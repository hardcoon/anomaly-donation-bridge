using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.App;

public static class TemplateViewOptions
{
    public static readonly DependencyProperty HasDescriptionOptionProperty =
        DependencyProperty.RegisterAttached("HasDescriptionOption", typeof(bool), typeof(TemplateViewOptions));
    public static readonly DependencyProperty ShowDescriptionsProperty =
        DependencyProperty.RegisterAttached("ShowDescriptions", typeof(bool), typeof(TemplateViewOptions),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static bool GetHasDescriptionOption(DependencyObject target) => (bool)target.GetValue(HasDescriptionOptionProperty);
    public static void SetHasDescriptionOption(DependencyObject target, bool value) => target.SetValue(HasDescriptionOptionProperty, value);
    public static bool GetShowDescriptions(DependencyObject target) => (bool)target.GetValue(ShowDescriptionsProperty);
    public static void SetShowDescriptions(DependencyObject target, bool value) => target.SetValue(ShowDescriptionsProperty, value);
}

public sealed class TemplateTagBrushConverter : IValueConverter
{
    private static readonly IReadOnlyDictionary<string, (Brush Dot, Brush Surface)> BrushesById =
        TemplateTagPalette.Colors.ToDictionary(color => color.Id, color =>
        {
            var rgb = (Color)ColorConverter.ConvertFromString(color.Hex);
            return (Freeze(new SolidColorBrush(rgb)), Freeze(new SolidColorBrush(Color.FromArgb(42, rgb.R, rgb.G, rgb.B))));
        }, StringComparer.Ordinal);

    private static Brush Freeze(SolidColorBrush brush) { brush.Freeze(); return brush; }
    internal static Brush Dot(string? id) => BrushesById[TemplateTagPalette.Find(id).Id].Dot;
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string id && BrushesById.TryGetValue(id, out var brush)
            ? (parameter as string == "surface" ? brush.Surface : brush.Dot) : Brushes.Transparent;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

internal sealed class TemplateTagPalettePicker : StackPanel
{
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.Ordinal);
    private readonly TextBlock _selection;

    internal TemplateTagPalettePicker(string colorId)
    {
        var heading = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 3) };
        _selection = TemplateTagUi.Caption("", "MutedBrush", 11);
        _selection.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(_selection, Dock.Right);
        heading.Children.Add(_selection);
        heading.Children.Add(TemplateTagUi.Caption("Цвет тега", "MutedBrush", 11));
        Children.Add(heading);
        var palette = new UniformGrid { Rows = 1, Columns = TemplateTagPalette.Colors.Count };
        foreach (var color in TemplateTagPalette.Colors)
        {
            var button = new Button
            {
                Height = 27, MinHeight = 24, MinWidth = 0, Padding = new Thickness(0), Margin = new Thickness(1, 0, 1, 0),
                ToolTip = color.Name, Content = new Ellipse { Width = 14, Height = 14, Fill = TemplateTagBrushConverter.Dot(color.Id) }
            };
            AutomationProperties.SetName(button, color.Name);
            button.Click += (_, _) => Select(color.Id);
            _buttons.Add(color.Id, button);
            palette.Children.Add(button);
        }
        Children.Add(palette);
        Select(colorId);
    }

    internal string SelectedColorId { get; private set; } = string.Empty;

    internal void Select(string id)
    {
        var color = TemplateTagPalette.Find(id);
        SelectedColorId = color.Id;
        _selection.Text = color.Name;
        foreach (var (key, button) in _buttons)
        {
            button.SetResourceReference(FrameworkElement.StyleProperty, key == color.Id ? "AccentOutlineButtonStyle" : "GhostButtonStyle");
            if (key == color.Id) button.SetResourceReference(Control.BorderBrushProperty, "AccentBrush");
            else button.ClearValue(Control.BorderBrushProperty);
            AutomationProperties.SetItemStatus(button, key == color.Id ? "Выбран" : string.Empty);
        }
    }
}

internal static class TemplateTagUi
{
    internal const double ChipHeight = 26;

    internal static TextBlock Caption(string text, string brush = "TextBrush", double size = 13)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return label;
    }

    internal static TextBlock Error()
    {
        var label = Caption("", "BadBrush", 12);
        label.TextWrapping = TextWrapping.Wrap;
        label.Visibility = Visibility.Collapsed;
        return label;
    }

    internal static void SetError(TextBlock label, string? error)
    {
        label.Text = error ?? "";
        label.Visibility = string.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal static ToggleButton ChoiceChip(TemplateTag tag, bool selected, TextBlock? count = null)
    {
        var label = new TextBlock { Text = tag.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        FrameworkElement content = label;
        if (count is not null)
        {
            var layout = new DockPanel();
            count.Margin = new Thickness(6, 0, 0, 0);
            count.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(count, Dock.Right);
            layout.Children.Add(count);
            layout.Children.Add(label);
            content = layout;
        }
        var chip = new ToggleButton
        {
            DataContext = tag, Content = content, IsChecked = selected,
            Height = ChipHeight, MaxWidth = 340, FontSize = 12
        };
        AutomationProperties.SetName(chip, tag.Name);
        chip.SetResourceReference(FrameworkElement.StyleProperty, "QuickTagToggleStyle");
        return chip;
    }

    internal static ScrollViewer OptionsList(Panel list) => new()
    {
        Content = list, MaxHeight = 214, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };

    internal static Border Divider()
    {
        var line = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) };
        line.SetResourceReference(Border.BackgroundProperty, "BorderBrush");
        return line;
    }
}
