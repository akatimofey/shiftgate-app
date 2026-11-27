using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rect = global::Windows.Foundation.Rect;
using Size = global::Windows.Foundation.Size;

namespace ChromeUrlRouter.Desktop;

/// <summary>
/// Cards of one width in as many columns as fit; each card goes under the currently shortest column, so a short card
/// fills the gap next to a tall (expanded) one instead of starting a new row below it. Order stays left to right.
/// </summary>
internal sealed partial class MasonryPanel : Panel
{
    public double ColumnWidth { get; set; } = 368;

    public double Spacing { get; set; } = 12;

    protected override Size MeasureOverride(Size availableSize)
    {
        var placements = Place(availableSize.Width, measure: true);
        double height = placements.Count == 0 ? 0 : placements.Max(p => p.Y + p.Height);
        int columns = Columns(availableSize.Width);
        return new Size((columns * ColumnWidth) + ((columns - 1) * Spacing), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var placements = Place(finalSize.Width, measure: false);
        for (int i = 0; i < Children.Count; i++)
        {
            var p = placements[i];
            Children[i].Arrange(new Rect(p.X, p.Y, ColumnWidth, p.Height));
        }

        return finalSize;
    }

    private int Columns(double width) =>
        double.IsInfinity(width) ? Math.Max(1, Children.Count) : Math.Max(1, (int)((width + Spacing) / (ColumnWidth + Spacing)));

    private List<(double X, double Y, double Height)> Place(double width, bool measure)
    {
        int columns = Columns(width);
        double[] bottoms = new double[columns];
        var placements = new List<(double X, double Y, double Height)>();
        foreach (var child in Children)
        {
            if (measure)
            {
                child.Measure(new Size(ColumnWidth, double.PositiveInfinity));
            }

            int column = Array.IndexOf(bottoms, bottoms.Min());
            double y = bottoms[column];
            double height = child.DesiredSize.Height;
            placements.Add((column * (ColumnWidth + Spacing), y, height));
            bottoms[column] = y + height + (child.Visibility == Visibility.Visible ? Spacing : 0);
        }

        return placements;
    }
}
