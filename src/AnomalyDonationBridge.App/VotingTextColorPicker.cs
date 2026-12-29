using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App;

internal sealed class VotingTextColorPicker : StackPanel
{
    private readonly Dictionary<int, Button> _swatches = new();
    private readonly TextBlock _value = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
    private readonly Button _reset = new() { Content = "Сбросить" };
    private readonly Ellipse _custom = Dot();

    internal int? SelectedRgb { get; private set; }
    internal event Action? Changed;

    internal VotingTextColorPicker()
    {
        Margin = new Thickness(0, 14, 0, 0);
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        _value.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        DockPanel.SetDock(_value, Dock.Right);
        heading.Children.Add(_value);
        heading.Children.Add(new TextBlock { Text = "Цвет текста в игре", TextWrapping = TextWrapping.Wrap });
        Children.Add(heading);
        var palette = new WrapPanel();
        Children.Add(palette);
        foreach (var (rgb, name) in new[] { (0xFFFFFF, "Белый"), (0xFFDE91, "Золотистый"), (0xA3E6A4, "Зелёный"),
                     (0x8EDBFF, "Голубой"), (0xCDB4FF, "Сиреневый"), (0xFF9E98, "Коралловый") })
        {
            var dot = Dot();
            dot.Fill = BrushFor(rgb);
            var button = new Button { Content = dot, ToolTip = name, Width = 30, Height = 30, MinWidth = 0, MinHeight = 0,
                Padding = new Thickness(0), Margin = new Thickness(0, 2, 2, 2) };
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => Select(rgb);
            _swatches.Add(rgb, button);
            palette.Children.Add(button);
        }
        var customLabel = new StackPanel { Orientation = Orientation.Horizontal };
        customLabel.Children.Add(_custom);
        customLabel.Children.Add(new TextBlock { Text = "Другой…", Margin = new Thickness(6, 0, 0, 0) });
        var custom = new Button { Content = customLabel, Margin = new Thickness(0, 0, 4, 0) };
        AutomationProperties.SetName(custom, "Выбрать другой цвет текста");
        custom.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, AnyColor = true,
                Color = System.Drawing.Color.FromArgb(unchecked((int)0xFF000000) | (SelectedRgb ?? VotingAutomation.DefaultHudRgb)) };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) Select(dialog.Color.ToArgb() & 0xFFFFFF);
        };
        palette.Children.Add(custom);
        _reset.SetResourceReference(StyleProperty, "GhostButtonStyle");
        _reset.Click += (_, _) => Select(null);
        palette.Children.Add(_reset);
        Select(null);
    }

    private static Ellipse Dot() => new() { Width = 15, Height = 15, Stroke = new SolidColorBrush(Color.FromArgb(65, 0, 0, 0)) };

    internal static SolidColorBrush BrushFor(int rgb) =>
        new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    internal void Select(int? rgb)
    {
        var changed = SelectedRgb != rgb;
        SelectedRgb = rgb;
        _value.Text = rgb.HasValue ? $"#{rgb.Value:X6}" : "По умолчанию";
        _custom.Fill = BrushFor(rgb ?? VotingAutomation.DefaultHudRgb);
        _reset.IsEnabled = rgb.HasValue;
        foreach (var (key, button) in _swatches)
        {
            button.SetResourceReference(StyleProperty, key == rgb ? "AccentOutlineButtonStyle" : "GhostButtonStyle");
            AutomationProperties.SetItemStatus(button, key == rgb ? "Выбран" : string.Empty);
        }
        if (changed) Changed?.Invoke();
    }
}
