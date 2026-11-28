using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AnomalyDonationBridge.App;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.AppTests;

// Opt-in check using actual Windows mouse input and a fixture with no running bridge.
internal static class ActivePriceDragUiChecks
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct ScreenPoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        internal uint Size;
        internal uint Tick;
    }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out ScreenPoint point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(ScreenPoint point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint kind);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);

    public static int Run(string output)
    {
        try
        {
            Directory.CreateDirectory(output);
            var app = new AnomalyDonationBridge.App.App(startRuntime: false);
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ThemeManager.Apply(false, "yellow");
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            var test = CheckAsync(output);
            var frame = new DispatcherFrame();
            _ = test.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.PushFrame(frame);
            test.GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static async Task CheckAsync(string output)
    {
        var paths = new AppPaths(Path.Combine(output, "isolated-" + Guid.NewGuid().ToString("N")));
        await using var runtime = new BridgeRuntime(paths);
        static ActionDefinition Action(string id, string title, decimal price) => new()
        {
            Id = id, DisplayName = title, HandlerId = "change_money", IsActive = true,
            Triggers = [new() { Amount = price, Currency = "RUB" }]
        };
        var original = Action("source", "Добавить радиацию", 10);
        var first = Action("first", "Случайный телепорт", 100);
        var second = Action("second", "Выдать тайник", 100);
        var profile = new DonationProfile { Name = "Проверка переноса", Actions = [original, first, second] };
        runtime.Settings.Profiles.Add(profile);
        runtime.Settings.ActiveProfileId = profile.Id;
        runtime.Settings.Actions = profile.Actions;
        var model = new MainViewModel(runtime);
        model.RefreshFromSettings();
        var window = new MainWindow(model, runtime)
        {
            Title = "Anomaly Donation Bridge — проверка переноса",
            Width = Math.Min(1400, SystemParameters.WorkArea.Width - 32),
            Height = Math.Min(840, SystemParameters.WorkArea.Height - 32),
            ShowInTaskbar = false,
            Topmost = true
        };
        var wasDown = false;
        ScreenPoint? pointer = null;
        await WaitFor(() => MouseIdle(), () => "The interactive desktop is busy.", timeoutSeconds: 25);
        Check(GetCursorPos(out var originalPointer) && GetAsyncKeyState(1) >= 0, "A free mouse is required.");
        try
        {
            window.Show();
            var hwnd = new WindowInteropHelper(window).Handle;
            var groupKey = ActionPriceOrdering.GroupKey(first);
            foreach (var layout in new[] { "grid", "list", "small-window" })
            {
                if (layout == "list") model.ActiveBrowser.CompactMode = true;
                if (layout == "small-window") window.Width = 790;
                await Idle();
                Check(window.IsCompactLayout == (layout == "small-window"), $"Wrong layout for {layout}.");
                var host = Find<FrameworkElement>(window).Single(element => element.IsVisible && ActivePriceDrag.GetIsEnabled(element));
                var source = Find<TextBlock>(host).First(text => text.IsVisible && text.Text == original.DisplayName);
                var group = Find<FrameworkElement>(host).Single(element => element.IsVisible &&
                    ActivePriceDrag.GetIsTarget(element) && element.DataContext is ActivePriceGroupViewModel);

                await PressTitle();

                // Start the drag with the pointer already outside the list.
                await MoveTo(hwnd, window.PointToScreen(new Point(18, window.ActualHeight / 2)));
                var layer = AdornerLayer.GetAdornerLayer(host);
                Check(layer?.GetAdorners(host) is { Length: 1 }, "The moving card did not appear outside the list.");

                if (layout == "grid")
                {
                    ReleaseMouse();
                    await Idle();
                    Check(layer!.GetAdorners(host) is null && Mouse.Captured is null && !model.ShowActivePriceMoveUndo &&
                        runtime.Settings.Actions[0].Triggers.Single().Amount == 10,
                        "Dropping outside the list did not cancel the move.");
                    await PressTitle();
                }

                await MoveTo(hwnd, group.PointToScreen(new Point(group.ActualWidth / 2, group.ActualHeight / 2)));
                var preview = layer!.GetAdorners(host)?.Single();
                Check(preview is not null && !preview.IsHitTestVisible && VisualTreeHelper.GetDrawing(preview) is not null,
                    "The floating preview did not render or captured input.");
                if (layout == "grid") SaveWindow(window, Path.Combine(output, "active-price-drag.png"));

                ReleaseMouse();
                await WaitFor(() => model.ShowActivePriceMoveUndo, () => "Dropping on the collapsed group did not save. " +
                    layout + " " + model.Notice);
                Check(layer.GetAdorners(host) is null && Mouse.Captured is null &&
                    model.ActiveBrowser.VisibleEntries.Single(entry => entry.IsGroup).Group is { IsExpanded: true, Actions.Count: 3 } &&
                    ActionPriceOrdering.GroupKey(runtime.Settings.Actions.Single(action => action.Id == original.Id)) == groupKey,
                    "Dropped card or preview had the wrong state. " + layout);
                model.UndoActivePriceMoveCommand.Execute(null);
                await WaitFor(() => !model.ShowActivePriceMoveUndo, () => "Undo did not finish. " + layout);
                Check(runtime.Settings.Actions[0].Id == original.Id && runtime.Settings.Actions[0].Triggers.Single().Amount == 10,
                    "Undo did not restore the price and position. " + layout);
                model.ActiveBrowser.VisibleEntries.Single(entry => entry.IsGroup).Group!.IsExpanded = false;
                Console.WriteLine("PASS real mouse drag, collapsed group, preview and undo in " + layout);

                async Task PressTitle()
                {
                    await MoveTo(hwnd, source.PointToScreen(new Point(16, source.ActualHeight / 2)));
                    Check(GetAsyncKeyState(1) >= 0, "Mouse was clicked during the test.");
                    mouse_event(2, 0, 0, 0, 0);
                    wasDown = true;
                    await Idle();
                    Check(ReferenceEquals(Mouse.Captured, host), "The active list did not capture a press on the card title.");
                }
            }
        }
        finally
        {
            if (wasDown) mouse_event(4, 0, 0, 0, 0);
            window.Close();
            if (pointer is { } last && GetCursorPos(out var actual) && actual == last)
                SetCursorPos(originalPointer.X, originalPointer.Y);
        }

        async Task MoveTo(nint hwnd, Point position)
        {
            var point = new ScreenPoint((int)Math.Round(position.X), (int)Math.Round(position.Y));
            Check(GetAncestor(WindowFromPoint(point), 2) == hwnd, "The test window is not visible at the input point.");
            Check(SetCursorPos(point.X, point.Y), "Could not position the mouse in the test window.");
            pointer = point;
            await Idle();
            Check(GetCursorPos(out var actual) && actual == point, "The mouse moved during the test.");
        }

        void ReleaseMouse()
        {
            mouse_event(4, 0, 0, 0, 0);
            wasDown = false;
        }
    }

    private static async Task Idle()
    {
        await Task.Delay(80);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static bool MouseIdle()
    {
        var idle = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref idle) && unchecked((uint)Environment.TickCount - idle.Tick) >= 1800;
    }

    private static async Task WaitFor(Func<bool> condition, Func<string> message, int timeoutSeconds = 3)
    {
        var deadline = Environment.TickCount64 + timeoutSeconds * 1000;
        while (!condition() && Environment.TickCount64 < deadline) await Idle();
        if (!condition()) throw new InvalidOperationException(message());
        await Idle();
    }

    private static void SaveWindow(Window window, string path)
    {
        var visual = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var image = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
