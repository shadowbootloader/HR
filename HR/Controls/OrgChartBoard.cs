using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HR.Services;
using HR.Services.Org;

namespace HR.Controls
{
    /// <summary>چارت بالا به پایین با خط رابط، قابل بزرگ‌نمایی داخل ScrollViewer والد.</summary>
    public class OrgChartBoard : UserControl
    {
        private readonly ScaleTransform _zoom = new(1, 1);
        private readonly Grid _host = new();
        private readonly Dictionary<Guid, Border> _positionCards = new();
        private Guid? _highlightPositionId;

        public event Action<Guid>? PositionClicked;

        public OrgChartBoard()
        {
            FlowDirection = FlowDirection.LeftToRight;
            var scroller = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _host
            };
            _host.LayoutTransform = _zoom;
            _host.HorizontalAlignment = HorizontalAlignment.Center;
            Content = scroller;
        }

        public void SetZoom(double value)
        {
            var scale = value <= 0 ? 1 : value;
            _zoom.ScaleX = scale;
            _zoom.ScaleY = scale;
        }

        public void Show(OrgBox? root)
        {
            _host.Children.Clear();
            _positionCards.Clear();
            if (root == null || root.Kind == "empty")
            {
                _host.Children.Add(new TextBlock
                {
                    Text = root?.Subtitle ?? "دپارتمانی برای رسم چارت ثبت نشده است",
                    Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                    FontSize = 16,
                    Margin = new Thickness(24)
                });
                return;
            }

            _host.Children.Add(Draw(root));
            if (_highlightPositionId is Guid focus)
                Highlight(focus);
        }

        public void Highlight(Guid? positionId)
        {
            _highlightPositionId = positionId;
            foreach (var pair in _positionCards)
            {
                var selected = positionId != null && pair.Key == positionId;
                pair.Value.BorderThickness = new Thickness(selected ? 3 : pair.Value.Tag as string == "vacant" ? 2 : 1);
                if (selected)
                    pair.Value.BringIntoView();
            }
        }

        private UIElement Draw(OrgBox node)
        {
            var card = Card(node);
            if (node.Children.Count == 0) return card;

            var children = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            foreach (var child in node.Children)
            {
                var column = new StackPanel { Margin = new Thickness(8, 0, 8, 0) };
                column.Children.Add(Stem());
                column.Children.Add(Draw(child));
                children.Children.Add(column);
            }

            var tree = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            tree.Children.Add(card);
            tree.Children.Add(Stem());
            if (node.Children.Count > 1)
            {
                tree.Children.Add(new Border
                {
                    Height = 2,
                    Background = Line(),
                    Margin = new Thickness(48, 0, 48, 0)
                });
            }
            tree.Children.Add(children);
            return tree;
        }

        private Border Card(OrgBox node)
        {
            var person = node.Kind is "person" or "position" or "vacant";
            var vacant = node.Kind == "vacant";
            var photo = ImagePicker.Load(node.LogoPath);
            var mark = new Ellipse
            {
                Width = 36,
                Height = 36,
                Stroke = vacant ? VacantStroke() : Line(),
                StrokeThickness = vacant ? 2 : 1,
                StrokeDashArray = vacant ? new DoubleCollection { 2, 2 } : null,
                Fill = photo == null
                    ? new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B))
                    : new ImageBrush(photo) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center },
                Margin = new Thickness(0, 0, 10, 0)
            };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.RightToLeft };
            text.Children.Add(new TextBlock
            {
                Text = node.Title,
                Foreground = Brushes.White,
                FontSize = person ? 14 : 16,
                FontWeight = FontWeights.SemiBold
            });
            text.Children.Add(new TextBlock
            {
                Text = vacant && (node.Subtitle == null || !node.Subtitle.Contains(OrgChartLayout.VacantLabel, StringComparison.Ordinal))
                    ? OrgChartLayout.VacantLabel + (string.IsNullOrWhiteSpace(node.Subtitle) ? "" : " · " + node.Subtitle)
                    : node.Subtitle,
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                FontSize = 12
            });
            if (vacant)
            {
                text.Children.Add(new TextBlock
                {
                    Text = ApprovedChartVacancy.VacantMark,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)),
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
            row.Children.Add(mark);
            row.Children.Add(text);
            var card = new Border
            {
                Child = row,
                Background = vacant
                    ? VacantFill()
                    : new SolidColorBrush(person ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0x11, 0x18, 0x27)),
                BorderBrush = new SolidColorBrush(BorderColor(node.Kind)),
                BorderThickness = new Thickness(vacant ? 2 : 1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(4),
                MinWidth = person ? 140 : 180,
                Tag = node.Kind,
                Cursor = node.PositionId != null ? Cursors.Hand : Cursors.Arrow
            };
            if (vacant)
                card.BorderBrush = VacantDashBrush();

            if (node.PositionId is Guid positionId)
            {
                _positionCards[positionId] = card;
                card.MouseLeftButtonUp += (_, _) => PositionClicked?.Invoke(positionId);
            }

            return card;
        }

        private static Rectangle Stem()
            => new()
            {
                Width = 2,
                Height = 16,
                Fill = Line(),
                HorizontalAlignment = HorizontalAlignment.Center
            };

        private static Color BorderColor(string kind) => kind switch
        {
            "position" => Color.FromRgb(0xF5, 0xB9, 0x42),
            "vacant" => Color.FromRgb(0xF9, 0x73, 0x16),
            "person" => Color.FromRgb(0x33, 0x41, 0x55),
            _ => Color.FromRgb(0x38, 0xBD, 0xF8)
        };

        private static SolidColorBrush Line() => new(Color.FromRgb(0x33, 0x41, 0x55));

        private static SolidColorBrush VacantStroke() => new(Color.FromRgb(0xFB, 0xBF, 0x24));

        private static Brush VacantFill()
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

        private static Brush VacantDashBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0xF9, 0x73, 0x16));
            brush.Freeze();
            return brush;
        }
    }
}
