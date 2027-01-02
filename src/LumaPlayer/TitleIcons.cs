using Windows.Foundation;
using Ellipse = Microsoft.UI.Xaml.Shapes.Ellipse;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace LumaPlayer;

internal sealed partial class PlayerWindow
{
    private static IconElement TitleBackIcon()
    {
        // Symmetric around y=6, independent of font baseline and text scaling.
        var arrow = LibraryIcon(
            "M5.3 .4Q5.65 .05 6 .4Q6.35 .75 6 1.1L1.7 5.5H11.5Q12 5.5 12 6" +
            "Q12 6.5 11.5 6.5H1.7L6 10.9Q6.35 11.25 6 11.6Q5.65 11.95 5.3 11.6" +
            "L.15 6.35Q-.15 6 .15 5.65Z", "\uE72B");
        arrow.Width = arrow.Height = 12;
        if (arrow is FontIcon fallback) fallback.FontSize = 12;
        return arrow;
    }

    private static Viewbox TitleMark()
    {
        // Match design/Mark.svg. Preserve fractional radii so that the rings
        // stay concentric at every display scale.
        static LinearGradientBrush Paint(Point start, Point end, params (double Offset, uint Color)[] stops)
        {
            var paint = new LinearGradientBrush { StartPoint = start, EndPoint = end };
            foreach (var (offset, color) in stops)
                paint.GradientStops.Add(new GradientStop { Offset = offset, Color = Brush(color).Color });
            return paint;
        }

        var mark = new Grid { Width = 26, Height = 26, UseLayoutRounding = false };
        mark.Place(new Ellipse
        {
            UseLayoutRounding = false,
            Fill = Paint(new(.25, 0), new(.79, .98), (0, 0xFFFF932F), (.4, 0xFFF86968),
                (.73, 0xFFC35CA0), (1, 0xFF8554B5))
        });
        mark.Place(new Ellipse
        {
            Width = 21.9, Height = 21.9, UseLayoutRounding = false,
            HorizontalAlignment = H.Center, VerticalAlignment = V.Center,
            Fill = Paint(new(.36, 0), new(.63, 1), (0, 0xFF565250), (1, 0xFF242222))
        });
        var play = new PathFigure
        {
            StartPoint = new(10, 8.3), IsClosed = true, IsFilled = true,
            Segments = new PathSegmentCollection
            {
                new QuadraticBezierSegment { Point1 = new(10, 6.6), Point2 = new(11.45, 7.4) },
                new LineSegment { Point = new(18.15, 11.95) },
                new QuadraticBezierSegment { Point1 = new(19.7, 13), Point2 = new(18.15, 14.05) },
                new LineSegment { Point = new(11.45, 18.6) },
                new QuadraticBezierSegment { Point1 = new(10, 19.4), Point2 = new(10, 17.7) }
            }
        };
        mark.Place(new ShapePath
        {
            Width = 26, Height = 26, Stretch = Stretch.None, UseLayoutRounding = false,
            Data = new PathGeometry { Figures = new PathFigureCollection { play } },
            Fill = Paint(new(0, .25), new(1, .75), (0, 0xFFFFFFFF), (1, 0xFFD2D0D0))
        });
        const double size = 26 / 1.5;
        return new Viewbox
        {
            Width = size, Height = size, Child = mark, UseLayoutRounding = false,
            HorizontalAlignment = H.Center, VerticalAlignment = V.Center, IsHitTestVisible = false
        };
    }
}
