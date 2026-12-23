namespace HR.Services.Compensation
{
    public sealed class CompensationPolicyFormDraft
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string RuleType { get; set; } = string.Empty;
        public string CalculationMode { get; set; } = string.Empty;
        public string ElementTitle { get; set; } = string.Empty;
        public string AmountText { get; set; } = string.Empty;
        public string PercentageText { get; set; } = string.Empty;
        public string MultiplierText { get; set; } = "1";
        public string PriorityText { get; set; } = "100";
        public string? TiersJson { get; set; }
        public string? Formula { get; set; }
        public string? Description { get; set; }
        public bool IsActive { get; set; } = true;
        public int? FilterMinGrade { get; set; }
        public int? FilterMaxGrade { get; set; }
        public string? FilterJobFamily { get; set; }
        public string? FilterPositionTitleContains { get; set; }
    }

    public sealed class CompensationPolicyListItem
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string RuleTypeLabel { get; set; } = string.Empty;
        public string ModeLabel { get; set; } = string.Empty;
        public string AmountLabel { get; set; } = string.Empty;
        public string PriorityLabel { get; set; } = string.Empty;
        public string StatusLabel { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public CompensationPolicyRuleRecord Rule { get; set; } = new();
    }

    public sealed class CompensationEmployeeOption
    {
        public Guid EmployeeId { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    public sealed class CompensationPoliciesSnapshot
    {
        public IReadOnlyList<CompensationPolicyListItem> Rules { get; set; } = Array.Empty<CompensationPolicyListItem>();
        public IReadOnlyList<CompensationAdjustmentLogRecord> Logs { get; set; } = Array.Empty<CompensationAdjustmentLogRecord>();
        public IReadOnlyList<CompensationEmployeeOption> Employees { get; set; } = Array.Empty<CompensationEmployeeOption>();
        public int ActiveRuleCount { get; set; }
        public int EmployeeCount { get; set; }
    }
}
