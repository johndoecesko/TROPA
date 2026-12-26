using v2rayN.Desktop.Common;
using v2rayN.Desktop.Manager;

namespace v2rayN.Desktop;

internal class Program
{
    public static EventWaitHandle ProgramStarted;
    private static Mutex? _instanceMutex;

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // Smoke test compiled views without loading user configuration or touching OS routes.
        if (args is ["--check-views"] && OperatingSystem.IsWindows())
        {
            try
            {
                BuildAvaloniaApp().SetupWithoutStarting();
                var dashboard = new Views.DashboardView();
                var protection = new Views.ProtectionView();
                var routes = new Views.RoutesView();
                var diagnostics = new Views.DiagnosticsView();
                var backup = new Views.BackupAndRestoreView();
                var settings = new Views.SettingsHubView();
                settings.Measure(new Avalonia.Size(920, 720));
                dashboard.Measure(new Avalonia.Size(920, 720));
                backup.Measure(new Avalonia.Size(900, 600));
                if (dashboard.FindControl<Button>("showSubscription") == null ||
                    dashboard.FindControl<TextBox>("subscriptionInput")?.PasswordChar != '●' ||
                    dashboard.FindControl<Button>("saveRoute") != null ||
                    dashboard.FindControl<Button>("checkConnection") != null ||
                    dashboard.FindControl<Button>("goDiagnosis") == null ||
                    routes.FindControl<Button>("saveRoute") == null ||
                    routes.FindControl<ToggleSwitch>("allowLan") == null ||
                    diagnostics.FindControl<Button>("checkConnection") == null ||
                    diagnostics.FindControl<Button>("copyRouter") == null ||
                    protection.FindControl<Button>("enableDevice") == null ||
                    protection.FindControl<Button>("restoreVerified") == null ||
                    protection.FindControl<Expander>("expertProtection")?.IsExpanded != false ||
                    settings.FindControl<Expander>("expertSettings")?.IsExpanded != false ||
                    settings.FindControl<ToggleSwitch>("autoRun") == null ||
                    dashboard.FindControl<ToggleSwitch>("connectAuto") == null ||
                    dashboard.FindControl<Button>("cancelAuto") == null ||
                    dashboard.FindControl<Button>("surveyPeers") == null ||
                    settings.FindControl<Button>("portableUpdate") == null ||
                    backup.FindControl<TextBox>("copyPassword") == null)
                    throw new InvalidOperationException("Missing controls");
                var host = new Window { ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Width = 480, Height = 485, Content = dashboard };
                host.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var power = dashboard.FindControl<Button>("btnPower")!;
                var details = dashboard.FindControl<ScrollViewer>("details")!;
                dashboard.FindControl<TextBlock>("txtConnectionState")!.Text = "Проверка соединения";
                dashboard.FindControl<TextBlock>("txtPowerAction")!.Text = "Автоподключение";
                host.UpdateLayout();
                var powerY = power.TranslatePoint(default, dashboard)?.Y;
                details.Offset = new Avalonia.Vector(0, 400);
                host.UpdateLayout();
                if (powerY == null || powerY != power.TranslatePoint(default, dashboard)?.Y ||
                    power.Bounds.Height < 40 || details.Bounds.Height < 100 || details.Offset.Y == 0)
                    throw new InvalidOperationException("Compact dashboard navigation failed");
                foreach (var view in new UserControl[] { protection, routes, diagnostics, settings })
                {
                    host.Content = view;
                    host.UpdateLayout();
                    if (view.Bounds.Height < 100 || view.Bounds.Width < 300)
                        throw new InvalidOperationException($"Compact layout failed for {view.GetType().Name}");
                }
                host.Content = null;
                host.Close();
                Environment.ExitCode = 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Environment.ExitCode = 1;
            }
            return;
        }

        try
        {
            if (OnStartup(args) == false)
            {
                Environment.Exit(0);
                return;
            }

            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            // Last line of defense: an unhandled exception raised before the dispatcher
            // unhandled-exception handler is active aborts the process without any trace
            // in the app log (observed on macOS when relaunching right after wake).
            try
            {
                Logging.SaveLog("Unhandled exception during startup or shutdown", ex);
            }
            catch
            {
                // Ignore logging failures
            }
        }
    }

    private static bool OnStartup(string[]? Args)
    {
        if (Utils.IsWindows())
        {
            var exePathKey = Utils.GetMd5(Utils.GetExePath());
            var rebootas = (Args ?? []).Any(t => t == Global.RebootAs);
            ProgramStarted = new EventWaitHandle(false, EventResetMode.AutoReset, exePathKey, out var bCreatedNew);
            if (!rebootas && !bCreatedNew)
            {
                ProgramStarted.Set();
                return false;
            }
        }
        else
        {
            // Keep the named mutex alive for the process lifetime. Discarding the handle lets
            // the runtime finalize it, so the next launch sees no running instance.
            _instanceMutex = new Mutex(true, "v2rayN", out var bOnlyOneInstance);
            if (!bOnlyOneInstance)
            {
                return false;
            }
        }

        if (!AppManager.Instance.InitApp())
        {
            return false;
        }

        AppManager.Instance.WindowDialog = new WindowDialog();
        return true;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
           .UsePlatformDetect()
           //.WithInterFont()
           .WithFontByDefault()
#if DEBUG
           .WithDeveloperTools()
#endif
           .LogToTrace()
           .UseReactiveUI(_ => { });

        if (OperatingSystem.IsMacOS())
        {
            var showInDock = Design.IsDesignMode || ConfigTextHandler.Config.UiItem.MacOSShowInDock;
            builder = builder.With(new MacOSPlatformOptions { ShowInDock = showInDock });
        }

        return builder;
    }
}
