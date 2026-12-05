using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using AnomalyDonationBridge.App;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.AppTests;

// Detached WPF rendering: no user settings, visible windows, game or providers.
internal static class SafeZoneUiChecks
{
    internal static int Run(string output)
    {
        try
        {
            Directory.CreateDirectory(output);
            var app = new AnomalyDonationBridge.App.App(startRuntime: false); app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            using var temporary = new Program.TemporaryDirectory();
            var runtime = new BridgeRuntime(new AppPaths(Path.Combine(temporary.Path, "data")));
            var game = Path.Combine(temporary.Path, "game");
            Directory.CreateDirectory(Path.Combine(game, "gamedata", "scripts"));
            var loader = new FilePresetLoader();
            foreach (var script in Directory.EnumerateFiles(loader.EffectsDirectory, "*.script"))
                File.Copy(script, Path.Combine(game, "gamedata", "scripts", Path.GetFileName(script)));
            var presets = loader.Load(game).Presets.ToList();
            Check(presets.Count == 79, "UI fixture must contain all 79 real templates.");
            typeof(BridgeRuntime).GetField("_presets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(runtime, presets);
            var catalog = new CatalogSnapshot(new CatalogRevision("safe-zone-ui"), new string('a',64),
                [SafeZoneTests.Level("l01_escape","Кордон"),SafeZoneTests.Level("l05_bar","Бар"),SafeZoneTests.Level("l02_garbage","Свалка")]);
            var catalogField = typeof(BridgeRuntime).GetField("_catalogState", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var trace = new StringWriter(); var listener = new TextWriterTraceListener(trace);
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            try
            {
                foreach (var light in new[]{false,true})
                {
                    ThemeManager.Apply(light);
                    foreach (var width in new[]{540,860,1080,1320})
                    foreach (var state in new[]{"collapsed","selected","all","selected-disabled","all-disabled","empty-enabled","empty-disabled","no-catalog","long-name","adding"})
                    {
                        catalogField.SetValue(runtime, state == "no-catalog" ? CatalogRuntimeState.Empty :
                            new CatalogRuntimeState(CapabilitySet.Empty,catalog,false,"UI fixture"));
                        runtime.Settings.SafeZone = new SafeZoneSettings
                        {
                            Enabled = !state.EndsWith("-disabled",StringComparison.Ordinal),
                            Rules = state.StartsWith("empty-") || state == "no-catalog" ? [] :
                            [new() { LevelName="l01_escape",DisplayName="Кордон" },
                             new() { LevelName="l05_bar",DisplayName=state=="long-name" ?
                                 "Очень длинное название локации из модифицированной игры — промзона и исследовательский комплекс" : "Бар",
                                 BlockAll=false,HandlerIds=["spawn_mutants","spawn_donor_boss","hardcoon.adb.helicopter_boss"] }]
                        };
                        var window = new SafeZoneView(runtime);
                        var viewModel = window.Editor;
                        if (state is "selected" or "selected-disabled") viewModel.SelectedRule = viewModel.Rules[1];
                        if (state is "all" or "all-disabled") viewModel.SelectedRule = viewModel.Rules[0];
                        if (state == "adding") viewModel.BeginAddLocationCommand.Execute(null);
                        FrameworkElement root = window;
                        Layout(root,width);
                        var pane=(FrameworkElement)window.FindName("SafeZonePane");
                        var heading=(FrameworkElement)window.FindName("SafeZoneHeading");
                        var host=(ScrollViewer)window.FindName("SafeZoneScroll");
                        Check(host.VerticalContentAlignment==VerticalAlignment.Top, "Safe Zone centres its content vertically.");
                        var gap=Bounds(heading,root).Top-Bounds(host,root).Top;
                        Check(gap>=0 && gap<=20, "Settings heading drifts into the middle of the tab: "+gap);
                        Check(!Find<ListBox>(pane).Any(), "Native empty/disabled ListBox can still paint a white surface.");
                        Check(Find<ScrollViewer>(pane).Count()==0, "Compact rules contain nested scrolling areas.");
                        var cards=Find<Border>(pane).Where(border=>Equals(border.Tag,"SafeZoneRuleCard")).ToList();
                        Check(cards.Count==viewModel.Rules.Count,"Missing compact rule rows.");
                        var editors=Find<Border>(pane).Where(border=>Equals(border.Tag,"SafeZoneExpandedEditor")).ToList();
                        Check(editors.Count==(state is "selected" or "all" or "selected-disabled" or "all-disabled" ? 1:0),"Collapsed rules keep extra editors alive.");
                        CheckThemedControls(pane,window,app,root,width);
                        foreach(var card in cards)
                        {
                            var bounds=Bounds(card,root);
                            Check(bounds.Left>=0 && bounds.Right<=root.ActualWidth+1,"Rule card overflows settings width.");
                            foreach(var button in Find<Button>(card).Where(button=>button.Tag is "SafeZoneToggleRule" or "SafeZoneRemoveRule"))
                            {
                                var buttonBounds=Bounds(button,root);
                                Check(buttonBounds.Right<=bounds.Right+1,"Rule buttons overflow card.");
                                Check(button.Command is not null && button.CommandParameter==card.DataContext,"Rule action lost its command or location.");
                            }
                        }
                        if(state=="selected")
                        {
                            var rule=viewModel.SelectedRule!;
                            var allMode=Find<RadioButton>(pane).Single(button=>Equals(button.Content,"Все эффекты"));
                            var selectedMode=Find<RadioButton>(pane).Single(button=>Equals(button.Content,"Выбранные эффекты"));
                            allMode.SetCurrentValue(ToggleButton.IsCheckedProperty,true);
                            allMode.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();
                            Check(rule.BlockAll && selectedMode.IsChecked==false,"Styled radios broke exclusive mode selection.");
                            selectedMode.SetCurrentValue(ToggleButton.IsCheckedProperty,true);
                            selectedMode.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();
                            Layout(root,width);
                            Check(rule.BlockSelected && allMode.IsChecked==false,"Styled radios failed to restore selected-effect mode.");
                            Check(rule.TotalCount==79,"Template picker lost shipped templates.");
                            var checkbox=Find<CheckBox>(pane).Single(box=>box.DataContext is SafeZoneEffectViewModel effect && effect.HandlerId=="spawn_mutants");
                            checkbox.SetCurrentValue(ToggleButton.IsCheckedProperty,false);
                            checkbox.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();
                            Check(rule.SelectedCount==2,"Native checkbox did not update the rule.");
                            checkbox.SetCurrentValue(ToggleButton.IsCheckedProperty,true);
                            checkbox.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();
                            CheckBulkSelection(editors.Single(), cards[1], root, width, rule);
                            var toggle=Find<Button>(cards[1]).Single(button=>Equals(button.Tag,"SafeZoneToggleRule"));
                            toggle.Command!.Execute(toggle.CommandParameter); Layout(root,width);
                            Check(!rule.IsExpanded && !Find<Border>(pane).Any(border=>Equals(border.Tag,"SafeZoneExpandedEditor")),"Collapse does not remove the editor.");
                            toggle.Command.Execute(toggle.CommandParameter); Layout(root,width);
                            Check(rule.IsExpanded && viewModel.Rules[0].BlockAll,"Switching rule editors changed another location's block mode.");
                        }
                        if(state=="selected-disabled")
                            Check(Find<Button>(editors.Single()).Where(button=>button.Content is "Выделить всё" or "Снять все отметки")
                                .Count(button=>!button.IsEnabled)==2,"Disabled Safe Zone still accepts bulk selection.");
                        var empty=(Border)window.FindName("SafeZoneEmptyCard");
                        Check((empty.Visibility==Visibility.Visible)==!viewModel.HasRules,"Empty state is displayed over configured rules.");
                        var bitmap=Save(root,Path.Combine(output,$"safe-zone-{(light?"light":"dark")}-{width}-{state}.png"));
                        if(!viewModel.HasRules)
                        {
                            var rect=Bounds(empty,root);
                            var sample=new byte[4];
                            bitmap.CopyPixels(new Int32Rect((int)rect.Left+10,(int)rect.Top+10,1,1),sample,4,0);
                            var surface=((SolidColorBrush)app.FindResource("SurfaceBrush")).Color;
                            var workspace=((SolidColorBrush)app.FindResource("BackgroundBrush")).Color;
                            double Composite(byte top, byte bottom) =>
                                (top * surface.A + bottom * (255 - surface.A)) / 255.0;
                            Check(sample[3] == 255 && Math.Abs(sample[0] - Composite(surface.B, workspace.B)) <= 1 &&
                                Math.Abs(sample[1] - Composite(surface.G, workspace.G)) <= 1 &&
                                Math.Abs(sample[2] - Composite(surface.R, workspace.R)) <= 1,
                                "Empty/disabled state did not render the Fluent card over the workspace.");
                        }
                        if(state=="no-catalog")
                            Check(!viewModel.BeginAddLocationCommand.CanExecute(null),"Location picker enabled without a catalog.");
                        if(state=="adding")
                        {
                            var form=(Border)window.FindName("SafeZoneAddForm");
                            Check(form.Visibility==Visibility.Visible && Bounds(form,root).Right<=root.ActualWidth,"Inline add form is hidden or overflowing.");
                            var add=Find<Button>(form).Single(button=>Equals(button.Content,"Добавить"));
                            Check(add.Command is not null && add.Command.CanExecute(null),"Native Add button is disconnected.");
                            add.Command!.Execute(null); Layout(root,width);
                            Check(viewModel.Rules.Count==3 && !viewModel.IsAddingLocation && viewModel.SelectedRule is {IsExpanded:true},
                                "Adding a location failed to close the picker and open its editor.");
                        }
                    }
                }
                Check(trace.ToString().Length==0,"Safe-zone WPF binding errors: "+trace);
            }
            finally
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                runtime.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            Console.WriteLine("PASS standalone safe-zone WPF: 80 dark/light and width/state cases, bulk marking all 79 templates, empty/disabled states and no binding errors.");
            return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
    private static void Check(bool condition,string reason){if(!condition)throw new InvalidOperationException(reason);}

    private static void CheckBulkSelection(FrameworkElement editor, FrameworkElement card, FrameworkElement root, int width, SafeZoneRuleViewModel rule)
    {
        var selectAll=Find<Button>(editor).Single(button=>Equals(button.Content,"Выделить всё"));
        var clear=Find<Button>(editor).Single(button=>Equals(button.Content,"Снять все отметки"));
        var groups=Find<ItemsControl>(editor).Single(control=>ReferenceEquals(control.ItemsSource,rule.Groups));
        Check(selectAll.Command==rule.SelectAllEffectsCommand && clear.Command==rule.ClearEffectSelectionCommand &&
            selectAll.IsEnabled && clear.IsEnabled && Bounds(selectAll,root).Top>=Bounds(groups,root).Bottom &&
            Bounds(selectAll,root).Right<=Bounds(clear,root).Left && Bounds(clear,root).Right<=Bounds(card,root).Right,
            "Bulk actions are disconnected or do not fit below the template groups.");
        var original=rule.ToSettings().HandlerIds.ToHashSet(StringComparer.Ordinal);
        selectAll.Command.Execute(null);
        Layout(root,width);
        Check(!selectAll.IsEnabled && clear.IsEnabled && rule.SelectionLabel=="79 из 79" &&
            rule.Groups.All(group=>group.SelectionLabel==$"{group.Effects.Count} / {group.Effects.Count}"),
            "Checking all effects did not update the buttons and counters across groups.");
        clear.Command.Execute(null);
        Layout(root,width);
        Check(selectAll.IsEnabled && !clear.IsEnabled && rule.SelectionLabel=="0 из 79" &&
            rule.Groups.All(group=>group.SelectionLabel==$"0 / {group.Effects.Count}"),
            "Clearing effects did not update the buttons and counters across groups.");
        foreach(var effect in rule.Groups.SelectMany(group=>group.Effects)) effect.IsSelected=original.Contains(effect.HandlerId);
        Layout(root,width);
    }

    private static void CheckThemedControls(FrameworkElement pane,FrameworkElement window,Application app,FrameworkElement root,int width)
    {
        foreach(var radio in Find<RadioButton>(pane))
        {
            Check(radio.Style==(Style)window.FindResource("SafeZoneRadioButtonStyle") &&
                radio.Style.BasedOn==(Style)app.FindResource("DefaultRadioButtonStyle") && radio.Focusable,
                "Safe-zone radio lost the WPF UI style or keyboard focus.");
            var ring=radio.Template.FindName("OuterEllipse",radio) as Ellipse;
            var checkedRing=radio.Template.FindName("CheckOuterEllipse",radio) as Ellipse;
            var glyph=radio.Template.FindName("CheckGlyph",radio) as Ellipse;
            Check(ring is not null && checkedRing is not null && glyph is not null,"Fluent radio indicator is missing.");
            var fillKey = !radio.IsEnabled ? "RadioButtonOuterEllipseFillDisabled" :
                radio.IsMouseOver ? "RadioButtonOuterEllipseFillPointerOver" : "RadioButtonOuterEllipseFill";
            Check(((SolidColorBrush)ring!.Fill).Color==((SolidColorBrush)app.FindResource(fillKey)).Color,
                "Radio no longer uses the Fluent theme for the unselected surface.");
            Check((glyph!.Opacity > 0) == (radio.IsChecked == true) && (checkedRing!.Opacity > 0) == (radio.IsChecked == true),
                "Radio selected mark ignores the checked state.");
            if (radio.IsChecked == true && radio.IsEnabled && !radio.IsMouseOver)
                Check(((SolidColorBrush)checkedRing!.Fill).Color==((SolidColorBrush)app.FindResource("AccentBrush")).Color,
                    "Selected radio indicator does not use the app accent.");
        }
        foreach(var expander in Find<Expander>(pane).ToList())
        {
            Check(expander.Style==(Style)window.FindResource("SafeZoneGroupExpanderStyle"),"Group fell back to the native circular Windows icon.");
            if(expander.ActualHeight<=0)continue;
            var header=expander.Template.FindName("HeaderSite",expander) as ToggleButton;
            Check(header is not null && header.Focusable,"Themed group header is missing or not keyboard-accessible.");
            var arrow=header!.Template.FindName("Arrow",header) as System.Windows.Shapes.Path;
            Check(arrow is not null && !Find<Ellipse>(header).Any(),"Group header contains a native circle instead of the app chevron.");
            var expected=(SolidColorBrush)app.FindResource(expander.IsExpanded?"AccentForegroundBrush":"MutedBrush");
            Check(((SolidColorBrush)arrow!.Fill).Color==expected.Color &&
                ((RotateTransform)arrow.RenderTransform).Angle==(expander.IsExpanded?0:-90),"Chevron color/direction does not follow group state.");
            if(!header.IsEnabled)continue;
            var wasExpanded=expander.IsExpanded;
            header.SetCurrentValue(ToggleButton.IsCheckedProperty,!wasExpanded);
            header.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();Layout(root,width);
            Check(expander.IsExpanded!=wasExpanded &&
                ((RotateTransform)arrow.RenderTransform).Angle==(expander.IsExpanded?0:-90),"Styled header stopped expanding/collapsing the group.");
            header.SetCurrentValue(ToggleButton.IsCheckedProperty,wasExpanded);
            header.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();Layout(root,width);
        }
    }
    private static Rect Bounds(FrameworkElement element,FrameworkElement ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));
    private static void Layout(FrameworkElement root,int width)
    { root.Measure(new Size(width,700));root.Arrange(new Rect(0,0,width,700));root.UpdateLayout(); }
    private static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T result)yield return result;
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    private static RenderTargetBitmap Save(FrameworkElement root,string path)
    {
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var bounds = new Rect(root.RenderSize);
            context.DrawRectangle((Brush)root.FindResource("BackgroundBrush"), null, bounds);
            context.DrawRectangle(new VisualBrush(root), null, bounds);
        }
        bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(path);encoder.Save(stream);return bitmap;
    }
}
