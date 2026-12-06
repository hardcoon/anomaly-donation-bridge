using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AnomalyDonationBridge.App;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.AppTests;

internal static class PriceChipsUiChecks
{
    public static int Run(string output)
    {
        try
        {
            Directory.CreateDirectory(output);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            var application = new AnomalyDonationBridge.App.App(startRuntime: false);
            application.InitializeComponent();
            application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            using var directory = new Program.TemporaryDirectory();
            var runtime = new BridgeRuntime(new AppPaths(directory.Path));
            try { CheckWindow(runtime, output); }
            finally { runtime.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            Console.WriteLine("PASS price block: compact pills, at most two rows, independent expansion and collapse, unchanged price commands, compact list and export.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void CheckWindow(BridgeRuntime runtime, string output)
    {
        var profile = new DonationProfile { Name = "Проверка сумм" };
        runtime.Settings.Profiles.Add(profile);
        runtime.Settings.ActiveProfileId = profile.Id;
        var model = new MainViewModel(runtime) { ShowTemplateDescriptions = false };
        var browser = model.ActiveBrowser;
        browser.GroupByTags = false;
        var source = DefaultActionCatalog.CreatePresets().First();
        ActionViewModel Add(string name, params TriggerRule[] conditions)
        {
            var copy = source.CloneAsNewInstance();
            copy.IsActive = true;
            copy.DisplayName = name;
            copy.Triggers = conditions.ToList();
            var action = new ActionViewModel(copy);
            action.SetTemplateTags([new TemplateTag("demo", "Спавны", "teal")]);
            model.ActiveActions.Add(action);
            return action;
        }

        var guitar = Add("Сыграть на гитаре",
            new TriggerRule { Amount = 9, Currency = "RUB", Comparator = TriggerComparator.GreaterOrEqual },
            new TriggerRule { Amount = .1m, Currency = "EUR", Comparator = TriggerComparator.GreaterOrEqual });
        var many = Add("Новая жизнь (Азазель)", Enumerable.Range(0, 12).Select(index =>
            new TriggerRule { Amount = 87 + index * 100, Currency = index % 2 == 0 ? "RUB" : "EUR" }).ToArray());
        var export = ActivePresetTextExporter.BuildRows(browser.BuildExportRows());
        var window = new MainWindow(model, runtime);
        try
        {
            var root = (FrameworkElement)window.Content;
            void Layout(double width)
            {
                TemplateSearchUiChecks.WaitForSearch(model, window.Dispatcher);
                window.Width = width;
                window.Height = 800;
                root.Width = width - 16;
                root.Height = window.Height - 40;
                for (var pass = 0; pass < 3; pass++)
                {
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    root.Measure(new Size(root.Width, root.Height));
                    root.Arrange(new Rect(0, 0, root.Width, root.Height));
                    root.UpdateLayout();
                }
            }
            PriceChipsList List(ActionViewModel action) => Find<PriceChipsList>(root)
                .Single(x => ReferenceEquals(x.DataContext, action) && Visible(x, root));

            ThemeManager.Apply(false, "yellow");
            browser.SelectedView = ActionBrowserViewModel.ViewOptions.Single(option => option.Columns == 3);
            foreach (var width in new[] { 1120d, 1390d })
            {
                Layout(width);
                var shortList = List(guitar);
                var largeList = List(many);
                Check(!Visible(shortList.More, shortList) && VisiblePrices(shortList) == 2,
                    "Two prices that fit should be visible without an overflow button.");
                var buttons = Find<Button>(shortList).Where(button=>Visible(button,shortList)).ToArray();
                Check(guitar.Triggers.Select(x=>x.Label).SequenceEqual(["≥ 9 RUB", "≥ 0,1 EUR"]) &&
                    buttons.Any(b=>Equals(b.Content,"+ Сумма") && ReferenceEquals(b.Command,model.AddTriggerCommand)),
                    "The visible prices lost the threshold, currency or Add amount command.");
                Check(guitar.Triggers.All(trigger=>buttons.Count(button=>ReferenceEquals(button.CommandParameter,trigger) &&
                    (ReferenceEquals(button.Command,model.EditTriggerCommand) || ReferenceEquals(button.Command,model.DeleteTriggerCommand))) == 2),
                    "Editing or removing a visible price no longer targets its condition.");

                var height = largeList.ActualHeight;
                Check(height <= 56 && VisiblePrices(largeList) is > 0 and < 12 && Visible(largeList.More,largeList) &&
                      Find<Button>(largeList).Any(b=>Equals(b.Content,"+ Сумма") && Visible(b,largeList)),
                    "Long prices should have at most two rows and keep Add amount and More available.");
                largeList.More.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Layout(width);
                Check(largeList.Expanded && largeList.ActualHeight > height && VisiblePrices(largeList) == 12 &&
                      Visible(largeList.More,largeList) && VisiblePrices(shortList) == 2,
                    "Expansion should affect only the clicked card and reveal every price.");
                if (width > 1200) Save(root, Path.Combine(output,"expanded.png"));
                largeList.More.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Layout(width);
                Check(!largeList.Expanded && largeList.ActualHeight <= 56 && VisiblePrices(largeList) < 12,
                    "Collapse did not restore the two-row limit.");
                if (width > 1200) Save(root, Path.Combine(output,"cards.png"));
            }

            browser.SelectedView = ActionBrowserViewModel.ViewOptions.Single(option => option.Columns == -1);
            Layout(1390);
            Check(!Find<PriceChipsList>(root).Any(list=>Visible(list,root)) &&
                ActivePresetTextExporter.BuildRows(browser.BuildExportRows()) == export && many.Triggers.Count == 12,
                "The change affected the release compact list or data used by export.");
        }
        finally { window.Close(); }
    }

    private static int VisiblePrices(PriceChipsList list) =>
        Find<PriceChipRowsPanel>(list).Single().Children.OfType<ContentPresenter>()
            .Count(x=>x.Content is TriggerRuleViewModel && Visible(x,list));
    private static bool Visible(FrameworkElement element, FrameworkElement root)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible }) return false;
            if (ReferenceEquals(current, root)) return true;
        }
        return false;
    }
    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root,index);
            if (child is T match) yield return match;
            foreach (var nested in Find<T>(child)) yield return nested;
        }
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Save(FrameworkElement root, string path)
    {
        var target = new DrawingVisual();
        using (var context = target.RenderOpen())
        {
            var area = new Rect(root.RenderSize);
            context.DrawRectangle((Brush)Application.Current.FindResource("BackgroundBrush"), null, area);
            context.DrawRectangle(new VisualBrush(root)
            {
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area, Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top
            }, null, area);
        }
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(target);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
