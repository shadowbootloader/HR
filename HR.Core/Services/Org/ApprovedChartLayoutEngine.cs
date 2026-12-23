namespace HR.Services.Org
{
    public sealed class ApprovedChartNodeLayout
    {
        public Guid SeatId { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
        public double Width { get; init; }
        public double Height { get; init; }
        public Guid? ParentId { get; init; }
    }

    public sealed class ApprovedChartLayoutResult
    {
        public IReadOnlyList<ApprovedChartNodeLayout> Nodes { get; init; } = Array.Empty<ApprovedChartNodeLayout>();
        public double Width { get; init; }
        public double Height { get; init; }
    }

    /// <summary>چیدمان مرتب بالا به پایین؛ والد در میانهٔ فرزندان قرار می‌گیرد.</summary>
    public static class ApprovedChartLayoutEngine
    {
        public const double NodeWidth = 188;
        public const double NodeHeight = 78;
        public const double HorizontalGap = 28;
        public const double VerticalGap = 56;
        public const double Margin = 24;

        public static ApprovedChartLayoutResult Arrange(ApprovedChartTree tree)
            => Arrange(tree.Seats);

        public static ApprovedChartLayoutResult Arrange(IReadOnlyList<ApprovedChartSeatDraft> seats)
        {
            var byParent = seats
                .GroupBy(item => item.ReportsToSeatId)
                .ToDictionary(group => group.Key ?? Guid.Empty, group => group
                    .OrderBy(item => item.SortOrder)
                    .ThenBy(item => item.Title, StringComparer.CurrentCulture)
                    .ToList());

            var roots = seats
                .Where(item => item.ReportsToSeatId == null || seats.All(other => other.SeatId != item.ReportsToSeatId))
                .OrderBy(item => item.SortOrder)
                .ThenBy(item => item.Title, StringComparer.CurrentCulture)
                .ToList();

            var nodes = new List<ApprovedChartNodeLayout>();
            var cursor = Margin;
            var maxDepth = 0;
            foreach (var root in roots)
            {
                var placed = Place(root, 0, cursor, byParent, nodes, ref maxDepth, new HashSet<Guid>());
                cursor = placed + HorizontalGap;
            }

            var width = Math.Max(Margin * 2 + NodeWidth, cursor - HorizontalGap + Margin);
            var height = Margin * 2 + (maxDepth + 1) * NodeHeight + maxDepth * VerticalGap;
            if (roots.Count == 0)
            {
                width = Margin * 2 + NodeWidth;
                height = Margin * 2 + NodeHeight;
            }

            return new ApprovedChartLayoutResult
            {
                Nodes = nodes,
                Width = width,
                Height = height
            };
        }

        private static double Place(
            ApprovedChartSeatDraft seat,
            int depth,
            double left,
            IReadOnlyDictionary<Guid, List<ApprovedChartSeatDraft>> byParent,
            List<ApprovedChartNodeLayout> nodes,
            ref int maxDepth,
            HashSet<Guid> visiting)
        {
            if (depth > maxDepth)
                maxDepth = depth;
            if (!visiting.Add(seat.SeatId))
            {
                AddNode(nodes, seat, left, depth);
                return left + NodeWidth;
            }

            byParent.TryGetValue(seat.SeatId, out var children);
            children ??= new List<ApprovedChartSeatDraft>();
            var y = Margin + depth * (NodeHeight + VerticalGap);

            if (children.Count == 0)
            {
                nodes.Add(new ApprovedChartNodeLayout
                {
                    SeatId = seat.SeatId,
                    X = left,
                    Y = y,
                    Width = NodeWidth,
                    Height = NodeHeight,
                    ParentId = seat.ReportsToSeatId
                });
                visiting.Remove(seat.SeatId);
                return left + NodeWidth;
            }

            var childLeft = left;
            var firstCenter = 0d;
            var lastCenter = 0d;
            for (var i = 0; i < children.Count; i++)
            {
                var child = children[i];
                var childRight = Place(child, depth + 1, childLeft, byParent, nodes, ref maxDepth, visiting);
                var childNode = nodes.Last(item => item.SeatId == child.SeatId);
                var center = childNode.X + childNode.Width / 2;
                if (i == 0) firstCenter = center;
                lastCenter = center;
                childLeft = childRight + HorizontalGap;
            }

            var subtreeRight = childLeft - HorizontalGap;
            var parentCenter = (firstCenter + lastCenter) / 2;
            var parentX = parentCenter - NodeWidth / 2;
            if (parentX < left)
            {
                var shift = left - parentX;
                ShiftSubtree(nodes, shift, children, byParent);
                parentX = left;
                subtreeRight += shift;
            }

            nodes.Add(new ApprovedChartNodeLayout
            {
                SeatId = seat.SeatId,
                X = parentX,
                Y = y,
                Width = NodeWidth,
                Height = NodeHeight,
                ParentId = seat.ReportsToSeatId
            });
            visiting.Remove(seat.SeatId);
            return Math.Max(subtreeRight, parentX + NodeWidth);
        }

        private static void ShiftSubtree(
            List<ApprovedChartNodeLayout> nodes,
            double shift,
            List<ApprovedChartSeatDraft> children,
            IReadOnlyDictionary<Guid, List<ApprovedChartSeatDraft>> byParent)
        {
            var ids = new HashSet<Guid>();
            var stack = new Stack<Guid>();
            foreach (var child in children)
                stack.Push(child.SeatId);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (!ids.Add(id))
                    continue;
                if (byParent.TryGetValue(id, out var nested))
                {
                    foreach (var child in nested)
                        stack.Push(child.SeatId);
                }
            }

            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (!ids.Contains(node.SeatId))
                    continue;
                nodes[i] = new ApprovedChartNodeLayout
                {
                    SeatId = node.SeatId,
                    X = node.X + shift,
                    Y = node.Y,
                    Width = node.Width,
                    Height = node.Height,
                    ParentId = node.ParentId
                };
            }
        }

        private static void AddNode(List<ApprovedChartNodeLayout> nodes, ApprovedChartSeatDraft seat, double left, int depth)
        {
            nodes.Add(new ApprovedChartNodeLayout
            {
                SeatId = seat.SeatId,
                X = left,
                Y = Margin + depth * (NodeHeight + VerticalGap),
                Width = NodeWidth,
                Height = NodeHeight,
                ParentId = seat.ReportsToSeatId
            });
        }
    }
}
