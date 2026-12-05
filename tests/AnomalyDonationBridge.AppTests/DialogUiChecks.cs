using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AnomalyDonationBridge.App;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.AppTests;

// Detached WPF rendering only: no user profile, window display or real actions.
internal static class DialogUiChecks
{
    internal static int Run(string output)
    {
        try
        {
            Directory.CreateDirectory(output);
            var app = new AnomalyDonationBridge.App.App(startRuntime: false);
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            foreach (var light in new[] { false, true, false })
            {
                ThemeManager.Apply(light);
                foreach (var (id, title, message, text, confirmation, danger) in new[]
                {
                    ("preset", "Удалить пользовательский шаблон", "Удалить пользовательский шаблон «Телепортация на случайную локацию»?", "Удалить", true, true),
                    ("queue", "Очистить очередь", "Удалить все ещё не отправленные эффекты из очереди? Уже переданный игре эффект отменён не будет, но если игра его отложит, он не вернётся в очередь.", "Очистить", true, true),
                    ("update", "Доступно обновление", "Доступна новая версия.\n\nОткрыть страницу релиза в браузере?", "Открыть", true, false),
                    ("notice", "Anomaly Donation Bridge", "Отметьте хотя бы одну секцию.", "ОК", false, false),
                    ("long", "Сообщение", string.Join("\n", Enumerable.Repeat("Длинный текст с подробностями: окно должно оставаться в пределах экрана и прокручиваться.", 40)), "ОК", false, false)
                })
                {
                    var window = new AppDialogWindow(title, message, text, confirmation, danger);
                    window.ApplyTemplate();
                    Check(window.Template.FindName("DialogTitleBar", window) is Wpf.Ui.Controls.TitleBar caption &&
                        caption.Title == title, "Dialog did not use the Fluent caption.");
                    var root = (FrameworkElement)window.Content;
                    root.Measure(new Size(520, double.PositiveInfinity));
                    root.Arrange(new Rect(0, 0, 520, Math.Ceiling(root.DesiredSize.Height)));
                    root.UpdateLayout();
                    var buttons = Find<Button>(root).ToArray();
                    Check(buttons.Length == (confirmation ? 2 : 1), "Unexpected dialog button count");
                    var primary = buttons.Single(button => Equals(button.Content, text));
                    Check(primary.IsDefault == !confirmation, "Destructive action cannot be the Enter default");
                    if (confirmation)
                        Check(buttons.Single(button => Equals(button.Content, "Отмена")) is { IsDefault: true, IsCancel: true }, "Cancel must be the safe default and Escape action");
                    Check(root.ActualHeight < 700 && root.ActualWidth == 520, "Long message overflowed dialog bounds");
                    Check(window.Background == (Brush)app.FindResource("DialogSurfaceBrush"), "Background ignores current theme");
                    Check((primary.Style == (Style)window.FindResource("DangerButtonStyle")) == danger, "Wrong destructive/neutral button style");
                    var bitmap = new RenderTargetBitmap(520, (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var stream = File.Create(Path.Combine(output, $"dialog-{id}-{(light ? "light" : "dark")}.png"))) encoder.Save(stream);
                    window.Close();
                }
                CheckExportIndicator();
                var runtime = new BridgeRuntime(new AppPaths(Path.Combine(output, "isolated-settings-unused")));
                var viewModel = new SettingsViewModel(runtime);
                var settings = new SettingsView(viewModel);
                var settingsRoot = (FrameworkElement)settings.Content;
                var tabs = Find<TabControl>(settingsRoot).Single();
                var sections = tabs.Items.OfType<TabItem>().ToArray();
                Check(sections.Length == 7 && sections.All(section => !Equals(section.Header, "Безопасная зона")),
                    "Settings navigation lost a section or still contains the separate Safe Zone page.");
                var cardBackground = (SolidColorBrush)app.FindResource("CardBackgroundFillColorDefaultBrush");
                var fallback = (SolidColorBrush)app.FindResource("BackgroundBrush");
                Check(light ? fallback.Color.R > 235 : fallback.Color.R < 60,
                    "The backdrop fallback retained a previously opened theme.");
                for (var index = 0; index < sections.Length; index++)
                {
                    tabs.SelectedItem = sections[index];
                    settingsRoot.Measure(new Size(1170, 765));
                    settingsRoot.Arrange(new Rect(0, 0, 1170, 765));
                    settingsRoot.UpdateLayout();
                    Check(settings.Background is SolidColorBrush { Color.A: 0 } &&
                        ((Panel)settingsRoot).Background is SolidColorBrush { Color.A: 0 },
                        "A settings section painted over the shared backdrop.");
                    if (index == 0)
                    {
                        var style = (Style)settings.FindResource("SettingsCardStyle");
                        var cards = Find<Border>(settingsRoot).Where(border => border.Style == style).ToArray();
                        Check(cards.Length >= 3 && cards.All(card => card.Background is SolidColorBrush fill &&
                            fill.Color == cardBackground.Color), "Settings cards did not inherit WPF UI surfaces.");
                    }
                    var sectionImage = new RenderTargetBitmap(1170, 765, 96, 96, PixelFormats.Pbgra32);
                    var rendered = new DrawingVisual();
                    using (var context = rendered.RenderOpen())
                    {
                        var bounds = new Rect(0, 0, 1170, 765);
                        context.DrawRectangle(fallback, null, bounds);
                        context.DrawRectangle(new VisualBrush(settingsRoot), null, bounds);
                    }
                    sectionImage.Render(rendered);
                    var sectionEncoder = new PngBitmapEncoder();
                    sectionEncoder.Frames.Add(BitmapFrame.Create(sectionImage));
                    using var sectionFile = File.Create(Path.Combine(output,
                        $"settings-section-{index + 1}-{(light ? "light" : "dark")}.png"));
                    sectionEncoder.Save(sectionFile);
                }
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(tab => Equals(tab.Header, "Общие настройки"));
                settingsRoot.Measure(new Size(940, 640)); settingsRoot.Arrange(new Rect(0, 0, 940, 640)); settingsRoot.UpdateLayout();
                var retention = Find<TextBox>(settingsRoot).Single(box => box.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == "EffectSaveRetentionCount");
                Check(retention.Text == "50" && viewModel.EffectSaveRetentionCount == 50, "General settings do not show the default 50 saves");
                retention.Text = "17"; retention.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
                Check(viewModel.EffectSaveRetentionCount == 17 && runtime.Settings.EffectSaveRetentionCount == 50, "Retention edit is not bound or bypasses normal settings Save");
                var heading = Find<TextBlock>(settingsRoot).Single(block => block.Text == "Автоматические сохранения эффектов");
                var saveCard = (Border)((StackPanel)heading.Parent).Parent;
                // The card is below the scroll viewport in this detached window.
                // Render it in isolation instead of capturing its ancestor's clip.
                ((Panel)saveCard.Parent).Children.Remove(saveCard);
                saveCard.DataContext = viewModel;
                saveCard.Margin = new Thickness(0);
                settings.Content = null;
                var cardHost = new ContentControl
                {
                    Content = saveCard,
                    Foreground = (Brush)app.FindResource("TextBrush"),
                    FontFamily = new FontFamily("Segoe UI"), FontSize = 13
                };
                settings.Content = cardHost;
                cardHost.Measure(new Size(880, double.PositiveInfinity));
                cardHost.Arrange(new Rect(0, 0, 880, Math.Ceiling(cardHost.DesiredSize.Height)));
                cardHost.UpdateLayout();
                var cardBitmap = new RenderTargetBitmap((int)Math.Ceiling(cardHost.ActualWidth), (int)Math.Ceiling(cardHost.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                cardBitmap.Render(cardHost);
                var pixels = new byte[cardBitmap.PixelWidth * cardBitmap.PixelHeight * 4];
                cardBitmap.CopyPixels(pixels, cardBitmap.PixelWidth * 4, 0);
                Check(Enumerable.Range(0, pixels.Length / 4).Count(index => pixels[index * 4 + 3] > 0) > pixels.Length / 8,
                    "Save retention card rendered blank");
                var cardEncoder = new PngBitmapEncoder(); cardEncoder.Frames.Add(BitmapFrame.Create(cardBitmap));
                using (var stream = File.Create(Path.Combine(output, $"settings-save-retention-{(light ? "light" : "dark")}.png"))) cardEncoder.Save(stream);
                settings.Dispose();
            }
            Console.WriteLine("PASS Fluent dialogs, export tag option and selector at 100–150%, seven settings sections in dark / light / dark, save retention and safe actions.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void CheckExportIndicator()
    {
        var rows = Enumerable.Range(1, 10).SelectMany(index => new ActivePresetExportRow[]
        {
            new(null, "Раздел " + index),
            new(new ActionDefinition { DisplayName = "Локальный шаблон " + index, IsActive = true, Triggers = [new() { Amount = 15, Currency = "RUB" }] })
        }).ToArray();
        var export = new ActivePresetExportWindow(rows, new ActivePresetExportOptions(AmountFirst: false, NumberRows: true));
        try
        {
            var content = (FrameworkElement)export.Content;
            var nameFirst = (RadioButton)export.FindName("NameFirstOption");
            var amountFirst = (RadioButton)export.FindName("AmountFirstOption");
            var numberRows = (CheckBox)export.FindName("NumberRowsOption");
            var showTagHeadings = (CheckBox)export.FindName("ShowTagHeadingsOption");
            var preview = (TextBox)export.FindName("PreviewText");
            var count = (TextBlock)export.FindName("PreviewCount");
            Check(showTagHeadings.IsChecked == true && count.Text == "Первые 8 из 20 строк" && preview.Text.StartsWith("[Раздел 1]", StringComparison.Ordinal),
                "Tagged preview did not preserve the number of printed lines.");
            showTagHeadings.IsChecked = false;
            Check(count.Text == "Первые 8 из 10 строк" && preview.Text.StartsWith("№1 ", StringComparison.Ordinal) &&
                preview.Text.Contains("№8 ") && !preview.Text.Contains('['), "Preview did not recalculate its limit without tag headings.");
            foreach (var scale in new[] { 1, 1.10, 1.25, 1.5 })
            {
                content.LayoutTransform = new ScaleTransform(scale, scale);
                foreach (var selected in new[] { nameFirst, amountFirst })
                {
                    selected.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                    content.Measure(new Size(530 * scale, double.PositiveInfinity));
                    content.Arrange(new Rect(0, 0, 530 * scale, content.DesiredSize.Height));
                    content.UpdateLayout();
                    var leftEnd = numberRows.TranslatePoint(new Point(numberRows.ActualWidth, numberRows.ActualHeight / 2), content);
                    var rightStart = showTagHeadings.TranslatePoint(new Point(0, showTagHeadings.ActualHeight / 2), content);
                    Check(leftEnd.X < rightStart.X && Math.Abs(leftEnd.Y - rightStart.Y) <= 1,
                        $"Export checkboxes overlap or split rows at {scale:P0}.");
                    var unselected = ReferenceEquals(selected, nameFirst) ? amountFirst : nameFirst;
                    var ring = (System.Windows.Shapes.Path)selected.Template.FindName("Ring", selected);
                    var dot = (System.Windows.Shapes.Path)selected.Template.FindName("Dot", selected);
                    var otherDot = (System.Windows.Shapes.Path)unselected.Template.FindName("Dot", unselected);
                    Point Center(System.Windows.Shapes.Path shape)
                    {
                        var bounds = shape.RenderedGeometry.Bounds;
                        return shape.TranslatePoint(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2), selected);
                    }
                    var ringCenter = Center(ring);
                    Check(dot.Visibility == Visibility.Visible && otherDot.Visibility == Visibility.Collapsed &&
                        (ringCenter - Center(dot)).Length < 0.01 && Math.Abs(ringCenter.Y - selected.ActualHeight / 2) <= 0.5,
                        $"Export selector is not centered at {scale:P0}.");
                }
            }
        }
        finally { export.Close(); }
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var found in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return found;
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
