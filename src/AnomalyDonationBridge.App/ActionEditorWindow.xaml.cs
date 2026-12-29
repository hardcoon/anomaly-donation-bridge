using System.ComponentModel;
using System.Windows;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;

namespace AnomalyDonationBridge.App;

public partial class ActionEditorWindow : FluentDialogWindow
{
    private readonly ActionEditorViewModel _viewModel;
    public ActionEditorWindow(ActionEditorViewModel viewModel, DataTemplate editorTemplate)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        EditorContent.ContentTemplate = editorTemplate;
        // Fit the work area (including taskbar) on smaller / scaled displays.
        MaxHeight = Math.Min(MaxHeight, SystemParameters.WorkArea.Height);
    }
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (await _viewModel.SaveAsync()) DialogResult = true;
    }
    private async void ImmediateAction_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Draft.HandlerId == DiplomacyReset.HandlerId &&
            !AppDialogs.Confirm(this, "Сбросить отношения?", _viewModel.ImmediateActionDescription, "Сбросить")) return;
        await _viewModel.RunImmediateActionAsync();
    }
    private void SourceLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkContentElement { DataContext: TemplateSourceLink link }) _viewModel.OpenSource(link);
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_viewModel.IsBusy) e.Cancel = true;
        base.OnClosing(e);
    }
}
