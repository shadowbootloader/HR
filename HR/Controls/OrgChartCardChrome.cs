using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using HR.Services;
using HR.Services.Org;

namespace HR.Controls
{
    /// <summary>ظاهر مشترک کارت چارت زنده و چارت مصوب: عکس گرد، لوگو، رنگ دپارتمان و جایگزین خوانا.</summary>
    internal static class OrgChartCardChrome
    {
        public static readonly FontFamily ChartFont = new("pack://application:,,,/Fonts/#B Nazanin");

        public static SolidColorBrush Brush(OrgChartAccent accent)
        {
            var brush = new SolidColorBrush(Color.FromRgb(accent.R, accent.G, accent.B));
            brush.Freeze();
            return brush;
        }

        public static SolidColorBrush Fill(OrgChartAccent accent, byte alpha = 0x33)
        {
            var brush = new SolidColorBrush(Color.FromArgb(alpha, accent.R, accent.G, accent.B));
            brush.Freeze();
            return brush;
        }

        public static FrameworkElement Portrait(
            string? imagePath,
            string displayName,
            string kind,
            OrgChartAccent accent,
            bool vacant,
            double size = 44)
        {
            var photo = vacant ? null : ChartImageCache.Load(imagePath);
            var ring = new Ellipse
            {
                Width = size,
                Height = size,
                Stroke = vacant ? VacantStroke() : Brush(accent),
                StrokeThickness = vacant ? 2 : 2,
                StrokeDashArray = vacant ? new DoubleCollection { 2, 2 } : null
            };

            if (photo != null)
            {
                ring.Fill = new ImageBrush(photo)
                {
                    Stretch = Stretch.UniformToFill,
                    AlignmentX = AlignmentX.Center,
                    AlignmentY = AlignmentY.Center
                };
                return ring;
            }

            ring.Fill = vacant
                ? new SolidColorBrush(Color.FromRgb(0x1C, 0x19, 0x17))
                : Fill(accent, 0x55);

            var initials = new TextBlock
            {
                Text = OrgChartVisuals.Initials(displayName, kind),
                Foreground = Brushes.White,
                FontFamily = ChartFont,
                FontWeight = FontWeights.Bold,
                FontSize = vacant ? 11 : 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FlowDirection = FlowDirection.RightToLeft
            };

            var host = new Grid { Width = size, Height = size };
            host.Children.Add(ring);
            host.Children.Add(initials);
            return host;
        }

        public static FrameworkElement LogoOrInitials(string? logoPath, string title, OrgChartAccent accent, double size = 40)
        {
            var logo = ChartImageCache.Load(logoPath);
            if (logo != null)
            {
                return new Border
                {
                    Width = size,
                    Height = size,
                    CornerRadius = new CornerRadius(10),
                    BorderBrush = Brush(accent),
                    BorderThickness = new Thickness(1.5),
                    Background = new ImageBrush(logo)
                    {
                        Stretch = Stretch.UniformToFill,
                        AlignmentX = AlignmentX.Center,
                        AlignmentY = AlignmentY.Center
                    }
                };
            }

            return Portrait(null, title, "department", accent, vacant: false, size);
        }

        public static Brush VacantFill()
        {
            var brush = new DrawingBrush
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 8, 8),
                ViewportUnits = BrushMappingMode.Absolute,
                Drawing = new GeometryDrawing
                {
                    Brush = new SolidColorBrush(Color.FromRgb(0x1C, 0x19, 0x17)),
                    Pen = new Pen(new SolidColorBrush(Color.FromRgb(0x7C, 0x2D, 0x12)), 1),
                    Geometry = new GeometryGroup
                    {
                        Children =
                        {
                            new RectangleGeometry(new Rect(0, 0, 8, 8)),
                            new LineGeometry(new Point(0, 8), new Point(8, 0))
                        }
                    }
                }
            };
            brush.Freeze();
            return brush;
        }

        public static SolidColorBrush VacantStroke()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
            brush.Freeze();
            return brush;
        }

        public static SolidColorBrush VacantBorder()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0xF9, 0x73, 0x16));
            brush.Freeze();
            return brush;
        }

        public static SolidColorBrush Connector(OrgChartAccent accent)
        {
            var brush = new SolidColorBrush(Color.FromArgb(0xCC, accent.R, accent.G, accent.B));
            brush.Freeze();
            return brush;
        }
    }
}
