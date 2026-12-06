using System.Collections;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using AnomalyDonationBridge.App.ViewModels;

namespace AnomalyDonationBridge.App;

/// <summary>Shows the original price-condition containers and one view-local expansion button.</summary>
public sealed class PriceChipsList : ItemsControl
{
    public static readonly DependencyProperty ConditionsProperty = DependencyProperty.Register(
        nameof(Conditions), typeof(IEnumerable), typeof(PriceChipsList),
        new PropertyMetadata(null, (element, change) =>
            ((PriceChipsList)element)._conditions.Collection = (IEnumerable?)change.NewValue));

    private readonly CollectionContainer _conditions = new();
    internal Button More { get; }
    internal bool Expanded { get; private set; }

    public IEnumerable? Conditions
    {
        get => (IEnumerable?)GetValue(ConditionsProperty);
        set => SetValue(ConditionsProperty, value);
    }

    public PriceChipsList()
    {
        More = new Button { Content = "Ещё", ToolTip = "Показать остальные суммы" };
        More.SetResourceReference(StyleProperty, "PriceChipsOverflowButtonStyle");
        AutomationProperties.SetName(More, "Показать остальные суммы");
        More.Click += (_, _) => SetExpanded(!Expanded);
        ItemsSource = new CompositeCollection { _conditions, More };
        DataContextChanged += (_, _) => SetExpanded(false);
    }

    private void SetExpanded(bool expanded)
    {
        if (Expanded == expanded) return;
        Expanded = expanded;
        More.Content = expanded ? "Свернуть" : "Ещё";
        More.ToolTip = expanded ? "Свернуть список сумм" : "Показать остальные суммы";
        AutomationProperties.SetName(More, expanded ? "Свернуть список сумм" : "Показать остальные суммы");
        if (VisualTreeHelper.GetParent(More) is UIElement panel)
            panel.InvalidateMeasure();
    }
}

public sealed class PriceChipRowsPanel : Panel
{
    private const int CollapsedRows = 2;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));

        var rows = BuildLayout(availableSize.Width);
        return new Size(rows.Count == 0 ? 0 : rows.Max(row => row.Width), rows.Sum(row => row.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var bounds = new Dictionary<UIElement, Rect>();
        var y = 0d;
        foreach (var row in BuildLayout(finalSize.Width))
        {
            var x = 0d;
            foreach (var item in row.Items)
            {
                var width = Math.Min(finalSize.Width, item.DesiredSize.Width);
                var height = item.DesiredSize.Height;
                bounds[item] = new Rect(x, y + (row.Height - height) / 2, width, height);
                x += width;
            }
            y += row.Height;
        }

        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var placed = bounds.TryGetValue(child, out var slot);
            child.Visibility = placed ? Visibility.Visible : Visibility.Hidden;
            child.Arrange(placed ? slot : new Rect());
        }
        return finalSize;
    }

    private List<Row> BuildLayout(double width)
    {
        if (width <= 0) return [];
        var host = ItemsControl.GetItemsOwner(this) as PriceChipsList;
        var items = InternalChildren.Cast<UIElement>()
            .Where(item => !ReferenceEquals(item, host?.More) && item.Visibility != Visibility.Collapsed).ToArray();
        var natural = Wrap(items, width);
        if (host is null || natural.Count <= CollapsedRows) return natural;

        // The extra item in the editable list is the existing "+ Сумма" command.
        // Leave it visible even when part of the list of conditions is folded.
        var add = items.LastOrDefault() is ContentPresenter { Content: ActionViewModel } addPresenter ? addPresenter : null;
        var prices = add is null ? items : items[..^1];
        var count = Math.Min(prices.Length, natural.Take(CollapsedRows).Sum(row => row.Items.Count));

        List<Row> preview;
        do
        {
            var visible = prices.Take(count);
            if (add is not null) visible = visible.Append(add);
            preview = Wrap(visible.Append(host.More), width);
            if (preview.Count <= CollapsedRows || count == 0) break;
            count--;
        } while (true);

        if (host.Expanded) preview.AddRange(Wrap(prices.Skip(count), width));
        return preview;
    }

    private static List<Row> Wrap(IEnumerable<UIElement> items, double width)
    {
        List<Row> rows = [];
        foreach (var item in items)
        {
            var itemWidth = Math.Min(width, item.DesiredSize.Width);
            if (rows.Count == 0 || rows[^1].Width + itemWidth > width + .01)
                rows.Add(new Row());
            var row = rows[^1];
            row.Items.Add(item);
            row.Width += itemWidth;
            row.Height = Math.Max(row.Height, item.DesiredSize.Height);
        }
        return rows;
    }

    private sealed class Row
    {
        public readonly List<UIElement> Items = [];
        public double Width;
        public double Height;
    }
}
