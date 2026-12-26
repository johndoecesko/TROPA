using Avalonia.Controls.Notifications;
using Avalonia.Platform.Storage;
using DialogHostAvalonia;
using v2rayN.Desktop.Base;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.Manager;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public partial class MainWindow : WindowBase<MainWindowViewModel>
{
    private enum NavSection
    {
        Dashboard,
        Protection,
        Routes,
        Diagnostics,
        Servers,
        Proxies,
        Connections,
        Logs,
        Settings,
    }

    private static Config _config;
    private readonly WindowNotificationManager? _manager;
    private readonly ThemeSettingViewModel _themeViewModel;
    private CheckUpdateView? _checkUpdateView;
    private BackupAndRestoreView? _backupAndRestoreView;
    private bool _blCloseByUser = false;

    private DashboardView? _dashboardView;
    private ProtectionView? _protectionView;
    private RoutesView? _routesView;
    private DiagnosticsView? _diagnosticsView;
    private ProfilesView? _profilesView;
    private ClashProxiesView? _clashProxiesView;
    private ClashConnectionsView? _clashConnectionsView;
    private MsgView? _msgView;
    private SettingsHubView? _settingsHubView;
    private NavSection _currentSection = NavSection.Dashboard;
    private DispatcherTimer? _dropHideTimer;

    public MainWindow()
    {
        InitializeComponent();

        _config = ConfigTextHandler.Config;
        _themeViewModel = new ThemeSettingViewModel();
        _manager = new WindowNotificationManager(TopLevel.GetTopLevel(this)) { MaxItems = 3, Position = NotificationPosition.TopRight };

        KeyDown += MainWindow_KeyDown;
        btnNewUpdate.Click += MenuCheckUpdate_Click;
        btnQuickTheme.Click += (_, _) => ToggleQuickTheme();
        btnExit.Click += MenuClose_Click;

        navDashboard.Click += (_, _) => NavigateTo(NavSection.Dashboard);
        navProtection.Click += (_, _) => NavigateTo(NavSection.Protection);
        navRoutes.Click += (_, _) => NavigateTo(NavSection.Routes);
        navDiagnostics.Click += (_, _) => NavigateTo(NavSection.Diagnostics);
        navServers.Click += (_, _) => NavigateTo(NavSection.Servers);
        navProxies.Click += (_, _) => NavigateTo(NavSection.Proxies);
        navConnections.Click += (_, _) => NavigateTo(NavSection.Connections);
        navLogs.Click += (_, _) => NavigateTo(NavSection.Logs);
        navSettings.Click += (_, _) => NavigateTo(NavSection.Settings);

        txtBrandVersion.Text = $"v{Utils.GetVersionInfo()}";

        InitDragDropImport();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.StatusBarViewModel.BlConnected, v => v.dotConnected.IsVisible).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusBarViewModel.BlConnected, v => v.dotDisconnected.IsVisible, connected => !connected).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.BlNewUpdate, v => v.btnNewUpdate.IsVisible).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusBarViewModel, v => v.contentStatusBarView.Content).DisposeWith(disposables);

            this.WhenAnyValue(v => v.ViewModel!.ShowClashUI)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(show =>
                {
                    if (!show && _currentSection is NavSection.Proxies or NavSection.Connections)
                    {
                        NavigateTo(NavSection.Dashboard);
                    }
                })
                .DisposeWith(disposables);

            ViewModel.ReadTextFromClipboardInteraction.RegisterHandler(async interaction =>
            {
                var result = await AvaUtils.GetClipboardData(this);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.ScanScreenInteraction.RegisterHandler(async interaction =>
            {
                ShowHideWindow(false);
                await Task.Delay(200);
                var result = QRCodeAvaloniaUtils.CaptureScreen();
                ShowHideWindow(true);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.BrowseImageFileInteraction.RegisterHandler(async interaction =>
            {
                var result = await UI.OpenFileDialog(null);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.ShowHideWindowInteraction.RegisterHandler(interaction =>
            {
                ShowHideWindow(interaction.Input);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            AppEvents.SendSnackMsgRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(async content => await DelegateSnackMsg(content))
              .DisposeWith(disposables);

            AppEvents.AppExitRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(_ => StorageUI())
              .DisposeWith(disposables);

            AppEvents.ShutdownRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(Shutdown)
              .DisposeWith(disposables);

            NavigateTo(_currentSection);
        });

        if (Utils.IsWindows())
        {
            Title = $"{Utils.GetVersion()} - {(Utils.IsAdministrator() ? ResUI.RunAsAdmin : ResUI.NotRunAsAdmin)}";

            if (!Design.IsDesignMode)
            {
                ThreadPool.RegisterWaitForSingleObject(Program.ProgramStarted, OnProgramStarted, null, -1, false);
                HotkeyManager.Instance.Init(_config, OnHotkeyHandler);
            }
        }
        else
        {
            Title = $"{Utils.GetVersion()}";
        }

        if (_config.UiItem.AutoHideStartup && Utils.IsWindows())
        {
            WindowState = WindowState.Minimized;
        }
    }

    #region Navigation

    private void NavigateTo(NavSection section)
    {
        if (section is NavSection.Proxies or NavSection.Connections && ViewModel?.ShowClashUI != true)
        {
            section = NavSection.Dashboard;
        }

        _currentSection = section;
        UpdateNavButtonStates(section);

        contentMain.Content = section switch
        {
            NavSection.Protection => _protectionView ??= new ProtectionView { ViewModel = ViewModel },
            NavSection.Routes => _routesView ??= new RoutesView { ViewModel = ViewModel },
            NavSection.Diagnostics => _diagnosticsView ??= new DiagnosticsView
            {
                ViewModel = ViewModel,
                OpenProtection = () => NavigateTo(NavSection.Protection),
                OpenRoutes = () => NavigateTo(NavSection.Routes),
                OpenServers = () => NavigateTo(NavSection.Servers),
                OpenLogs = () => NavigateTo(NavSection.Logs)
            },
            NavSection.Servers => EnsureProfilesView(),
            NavSection.Proxies => _clashProxiesView ??= new ClashProxiesView { DataContext = ViewModel?.ClashProxiesViewModel },
            NavSection.Connections => _clashConnectionsView ??= new ClashConnectionsView { DataContext = ViewModel?.ClashConnectionsViewModel },
            NavSection.Logs => _msgView ??= new MsgView { DataContext = ViewModel?.MsgViewModel },
            NavSection.Settings => EnsureSettingsHubView(),
            _ => EnsureDashboardView(),
        };
    }

    private DashboardView EnsureDashboardView()
    {
        if (_dashboardView is null)
        {
            _dashboardView = new DashboardView { ViewModel = ViewModel };
            _dashboardView.ProtectionRequested += () => NavigateTo(NavSection.Protection);
            _dashboardView.DiagnosisRequested += async () =>
            {
                NavigateTo(NavSection.Diagnostics);
                await _diagnosticsView!.CheckAsync();
            };
            _dashboardView.TransferRequested += () => MenuBackupAndRestore_Click(this, new RoutedEventArgs());
            _dashboardView.NavigateToServersRequested += () => NavigateTo(NavSection.Servers);
            _dashboardView.NavigateToLogsRequested += () => NavigateTo(NavSection.Logs);
        }
        else
        {
            _dashboardView.ViewModel = ViewModel;
        }
        return _dashboardView;
    }

    private ProfilesView EnsureProfilesView()
    {
        if (_profilesView is null)
        {
            _profilesView = new ProfilesView { DataContext = ViewModel?.ProfilesViewModel };
            if (ViewModel != null)
            {
                _profilesView.AttachMainViewModel(ViewModel);
            }
        }
        return _profilesView;
    }

    private SettingsHubView EnsureSettingsHubView()
    {
        if (_settingsHubView is null)
        {
            _settingsHubView = new SettingsHubView { ViewModel = ViewModel };
            _settingsHubView.AttachThemeViewModel(_themeViewModel);
            _settingsHubView.CheckUpdateRequested += () => MenuCheckUpdate_Click(this, new RoutedEventArgs());
            _settingsHubView.BackupAndRestoreRequested += () => MenuBackupAndRestore_Click(this, new RoutedEventArgs());
            _settingsHubView.UwpLoopbackRequested += () => MenuSettingsSetUWP_Click(this, new RoutedEventArgs());
        }
        else
        {
            _settingsHubView.ViewModel = ViewModel;
        }
        return _settingsHubView;
    }

    private void UpdateNavButtonStates(NavSection activeSection)
    {
        navDashboard.Classes.Set("Active", activeSection == NavSection.Dashboard);
        navProtection.Classes.Set("Active", activeSection == NavSection.Protection);
        navRoutes.Classes.Set("Active", activeSection == NavSection.Routes);
        navDiagnostics.Classes.Set("Active", activeSection == NavSection.Diagnostics);
        navServers.Classes.Set("Active", activeSection == NavSection.Servers);
        navProxies.Classes.Set("Active", activeSection == NavSection.Proxies);
        navConnections.Classes.Set("Active", activeSection == NavSection.Connections);
        navLogs.Classes.Set("Active", activeSection == NavSection.Logs);
        navSettings.Classes.Set("Active", activeSection == NavSection.Settings);
    }

    private void ToggleQuickTheme()
    {
        var isCurrentlyDark = _themeViewModel.CurrentTheme is nameof(ETheme.Dark)
            or nameof(ETheme.Aquatic)
            or nameof(ETheme.Dusk)
            or nameof(ETheme.NightSky);
        _themeViewModel.CurrentTheme = isCurrentlyDark ? nameof(ETheme.Light) : nameof(ETheme.Dark);
    }

    #endregion Navigation

    #region Event

    private void OnProgramStarted(object state, bool timeout)
    {
        Dispatcher.UIThread.Post(() =>
                ShowHideWindow(true),
            DispatcherPriority.Default);
    }

    private async Task DelegateSnackMsg(SnackMessage msg)
    {
        var (type, seconds) = msg.Severity switch
        {
            ENoticeSeverity.Success => (NotificationType.Success, 4),
            ENoticeSeverity.Warning => (NotificationType.Warning, 7),
            ENoticeSeverity.Error => (NotificationType.Error, 10),
            _ => (NotificationType.Information, 5),
        };
        _manager?.Show(new Avalonia.Controls.Notifications.Notification(null, msg.Content, type, TimeSpan.FromSeconds(seconds)));
        await Task.CompletedTask;
    }

    private void OnHotkeyHandler(EGlobalHotkey e)
    {
        switch (e)
        {
            case EGlobalHotkey.ShowForm:
                Dispatcher.UIThread.Post(() => ShowHideWindow(null));
                break;

            case EGlobalHotkey.SystemProxyClear:
            case EGlobalHotkey.SystemProxySet:
            case EGlobalHotkey.SystemProxyUnchanged:
            case EGlobalHotkey.SystemProxyPac:
                AppEvents.SysProxyChangeRequested.Publish((ESysProxyType)((int)e - 1));
                break;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_blCloseByUser)
        {
            return;
        }

        Logging.SaveLog("OnClosing -> " + e.CloseReason.ToString());

        switch (e.CloseReason)
        {
            case WindowCloseReason.OwnerWindowClosing or WindowCloseReason.WindowClosing:
                e.Cancel = true;
                ShowHideWindow(false);
                break;

            case WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown:
                await AppManager.Instance.AppExitAsync(false);
                break;
        }

        base.OnClosing(e);
    }

    private async void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            switch (e.Key)
            {
                case Key.V:
                    if (e.Source is TextBox) return;
                    await AddServerViaClipboardAsync();
                    break;

                case Key.S:
                    await ScanScreenTaskAsync();
                    break;
            }
        }
        else
        {
            if (e.Key == Key.F5)
            {
                ViewModel?.Reload();
            }
        }
    }

    private void MenuSettingsSetUWP_Click(object? sender, RoutedEventArgs e)
    {
        ProcUtils.ProcessStart(Utils.GetBinPath("EnableLoopback.exe"));
    }

    public async Task AddServerViaClipboardAsync()
    {
        var clipboardData = await AvaUtils.GetClipboardData(this);
        if (clipboardData.IsNotEmpty() && ViewModel != null)
        {
            await ViewModel.AddServerViaClipboardAsync(clipboardData);
        }
    }

    public async Task ScanScreenTaskAsync()
    {
        ShowHideWindow(false);

        await Task.Delay(200);

        var bytes = QRCodeAvaloniaUtils.CaptureScreen();
        if (bytes != null && ViewModel != null)
        {
            await ViewModel.ScanScreenResult(bytes);
        }

        ShowHideWindow(true);
    }

    private void MenuCheckUpdate_Click(object? sender, RoutedEventArgs e)
    {
        _checkUpdateView ??= new CheckUpdateView();
        _checkUpdateView.ViewModel = ViewModel?.CheckUpdateViewModel;
        DialogHost.Show(_checkUpdateView);

        AppEvents.HasUpdateNotified.Publish(false);
    }

    private void MenuBackupAndRestore_Click(object? sender, RoutedEventArgs e)
    {
        _backupAndRestoreView ??= new BackupAndRestoreView();
        _backupAndRestoreView.ViewModel = ViewModel?.BackupAndRestoreViewModel;
        DialogHost.Show(_backupAndRestoreView);
    }

    private async void MenuClose_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (await UI.ShowYesNo(ResUI.menuExitTips) != ButtonResult.Yes)
            {
                return;
            }

            _blCloseByUser = true;
            StorageUI();

            await AppManager.Instance.AppExitAsync(true);
        }
        catch
        {
            // Ignore
        }
    }

    private void Shutdown(bool obj)
    {
        if (obj is bool b && _blCloseByUser == false)
        {
            _blCloseByUser = b;
        }
        StorageUI();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            HotkeyManager.Instance.Dispose();
            desktop.Shutdown();
        }
    }

    #endregion Event

    #region Drag-and-drop import

    private void InitDragDropImport()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnImportDragOver);
        AddHandler(DragDrop.DragOverEvent, OnImportDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnImportDragLeave);
        AddHandler(DragDrop.DropEvent, OnImportDrop);
    }

    private static bool IsImportableDrag(DragEventArgs e)
    {
        return e.DataTransfer.Contains(DataFormat.File) || e.DataTransfer.Contains(DataFormat.Text);
    }

    private void OnImportDragOver(object? sender, DragEventArgs e)
    {
        if (!IsImportableDrag(e))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        e.DragEffects = DragDropEffects.Copy;
        SetDropOverlayVisible(true);
    }

    private void OnImportDragLeave(object? sender, DragEventArgs e)
    {
        // DragLeave also fires when the pointer moves between child elements (followed at once by
        // DragEnter), so hiding is deferred slightly to avoid flicker.
        if (_dropHideTimer == null)
        {
            _dropHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _dropHideTimer.Tick += (_, _) => SetDropOverlayVisible(false);
        }
        _dropHideTimer.Stop();
        _dropHideTimer.Start();
    }

    private void SetDropOverlayVisible(bool visible)
    {
        _dropHideTimer?.Stop();
        if (dropOverlay.IsVisible != visible)
        {
            dropOverlay.IsVisible = visible;
        }
    }

    private async void OnImportDrop(object? sender, DragEventArgs e)
    {
        SetDropOverlayVisible(false);
        if (ViewModel == null || !IsImportableDrag(e))
        {
            return;
        }

        try
        {
            // Read everything synchronously: the drag data is not guaranteed to outlive the event.
            var hasFiles = e.DataTransfer.Contains(DataFormat.File);
            var paths = hasFiles
                ? (e.DataTransfer.TryGetFiles() ?? [])
                    .Select(item => item.TryGetLocalPath())
                    .Where(path => path.IsNotEmpty() && MainWindowViewModel.IsSupportedDropFile(path))
                    .Select(path => path!)
                    .ToList()
                : [];
            var text = hasFiles ? null : e.DataTransfer.TryGetText();
            e.Handled = true;

            if (hasFiles && paths.Count == 0)
            {
                NoticeManager.Instance.EnqueueWarning(ResUI.ImportNothingFound);
                return;
            }
            if (!hasFiles && text.IsNullOrEmpty())
            {
                return;
            }

            await ViewModel.ImportFromDropAsync(text, paths);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MainWindow.OnImportDrop", ex);
        }
    }

    #endregion Drag-and-drop import

    #region UI

    public void ShowHideWindow(bool? blShow)
    {
        var bl = blShow ??
                    (Utils.IsLinux() || Utils.IsMacOS()
                    ? (!AppManager.Instance.ShowInTaskbar ^ (WindowState == WindowState.Minimized))
                    : !AppManager.Instance.ShowInTaskbar);
        if (bl)
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
            Focus();
        }
        else
        {
            if (Utils.IsLinux() && _config.UiItem.Hide2TrayWhenClose == false)
            {
                WindowState = WindowState.Minimized;
                return;
            }

            foreach (var ownedWindow in OwnedWindows)
            {
                ownedWindow.Close();
            }
            Hide();
        }

        AppManager.Instance.ShowInTaskbar = bl;
    }

    protected override void OnLoaded(object? sender, RoutedEventArgs e)
    {
        base.OnLoaded(sender, e);
        if (_config.UiItem.AutoHideStartup)
        {
            ShowHideWindow(false);
        }
    }

    private void StorageUI()
    {
        ConfigTextHandler.SaveWindowSizeItem(GetType().Name, Width, Height);
    }

    #endregion UI
}
