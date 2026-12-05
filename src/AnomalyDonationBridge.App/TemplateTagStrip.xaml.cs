using System.Windows;
using System.Windows.Controls;
using AnomalyDonationBridge.App.ViewModels;

namespace AnomalyDonationBridge.App;

public partial class TemplateTagStrip : UserControl
{
    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact), typeof(bool), typeof(TemplateTagStrip));

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public TemplateTagStrip() => InitializeComponent();

    private void OpenTags_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow owner || sender is not Button { DataContext: TemplateTagChip { IsAdd: true } } button) return;
        if (DataContext is ActionViewModel card) owner.OpenTemplateTagPicker(button, card);
        else if (DataContext is ActivePriceGroupViewModel group) owner.OpenPriceGroupTags(button, group);
    }
}
