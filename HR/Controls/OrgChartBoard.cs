using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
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
            FontFamily = OrgChartCardChrome.ChartFont;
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
                    FontFamily = OrgChartCardChrome.ChartFont,
                    FontSize = 16,
                    Margin = new Thickness(24)
                });
                return;
            }

            _host.Children.Add(Draw(root, root.DepartmentId));
            if (_highlightPositionId is Guid focus)
                Highlight(focus);
        }

        public void Highlight(Guid? positionId)
        {
            _highlightPositionId = positionId;
            foreach (var pair in _positionCards)
            {
                var selected = positionId != null && pair.Key == positionId;
                var vacant = pair.Value.Tag as string == "vacant";
                pair.Value.BorderThickness = new Thickness(selected ? 3 : vacant ? 2 : 1.5);
                if (selected)
                {
                    pair.Value.BorderBrush = new SolidColorBrush(Color.FromRgb(0x22, 0xD3, 0xEE));
                    pair.Value.BringIntoView();
                }
                else if (vacant)
                {
                    pair.Value.BorderBrush = OrgChartCardChrome.VacantBorder();
                }
                else if (pair.Value.Resources["AccentBrush"] is Brush accent)
                {
                    pair.Value.BorderBrush = accent;
                }
            }
        }

        private UIElement Draw(OrgBox node, short? inheritedDepartmentId)
        {
            var departmentId = node.DepartmentId ?? inheritedDepartmentId;
            var card = Card(node, departmentId);
            if (node.Children.Count == 0) return card;

            var accent = OrgChartVisuals.AccentFor(departmentId);
            var children = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            foreach (var child in node.Children)
            {
                var column = new StackPanel { Margin = new Thickness(8, 0, 8, 0) };
                column.Children.Add(Stem(accent));
                column.Children.Add(Draw(child, child.DepartmentId ?? departmentId));
                children.Children.Add(column);
            }

            var tree = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            tree.Children.Add(card);
            tree.Children.Add(Stem(accent));
            if (node.Children.Count > 1)
            {
                tree.Children.Add(new Border
                {
                    Height = 2,
                    Background = OrgChartCardChrome.Connector(accent),
                    Margin = new Thickness(48, 0, 48, 0)
                });
            }
            tree.Children.Add(children);
            return tree;
        }

        private Border Card(OrgBox node, short? departmentId)
        {
            var person = node.Kind is "person" or "position" or "vacant";
            var vacant = node.Kind == "vacant";
            var header = OrgChartVisuals.IsDepartmentHeader(node.Kind);
            var accent = OrgChartVisuals.AccentFor(departmentId);
            var imagePath = OrgChartVisuals.ImagePathFor(node);
            var mark = header
                ? OrgChartCardChrome.LogoOrInitials(imagePath, node.Title, accent, 46)
                : OrgChartCardChrome.Portrait(imagePath, vacant ? node.Title : OccupantName(node), node.Kind, accent, vacant, 46);
            mark.Margin = new Thickness(0, 0, 10, 0);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.RightToLeft };
            text.Children.Add(new TextBlock
            {
                Text = node.Title,
                Foreground = Brushes.White,
                FontFamily = OrgChartCardChrome.ChartFont,
                FontSize = person ? 14 : 16,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            text.Children.Add(new TextBlock
            {
                Text = vacant && (node.Subtitle == null || !node.Subtitle.Contains(OrgChartLayout.VacantLabel, StringComparison.Ordinal))
                    ? OrgChartLayout.VacantLabel + (string.IsNullOrWhiteSpace(node.Subtitle) ? "" : " · " + node.Subtitle)
                    : node.Subtitle,
                Foreground = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)),
                FontFamily = OrgChartCardChrome.ChartFont,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
            if (vacant)
            {
                text.Children.Add(new TextBlock
                {
                    Text = ApprovedChartVacancy.VacantMark,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)),
                    FontFamily = OrgChartCardChrome.ChartFont,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
            row.Children.Add(mark);
            row.Children.Add(text);

            UIElement body = row;
            if (header)
            {
                var stack = new StackPanel();
                stack.Children.Add(new Border
                {
                    Height = 4,
                    CornerRadius = new CornerRadius(8, 8, 0, 0),
                    Background = OrgChartCardChrome.Brush(accent),
                    Margin = new Thickness(-10, -8, -10, 8)
                });
                stack.Children.Add(row);
                body = stack;
            }

            var accentBrush = OrgChartCardChrome.Brush(accent);
            var card = new Border
            {
                Child = body,
                Background = vacant
                    ? OrgChartCardChrome.VacantFill()
                    : header
                        ? OrgChartCardChrome.Fill(accent, 0x40)
                        : new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
                BorderBrush = vacant ? OrgChartCardChrome.VacantBorder() : accentBrush,
                BorderThickness = new Thickness(vacant ? 2 : 1.5),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(4),
                MinWidth = person ? 168 : 200,
                Tag = node.Kind,
                Cursor = node.PositionId != null ? Cursors.Hand : Cursors.Arrow
            };
            card.Resources["AccentBrush"] = accentBrush;
            if (!vacant && person)
                card.BorderBrush = accentBrush;

            if (node.PositionId is Guid positionId)
            {
                _positionCards[positionId] = card;
                card.MouseLeftButtonUp += (_, _) => PositionClicked?.Invoke(positionId);
            }

            return card;
        }

        private static string OccupantName(OrgBox node)
        {
            if (node.Kind == "position" && !string.IsNullOrWhiteSpace(node.Subtitle))
            {
                var occupant = node.Subtitle.Split('·')[0].Trim();
                if (occupant.Length > 0 && occupant != OrgChartLayout.VacantLabel)
                    return occupant;
            }

            return node.Title;
        }

        private static Rectangle Stem(OrgChartAccent accent)
            => new()
            {
                Width = 2,
                Height = 16,
                Fill = OrgChartCardChrome.Connector(accent),
                HorizontalAlignment = HorizontalAlignment.Center
            };
    }
}
