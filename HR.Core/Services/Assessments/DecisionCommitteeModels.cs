namespace HR.Services.Assessments
{
    public sealed class DecisionCaseDraft
    {
        public Guid CommitteeId { get; set; }
        public Guid EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public Guid? AggregateId { get; set; }
        public string CaseType { get; set; } = string.Empty;
    }

    public sealed class DecisionVoteDraft
    {
        public Guid MemberEmployeeId { get; set; }
        public string Vote { get; set; } = string.Empty;
        public string? Reason { get; set; }
    }

    public sealed class DecisionCommitteeDraft
    {
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int Quorum { get; set; }
        public int MinApproveVotes { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public sealed class DecisionCommitteeMemberDraft
    {
        public Guid CommitteeId { get; set; }
        public Guid EmployeeId { get; set; }
        public string Role { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    public sealed class DecisionCommitteeRecord
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int Quorum { get; set; }
        public int MinApproveVotes { get; set; }
        public bool IsActive { get; set; }
        public IReadOnlyList<DecisionCommitteeMemberRecord> Members { get; set; } =
            Array.Empty<DecisionCommitteeMemberRecord>();
    }

    public sealed class DecisionCommitteeMemberRecord
    {
        public Guid Id { get; set; }
        public Guid CommitteeId { get; set; }
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public string DisplayLabel => EmployeeName + " · " + Role + (IsActive ? string.Empty : " · غیرفعال");
    }

    public sealed class DecisionCaseRecord
    {
        public Guid Id { get; set; }
        public Guid CommitteeId { get; set; }
        public string CommitteeTitle { get; set; } = string.Empty;
        public Guid EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public Guid? EvaluationCycleId { get; set; }
        public Guid? AggregateId { get; set; }
        public string CaseType { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime OpenedAt { get; set; }
        public string? OpenedBy { get; set; }
        public DateTime? ClosedAt { get; set; }
        public int Quorum { get; set; }
        public int MinApproveVotes { get; set; }
        public int EligibleVoteCount { get; set; }
        public int ApproveVoteCount { get; set; }
        public bool OutcomeOnly { get; set; }
        public IReadOnlyList<DecisionCaseConflictRecord> Conflicts { get; set; } =
            Array.Empty<DecisionCaseConflictRecord>();
        public IReadOnlyList<DecisionCaseVoteRecord> Votes { get; set; } =
            Array.Empty<DecisionCaseVoteRecord>();
        public IReadOnlyList<DecisionCaseMinutesRecord> Minutes { get; set; } =
            Array.Empty<DecisionCaseMinutesRecord>();
        public string DisplayLabel => EmployeeName + " · " + CaseType + " · " + Status;
    }

    public sealed class DecisionCaseConflictRecord
    {
        public Guid Id { get; set; }
        public Guid CaseId { get; set; }
        public Guid MemberEmployeeId { get; set; }
        public string MemberName { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public DateTime DeclaredAt { get; set; }
    }

    public sealed class DecisionCaseVoteRecord
    {
        public Guid Id { get; set; }
        public Guid CaseId { get; set; }
        public Guid MemberEmployeeId { get; set; }
        public string MemberName { get; set; } = string.Empty;
        public string Vote { get; set; } = string.Empty;
        public string? Reason { get; set; }
        public DateTime VotedAt { get; set; }
    }

    public sealed class DecisionCaseMinutesRecord
    {
        public Guid Id { get; set; }
        public Guid CaseId { get; set; }
        public string Body { get; set; } = string.Empty;
        public DateTime RecordedAt { get; set; }
        public string? RecordedBy { get; set; }
    }

    public sealed class DecisionCommitteeEmployeeOption
    {
        public Guid EmployeeId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
    }

    public sealed class DecisionCommitteeCycleOption
    {
        public Guid CycleId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string DisplayLabel => Title + " · " + Status;
    }
}
