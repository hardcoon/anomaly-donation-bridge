using System.Collections;
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AnomalyDonationBridge.App.Services;

internal static class ThemeManager
{
    // Accent preference names remain stable. Neutral surfaces follow WPF UI.
    private static readonly IReadOnlyDictionary<string, (string Dark, string Light)> Accents =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["yellow"] = ("#E4BE73", "#82570D"),
            ["red"] = ("#E4A5A2", "#99524F"),
            ["green"] = ("#AFCC9D", "#4C6E40"),
            ["blue"] = ("#A8C2E8", "#42618B")
        };

    public static bool IsLightTheme { get; private set; }
    public static string ColorKey { get; private set; } = "yellow";
    public static bool UseTransparencyEffects { get; private set; } = true;
    public static event Action? ThemeChanged;

    internal static WindowBackdropType FluentBackdrop =>
        UseTransparencyEffects && !SystemParameters.HighContrast && WindowBackdrop.IsSupported(WindowBackdropType.Mica)
            ? WindowBackdropType.Mica : WindowBackdropType.None;

    internal static void ApplyWindowBackdrop(FluentWindow window)
    {
        var backdrop = FluentBackdrop;
        if (backdrop == WindowBackdropType.None)
        {
            window.SetCurrentValue(FluentWindow.WindowBackdropTypeProperty, backdrop);
            window.SetResourceReference(FluentWindow.BackgroundProperty, "BackgroundBrush");
        }
        else
        {
            window.Background = Brushes.Transparent;
            window.SetCurrentValue(FluentWindow.WindowBackdropTypeProperty, backdrop);
        }
    }

    public static string NormalizeColor(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "red" => "red", "green" => "green", "blue" => "blue", _ => "yellow"
    };

    public static void Apply(bool useLightTheme, string? themeColor = null, bool? useTransparencyEffects = null)
    {
        var application = Application.Current
            ?? throw new InvalidOperationException("WPF Application is not initialized.");
        if (!application.Dispatcher.CheckAccess())
            throw new InvalidOperationException("The application theme must be changed on the UI thread.");

        var fluentTheme = useLightTheme ? ApplicationTheme.Light : ApplicationTheme.Dark;
        var themeChanged = ApplicationThemeManager.GetAppTheme() != fluentTheme;
        UseTransparencyEffects = useTransparencyEffects ?? UseTransparencyEffects;
        var backdrop = FluentBackdrop;
        if (themeChanged)
            ApplicationThemeManager.Apply(fluentTheme, backdrop, updateAccent: false);
        foreach (var window in application.Windows.OfType<FluentWindow>())
        {
            if (window is not (MainWindow or DetachedSectionWindow)) continue;
            if (themeChanged && window is DetachedSectionWindow && window.WindowBackdropType == backdrop)
                WindowBackgroundManager.UpdateBackground(window, fluentTheme, backdrop);
            if (themeChanged || window.WindowBackdropType != backdrop)
                ApplyWindowBackdrop(window);
        }

        var selectedColor = NormalizeColor(themeColor);
        var selected = Accents[selectedColor];
        var accent = Parse(useLightTheme ? selected.Light : selected.Dark);
        ApplicationAccentColorManager.Apply(accent, fluentTheme);

        var resources = application.Resources;
        var ink = useLightTheme ? Colors.White : Parse("#151515");
        // Publish top-level brush resources so open views and popups update
        // together. A nested DynamicResource in a cached application brush
        // can keep the previously resolved color after a dictionary swap.
        var roles = (ResourceDictionary)resources["FluentBrushRoles"];
        foreach (DictionaryEntry role in roles)
            resources[role.Key] = FrozenBrush((Color)application.FindResource((string)role.Value!));

        var surface = (Color)application.FindResource("SolidBackgroundFillColorTertiary");
        var selectedSurface = Mix(surface, accent, useLightTheme ? 0.13 : 0.18);
        void SetRole(string name, Color color)
        {
            resources[name + "Color"] = color;
            resources[name + "Brush"] = FrozenBrush(color);
        }
        SetRole("Accent", accent);
        SetRole("AccentForeground", accent);
        SetRole("AccentText", ink);
        SetRole("PromotionFill", Alpha(accent, 0x19));
        SetRole("PromotionBorder", Alpha(accent, 0x66));
        SetRole("Selection", Alpha(accent, 0x72));
        SetRole("SelectionSurface", selectedSurface);
        SetRole("ComboItemSelected", selectedSurface);
        SetRole("DataGridSelected", selectedSurface);
        SetRole("ActionRowMarker", Alpha(accent, 0x74));
        SetRole("TriggerChip", Alpha(accent, 0x22));
        SetRole("HistoryRowSelected", Alpha(accent, useLightTheme ? (byte)0x38 : (byte)0x37));
        var flyout = (Color)application.FindResource("AcrylicBackgroundFillColorDefault");
        SetRole("ContextMenuFill", flyout);
        var windowBase = (Color)application.FindResource("SolidBackgroundFillColorBase");
        SetRole("ContextMenuUnderlay", backdrop == WindowBackdropType.Mica
            ? Mix(windowBase, ApplicationAccentColorManager.GetColorizationColor(), useLightTheme ? 0.04 : 0.10)
            : windowBase);

        // Inline notices and compact badges need softer colors than Fluent's
        // opaque system alert colors, especially over Mica and selected rows.
        void SetFeedback(string name, string dark, string light, byte tint)
        {
            var color = Parse(useLightTheme ? light : dark);
            SetRole("Feedback" + name + "Text", color);
            SetRole("Feedback" + name + "Fill", Alpha(color, tint));
        }
        SetFeedback("Info", "#BDD3EB", "#2D526E", 0x16);
        SetFeedback("Success", "#BDD7B4", "#30562B", 0x18);
        SetFeedback("Warning", "#EAD3AE", "#604519", 0x1C);
        SetFeedback("Error", "#EDC4BF", "#783833", 0x18);

        // WPF UI palette generator uses lighter accent shades for some controls.
        // Match the exact choice in the app on stock switches, checkboxes and focus.
        resources["AccentFillColorDefault"] = accent;
        var hover = Mix(accent, useLightTheme ? Colors.Black : Colors.White, 0.09);
        var pressed = Mix(accent, useLightTheme ? Colors.Black : Colors.White, 0.19);
        void SetBrushes(Color color, params string[] keys)
        {
            var brush = FrozenBrush(color);
            foreach (var key in keys) resources[key] = brush;
        }

        SetBrushes(accent, "AccentFillColorDefaultBrush", "AccentButtonBackground", "ToggleSwitchFillOn",
            "CheckBoxCheckBackgroundFillChecked", "RadioButtonOuterEllipseCheckedStroke", "TextControlFocusedBorderBrush");
        SetBrushes(hover, "AccentButtonBackgroundPointerOver", "ToggleSwitchFillOnPointerOver",
            "CheckBoxCheckBackgroundFillCheckedPointerOver", "RadioButtonOuterEllipseCheckedStrokePointerOver");
        SetBrushes(pressed, "AccentButtonBackgroundPressed", "ToggleSwitchFillOnPressed",
            "CheckBoxCheckBackgroundFillCheckedPressed", "RadioButtonOuterEllipseCheckedStrokePressed");
        SetBrushes(ink, "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
            "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed",
            "CheckBoxCheckGlyphForeground");

        IsLightTheme = useLightTheme;
        ColorKey = selectedColor;
        ThemeChanged?.Invoke();
    }

    private static Color Alpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Color Mix(Color from, Color to, double amount) =>
        Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * amount),
            (byte)Math.Round(from.G + (to.G - from.G) * amount),
            (byte)Math.Round(from.B + (to.B - from.B) * amount));

    private static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);

    private static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
