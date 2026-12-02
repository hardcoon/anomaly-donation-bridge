using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;
using System.Windows.Threading;
using AnomalyDonationBridge.App;
using AnomalyDonationBridge.App.Services;

namespace AnomalyDonationBridge.AppTests;

internal static class FrostedMenuUiChecks
{
    internal static int Run(string output)
    {
        try
        {
            Directory.CreateDirectory(output);
            var app = new AnomalyDonationBridge.App.App(startRuntime: false);
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            CheckBlurPixels();
            CheckPopups(output);
            Console.WriteLine("PASS matte menu pixels, real main/submenu placement, opaque fallback and live transparency toggle in both themes.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    private static void CheckBlurPixels()
    {
        var source = new Canvas { Background = new SolidColorBrush(Color.FromRgb(96, 42, 42)) };
        Place(source, new Border { Width = 260, Height = 300, Background = new SolidColorBrush(Color.FromRgb(34, 43, 107)) }, 260, 0);
        for (var y = 0; y < 300; y += 8)
            Place(source, new Rectangle { Width = 520, Height = 4, Fill = Brushes.White }, 0, y);
        source.Measure(new Size(520, 300));
        source.Arrange(new Rect(0, 0, 520, 300));
        source.UpdateLayout();
        var tint = Color.FromRgb(44, 44, 44);
        var brush = FrostedMenuSurface.CreateFrost(source, new Rect(50, 50, 420, 200), tint, tint, light: false);
        Check(brush?.ImageSource is BitmapSource { Format: var format } && format == PixelFormats.Bgr32,
            "The menu material must be opaque so sharp text below it cannot bleed through.");
        var image = (BitmapSource)brush!.ImageSource;
        var left = Read(image, 12, 24);
        var right = Read(image, image.PixelWidth - 13, 24);
        Check(left.R - right.R >= 8 && right.B - left.B >= 8,
            $"The frost is a flat fill or samples the wrong part of the window: {left} / {right}.");
        var nearby = Enumerable.Range(20, 10).Select(y => Luma(Read(image, 12, y))).ToArray();
        Check(nearby.Max() - nearby.Min() <= 3 && nearby.Max() <= 66,
            "Thin high-contrast shapes under the menu survived the blur or the material is too bright.");
        Check(FrostedMenuSurface.CreateFrost(source, new Rect(600, 0, 200, 200), tint, tint, light: false) is null,
            "A popup outside its own window must fall back without sampling other windows.");
    }

    private static void CheckPopups(string output)
    {
        var screen = SystemParameters.WorkArea;
        const double width = 670, height = 350;
        var scene = new Canvas { Background = Brushes.Black };
        var host = new Window
        {
            Content = scene, Width = width, Height = height, WindowStyle = WindowStyle.None,
            AllowsTransparency = true, Background = Brushes.Transparent, Opacity = 0,
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = screen.Left + Math.Max(0, (screen.Width - width) / 2),
            Top = screen.Top + Math.Max(0, (screen.Height - height) / 2)
        };
        var target = new Border { Width = 70, Height = 32 };
        Place(scene, target, 92, 40);
        var submenu = new MenuItem { Header = "Добавить в голосование", Items = { new MenuItem { Header = "Голосование №1" } } };
        var menu = new ContextMenu
        {
            Placement = PlacementMode.Bottom, PlacementTarget = target, Opacity = 0,
            Items = { new MenuItem { Header = "Сумма" }, new MenuItem { Header = "В активные" },
                new Separator(), submenu, new MenuItem { Header = "Переименовать" }, new MenuItem { Header = "Открыть код" } }
        };
        foreach (var (item, glyph) in menu.Items.OfType<MenuItem>().Zip(new[] { "\uE710", "\uE8FD", "\uEB05", "\uE70F", "\uE943" }))
            ButtonVisual.SetGlyph(item, glyph);
        try
        {
            host.Show();
            foreach (var light in new[] { false, true })
            {
                ThemeManager.Apply(light, useTransparencyEffects: true);
                scene.Background = new SolidColorBrush(light ? Color.FromRgb(233, 223, 240) : Color.FromRgb(38, 27, 44));
                while (scene.Children.Count > 1) scene.Children.RemoveAt(scene.Children.Count - 1);
                for (var i = 0; i < 4; i++)
                {
                    var card = new Border
                    {
                        Width = 595, Height = 59, CornerRadius = new CornerRadius(6), Padding = new Thickness(14),
                        Background = (Brush)Application.Current.FindResource("CardBackgroundFillColorDefaultBrush"),
                        Child = new TextBlock { Text = $"Настройка шаблона №{i + 1}      Новая жизнь       + Сумма",
                            FontSize = 17, FontWeight = FontWeights.SemiBold,
                            Foreground = (Brush)Application.Current.FindResource("TextBrush") }
                    };
                    Place(scene, card, 20, 44 + i * 69);
                }
                scene.UpdateLayout();
                menu.IsOpen = true; Pump();
                var surface = (FrostedMenuSurface)menu.Template.FindName("MenuSurface", menu);
                var popup = (Popup)submenu.Template.FindName("PART_Popup", submenu);
                var subSurface = (FrostedMenuSurface)popup.Child;
                subSurface.Opacity = 0; // The submenu owns a separate transparent test HWND.
                submenu.IsSubmenuOpen = true; Pump();
                var canBlur = !SystemParameters.HighContrast;
                Check(menu.IsOpen && popup.IsOpen && (!canBlur ||
                    surface.Background is ImageBrush && subSurface.Background is ImageBrush),
                    $"A real menu or submenu did not obtain the blurred underlay: {surface.Background} / {subSurface.Background}.");
                SavePreview(scene, surface, Path.Combine(output, light ? "acrylic-light.png" : "acrylic-dark.png"));

                ThemeManager.Apply(light, useTransparencyEffects: false); Pump();
                Check(surface.Background is SolidColorBrush { Color.A: 255 } &&
                    subSurface.Background is SolidColorBrush { Color.A: 255 }, "Turning off the effect did not restore both open menus to solid fills.");
                ThemeManager.Apply(light, useTransparencyEffects: true); Pump();
                Check(!canBlur || surface.Background is ImageBrush && subSurface.Background is ImageBrush,
                    "Turning the effect back on did not restore the blurring.");
                submenu.IsSubmenuOpen = false;
                menu.IsOpen = false; Pump();
                Check(surface.Background is SolidColorBrush, "Closing a menu retained its captured underlay.");
            }
        }
        finally
        {
            menu.IsOpen = false;
            host.Close();
        }
    }

    private static void SavePreview(FrameworkElement scene, FrostedMenuSurface surface, string path)
    {
        var origin = scene.PointFromScreen(surface.PointToScreen(new Point()));
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new VisualBrush(scene), null, new Rect(scene.RenderSize));
            context.DrawRectangle(new VisualBrush(surface), null, new Rect(origin, surface.RenderSize));
        }
        var image = new RenderTargetBitmap((int)scene.ActualWidth, (int)scene.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(drawing);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path); png.Save(stream);
    }

    private static Color Read(BitmapSource image, int x, int y)
    {
        var data = new byte[4];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), data, 4, 0);
        return Color.FromRgb(data[2], data[1], data[0]);
    }
    private static int Luma(Color color) => (color.R * 21 + color.G * 72 + color.B * 7) / 100;
    private static void Place(Canvas canvas, UIElement child, double x, double y)
    { Canvas.SetLeft(child, x); Canvas.SetTop(child, y); canvas.Children.Add(child); }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
