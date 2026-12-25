using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class BackupAndRestoreView : ReactiveUserControl<BackupAndRestoreViewModel>
{
    public BackupAndRestoreView()
    {
        InitializeComponent();
        menuLocalBackup.Click += MenuLocalBackup_Click;
        menuLocalRestore.Click += MenuLocalRestore_Click;

        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, vm => vm.OperationMsg, v => v.txtMsg.Text).DisposeWith(disposables);

            this.Bind(ViewModel, vm => vm.SelectedSource.Url, v => v.txtWebDavUrl.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.UserName, v => v.txtWebDavUserName.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.Password, v => v.txtWebDavPassword.Text).DisposeWith(disposables);
            this.Bind(ViewModel, vm => vm.SelectedSource.DirName, v => v.txtWebDavDirName.Text).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.WebDavCheckCmd, v => v.menuWebDavCheck).DisposeWith(disposables);

            this.BindCommand(ViewModel, vm => vm.RemoteBackupCmd, v => v.menuRemoteBackup).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RemoteRestoreCmd, v => v.menuRemoteRestore).DisposeWith(disposables);
        });
    }

    private async void MenuLocalBackup_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel == null) return;
        var encrypted = protectCopy.IsChecked == true;
        if (encrypted && (copyPassword.Text?.Length ?? 0) < 12)
        {
            ViewModel.OperationMsg = "Введите пароль длиной не менее 12 символов.";
            copyPassword.Focus();
            return;
        }
        var fileName = await UI.SaveFileDialog(encrypted ? "TROPA|*.tropa" : "Zip|*.zip", "Tropa-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        if (fileName.IsNullOrEmpty())
        {
            return;
        }

        if (ViewModel == null) return;
        if (protectCopy.IsChecked != true && fileName.EndsWith(".tropa", StringComparison.OrdinalIgnoreCase))
        {
            ViewModel.OperationMsg = "Для .tropa включите шифрование и введите пароль";
            return;
        }
        if (protectCopy.IsChecked == true)
        {
            var password = copyPassword.Text ?? "";
            copyPassword.Text = "";
            await ViewModel.LocalProtected(fileName.EndsWith(".tropa", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".tropa", password, false);
        }
        else
        {
            await ConfigTextHandler.SaveConfig();
            await ViewModel.LocalBackup(fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".zip");
        }
    }

    private async void MenuLocalRestore_Click(object? sender, RoutedEventArgs e)
    {
        var fileName = await UI.OpenFileDialog(null);
        if (fileName.IsNullOrEmpty())
        {
            return;
        }

        if (ViewModel == null) return;
        var encrypted = fileName.EndsWith(".tropa", StringComparison.OrdinalIgnoreCase);
        if (!encrypted && !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ViewModel.OperationMsg = "Выберите копию .tropa или .zip";
            return;
        }
        if (encrypted && (copyPassword.Text?.Length ?? 0) < 12)
        {
            protectCopy.IsChecked = true;
            ViewModel.OperationMsg = "Введите пароль копии и повторите импорт.";
            copyPassword.Focus();
            return;
        }
        if (await UI.ShowYesNo("Заменить настройки, серверы и подписки данными из копии? TROPA перезапустится.") != ButtonResult.Yes) return;
        if (encrypted)
        {
            var password = copyPassword.Text ?? "";
            copyPassword.Text = "";
            await ViewModel.LocalProtected(fileName, password, true);
        }
        else await ViewModel.LocalRestore(fileName);
    }
}
