namespace HR.Services.Org
{
    /// <summary>پشتهٔ بازگشت و ازنو برای تصویر کامل درخت.</summary>
    public sealed class ApprovedChartHistory
    {
        private readonly Stack<List<ApprovedChartSeatDraft>> _undo = new();
        private readonly Stack<List<ApprovedChartSeatDraft>> _redo = new();

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
        }

        public void Remember(IEnumerable<ApprovedChartSeatDraft> current)
        {
            _undo.Push(ApprovedChartSeatDraft.CloneAll(current));
            _redo.Clear();
        }

        public List<ApprovedChartSeatDraft>? Undo(IEnumerable<ApprovedChartSeatDraft> current)
        {
            if (_undo.Count == 0)
                return null;
            _redo.Push(ApprovedChartSeatDraft.CloneAll(current));
            return _undo.Pop();
        }

        public List<ApprovedChartSeatDraft>? Redo(IEnumerable<ApprovedChartSeatDraft> current)
        {
            if (_redo.Count == 0)
                return null;
            _undo.Push(ApprovedChartSeatDraft.CloneAll(current));
            return _redo.Pop();
        }
    }
}
