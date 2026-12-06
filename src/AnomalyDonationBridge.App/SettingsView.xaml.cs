using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using Microsoft.Win32;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.DonationAlerts;
using AnomalyDonationBridge.DonateX;

namespace AnomalyDonationBridge.App;

public partial class SettingsView : UserControl, IDisposable
{
    private const string SupportCardNumber = "2200396126139183";
    private readonly GitHubReleaseUpdateChecker _updateChecker = new();
    private readonly SettingsViewModel _viewModel;
    private readonly System.Windows.Threading.DispatcherTimer _integrationRefresh = new()
    { Interval = TimeSpan.FromMilliseconds(500) };
    private static readonly DependencyPropertyKey IsCompactNavigationPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsCompactNavigation), typeof(bool), typeof(SettingsView), new PropertyMetadata(false));
    public static readonly DependencyProperty IsCompactNavigationProperty = IsCompactNavigationPropertyKey.DependencyProperty;
    public bool IsCompactNavigation => (bool)GetValue(IsCompactNavigationProperty);

    private bool _initialized, _disposed;
    private Task? _pendingApply;
    private Window? HostWindow => Window.GetWindow(this);
    internal Task PendingApply => _pendingApply ?? Task.CompletedTask;
    internal event EventHandler? CloseRequested;

    public SettingsView(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _integrationRefresh.Tick += (_, _) =>
        {
            if (YouTubeChatTab.IsSelected) _viewModel.RefreshYouTubeChat();
            if (DonattyTab.IsSelected || OdaTab.IsSelected) _viewModel.RefreshExternalDonationState();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !_disposed)
            {
                _viewModel.RefreshYouTubeChat();
                _viewModel.RefreshExternalDonationState();
                _integrationRefresh.Start();
            }
            else _integrationRefresh.Stop();
        };
        Loaded += async (_, _) =>
        {
            if (_initialized || _disposed) return;
            _initialized = true;
            await RunAsync(_viewModel.RefreshAddonStatusAsync, showDialog: false);
            await RunAsync(_viewModel.RefreshEffectsStatusAsync, showDialog: false);
        };
    }

    internal void EditPresetHotkey(int presetNumber)
    {
        _viewModel.AddActivePresetHotkey(presetNumber);
        SettingsTabs.SelectedItem = HotkeySettingsTab;
    }

    private void Surface_SizeChanged(object sender, SizeChangedEventArgs e) =>
        SetValue(IsCompactNavigationPropertyKey, e.NewSize.Width < 800);

    public void Dispose()
    {
        _disposed = true;
        _integrationRefresh.Stop();
        ClientSecretBox.Clear();
        DonateXTokenBox.Clear();
        DonattyTokenBox.Clear();
        OdaTokenBox.Clear();
        YouTubeKeyBox.Clear();
    }

    private void BrowseGame_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Выберите папку игры", Multiselect = false };
        if (Directory.Exists(_viewModel.GamePath)) dialog.InitialDirectory = _viewModel.GamePath;
        if (dialog.ShowDialog(HostWindow) == true)
        {
            _viewModel.GamePath = dialog.FolderName;
            _ = RunAsync(_viewModel.RefreshAddonStatusAsync, showDialog: false);
            _ = RunAsync(_viewModel.RefreshEffectsStatusAsync, showDialog: false);
        }
    }

    private void BrowseEditor_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Выберите редактор", Filter = "Программы (*.exe)|*.exe|Все файлы (*.*)|*.*" };
        if (dialog.ShowDialog(HostWindow) == true) _viewModel.EditorPath = dialog.FileName;
    }

    private void OpenDataDirectory_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_viewModel.DataDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = _viewModel.DataDirectory,
            UseShellExecute = true
        });
    }

    private void BrowseEffectMod_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Выберите корень мода MO2 для эффектов", Multiselect = false };
        if (Directory.Exists(_viewModel.EffectMo2ModPath)) dialog.InitialDirectory = _viewModel.EffectMo2ModPath;
        if (dialog.ShowDialog(HostWindow) == true)
        {
            _viewModel.EffectMo2ModPath = dialog.FolderName;
            _ = RunAsync(_viewModel.RefreshEffectsStatusAsync, showDialog: false);
        }
    }

    private void OpenEffectsDirectory_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_viewModel.EffectsDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = _viewModel.EffectsDirectory,
            UseShellExecute = true
        });
    }

    private async void RefreshEffects_Click(object sender, RoutedEventArgs e)
        => await RunAsync(_viewModel.RefreshEffectsStatusAsync, showDialog: false);

    private void OpenApplications_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(DonationAlertsEndpoints.Applications) { UseShellExecute = true });

    private void OpenApiDocumentation_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(DonationAlertsEndpoints.ApiDocumentation) { UseShellExecute = true });

    private void OpenDonateXCabinet_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(DonateXEndpoints.Cabinet) { UseShellExecute = true });

    private void OpenDonateXApiDocumentation_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(DonateXEndpoints.ApiDocumentation) { UseShellExecute = true });

    private void RepositoryLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void CopySupportCard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(SupportCardNumber);
            _viewModel.Status = "Номер карты Т-Банка скопирован.";
        }
        catch
        {
            _viewModel.Status = "Не удалось скопировать номер. Выделите и скопируйте его вручную.";
        }
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckForUpdatesButton.IsEnabled = false;
        CheckForUpdatesButton.Content = "Проверка…";
        try
        {
            var result = await _updateChecker.CheckAsync();
            if (!result.IsUpdateAvailable)
            {
                AppDialogs.Info(HostWindow, "Проверка обновлений", $"У вас установлена актуальная версия {result.CurrentVersion}.");
                return;
            }

            if (AppDialogs.Confirm(HostWindow, "Доступно обновление",
                $"Доступна новая версия {result.LatestVersion}.\n" +
                $"Установлена версия {result.CurrentVersion}.\n\n" +
                "Открыть страницу релиза в браузере?",
                "Открыть", destructive: false))
            {
                Process.Start(new ProcessStartInfo(result.ReleaseUri.AbsoluteUri) { UseShellExecute = true });
            }
        }
        catch (Exception exception)
        {
            AppDialogs.Info(HostWindow, "Проверка обновлений",
                "Не удалось проверить обновления. Проверьте подключение к интернету.\n\n" + exception.Message);
        }
        finally
        {
            CheckForUpdatesButton.Content = "Проверить обновление";
            CheckForUpdatesButton.IsEnabled = true;
        }
    }

    private void Hotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox textBox) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (GlobalHotkeyGesture.IsModifierKey(key)) return;
        var value = GlobalHotkeyGesture.Format(key, Keyboard.Modifiers);
        if (textBox.Name == nameof(ToggleDonationProcessingHotkeyBox))
            _viewModel.ToggleDonationProcessingHotkey = value;
        else if (textBox.Name == nameof(RepeatLastDonationHotkeyBox))
            _viewModel.RepeatLastDonationHotkey = value;
        else if (textBox.DataContext is ActivePresetHotkeyViewModel presetHotkey)
            presetHotkey.Hotkey = value;
    }

    private void AddPresetHotkey_Click(object sender, RoutedEventArgs e) =>
        _viewModel.AddActivePresetHotkey();

    private void ClearPresetHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ActivePresetHotkeyViewModel binding })
            binding.Hotkey = string.Empty;
    }

    private void RemovePresetHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ActivePresetHotkeyViewModel binding })
            _viewModel.RemoveActivePresetHotkey(binding);
    }

    private void ClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string target }) return;
        if (target == "toggle") _viewModel.ToggleDonationProcessingHotkey = string.Empty;
        else if (target == "repeat") _viewModel.RepeatLastDonationHotkey = string.Empty;
    }

    private void AddManualExclusion_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ManualCatalogExclusionWindow { Owner = HostWindow };
        if (AppDialogs.ShowModal(dialog) != true) return;
        try
        {
            _viewModel.AddManualCatalogExclusion(
                dialog.SelectedKind, dialog.SectionId, dialog.DisplayName);
        }
        catch (Exception exception)
        {
            _viewModel.Status = exception.Message;
            AppDialogs.Info(HostWindow, "Anomaly Donation Bridge", exception.Message);
        }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
        => await RunAsync(() => _viewModel.ConnectAsync(ClientSecretBox.Password, LoopbackOAuthFlow.OpenSystemBrowser));

    private async void Disconnect_Click(object sender, RoutedEventArgs e)
        => await RunAsync(() => _viewModel.DisconnectAsync(false));

    private async void Forget_Click(object sender, RoutedEventArgs e)
    {
        if (AppDialogs.Confirm(HostWindow, "Забыть подключение", "Удалить токены, Client ID и сохранённый Client Secret?", "Удалить"))
        {
            await RunAsync(() => _viewModel.DisconnectAsync(true));
            ClientSecretBox.Clear();
        }
    }

    private async void ConnectDonateX_Click(object sender, RoutedEventArgs e)
        => await RunAsync(() => _viewModel.ConnectDonateXAsync(DonateXTokenBox.Password));

    private void OpenDonattyCabinet_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(ExternalDonationProviders.DonattyCabinet) { UseShellExecute = true });

    private void OpenDonattyDocumentation_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(ExternalDonationProviders.DonattyDocumentation) { UseShellExecute = true });

    private void OpenOdaCabinet_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(ExternalDonationProviders.OdaCabinet) { UseShellExecute = true });

    private void OpenOdaDocumentation_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(ExternalDonationProviders.OdaDocumentation) { UseShellExecute = true });

    private async void ConnectDonatty_Click(object sender, RoutedEventArgs e)
        => await ConnectExternalDonationAsync(ExternalDonationProvider.Donatty, DonattyTokenBox);

    private async void ConnectOda_Click(object sender, RoutedEventArgs e)
        => await ConnectExternalDonationAsync(ExternalDonationProvider.Oda, OdaTokenBox);

    private async Task ConnectExternalDonationAsync(ExternalDonationProvider provider, PasswordBox box)
    {
        if (await RunAsync(() => _viewModel.ConnectExternalDonationAsync(provider, box.Password))) box.Clear();
    }

    private async void DisconnectDonatty_Click(object sender, RoutedEventArgs e)
        => await DisconnectExternalDonationAsync(ExternalDonationProvider.Donatty, DonattyTokenBox);

    private async void DisconnectOda_Click(object sender, RoutedEventArgs e)
        => await DisconnectExternalDonationAsync(ExternalDonationProvider.Oda, OdaTokenBox);

    private async Task DisconnectExternalDonationAsync(ExternalDonationProvider provider, PasswordBox box)
    {
        if (!AppDialogs.Confirm(HostWindow, "Отключить " + provider.Label(),
                "Отключить сервис и удалить сохранённый токен?", "Отключить")) return;
        if (await RunAsync(() => _viewModel.DisconnectExternalDonationAsync(provider))) box.Clear();
    }

    private void OpenYouTubeApi_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("https://console.cloud.google.com/apis/library/youtube.googleapis.com") { UseShellExecute = true });

    private void OpenYouTubeCredentials_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("https://console.cloud.google.com/apis/credentials") { UseShellExecute = true });

    private async void SaveYouTubeKey_Click(object sender, RoutedEventArgs e)
    {
        if (await RunAsync(() => _viewModel.SaveYouTubeApiKeyAsync(YouTubeKeyBox.Password))) YouTubeKeyBox.Clear();
    }

    private async void ConnectYouTube_Click(object sender, RoutedEventArgs e)
        => await RunAsync(() => _viewModel.ConnectYouTubeChatAsync());

    private async void DisconnectYouTube_Click(object sender, RoutedEventArgs e)
        => await RunAsync(() => _viewModel.DisconnectYouTubeChatAsync());

    private async void ForgetYouTube_Click(object sender, RoutedEventArgs e)
    {
        if (!AppDialogs.Confirm(HostWindow, "Удалить ключ YouTube", "Отключить чат YouTube и удалить сохранённый ключ API?", "Удалить")) return;
        if (await RunAsync(() => _viewModel.DisconnectYouTubeChatAsync(forgetKey: true))) YouTubeKeyBox.Clear();
    }

    private async void DisconnectDonateX_Click(object sender, RoutedEventArgs e)
    {
        if (!AppDialogs.Confirm(HostWindow, "Отключить DonateX",
                "Отключить DonateX и удалить сохранённый внешний токен?",
                "Отключить")) return;
        await RunAsync(_viewModel.DisconnectDonateXAsync);
        DonateXTokenBox.Clear();
    }

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        await PendingApply;
        if (!_disposed) CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await ApplyAsync(_viewModel.SaveAsync);

    private async void InstallAddon_Click(object sender, RoutedEventArgs e) => await ApplyAsync(_viewModel.InstallBridgeAsync);

    private Task ApplyAsync(Func<Task> operation) =>
        _pendingApply is { IsCompleted: false } ? _pendingApply : _pendingApply = RunAsync(operation);

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Экспорт правил", Filter = "JSON (*.json)|*.json", FileName = "AnomalyDonationBridge.rules.json" };
        if (dialog.ShowDialog(HostWindow) == true) await RunAsync(() => _viewModel.ExportAsync(dialog.FileName));
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Импорт правил", Filter = "JSON (*.json)|*.json" };
        if (dialog.ShowDialog(HostWindow) == true) await ApplyAsync(() => _viewModel.ImportAsync(dialog.FileName));
    }

    private async Task<bool> RunAsync(Func<Task> operation, bool showDialog = true)
    {
        try { await operation(); return true; }
        catch (Exception exception)
        {
            _viewModel.Status = exception.Message;
            if (showDialog && !_disposed)
            {
                AppDialogs.Info(HostWindow, "Anomaly Donation Bridge", exception.Message);
            }
            return false;
        }
    }
}
