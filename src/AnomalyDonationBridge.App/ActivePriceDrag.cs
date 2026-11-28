using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App;

public static class ActivePriceDrag
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ActivePriceDrag), new PropertyMetadata(false, EnabledChanged));

    public static readonly DependencyProperty IsTargetProperty = DependencyProperty.RegisterAttached(
        "IsTarget", typeof(bool), typeof(ActivePriceDrag), new PropertyMetadata(false));

    public static readonly DependencyProperty IsSequenceHandleProperty = DependencyProperty.RegisterAttached(
        "IsSequenceHandle", typeof(bool), typeof(ActivePriceDrag), new PropertyMetadata(false));

    private static readonly ConditionalWeakTable<FrameworkElement, Controller> Controllers = new();

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);
    public static bool GetIsTarget(DependencyObject element) => (bool)element.GetValue(IsTargetProperty);
    public static void SetIsTarget(DependencyObject element, bool value) => element.SetValue(IsTargetProperty, value);
    public static bool GetIsSequenceHandle(DependencyObject element) => (bool)element.GetValue(IsSequenceHandleProperty);
    public static void SetIsSequenceHandle(DependencyObject element, bool value) => element.SetValue(IsSequenceHandleProperty, value);

    private static void EnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement host) return;
        if (e.NewValue is true)
        {
            Controllers.GetValue(host, element => new Controller(element));
        }
        else if (Controllers.TryGetValue(host, out var previous))
        {
            previous.Detach();
            Controllers.Remove(host);
        }
    }

    private sealed record PriceSource(string ProfileId, string Id, string? PriceKey, string Price, string Name, Point Origin);
    private sealed record PriceTarget(FrameworkElement Element, string ActionId, string Key, string Price);

    private sealed class Controller
    {
        private readonly FrameworkElement _host;
        private readonly DispatcherTimer _edgeScroll;
        private PriceSource? _source;
        private bool _dragging;
        private ScrollViewer? _scroll;
        private Window? _window;
        private PriceDragAdorner? _preview;
        private AdornerLayer? _layer;

        internal Controller(FrameworkElement host)
        {
            _host = host;
            _edgeScroll = new DispatcherTimer(DispatcherPriority.Input, host.Dispatcher)
                { Interval = TimeSpan.FromMilliseconds(40) };
            _edgeScroll.Tick += ScrollNearEdge;
            host.PreviewMouseDown += MouseDown;
            host.PreviewMouseMove += MouseMove;
            host.PreviewMouseUp += MouseUp;
            host.LostMouseCapture += LostCapture;
            host.IsVisibleChanged += VisibilityChanged;
            host.Unloaded += Unloaded;
        }

        internal void Detach()
        {
            Cancel();
            _host.PreviewMouseDown -= MouseDown;
            _host.PreviewMouseMove -= MouseMove;
            _host.PreviewMouseUp -= MouseUp;
            _host.LostMouseCapture -= LostCapture;
            _host.IsVisibleChanged -= VisibilityChanged;
            _host.Unloaded -= Unloaded;
        }

        private void MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || _source is not null ||
                _host.DataContext is not MainViewModel { CanMoveActivePrice: true } model ||
                FindCard(e.OriginalSource as DependencyObject, starting: true) is not
                    { DataContext: ActionViewModel { IsPreset: false } action } card ||
                !Mouse.Capture(_host))
                return;

            var key = ActionPriceOrdering.GroupKey(action.Model);
            _source = new(model.ActivePriceProfileId, action.Id, key,
                key is null ? "Без цены" : PriceLabel(action), action.DisplayName, e.GetPosition(_host));
            _scroll = Ancestors(card).OfType<ScrollViewer>().FirstOrDefault();
            if (_scroll is not null) _scroll.ScrollChanged += ScrollChanged;
            _window = Window.GetWindow(_host);
            if (_window is not null)
            {
                _window.PreviewKeyDown += KeyDown;
                _window.Deactivated += Deactivated;
            }
            e.Handled = true;
        }

        private void MouseMove(object sender, MouseEventArgs e)
        {
            if (_source is not { } source || e.LeftButton != MouseButtonState.Pressed) return;

            var pointer = e.GetPosition(_host);
            if (!_dragging)
            {
                var offset = pointer - source.Origin;
                if (Math.Abs(offset.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance) return;

                _dragging = true;
                _layer = AdornerLayer.GetAdornerLayer(_host);
                if (_layer is not null)
                {
                    _preview = new PriceDragAdorner(_host, source.Name, source.Price) { IsHitTestVisible = false };
                    _layer.Add(_preview);
                }
                if (_scroll is not null) _edgeScroll.Start();
            }
            ShowFeedback(pointer);
            e.Handled = true;
        }

        private async void MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || _source is not { } source) return;

            // Capture keeps the events on the list. Resolve the target under
            // the actual pointer again after any scrolling or layout changes.
            var target = _dragging ? TargetAt(e.GetPosition(_host), source) : null;
            Cancel();
            e.Handled = true;
            if (target is not null && _host.DataContext is MainViewModel model)
                await model.MoveActivePriceAsync(source.ProfileId, source.Id, source.PriceKey,
                    target.ActionId, target.Key, source.Name, target.Price);
        }

        private void LostCapture(object sender, MouseEventArgs e)
        {
            if (ReferenceEquals(e.OriginalSource, _host)) Cancel();
        }

        private void KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            Cancel();
            e.Handled = true;
        }

        private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!_host.IsVisible) Cancel();
        }

        private void Unloaded(object sender, RoutedEventArgs e) => Cancel();
        private void Deactivated(object? sender, EventArgs e) => Cancel();

        private void Cancel()
        {
            if (_source is null) return;
            _source = null;
            _dragging = false;
            _edgeScroll.Stop();
            if (_scroll is not null) _scroll.ScrollChanged -= ScrollChanged;
            _scroll = null;
            if (_window is not null)
            {
                _window.PreviewKeyDown -= KeyDown;
                _window.Deactivated -= Deactivated;
            }
            _window = null;
            if (_preview is not null) _layer?.Remove(_preview);
            _preview = null;
            _layer = null;
            if (_host.IsMouseCaptured) _host.ReleaseMouseCapture();
        }

        private void ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange != 0) ShowFeedback(Mouse.GetPosition(_host));
        }

        private void ScrollNearEdge(object? sender, EventArgs e)
        {
            if (_scroll is not { ScrollableHeight: > 0 } scroll) return;
            var pointer = Mouse.GetPosition(scroll);
            if (!new Rect(scroll.RenderSize).Contains(pointer)) return;
            if (pointer.Y < 28 && scroll.VerticalOffset > 0)
                scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset - 18));
            else if (pointer.Y > scroll.ActualHeight - 28 && scroll.VerticalOffset < scroll.ScrollableHeight)
                scroll.ScrollToVerticalOffset(Math.Min(scroll.ScrollableHeight, scroll.VerticalOffset + 18));
        }

        private void ShowFeedback(Point pointer)
        {
            if (_source is not { } source || _preview is null) return;
            var target = TargetAt(pointer, source);
            var bounds = target?.Element.TransformToAncestor(_host).TransformBounds(new Rect(target.Element.RenderSize));
            _preview.Update(pointer, bounds, target?.Price);
        }

        private PriceTarget? TargetAt(Point pointer, PriceSource source)
        {
            if (_host.DataContext is not MainViewModel { CanMoveActivePrice: true } model ||
                source.ProfileId != model.ActivePriceProfileId || !new Rect(_host.RenderSize).Contains(pointer) ||
                FindCard(_host.InputHitTest(pointer) as DependencyObject, starting: false) is not { } element) return null;

            return element.DataContext switch
            {
                ActionViewModel { IsPreset: false } action when action.Id != source.Id &&
                    ActionPriceOrdering.GroupKey(action.Model) is { } key && key != source.PriceKey =>
                    new(element, action.Id, key, PriceLabel(action)),
                ActivePriceGroupViewModel group when group.Key != source.PriceKey && group.Actions.Count > 0 =>
                    new(element, group.Actions[0].Id, group.Key, PriceLabel(group.Actions[0])),
                _ => null
            };
        }

        private FrameworkElement? FindCard(DependencyObject? hit, bool starting)
        {
            foreach (var current in Ancestors(hit))
            {
                if (ReferenceEquals(current, _host)) break;
                if (starting && (current is ButtonBase or TextBoxBase or Selector or ScrollBar or Hyperlink ||
                    GetIsSequenceHandle(current))) return null;
                if (current is FrameworkElement element && GetIsTarget(element)) return element;
            }
            return null;
        }

        private static string PriceLabel(ActionViewModel action) =>
            string.Join(", ", action.Triggers.Where(trigger => trigger.Model.Enabled).Select(trigger => trigger.Label.TrimStart('=', ' ')));
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject? element)
    {
        for (var current = element; current is not null; current = current switch
        {
            Visual or Visual3D => VisualTreeHelper.GetParent(current),
            FrameworkContentElement content => content.Parent,
            _ => LogicalTreeHelper.GetParent(current)
        })
            yield return current;
    }

    private sealed class PriceDragAdorner(FrameworkElement host, string name, string price) : Adorner(host)
    {
        private readonly Pen _outline = new((Brush)host.FindResource("AccentBrush"), 2);
        private readonly Brush _background = (Brush)host.FindResource("PanelBrush");
        private readonly Brush _title = (Brush)host.FindResource("TextBrush");
        private readonly Brush _accent = (Brush)host.FindResource("AccentForegroundBrush");
        private Point _pointer;
        private Rect? _target;
        private string? _targetPrice;

        internal void Update(Point pointer, Rect? target, string? targetPrice)
        {
            _pointer = pointer;
            _target = target;
            _targetPrice = targetPrice;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            var size = AdornedElement.RenderSize;
            var width = Math.Min(270, size.Width - 12);
            const double height = 50;
            if (width < 40 || size.Height < height + 12) return;

            context.PushClip(new RectangleGeometry(new Rect(size)));
            if (_target is { Width: > 4, Height: > 4 } target)
            {
                target.Inflate(-1, -1);
                context.DrawRoundedRectangle(null, _outline, target, 4, 4);
            }

            var left = Math.Clamp(_pointer.X + 14, 6, size.Width - width - 6);
            var top = _pointer.Y + height + 20 <= size.Height ? _pointer.Y + 14 : _pointer.Y - height - 14;
            top = Math.Clamp(top, 6, size.Height - height - 6);
            var card = new Rect(left, top, width, height);
            context.DrawRoundedRectangle(_background, _outline, card, 4, 4);
            DrawLine(context, name, _title, 13, width - 24, new Point(left + 12, top + 7));
            DrawLine(context, _targetPrice is null ? price : price + " → " + _targetPrice,
                _accent, 12, width - 24, new Point(left + 12, top + 27));
            context.Pop();
        }

        private void DrawLine(DrawingContext context, string text, Brush foreground, double fontSize, double maxWidth, Point at)
        {
            var label = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), fontSize, foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip)
                { MaxTextWidth = maxWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            context.DrawText(label, at);
        }
    }
}
