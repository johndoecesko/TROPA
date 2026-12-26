using Avalonia.Data.Converters;

namespace v2rayN.Desktop.Views;

public sealed class RouteNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => StatusBarViewModel.GetRoutingDisplayName(value as string) switch
        {
            "Всё через прокси" => "Весь интернет через VPN",
            "Российские сайты напрямую" => "Российские сайты без VPN",
            var name => name
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public partial class RoutesView : ReactiveUserControl<MainWindowViewModel>
{
    public RoutesView()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshLan();
        allowLan.Click += async (_, _) => await ChangeLanAsync();
        personalRoutes.SelectionChanged += (_, _) => removeRoute.IsEnabled = personalRoutes.SelectedIndex >= 0;
        async Task Edit(int action, int remove = -1)
        {
            if (ViewModel != null)
                await ViewModel.StatusBarViewModel.EditRoute(ruleInput.Text ?? "", ruleType.SelectedIndex == 1, action, remove);
        }
        saveRoute.Click += async (_, _) => await Edit(ruleTarget.SelectedIndex);
        inspectRoute.Click += async (_, _) => await Edit(-1);
        removeRoute.Click += async (_, _) =>
        {
            if (personalRoutes.SelectedIndex >= 0) await Edit(-1, personalRoutes.SelectedIndex);
        };
    }

    private void RefreshLan()
    {
        if (ViewModel == null) return;
        var state = ProtectionPolicy.Capture(ConfigTextHandler.Config.TunModeItem);
        allowLan.IsChecked = state.ManagedLan?.Count > 0;
        lanNetworks.Text = allowLan.IsChecked == true
            ? "Без VPN · " + string.Join(", ", state.ManagedLan!)
            : "Автоматические исключения выключены";
        var manual = (state.Exclusions ?? []).Except(state.ManagedLan ?? []).ToList();
        manualExclusions.IsVisible = manual.Count > 0;
        manualExclusions.Text = "Ручные исключения сохранятся · " + string.Join(", ", manual);
    }

    private async Task ChangeLanAsync()
    {
        if (ViewModel == null) return;
        allowLan.IsEnabled = false;
        lanFeedback.Text = "Настраиваем доступ…";
        try
        {
            var enable = allowLan.IsChecked == true;
            var ranges = enable ? await Task.Run(ProtectionPolicy.LocalNetworks) : [];
            if (enable && ranges.Count == 0)
            {
                lanFeedback.Text = "Домашняя сеть не найдена. Подключитесь по Wi-Fi или кабелю и повторите.";
                return;
            }
            var state = ProtectionPolicy.Capture(ConfigTextHandler.Config.TunModeItem);
            ProtectionPolicy.SetLan(state, ranges);
            if (enable && state.ManagedLan?.Count == 0)
            {
                lanFeedback.Text = "Для этих сетей уже есть ручные исключения.";
                return;
            }
            lanFeedback.Text = await ViewModel.StatusBarViewModel.ApplyProtectionAsync(state);
        }
        catch (Exception) { lanFeedback.Text = "Не удалось изменить доступ. Проверьте подключение к локальной сети."; }
        finally
        {
            RefreshLan();
            allowLan.IsEnabled = true;
        }
    }
}
