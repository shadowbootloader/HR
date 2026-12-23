using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HR.Services.Org;

namespace HR.Controls
{
    /// <summary>بوم ویرایش چارت با بزرگ‌نمایی، جابه‌جایی و کشیدن پست زیر والد دیگر.</summary>
    public sealed class ApprovedChartCanvas : UserControl
    {
        private readonly ScaleTransform _zoom = new(1, 1);
        private readonly TranslateTransform _pan = new();
        private readonly Canvas _canvas = new();
        private readonly Dictionary<Guid, Border> _cards = new();
        private ApprovedChartTree? _tree;
        private ApprovedChartLayoutResult? _layout;
        private Guid? _selected;
        private bool _readOnly;
        private Point _panStart;
        private bool _panning;
        private Guid? _dragSeat;
        private Point _dragStart;
        private bool _draggingSeat;

        public event Action<Guid>? SeatSelected;
        public event Action<Guid, Guid?>? SeatDropped;

        public ApprovedChartCanvas()
        {
            FlowDirection = FlowDirection.LeftToRight;
            ClipToBounds = true;
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x11, 0x20));
            var group = new TransformGroup();
            group.Children.Add(_zoom);
            group.Children.Add(_pan);
            _canvas.RenderTransform = group;
            Content = _canvas;
            Focusable = true;
            MouseWheel += OnWheel;
            MouseLeftButtonDown += OnMouseDown;
            MouseLeftButtonUp += OnMouseUp;
            MouseMove += OnMouseMove;
            MouseRightButtonDown += (_, e) =>
            {
                _panning = true;
                _panStart = e.GetPosition(this);
                CaptureMouse();
            };
            MouseRightButtonUp += (_, _) =>
            {
                _panning = false;
                ReleaseMouseCapture();
            };
        }

        public double Zoom
        {
            get => _zoom.ScaleX;
            set
            {
                var scale = Math.Clamp(value, 0.4, 2.2);
                _zoom.ScaleX = scale;
                _zoom.ScaleY = scale;
            }
        }

        public void Show(ApprovedChartTree tree, Guid? selected, bool readOnly)
        {
            _tree = tree;
            _selected = selected;
            _readOnly = readOnly;
            _layout = ApprovedChartLayoutEngine.Arrange(tree);
            Redraw();
        }

        public void ResetView()
        {
            Zoom = 1;
            _pan.X = 0;
            _pan.Y = 0;
        }

        private void Redraw()
        {
            _canvas.Children.Clear();
            _cards.Clear();
            if (_tree == null || _layout == null)
                return;

            _canvas.Width = Math.Max(_layout.Width, 400);
            _canvas.Height = Math.Max(_layout.Height, 300);

            foreach (var node in _layout.Nodes)
            {
                if (node.ParentId is not Guid parentId)
                    continue;
                var parent = _layout.Nodes.FirstOrDefault(item => item.SeatId == parentId);
                if (parent == null)
                    continue;
                _canvas.Children.Add(new Line
                {
                    X1 = parent.X + parent.Width / 2,
                    Y1 = parent.Y + parent.Height,
                    X2 = node.X + node.Width / 2,
                    Y2 = node.Y,
                    Stroke = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55)),
                    StrokeThickness = 2
                });
            }

            foreach (var node in _layout.Nodes)
            {
                var seat = _tree.Find(node.SeatId);
                if (seat == null)
                    continue;
                var card = BuildCard(seat, node);
                _cards[seat.SeatId] = card;
                _canvas.Children.Add(card);
            }
        }

        private Border BuildCard(ApprovedChartSeatDraft seat, ApprovedChartNodeLayout node)
        {
            var vacant = seat.IsVacant;
            var selected = _selected == seat.SeatId;
            var text = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
            text.Children.Add(new TextBlock
            {
                Text = seat.Title,
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 14,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            text.Children.Add(new TextBlock
            {
                Text = ApprovedChartVacancy.SeatCaption(seat),
                Foreground = new SolidColorBrush(vacant ? Color.FromRgb(0xFB, 0xBF, 0x24) : Color.FromRgb(0x94, 0xA3, 0xB8)),
                FontSize = 12,
                FontWeight = vacant ? FontWeights.Bold : FontWeights.Normal
            });
            if (!string.IsNullOrWhiteSpace(seat.JobProfileTitle))
            {
                text.Children.Add(new TextBlock
                {
                    Text = seat.JobProfileTitle,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x67, 0xE8, 0xF9)),
                    FontSize = 11
                });
            }

            var card = new Border
            {
                Width = node.Width,
                Height = node.Height,
                Child = text,
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(10),
                Background = vacant
                    ? new SolidColorBrush(Color.FromRgb(0x1C, 0x19, 0x17))
                    : new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
                BorderBrush = new SolidColorBrush(selected
                    ? Color.FromRgb(0x22, 0xD3, 0xEE)
                    : vacant ? Color.FromRgb(0xF9, 0x73, 0x16) : Color.FromRgb(0xF5, 0xB9, 0x42)),
                BorderThickness = new Thickness(selected || vacant ? 2 : 1),
                Cursor = Cursors.Hand,
                Tag = seat.SeatId
            };
            if (vacant)
            {
                card.BorderBrush = new SolidColorBrush(Color.FromRgb(0xF9, 0x73, 0x16));
            }

            Canvas.SetLeft(card, node.X);
            Canvas.SetTop(card, node.Y);
            card.MouseLeftButtonDown += (_, e) =>
            {
                SeatSelected?.Invoke(seat.SeatId);
                if (_readOnly)
                    return;
                _dragSeat = seat.SeatId;
                _dragStart = e.GetPosition(this);
                _draggingSeat = false;
                card.CaptureMouse();
                e.Handled = true;
            };
            card.MouseMove += (_, e) =>
            {
                if (_dragSeat != seat.SeatId || e.LeftButton != MouseButtonState.Pressed)
                    return;
                var now = e.GetPosition(this);
                if (Math.Abs(now.X - _dragStart.X) + Math.Abs(now.Y - _dragStart.Y) > 6)
                    _draggingSeat = true;
            };
            card.MouseLeftButtonUp += (_, e) =>
            {
                card.ReleaseMouseCapture();
                if (_draggingSeat && _dragSeat is Guid moving)
                {
                    var target = HitSeat(e.GetPosition(_canvas));
                    if (target != moving)
                        SeatDropped?.Invoke(moving, target);
                }

                _dragSeat = null;
                _draggingSeat = false;
                e.Handled = true;
            };
            return card;
        }

        private Guid? HitSeat(Point canvasPoint)
        {
            foreach (var pair in _cards)
            {
                var left = Canvas.GetLeft(pair.Value);
                var top = Canvas.GetTop(pair.Value);
                if (canvasPoint.X >= left && canvasPoint.X <= left + pair.Value.Width &&
                    canvasPoint.Y >= top && canvasPoint.Y <= top + pair.Value.Height)
                    return pair.Key;
            }

            return null;
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            Zoom += e.Delta > 0 ? 0.08 : -0.08;
            e.Handled = true;
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource != this && e.OriginalSource != _canvas)
                return;
            _panning = true;
            _panStart = e.GetPosition(this);
            CaptureMouse();
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_panning)
                return;
            _panning = false;
            ReleaseMouseCapture();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_panning || e.LeftButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed)
                return;
            var now = e.GetPosition(this);
            _pan.X += now.X - _panStart.X;
            _pan.Y += now.Y - _panStart.Y;
            _panStart = now;
        }
    }
}
