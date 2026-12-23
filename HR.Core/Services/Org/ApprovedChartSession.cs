namespace HR.Services.Org
{
    /// <summary>وضعیت ویرایش یک نسخه: درخت، تاریخچه، کثیفی و حالت فقط‌خواندنی.</summary>
    public sealed class ApprovedChartSession
    {
        public ApprovedChartTree Tree { get; } = new();
        public ApprovedChartHistory History { get; } = new();
        public OrgChartDocument? Document { get; private set; }
        public bool ReadOnly { get; private set; }
        public bool IsDirty { get; private set; }
        public Guid? SelectedSeatId { get; set; }

        public bool CanUndo => !ReadOnly && History.CanUndo;
        public bool CanRedo => !ReadOnly && History.CanRedo;

        public void Load(OrgChartDocument document, bool readOnly)
        {
            Document = document ?? throw new ArgumentNullException(nameof(document));
            ReadOnly = readOnly;
            Tree.Load(document.Seats);
            History.Clear();
            IsDirty = false;
            SelectedSeatId = Tree.Roots().FirstOrDefault()?.SeatId;
        }

        public void MarkSaved(OrgChartDocument document)
        {
            Document = document ?? throw new ArgumentNullException(nameof(document));
            Tree.Load(document.Seats);
            History.Clear();
            IsDirty = false;
        }

        public Guid AddRoot(string title, Guid? jobProfileId, string? jobProfileTitle, string? description)
            => Mutate(() => Tree.AddRoot(title, jobProfileId, jobProfileTitle, description));

        public Guid AddChild(Guid parentId, string title, Guid? jobProfileId, string? jobProfileTitle, string? description)
            => Mutate(() => Tree.AddChild(parentId, title, jobProfileId, jobProfileTitle, description));

        public void EditSelected(string title, Guid? jobProfileId, string? jobProfileTitle, string? description)
        {
            if (SelectedSeatId is not Guid seatId)
                throw new InvalidOperationException(ApprovedChartTree.MissingSeatMessage);
            Mutate(() =>
            {
                Tree.Edit(seatId, title, jobProfileId, jobProfileTitle, description);
                return seatId;
            });
        }

        public void Move(Guid seatId, Guid? newParentId)
        {
            Mutate(() =>
            {
                Tree.Move(seatId, newParentId);
                return seatId;
            });
        }

        public void DeleteSelected(ApprovedChartDeleteMode? mode)
        {
            if (SelectedSeatId is not Guid seatId)
                throw new InvalidOperationException(ApprovedChartTree.MissingSeatMessage);
            Mutate(() =>
            {
                Tree.Delete(seatId, mode);
                SelectedSeatId = Tree.Seats.FirstOrDefault()?.SeatId;
                return seatId;
            });
        }

        public bool Undo()
        {
            EnsureEditable();
            var previous = History.Undo(Tree.Seats);
            if (previous == null)
                return false;
            Tree.Replace(previous);
            IsDirty = true;
            if (SelectedSeatId is Guid selected && Tree.Find(selected) == null)
                SelectedSeatId = Tree.Seats.FirstOrDefault()?.SeatId;
            return true;
        }

        public bool Redo()
        {
            EnsureEditable();
            var next = History.Redo(Tree.Seats);
            if (next == null)
                return false;
            Tree.Replace(next);
            IsDirty = true;
            if (SelectedSeatId is Guid selected && Tree.Find(selected) == null)
                SelectedSeatId = Tree.Seats.FirstOrDefault()?.SeatId;
            return true;
        }

        public IReadOnlyList<OrgChartSeat> SnapshotSeats() => Tree.ToContract();

        private T Mutate<T>(Func<T> action)
        {
            EnsureEditable();
            var before = ApprovedChartSeatDraft.CloneAll(Tree.Seats);
            try
            {
                var result = action();
                History.Remember(before);
                IsDirty = true;
                return result;
            }
            catch
            {
                Tree.Replace(before);
                throw;
            }
        }

        private void EnsureEditable()
        {
            if (ReadOnly)
                throw new InvalidOperationException("این نسخه فقط خواندنی است.");
        }
    }
}
