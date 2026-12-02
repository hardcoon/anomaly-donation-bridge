using System.Windows;
using System.Windows.Controls;

namespace AnomalyDonationBridge.App;

/// <summary>Fills the card with evenly spaced actions and keeps controls within narrow cards.</summary>
public sealed class CardToolbarPanel : Panel
{
    private const double Gap = 6;

    private readonly record struct Row(int First, int Count, double Width, double Height);

    private UIElement[] VisibleChildren() => InternalChildren.Cast<UIElement>()
        .Where(child => child.Visibility != Visibility.Collapsed).ToArray();

    private static bool IsFlexible(UIElement child) =>
        child is Button button && ButtonVisual.GetGlyph(button).Length > 0 && double.IsNaN(button.Width);

    private static IEnumerable<Row> Rows(UIElement[] children, double availableWidth)
    {
        var first = 0;
        double width = 0, height = 0;
        for (var index = 0; index < children.Length; index++)
        {
            var size = children[index].DesiredSize;
            if (index > first && width + Gap + size.Width > availableWidth)
            {
                yield return new Row(first, index - first, width, height);
                first = index;
                width = height = 0;
            }
            width += size.Width + (index > first ? Gap : 0);
            height = Math.Max(height, size.Height);
        }
        if (first < children.Length)
            yield return new Row(first, children.Length - first, width, height);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = VisibleChildren();
        if (children.Length == 0) return new Size();
        var natural = Math.Max(0, children.Length - 1) * Gap;
        foreach (var child in children)
        {
            if (child is Button button && ButtonVisual.GetGlyph(button).Length > 0)
                natural += ButtonVisual.LabelledWidth(button);
            else
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                natural += child.DesiredSize.Width;
            }
        }
        // Measure the selected content only after deciding whether all labels fit.
        var showLabels = !double.IsFinite(availableSize.Width) || natural <= availableSize.Width;
        foreach (var button in children.OfType<Button>().Where(button => ButtonVisual.GetGlyph(button).Length > 0))
            ButtonVisual.SetShowLabel(button, showLabels);
        foreach (var child in children) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var rows = Rows(children, availableSize.Width).ToArray();
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : rows.Max(row => row.Width),
            rows.Sum(row => row.Height) + (rows.Length - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = VisibleChildren();
        double y = 0;
        foreach (var row in Rows(children, finalSize.Width))
        {
            var flexible = 0;
            var end = row.First + row.Count;
            for (var index = row.First; index < end; index++)
                if (IsFlexible(children[index])) flexible++;

            var spare = Math.Max(0, finalSize.Width - row.Width);
            var extra = flexible > 0 ? spare / flexible : 0;
            var x = flexible > 0 ? 0 : spare;
            for (var index = row.First; index < end; index++)
            {
                var child = children[index];
                var width = Math.Min(finalSize.Width, child.DesiredSize.Width + (IsFlexible(child) ? extra : 0));
                child.Arrange(new Rect(x, y, width, row.Height));
                x += width + Gap;
            }
            y += row.Height + Gap;
        }
        return finalSize;
    }
}
