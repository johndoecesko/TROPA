using System.IO.Compression;

namespace ServiceLib.Manager;

public sealed record PortableUpdate(Version Version, string Tag, string Digest)
{
    internal const string Repo = "johndoecesko/TROPA";
    internal string Root => $"Tropa-{Tag}-win-x64";
    private const long Limit = 512L << 20;

    internal static PortableUpdate? Find(JsonElement releases, Version installed)
    {
        PortableUpdate? best = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean()) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!Regex.IsMatch(tag, @"\A[0-9]+\.[0-9]+\.[0-9]+(-preview\.[0-9]+)?\z") ||
                !System.Version.TryParse(tag.Split('-')[0], out var version) || version <= installed ||
                best != null && version <= best.Version) continue;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != $"Tropa-{tag}-win-x64.zip" ||
                    !asset.TryGetProperty("digest", out var value) || value.GetString() is not string hash ||
                    !Regex.IsMatch(hash, @"\Asha256:[a-fA-F0-9]{64}\z")) continue;
                best = new(version, tag, hash[7..]);
            }
        }
        return best;
    }

    private static HttpClient Client()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(8), MaxResponseContentBufferSize = 8 << 20 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Tropa/" + Utils.GetVersionInfo());
        return client;
    }

    public static async Task<PortableUpdate?> Check(CancellationToken token)
    {
        using var client = Client();
        using var list = JsonDocument.Parse(await client.GetByteArrayAsync($"https://api.github.com/repos/{Repo}/releases", token));
        return Find(list.RootElement, System.Version.Parse(Utils.GetVersionInfo()));
    }

    internal void Extract(string archive, string work)
    {
        using var data = File.OpenRead(archive);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(data)), Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Контрольная сумма не совпала");
        data.Position = 0;
        using var zip = new ZipArchive(data);
        if (zip.Entries.Count > 5000 || zip.Entries.Sum(e => e.Length) > Limit * 3 ||
            zip.Entries.Any(e => !e.FullName.StartsWith(Root + "/", StringComparison.Ordinal) ||
                e.FullName.IndexOfAny(['\\', ':']) >= 0 ||
                e.FullName.Split('/').Any(p => p is "." or ".." || p.EndsWith(' ') || p.EndsWith('.') ||
                    p.Equals("guiConfigs", StringComparison.OrdinalIgnoreCase))) ||
            new[] { "Tropa.exe", "bin/xray/xray.exe", "bin/sing_box/sing-box.exe", "bin/mihomo/mihomo.exe" }
                .Any(p => zip.GetEntry(Root + "/" + p) == null))
            throw new InvalidDataException("Неверный состав обновления");
        zip.ExtractToDirectory(work);
    }

    internal static void CopySettings(string source, string destination)
    {
        if (Directory.Exists(destination)) throw new IOException("Настройки уже существуют");
        Directory.CreateDirectory(destination);
        File.Copy(Path.Combine(source, Global.ConfigFileName), Path.Combine(destination, Global.ConfigFileName));
        if (!File.Exists(Path.Combine(source, "guiNDB.db"))) throw new InvalidDataException("Нет базы профилей");
        using var db = new SQLite.SQLiteConnection(Path.Combine(source, "guiNDB.db"), false);
        var target = Path.Combine(destination, "guiNDB.db");
        db.Execute("VACUUM INTO ?", target);
        using var check = new SQLite.SQLiteConnection(target, false);
        if (check.ExecuteScalar<string>("PRAGMA integrity_check") != "ok") throw new InvalidDataException();
    }

    public async Task<string> Stage(CancellationToken token)
    {
        if (!Regex.IsMatch(Tag, @"\A[0-9]+\.[0-9]+\.[0-9]+(-preview\.[0-9]+)?\z")) throw new InvalidDataException();
        if (!OperatingSystem.IsWindows() || RuntimeInformation.OSArchitecture != Architecture.X64 ||
            Environment.GetEnvironmentVariable(Global.LocalAppData) == "1") throw new NotSupportedException();
        var parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tropa", "Versions");
        Directory.CreateDirectory(parent);
        var target = Path.Combine(parent, Root);
        if (Directory.Exists(target)) throw new IOException("Версия уже распакована");
        var work = Directory.CreateDirectory(Path.Combine(parent, ".update-" + Guid.NewGuid().ToString("N")));
        try
        {
            var archive = Path.Combine(work.FullName, "update.zip");
            using var client = Client();
            using (var stream = await client.GetStreamAsync($"https://github.com/{Repo}/releases/download/{Tag}/{Root}.zip", token))
            await using (var file = new FileStream(archive, FileMode.CreateNew, FileAccess.Write))
            {
                var chunk = new byte[131072];
                int n;
                while ((n = await stream.ReadAsync(chunk, token)) > 0)
                {
                    if (file.Position + n > Limit) throw new InvalidDataException();
                    await file.WriteAsync(chunk.AsMemory(0, n), token);
                }
            }
            await Task.Run(() => Extract(archive, work.FullName), token);
            if (KillSwitchManager.Instance.IsActive || KillSwitchManager.Instance.HasStaleMarker() ||
                await ConfigTextHandler.SaveConfig() != 0) throw new InvalidOperationException();
            await ProfileExManager.Instance.SaveTo();
            var staged = Path.Combine(work.FullName, Root);
            await Task.Run(() => CopySettings(Utils.GetConfigPath(), Path.Combine(staged, "guiConfigs")), token);
            token.ThrowIfCancellationRequested();
            Directory.Move(staged, target);
            return target;
        }
        finally { work.Delete(true); }
    }
}
