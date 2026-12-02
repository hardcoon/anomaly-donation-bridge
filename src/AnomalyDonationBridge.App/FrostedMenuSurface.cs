using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AnomalyDonationBridge.App.Services;

namespace AnomalyDonationBridge.App;

/// <summary>Paints a matte, blurred sample of the owning WPF window behind a menu.</summary>
public sealed class FrostedMenuSurface : Border
{
    private DispatcherOperation? _refresh;
    private (FrameworkElement Source, Rect Area, Color Underlay, Color Tint, bool Light)? _last;
    private ImageBrush? _frost;

    static FrostedMenuSurface() => BackgroundProperty.OverrideMetadata(typeof(FrostedMenuSurface),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.None, null,
            (element, background) => (object?)((FrostedMenuSurface)element)._frost ?? background));

    public FrostedMenuSurface()
    {
        Loaded += (_, _) =>
        {
            LayoutUpdated += SurfaceLayoutUpdated;
            ThemeManager.ThemeChanged += QueueRefresh;
            QueueRefresh();
        };
        Unloaded += (_, _) =>
        {
            LayoutUpdated -= SurfaceLayoutUpdated;
            ThemeManager.ThemeChanged -= QueueRefresh;
            _refresh?.Abort();
            _refresh = null;
            ClearFrost();
        };
        IsVisibleChanged += (_, _) => QueueRefresh();
    }

    private void SurfaceLayoutUpdated(object? sender, EventArgs e) => QueueRefresh();

    private void QueueRefresh()
    {
        if (!IsLoaded || _refresh is not null) return;
        _refresh = Dispatcher.BeginInvoke(DispatcherPriority.Render, (Action)(() =>
        {
            _refresh = null;
            RefreshFrost();
        }));
    }

    private void RefreshFrost()
    {
        if (!IsLoaded || !IsVisible || !ThemeManager.UseTransparencyEffects || SystemParameters.HighContrast ||
            ActualWidth <= 0 || ActualHeight <= 0 || FindSource() is not { } source ||
            PresentationSource.FromVisual(source) is null || PresentationSource.FromVisual(this) is null)
        {
            ClearFrost();
            return;
        }

        Rect area;
        try
        {
            area = new Rect(source.PointFromScreen(PointToScreen(new Point())),
                source.PointFromScreen(PointToScreen(new Point(ActualWidth, ActualHeight))));
        }
        catch (InvalidOperationException) // A popup can disconnect during a layout/close.
        {
            ClearFrost();
            return;
        }

        var sample = (Source: source, Area: area, Underlay: (Color)FindResource("ContextMenuUnderlayColor"),
            Tint: (Color)FindResource("ContextMenuFillColor"), Light: ThemeManager.IsLightTheme);
        if (_last == sample) return;
        _last = sample;
        _frost = CreateFrost(sample.Source, sample.Area, sample.Underlay, sample.Tint, sample.Light);
        CoerceValue(BackgroundProperty);
    }

    private FrameworkElement? FindSource()
    {
        // A submenu gets its own HWND. Walk the item containers back to the
        // original placement target so we never sample another menu's text.
        var owner = TemplatedParent as ItemsControl;
        while (owner is MenuItem item)
            owner = ItemsControl.ItemsControlFromItemContainer(item) ?? item.Parent as ItemsControl;
        return owner is ContextMenu { PlacementTarget: { } target } &&
            Window.GetWindow(target)?.Content is FrameworkElement source ? source : null;
    }

    private void ClearFrost()
    {
        _last = null;
        if (_frost is null) return;
        _frost = null;
        CoerceValue(BackgroundProperty);
    }

    internal static ImageBrush? CreateFrost(FrameworkElement source, Rect region, Color underlay, Color tint, bool light)
    {
        var sourceBounds = new Rect(source.RenderSize);
        if (sourceBounds.Width <= 0 || sourceBounds.Height <= 0 ||
            region.IsEmpty || !(region.Width > 0) || !(region.Height > 0) ||
            !double.IsFinite(region.Width) || !double.IsFinite(region.Height) || !region.IntersectsWith(sourceBounds))
            return null;

        // Rasterize only the area behind this popup with enough bleed for
        // blurring. The sampling budget does not grow with monitor DPI.
        const double bleed = 56;
        var scale = Math.Min(0.25, 384 / (Math.Max(region.Width, region.Height) + 2 * bleed));
        var inset = (int)Math.Ceiling(bleed * scale);
        var width = Math.Max(1, (int)Math.Ceiling(region.Width * scale));
        var height = Math.Max(1, (int)Math.Ceiling(region.Height * scale));
        var workWidth = width + 2 * inset;
        var workHeight = height + 2 * inset;
        var bounds = new Rect(0, 0, workWidth / scale, workHeight / scale);
        var capture = new DrawingVisual();
        using (var context = capture.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(underlay), null, bounds);
            context.DrawRectangle(new VisualBrush(source)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = sourceBounds,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(inset / scale - region.X, inset / scale - region.Y,
                    sourceBounds.Width, sourceBounds.Height),
                Stretch = Stretch.Fill,
                TileMode = TileMode.None
            }, null, bounds);
        }

        var dpi = 96 * scale;
        var captured = new RenderTargetBitmap(workWidth, workHeight, dpi, dpi, PixelFormats.Pbgra32);
        captured.Render(capture);
        var pixels = new byte[workWidth * workHeight * 4];
        captured.CopyPixels(pixels, workWidth * 4, 0);

        // Three small separable boxes approximate a Gaussian at this resolution.
        // The tint is composed into an opaque image, so no sharp pixels from a
        // window behind the popup can ever show through the finished material.
        var scratch = new byte[pixels.Length];
        var radius = Math.Max(1, (int)Math.Round(17 * scale));
        for (var pass = 0; pass < 3; pass++)
        {
            BlurAxis(pixels, scratch, workWidth, workHeight, radius, vertical: false);
            BlurAxis(scratch, pixels, workWidth, workHeight, radius, vertical: true);
        }
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var input = ((y + inset) * workWidth + x + inset) * 4;
            var output = (y * width + x) * 4;
            var b = (pixels[input] * 44 + tint.B * 56) / 100;
            var g = (pixels[input + 1] * 44 + tint.G * 56) / 100;
            var r = (pixels[input + 2] * 44 + tint.R * 56) / 100;
            var luminance = (r * 21 + g * 72 + b * 7) / 100;
            var correction = light ? Math.Max(0, 209 - luminance) : -Math.Max(0, luminance - 66);
            result[output] = (byte)Math.Clamp(b + correction, 0, 255);
            result[output + 1] = (byte)Math.Clamp(g + correction, 0, 255);
            result[output + 2] = (byte)Math.Clamp(r + correction, 0, 255);
        }
        var bitmap = BitmapSource.Create(width, height, dpi, dpi, PixelFormats.Bgr32, null, result, width * 4);
        var brush = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
        brush.Freeze();
        return brush;
    }

    private static void BlurAxis(byte[] source, byte[] result, int width, int height, int radius, bool vertical)
    {
        var length = vertical ? height : width;
        var lines = vertical ? width : height;
        var step = vertical ? width * 4 : 4;
        var pitch = vertical ? 4 : width * 4;
        var samples = radius * 2 + 1;
        for (var line = 0; line < lines; line++)
        {
            var start = line * pitch;
            int Pixel(int position) => start + Math.Clamp(position, 0, length - 1) * step;
            var b = 0; var g = 0; var r = 0;
            for (var position = -radius; position <= radius; position++)
            {
                var index = Pixel(position);
                b += source[index]; g += source[index + 1]; r += source[index + 2];
            }
            for (var position = 0; position < length; position++)
            {
                var index = start + position * step;
                result[index] = (byte)(b / samples);
                result[index + 1] = (byte)(g / samples);
                result[index + 2] = (byte)(r / samples);
                var left = Pixel(position - radius);
                var right = Pixel(position + radius + 1);
                b += source[right] - source[left];
                g += source[right + 1] - source[left + 1];
                r += source[right + 2] - source[left + 2];
            }
        }
    }
}
