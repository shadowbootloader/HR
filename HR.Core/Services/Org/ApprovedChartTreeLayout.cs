namespace HR.Services.Org
{
    /// <summary>
    /// چیدمان درختی بالا به پایین برای خروجی Visio.
    /// والد ناموجود، حلقه و شناسهٔ تکراری ریشه یا یال حذف‌شده می‌سازند و پیمایش را متوقف نمی‌کنند.
    /// </summary>
    internal static class ApprovedChartTreeLayout
    {
        public const double BoxWidth = 2.35;
        public const double BoxHeight = 1.22;
        public const double HorizontalGap = 0.32;
        public const double VerticalGap = 0.70;

        public static ApprovedChartVisioLayoutResult Layout(IReadOnlyList<OrgChartSeat> seats)
        {
            var unique = new List<OrgChartSeat>();
            var byId = new Dictionary<Guid, OrgChartSeat>();
            foreach (var seat in seats)
            {
                if (seat.SeatId == Guid.Empty || byId.ContainsKey(seat.SeatId))
                    continue;
                byId[seat.SeatId] = seat;
                unique.Add(seat);
            }

            var parentOf = new Dictionary<Guid, Guid?>();
            foreach (var seat in unique)
            {
                var parent = seat.ReportsToSeatId;
                if (parent is not Guid pid || pid == seat.SeatId || !byId.ContainsKey(pid))
                    parentOf[seat.SeatId] = null;
                else
                    parentOf[seat.SeatId] = pid;
            }

            BreakCycles(unique, parentOf);

            var children = unique.ToDictionary(s => s.SeatId, _ => new List<OrgChartSeat>());
            var roots = new List<OrgChartSeat>();
            foreach (var seat in unique
                .OrderBy(s => s.SortOrder)
                .ThenBy(s => s.Title, StringComparer.Ordinal)
                .ThenBy(s => s.SeatId))
            {
                if (parentOf[seat.SeatId] is Guid pid)
                    children[pid].Add(seat);
                else
                    roots.Add(seat);
            }

            foreach (var list in children.Values)
            {
                list.Sort((a, b) =>
                {
                    var order = a.SortOrder.CompareTo(b.SortOrder);
                    if (order != 0) return order;
                    var title = string.Compare(a.Title, b.Title, StringComparison.Ordinal);
                    return title != 0 ? title : a.SeatId.CompareTo(b.SeatId);
                });
            }

            var nodes = new Dictionary<Guid, LayoutNode>();
            foreach (var seat in unique)
                nodes[seat.SeatId] = new LayoutNode(seat);

            foreach (var seat in unique)
            {
                foreach (var child in children[seat.SeatId])
                    nodes[seat.SeatId].Children.Add(nodes[child.SeatId]);
            }

            var rootNodes = roots.Select(r => nodes[r.SeatId]).ToList();
            foreach (var root in rootNodes)
                Measure(root);

            double cursor = 0;
            // چند ریشه: اولی سمت راست، مطابق خواندن راست‌به‌چپ.
            for (var i = rootNodes.Count - 1; i >= 0; i--)
            {
                Place(rootNodes[i], cursor, 0);
                cursor += rootNodes[i].SubtreeWidth + HorizontalGap;
            }

            var width = rootNodes.Count == 0 ? 0 : cursor - HorizontalGap;
            var height = 0.0;
            var placed = new List<PlacedSeat>();
            var edges = new List<(Guid ParentId, Guid ChildId)>();
            foreach (var node in nodes.Values)
            {
                placed.Add(new PlacedSeat(node.Seat, node.X, node.Y, BoxWidth, BoxHeight));
                height = Math.Max(height, node.Y + BoxHeight);
                foreach (var child in node.Children)
                    edges.Add((node.Seat.SeatId, child.Seat.SeatId));
            }

            return new ApprovedChartVisioLayoutResult(placed, edges, width, height);
        }

        private static void BreakCycles(List<OrgChartSeat> seats, Dictionary<Guid, Guid?> parentOf)
        {
            var state = new Dictionary<Guid, int>();
            foreach (var seat in seats)
                Visit(seat.SeatId);

            void Visit(Guid id)
            {
                if (state.TryGetValue(id, out var mark))
                {
                    return;
                }

                state[id] = 1;
                if (parentOf[id] is Guid parent)
                {
                    if (state.TryGetValue(parent, out var parentMark) && parentMark == 1)
                        parentOf[id] = null;
                    else
                    {
                        Visit(parent);
                        if (parentOf[id] is Guid still && !seats.Exists(s => s.SeatId == still))
                            parentOf[id] = null;
                    }
                }

                state[id] = 2;
            }

            // اگر هنوز حلقه مانده باشد، یال برگشت را قطع کن.
            foreach (var seat in seats)
            {
                var seen = new HashSet<Guid>();
                var current = seat.SeatId;
                while (parentOf[current] is Guid parent)
                {
                    if (!seen.Add(current))
                    {
                        parentOf[current] = null;
                        break;
                    }

                    current = parent;
                    if (seen.Count > seats.Count)
                    {
                        parentOf[seat.SeatId] = null;
                        break;
                    }
                }
            }
        }

        private static void Measure(LayoutNode node)
        {
            foreach (var child in node.Children)
                Measure(child);

            if (node.Children.Count == 0)
            {
                node.SubtreeWidth = BoxWidth;
                return;
            }

            var childrenWidth = node.Children.Sum(c => c.SubtreeWidth)
                + HorizontalGap * (node.Children.Count - 1);
            node.SubtreeWidth = Math.Max(BoxWidth, childrenWidth);
        }

        private static void Place(LayoutNode node, double left, double top)
        {
            node.Y = top;
            node.X = left + (node.SubtreeWidth - BoxWidth) / 2.0;
            if (node.Children.Count == 0)
                return;

            var childrenWidth = node.Children.Sum(c => c.SubtreeWidth)
                + HorizontalGap * (node.Children.Count - 1);
            var start = left + (node.SubtreeWidth - childrenWidth) / 2.0;
            var childTop = top + BoxHeight + VerticalGap;
            var right = start + childrenWidth;
            foreach (var child in node.Children)
            {
                right -= child.SubtreeWidth;
                Place(child, right, childTop);
                right -= HorizontalGap;
            }
        }

        private sealed class LayoutNode
        {
            public LayoutNode(OrgChartSeat seat) => Seat = seat;
            public OrgChartSeat Seat { get; }
            public List<LayoutNode> Children { get; } = new();
            public double SubtreeWidth { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
        }
    }

    internal sealed class ApprovedChartVisioLayoutResult
    {
        public ApprovedChartVisioLayoutResult(
            IReadOnlyList<PlacedSeat> seats,
            IReadOnlyList<(Guid ParentId, Guid ChildId)> edges,
            double width,
            double height)
        {
            Seats = seats;
            Edges = edges;
            Width = width;
            Height = height;
        }

        public IReadOnlyList<PlacedSeat> Seats { get; }
        public IReadOnlyList<(Guid ParentId, Guid ChildId)> Edges { get; }
        public double Width { get; }
        public double Height { get; }
    }

    internal readonly record struct PlacedSeat(
        OrgChartSeat Seat,
        double X,
        double Y,
        double Width,
        double Height);
}
