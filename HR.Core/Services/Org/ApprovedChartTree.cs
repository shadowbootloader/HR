namespace HR.Services.Org
{
    public enum ApprovedChartDeleteMode
    {
        ReparentChildren = 0,
        DeleteSubtree = 1
    }

    /// <summary>ویرایش درخت پست‌ها با جلوگیری از حلقه. منطق بیرون از code-behind نگه داشته شده است.</summary>
    public sealed class ApprovedChartTree
    {
        public const string MissingTitleMessage = "عنوان جایگاه الزامی است.";
        public const string TitleTooLongMessage = "عنوان جایگاه نباید بیش از ۱۰۰ نویسه باشد.";
        public const string DescriptionTooLongMessage = "توضیح جایگاه نباید بیش از ۵۰۰ نویسه باشد.";
        public const string MissingSeatMessage = "جایگاه یافت نشد.";
        public const string MissingParentMessage = "جایگاه بالادستی یافت نشد.";
        public const string SelfReportMessage = "جایگاه نمی‌تواند به خودش گزارش دهد.";
        public const string CycleMessage = "نمی‌توان جایگاه زیرمجموعه را به‌عنوان بالادستی انتخاب کرد.";
        public const string DeleteModeRequiredMessage = "برای حذف جایگاهی که زیرمجموعه دارد باید تکلیف زیرمجموعه‌ها مشخص شود.";
        public const int MaxTitleLength = 100;
        public const int MaxDescriptionLength = 500;

        private readonly List<ApprovedChartSeatDraft> _seats = new();

        public IReadOnlyList<ApprovedChartSeatDraft> Seats => _seats;

        public void Load(IEnumerable<OrgChartSeat> seats)
        {
            _seats.Clear();
            foreach (var seat in seats)
                _seats.Add(ApprovedChartSeatDraft.From(seat));
            NormalizeParents();
            Renumber();
        }

        public void Replace(IEnumerable<ApprovedChartSeatDraft> seats)
        {
            _seats.Clear();
            foreach (var seat in seats)
                _seats.Add(seat.Clone());
        }

        public IReadOnlyList<OrgChartSeat> ToContract()
            => _seats.Select(item => item.ToContract()).ToList();

        public ApprovedChartSeatDraft? Find(Guid seatId)
            => _seats.FirstOrDefault(item => item.SeatId == seatId);

        public IReadOnlyList<ApprovedChartSeatDraft> Roots()
            => Ordered(_seats.Where(item => item.ReportsToSeatId == null));

        public IReadOnlyList<ApprovedChartSeatDraft> ChildrenOf(Guid seatId)
            => Ordered(_seats.Where(item => item.ReportsToSeatId == seatId));

        public bool HasChildren(Guid seatId)
            => _seats.Any(item => item.ReportsToSeatId == seatId);

        public Guid AddRoot(string title, Guid? jobProfileId = null, string? jobProfileTitle = null, string? description = null)
            => Add(null, title, jobProfileId, jobProfileTitle, description);

        public Guid AddChild(Guid parentId, string title, Guid? jobProfileId = null, string? jobProfileTitle = null, string? description = null)
        {
            if (Find(parentId) == null)
                throw new InvalidOperationException(MissingParentMessage);
            return Add(parentId, title, jobProfileId, jobProfileTitle, description);
        }

        public void Edit(Guid seatId, string title, Guid? jobProfileId, string? jobProfileTitle, string? description)
        {
            var seat = Require(seatId);
            seat.Title = NormalizeTitle(title);
            seat.JobProfileId = jobProfileId;
            seat.JobProfileTitle = string.IsNullOrWhiteSpace(jobProfileTitle) ? null : jobProfileTitle.Trim();
            seat.Description = NormalizeDescription(description);
        }

        public void Move(Guid seatId, Guid? newParentId)
        {
            var seat = Require(seatId);
            if (newParentId is Guid parentId)
            {
                if (parentId == seatId)
                    throw new InvalidOperationException(SelfReportMessage);
                if (Find(parentId) == null)
                    throw new InvalidOperationException(MissingParentMessage);
                if (IsDescendant(parentId, seatId))
                    throw new InvalidOperationException(CycleMessage);
            }

            if (seat.ReportsToSeatId == newParentId)
                return;

            seat.ReportsToSeatId = newParentId;
            seat.SortOrder = NextSortOrder(newParentId);
            Renumber();
        }

        public bool WouldCreateCycle(Guid seatId, Guid? newParentId)
        {
            if (newParentId is not Guid parentId)
                return false;
            if (parentId == seatId)
                return true;
            return IsDescendant(parentId, seatId);
        }

        public void Delete(Guid seatId, ApprovedChartDeleteMode? mode)
        {
            var seat = Require(seatId);
            var children = ChildrenOf(seatId);
            if (children.Count > 0 && mode == null)
                throw new InvalidOperationException(DeleteModeRequiredMessage);

            if (children.Count > 0 && mode == ApprovedChartDeleteMode.ReparentChildren)
            {
                foreach (var child in children)
                    child.ReportsToSeatId = seat.ReportsToSeatId;
            }
            else if (children.Count > 0 && mode == ApprovedChartDeleteMode.DeleteSubtree)
            {
                foreach (var descendant in Descendants(seatId).ToList())
                    _seats.Remove(descendant);
            }

            _seats.Remove(seat);
            Renumber();
        }

        public bool IsDescendant(Guid candidateId, Guid ancestorId)
        {
            var current = Find(candidateId);
            var guard = new HashSet<Guid>();
            while (current?.ReportsToSeatId is Guid parentId)
            {
                if (!guard.Add(current.SeatId))
                    return false;
                if (parentId == ancestorId)
                    return true;
                current = Find(parentId);
            }

            return false;
        }

        public IReadOnlyList<ApprovedChartSeatDraft> Descendants(Guid seatId)
        {
            var result = new List<ApprovedChartSeatDraft>();
            var stack = new Stack<Guid>();
            stack.Push(seatId);
            var seen = new HashSet<Guid> { seatId };
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                foreach (var child in ChildrenOf(current))
                {
                    if (!seen.Add(child.SeatId))
                        continue;
                    result.Add(child);
                    stack.Push(child.SeatId);
                }
            }

            return result;
        }

        private Guid Add(Guid? parentId, string title, Guid? jobProfileId, string? jobProfileTitle, string? description)
        {
            var seat = new ApprovedChartSeatDraft
            {
                SeatId = Guid.NewGuid(),
                Title = NormalizeTitle(title),
                ReportsToSeatId = parentId,
                JobProfileId = jobProfileId,
                JobProfileTitle = string.IsNullOrWhiteSpace(jobProfileTitle) ? null : jobProfileTitle.Trim(),
                Description = NormalizeDescription(description),
                SortOrder = NextSortOrder(parentId)
            };
            _seats.Add(seat);
            Renumber();
            return seat.SeatId;
        }

        private ApprovedChartSeatDraft Require(Guid seatId)
            => Find(seatId) ?? throw new InvalidOperationException(MissingSeatMessage);

        private int NextSortOrder(Guid? parentId)
        {
            var siblings = _seats.Where(item => item.ReportsToSeatId == parentId).ToList();
            return siblings.Count == 0 ? 0 : siblings.Max(item => item.SortOrder) + 1;
        }

        private void NormalizeParents()
        {
            var ids = _seats.Select(item => item.SeatId).ToHashSet();
            foreach (var seat in _seats)
            {
                if (seat.ReportsToSeatId is Guid parent && (!ids.Contains(parent) || parent == seat.SeatId))
                    seat.ReportsToSeatId = null;
            }
        }

        private void Renumber()
        {
            foreach (var group in _seats.GroupBy(item => item.ReportsToSeatId))
            {
                var order = 0;
                foreach (var seat in Ordered(group))
                    seat.SortOrder = order++;
            }
        }

        private static List<ApprovedChartSeatDraft> Ordered(IEnumerable<ApprovedChartSeatDraft> seats)
            => seats.OrderBy(item => item.SortOrder).ThenBy(item => item.Title, StringComparer.CurrentCulture).ToList();

        private static string NormalizeTitle(string? title)
        {
            var value = title?.Trim() ?? string.Empty;
            if (value.Length == 0)
                throw new InvalidOperationException(MissingTitleMessage);
            if (value.Length > MaxTitleLength)
                throw new InvalidOperationException(TitleTooLongMessage);
            return value;
        }

        private static string? NormalizeDescription(string? description)
        {
            if (string.IsNullOrWhiteSpace(description))
                return null;
            var value = description.Trim();
            if (value.Length > MaxDescriptionLength)
                throw new InvalidOperationException(DescriptionTooLongMessage);
            return value;
        }
    }
}
