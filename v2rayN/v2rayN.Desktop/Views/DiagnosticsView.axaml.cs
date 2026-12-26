using Avalonia.Input.Platform;

namespace v2rayN.Desktop.Views;

public partial class DiagnosticsView : ReactiveUserControl<MainWindowViewModel>
{
    public Action? OpenProtection { get; init; }
    public Action? OpenRoutes { get; init; }
    public Action? OpenServers { get; init; }
    public Action? OpenLogs { get; init; }

    public DiagnosticsView()
    {
        InitializeComponent();
        checkConnection.Click += async (_, _) => await CheckAsync();
        restartConnection.Click += async (_, _) => await CheckAsync(repair: true);
        checkInternet.Click += async (_, _) => await CheckAsync(direct: true);
        copyReport.Click += async (_, _) =>
        {
            if (ViewModel != null) await CopyAsync(ViewModel.StatusBarViewModel.Checks, feedback, "Отчёт скопирован");
        };
        copyRouter.Click += async (_, _) => await CopyAsync("Find-NetRoute -RemoteIPAddress 192.168.0.1", routerFeedback,
            "Команда скопирована. Вставьте её в PowerShell. Если адрес роутера другой, замените 192.168.0.1.");
        fixProtection.Click += (_, _) => OpenProtection?.Invoke();
        fixLan.Click += (_, _) => OpenRoutes?.Invoke();
        chooseServer.Click += (_, _) => OpenServers?.Invoke();
        showLog.Click += (_, _) => OpenLogs?.Invoke();
        externalDns.Click += (_, _) => OpenTest("https://www.dnsleaktest.com/");
        externalIPv6.Click += (_, _) => OpenTest("https://test-ipv6.com/");
        externalRtc.Click += (_, _) => OpenTest("https://browserleaks.com/webrtc");
    }

    public async Task CheckAsync(bool repair = false, bool direct = false)
    {
        if (ViewModel == null || !actions.IsEnabled) return;
        actions.IsEnabled = checkInternet.IsEnabled = false;
        feedback.Text = "";
        try
        {
            if (direct) await ViewModel.StatusBarViewModel.CheckInternetAsync();
            else await ViewModel.StatusBarViewModel.DiagnoseAsync(repair);
        }
        catch (Exception) { feedback.Text = "Проверка не завершена. Откройте журнал и повторите попытку."; }
        finally { actions.IsEnabled = checkInternet.IsEnabled = true; }
    }

    private async Task CopyAsync(string value, TextBlock output, string message)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            await clipboard.SetTextAsync(value);
            output.Text = message;
        }
        catch (Exception) { output.Text = "Не удалось записать текст в буфер обмена."; }
    }

    private static void OpenTest(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { NoticeManager.Instance.EnqueueWarning("Не удалось открыть браузер"); }
    }
}
