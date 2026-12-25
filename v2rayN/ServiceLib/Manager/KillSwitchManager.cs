using System.Diagnostics;

namespace ServiceLib.Manager;

/// <summary>
/// Changes the default outbound policy only. Existing explicit allow rules still apply.
/// Persist the three original defaults before mutation and retain them until verified cleanup.
/// </summary>
public sealed class KillSwitchManager
{
    private const string MarkerFileName = "killswitch.active";

    private static readonly Lazy<KillSwitchManager> _instance = new(() => new());
    public static KillSwitchManager Instance => _instance.Value;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsActive { get; private set; }

    private readonly string MarkerPath;
    private readonly Func<bool> _canManage;
    private readonly Func<List<string>> _corePaths;
    private readonly Func<string, List<string>?, Task<string>> _run;

    private KillSwitchManager() : this(Utils.GetConfigPath(MarkerFileName),
        () => Utils.IsWindows() && Utils.IsAdministrator(), GetCoreExePaths, RunAsync) { }

    internal KillSwitchManager(string path, Func<bool> canManage, Func<List<string>> corePaths,
        Func<string, List<string>?, Task<string>> run)
    {
        MarkerPath = path;
        _canManage = canManage;
        _corePaths = corePaths;
        _run = run;
    }

    public bool HasStaleMarker() => File.Exists(MarkerPath);

    // Outbound defaults only, in Domain / Private / Public order.
    public static bool IsSnapshot(string value) =>
        value.Length == 5 && value[1] == ',' && value[3] == ',' &&
        value.Split(',').All(x => x is "0" or "1");

    private const string Init = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        $phase = 'access'
        trap {
            [Console]::Out.WriteLine('TROPA-ERROR-' + $phase)
            exit 1
        }
        $fw = New-Object -ComObject HNetCfg.FwPolicy2
        $profiles = @(1,2,4)
        function Snapshot { ($profiles | ForEach-Object { [int]$fw.DefaultOutboundAction($_) }) -join ',' }
        function Cleanup {
            $script:phase = 'cleanup'
            $owned = @($fw.Rules | Where-Object { $_.Name -match '^Tropa-KillSwitch-Allow-(Local|DHCP|Core-[0-9]+)$' })
            foreach ($rule in $owned) { $fw.Rules.Remove($rule.Name) }
            if ($fw.Rules | Where-Object { $_.Name -match '^Tropa-KillSwitch-Allow-(Local|DHCP|Core-[0-9]+)$' }) { throw 'Cleanup failed' }
        }

        """;

    // Build detached COM objects before modifying any policy. Windows rejects the
    // IPv6 loopback literal ::1 in RemoteAddresses (0x80070057).
    private const string PrepareRules = """
        $phase = 'prepare'
        $pending = New-Object System.Collections.ArrayList
        function Allow($suffix, $path, $addresses, $dhcp) {
            $rule = New-Object -ComObject HNetCfg.FWRule
            $rule.Name = 'Tropa-KillSwitch-Allow-' + $suffix
            $rule.Direction = 2
            $rule.Action = 1
            $rule.Enabled = $true
            if ($path) { $rule.ApplicationName = $path }
            if ($addresses) { $rule.RemoteAddresses = $addresses }
            if ($dhcp) { $rule.Protocol = 17; $rule.RemotePorts = '67-68' }
            [void]$pending.Add($rule)
        }
        Allow 'Local' $null '127.0.0.0/8,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,169.254.0.0/16,fe80::/10,fc00::/7' $false
        Allow 'DHCP' $null $null $true
        $i = 0
        foreach ($path in ($env:TROPA_CORES -split '\|')) {
            Allow "Core-$i" $path $null $false
            $i++
        }
        """;

    internal static Task<string> CheckRulesAsync(string path) =>
        RunAsync(PrepareRules + "\n$pending.Count", [path]);

    public async Task<(bool Success, string Error)> EngageAsync()
    {
        if (!_canManage())
            return (false, "Для Kill Switch нужны права администратора Windows");

        await _gate.WaitAsync();
        try
        {
            if (IsActive) return (true, "");
            var paths = _corePaths();
            if (paths.Count == 0) return (false, "Не найдены ядра VPN");
            if (!HasStaleMarker())
            {
                var snapshot = await _run("Snapshot", null);
                if (!IsSnapshot(snapshot)) throw new IOException("Не удалось получить политики Windows");
                Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath)!);
                var temp = MarkerPath + ".tmp";
                await File.WriteAllTextAsync(temp, snapshot);
                File.Move(temp, MarkerPath);
            }
            await ReadSnapshotAsync();
            try
            {
                await _run(PrepareRules + "\n" + """
                    $phase = 'disabled'
                    foreach ($p in $profiles) {
                        if (!$fw.FirewallEnabled($p)) { throw 'Windows Firewall disabled' }
                    }
                    Cleanup
                    $phase = 'install'
                    foreach ($rule in $pending) { $fw.Rules.Add($rule) }
                    $phase = 'policy'
                    foreach ($p in $profiles) { $fw.DefaultOutboundAction($p) = 0 }
                    if ((Snapshot) -ne '0,0,0') { throw 'Policy verification failed' }
                    """, paths);
                IsActive = true;
                return (true, "");
            }
            catch
            {
                await RestoreAsync();
                throw;
            }
        }
        catch (Exception ex) { return (false, ex.Message); }
        finally { _gate.Release(); }
    }

    private async Task<string> ReadSnapshotAsync()
    {
        var value = await File.ReadAllTextAsync(MarkerPath);
        if (!IsSnapshot(value))
            throw new IOException("Нет сохранённых политик Kill Switch. Проверьте брандмауэр Windows вручную.");
        return value;
    }

    private async Task RestoreAsync()
    {
        var snapshot = await ReadSnapshotAsync();
        await _run($$"""
            $phase = 'restore'
            $actions = @({{snapshot}})
            for ($i=0; $i -lt 3; $i++) { $fw.DefaultOutboundAction($profiles[$i]) = $actions[$i] }
            if ((Snapshot) -ne '{{snapshot}}') { throw 'Restore failed' }
            Cleanup
            """, null);
        File.Delete(MarkerPath);
        IsActive = false;
    }

    public async Task<bool> DisengageAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!HasStaleMarker() && !IsActive) return true;
            if (!_canManage())
                throw new IOException("Для восстановления брандмауэра запустите Tropa от администратора");
            await RestoreAsync();
            return true;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(DisengageAsync), ex);
            NoticeManager.Instance.EnqueueError(ex.Message);
            return false;
        }
        finally { _gate.Release(); }
    }

    private static List<string> GetCoreExePaths()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var info in CoreInfoManager.Instance.GetCoreInfo())
        {
            if (info.CoreType == ECoreType.v2rayN || info.CoreExes == null)
            {
                continue;
            }

            foreach (var exeName in info.CoreExes)
            {
                var fullPath = Utils.GetBinPath(Utils.GetExeName(exeName), info.CoreType.ToString());
                if (File.Exists(fullPath))
                {
                    paths.Add(fullPath);
                }
            }
        }

        // Allow Tropa itself and AmazTool updater to download Aether, update subscriptions, and check IP.
        if (!string.IsNullOrEmpty(Environment.ProcessPath) && File.Exists(Environment.ProcessPath))
        {
            paths.Add(Environment.ProcessPath);
        }
        var tropaExe = Path.Combine(Utils.GetBaseDirectory(), Utils.GetExeName("Tropa"));
        if (File.Exists(tropaExe))
        {
            paths.Add(tropaExe);
        }
        var amazExe = Path.Combine(Utils.GetBaseDirectory(), Utils.GetExeName("AmazTool"));
        if (File.Exists(amazExe))
        {
            paths.Add(amazExe);
        }

        // Also allow optional external Aether core binary if present.
        var aetherRoot = Utils.GetBinPath("aether.exe");
        if (File.Exists(aetherRoot))
        {
            paths.Add(aetherRoot);
        }
        var aetherSub = Utils.GetBinPath("aether.exe", "aether");
        if (File.Exists(aetherSub))
        {
            paths.Add(aetherSub);
        }

        return [.. paths];
    }

    private static async Task<string> RunAsync(string script, List<string>? paths = null)
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Arguments = "-NoProfile -NonInteractive -EncodedCommand " +
                Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(Init + "\n" + script))
        };
        start.Environment["TROPA_CORES"] = string.Join("|", paths ?? []);
        using var process = Process.Start(start) ?? throw new IOException("PowerShell недоступен");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            await process.WaitForExitAsync();
            throw new TimeoutException("Брандмауэр Windows не ответил");
        }
        await error; // EncodedCommand can emit CLIXML on stderr. Never expose it to users.
        var result = (await output).Trim();
        if (process.ExitCode != 0) throw new IOException(FirewallError(result));
        return result;
    }

    internal static string FirewallError(string code) => code switch
    {
        "TROPA-ERROR-prepare" => "Windows отклонила параметры правил Kill Switch.",
        "TROPA-ERROR-disabled" => "Проверьте, включён ли брандмауэр Windows для всех профилей.",
        "TROPA-ERROR-install" => "Не удалось добавить исключения Kill Switch в брандмауэр Windows.",
        "TROPA-ERROR-policy" => "Не удалось применить исходящую политику Kill Switch.",
        "TROPA-ERROR-restore" => "Не удалось восстановить политики Windows. Снимок сохранён.",
        "TROPA-ERROR-cleanup" => "Не удалось удалить правила Tropa. Снимок сохранён.",
        _ => "Нет доступа к брандмауэру Windows. Проверьте права администратора и службу брандмауэра."
    };
}
