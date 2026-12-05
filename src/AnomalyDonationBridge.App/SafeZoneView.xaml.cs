using System.Windows;
using System.Windows.Controls;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;

namespace AnomalyDonationBridge.App;

public partial class SafeZoneView : UserControl
{
    private readonly BridgeRuntime _runtime;

    internal SafeZoneView(BridgeRuntime runtime)
    {
        _runtime = runtime;
        InitializeComponent();
        DataContext = Editor = new SafeZoneEditorViewModel(runtime.Settings.SafeZone, runtime.CatalogState.Catalog?.Entries ?? [],
            runtime.Presets.Concat(runtime.Settings.Actions).Concat(runtime.Settings.UserPresets));
    }

    internal SafeZoneEditorViewModel Editor { get; }
    internal event EventHandler? CloseRequested;
    internal Task PendingApply { get; private set; } = Task.CompletedTask;

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        await PendingApply;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!PendingApply.IsCompleted) return;
        await (PendingApply = SaveAsync());
    }

    private async Task SaveAsync()
    {
        SaveButton.IsEnabled = false;
        try
        {
            await _runtime.SaveSafeZoneAsync(Editor.ToSettings());
            SaveStatus.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            SaveStatus.Text = "Настройки сохранены.";
        }
        catch (Exception exception)
        {
            SaveStatus.SetResourceReference(TextBlock.ForegroundProperty, "BadBrush");
            SaveStatus.Text = exception.Message;
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }
}
