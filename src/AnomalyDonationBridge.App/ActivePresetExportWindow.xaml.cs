using System.Windows;
using System.Windows.Input;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.Core;
using Microsoft.Win32;

namespace AnomalyDonationBridge.App;

internal sealed record ActivePresetExportOptions(bool AmountFirst, bool NumberRows);
internal sealed record ActivePresetExportSelection(string Path, ActivePresetExportOptions Options);

public partial class ActivePresetExportWindow : Window
{
    private const int PreviewLineLimit = 8;
    private readonly ActionDefinition[] _previewActions;

    internal ActivePresetExportWindow(IReadOnlyList<ActionDefinition> actions, ActivePresetExportOptions options)
    {
        _previewActions = actions.Take(PreviewLineLimit).ToArray();
        InitializeComponent();
        DarkSystemFrame.Attach(this);
        if (actions.Count > PreviewLineLimit)
            PreviewCount.Text = $"Первые {PreviewLineLimit} из {actions.Count} строк";
        var option = options.AmountFirst ? AmountFirstOption : NameFirstOption;
        NumberRowsOption.IsChecked = options.NumberRows;
        option.IsChecked = true;
        Loaded += (_, _) => option.Focus();
    }

    internal ActivePresetExportSelection? Selection { get; private set; }
    private ActivePresetExportOptions Options => new(AmountFirstOption.IsChecked == true, NumberRowsOption.IsChecked == true);

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        var options = Options;
        PreviewText.Text = ActivePresetTextExporter.Build(_previewActions, options.AmountFirst, options.NumberRows).TrimEnd('\r', '\n');
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Экспорт активных шаблонов для стрима",
            FileName = "donation-presets.txt",
            DefaultExt = ".txt",
            Filter = "Текстовый файл (*.txt)|*.txt|Все файлы (*.*)|*.*",
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;
        Selection = new ActivePresetExportSelection(dialog.FileName, Options);
        DialogResult = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        DialogResult = false;
    }
}
