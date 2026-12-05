using System.Windows;
using System.Windows.Input;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.Core;
using Microsoft.Win32;

namespace AnomalyDonationBridge.App;

internal sealed record ActivePresetExportOptions(bool AmountFirst, bool NumberRows, bool ShowTagHeadings = true)
{
    internal IReadOnlyList<ActivePresetExportRow> SelectRows(IReadOnlyList<ActivePresetExportRow> rows) =>
        ShowTagHeadings ? rows : rows.Where(row => row.TagHeading is null).ToArray();
}
internal sealed record ActivePresetExportSelection(string Path, ActivePresetExportOptions Options);

public partial class ActivePresetExportWindow : FluentDialogWindow
{
    private const int PreviewLineLimit = 8;
    private readonly IReadOnlyList<ActivePresetExportRow> _rows;

    internal ActivePresetExportWindow(IReadOnlyList<ActionDefinition> actions, ActivePresetExportOptions options)
        : this(actions.Select(action => new ActivePresetExportRow(action)).ToArray(), options) { }

    internal ActivePresetExportWindow(IReadOnlyList<ActivePresetExportRow> rows, ActivePresetExportOptions options)
    {
        _rows = rows;
        InitializeComponent();
        var option = options.AmountFirst ? AmountFirstOption : NameFirstOption;
        NumberRowsOption.IsChecked = options.NumberRows;
        ShowTagHeadingsOption.IsChecked = options.ShowTagHeadings;
        option.IsChecked = true;
        Loaded += (_, _) => option.Focus();
    }

    internal ActivePresetExportSelection? Selection { get; private set; }
    internal ActivePresetExportOptions Options => new(AmountFirstOption.IsChecked == true, NumberRowsOption.IsChecked == true,
        ShowTagHeadingsOption.IsChecked == true);

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        var options = Options;
        var rows = options.SelectRows(_rows);
        var previewRows = rows.Take(PreviewLineLimit).ToArray();
        if (previewRows.Length > 0 && previewRows[^1].TagHeading is not null) previewRows = previewRows[..^1];
        PreviewCount.Text = rows.Count > previewRows.Length ? $"Первые {previewRows.Length} из {rows.Count} строк" : string.Empty;
        PreviewText.Text = ActivePresetTextExporter.BuildRows(previewRows, options.AmountFirst, options.NumberRows).TrimEnd('\r', '\n');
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
