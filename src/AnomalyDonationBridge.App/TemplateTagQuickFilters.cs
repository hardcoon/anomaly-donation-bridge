using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.App;

public sealed class TemplateTagQuickFilters : Panel
{
    private const double TopInset = 5, ColumnGap = 5, RowGap = 4;
    private const int ExpandedRows = 5;
    private const double RowHeight = TemplateTagUi.ChipHeight;
    public const double ExpandedViewportHeight = TopInset + ExpandedRows * RowHeight + (ExpandedRows - 1) * RowGap;
    private readonly Button _more;
    private bool _expanded;

    public TemplateTagQuickFilters()
    {
        ClipToBounds = true;
        _more = new Button { Content = "… Показать больше", Padding = new Thickness(7, 3, 7, 3), Height = RowHeight, MinHeight = RowHeight, FontSize = 12 };
        _more.SetResourceReference(StyleProperty, "GhostButtonStyle");
        _more.Click += (_, _) =>
        {
            _expanded = !_expanded;
            _more.Content = _expanded ? "Свернуть теги" : "… Показать больше";
            InvalidateMeasure();
        };
        Children.Add(_more);
        DataContextChanged += BrowserChanged;
    }

    private void BrowserChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ActionBrowserViewModel oldBrowser)
            PropertyChangedEventManager.RemoveHandler(oldBrowser, BrowserPropertyChanged, string.Empty);
        if (e.NewValue is ActionBrowserViewModel browser)
            PropertyChangedEventManager.AddHandler(browser, BrowserPropertyChanged, string.Empty);
        _expanded = false;
        _more.Content = "… Показать больше";
        RebuildChips();
    }

    private void BrowserPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActionBrowserViewModel.KnownTags)) RebuildChips();
        else if (e.PropertyName == nameof(ActionBrowserViewModel.SelectedTagFilters)) SyncChecks();
    }

    private void RebuildChips()
    {
        Children.Clear();
        if (DataContext is ActionBrowserViewModel { SupportsTags: true } browser)
            foreach (var tag in browser.KnownTags)
            {
                var button = TemplateTagUi.ChoiceChip(tag, browser.HasTagFilter(tag.Id));
                button.Click += (_, _) => browser.ToggleTagFilter(tag.Id, button.IsChecked == true);
                Children.Add(button);
            }
        Children.Add(_more);
        InvalidateMeasure();
    }

    private void SyncChecks()
    {
        if (DataContext is not ActionBrowserViewModel browser) return;
        foreach (var button in Children.OfType<ToggleButton>())
            if (button.DataContext is TemplateTag tag) button.IsChecked = browser.HasTagFilter(tag.Id);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in Children) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        var slots = BuildLayout(availableSize.Width);
        return slots.Count == 0 ? new Size() : new Size(slots.Max(slot => slot.Bounds.Right), slots[^1].Bounds.Bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var slots = BuildLayout(finalSize.Width).ToDictionary(slot => slot.Element, slot => slot.Bounds);
        foreach (UIElement child in Children)
        {
            var placed = slots.TryGetValue(child, out var bounds);
            child.Visibility = placed ? Visibility.Visible : Visibility.Hidden;
            child.Arrange(placed ? bounds : new Rect());
        }
        return finalSize;
    }

    private readonly record struct Slot(UIElement Element, Rect Bounds);

    private List<Slot> BuildLayout(double width)
    {
        var slots = new List<Slot>(Children.Count);
        if (Children.Count <= 1 || width <= 0) return slots;
        var tags = Children.OfType<ToggleButton>().ToArray();
        double Width(UIElement child) => Math.Min(width, child.DesiredSize.Width);
        var overflows = tags.Sum(Width) + (tags.Length - 1) * ColumnGap > width;
        var row = 0;
        var x = 0d;

        void Place(UIElement child)
        {
            var w = Width(child);
            if (x > 0 && x + w > width)
            {
                row++;
                x = 0;
            }
            slots.Add(new(child, new Rect(x, TopInset + row * (RowHeight + RowGap), w, RowHeight)));
            x += w + ColumnGap;
        }

        var index = 0;
        if (overflows)
        {
            // Reserve room on line one for the same toggle in either state.
            var tagSpace = width - Width(_more) - ColumnGap;
            while (index < tags.Length && x + Width(tags[index]) <= tagSpace) Place(tags[index++]);
            Place(_more);
            if (!_expanded) return slots;
            row = 1;
            x = 0;
        }
        while (index < tags.Length) Place(tags[index++]);
        return slots;
    }
}
