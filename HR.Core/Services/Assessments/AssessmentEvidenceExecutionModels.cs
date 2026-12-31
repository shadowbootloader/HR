using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public sealed class ExecutionListFilter
    {
        public Guid? EvaluationCycleId { get; set; }
        public bool AllCycles { get; set; }
        public Guid? EmployeeId { get; set; }
        public string? Status { get; set; }
        public string? SearchText { get; set; }
    }

    public sealed class EvidenceBarrierFilter
    {
        public Guid? EmployeeId { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string? VerificationStatus { get; set; }
        public bool IncludeResolvedBarriers { get; set; } = true;
        public string? SearchText { get; set; }
    }

    public sealed class ExecutionAssignmentDraft
    {
        public Guid EmployeeId { get; set; }
        public string AssessmentCode { get; set; } = string.Empty;
        public DateTime? DueDate { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public int? ProjectId { get; set; }
        public Guid? EvaluatorEmployeeId { get; set; }
        public string EvaluationType { get; set; } = EvaluationTypes.Self;
        public DateTime? ExpiresAt { get; set; }
    }

    public sealed class EvidenceFormDraft
    {
        public Guid EmployeeId { get; set; }
        public string EvidenceType { get; set; } = EvidenceTypes.BehavioralExample;
        public string Title { get; set; } = string.Empty;
        public Guid? AttemptId { get; set; }
        public int? ProjectId { get; set; }
        public Guid? CompetencyId { get; set; }
        public string? Description { get; set; }
        public string? ReferencePathOrUrl { get; set; }
        public DateTime? ValidUntil { get; set; }
        public Guid? EvaluationCycleId { get; set; }
        public string? CriterionCode { get; set; }
    }

    public sealed class BarrierFactorFormDraft
    {
        public Guid EmployeeId { get; set; }
        public string Category { get; set; } = BarrierFactorCategories.External;
        public int Severity { get; set; } = 3;
        public string Description { get; set; } = string.Empty;
        public Guid? EvaluationCycleId { get; set; }
        public Guid? AttemptId { get; set; }
        public string? ImpactNote { get; set; }
    }

    public sealed class DocumentLinkFormDraft
    {
        public Guid EmployeeId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string ReferencePathOrUrl { get; set; } = string.Empty;
        public string? Description { get; set; }
        public Guid? AttemptId { get; set; }
        public int? ProjectId { get; set; }
        public Guid? CompetencyId { get; set; }
        public bool SyncEmployeeFile { get; set; }
        public byte? FileTypeId { get; set; }
    }

    public sealed class EmployeeLookupOption
    {
        public Guid Id { get; init; }
        public string FullName { get; init; } = string.Empty;
        public string NationalCode { get; init; } = string.Empty;
        public string DisplayLabel => string.IsNullOrWhiteSpace(NationalCode)
            ? FullName
            : $"{FullName} ({NationalCode})";
    }

    public sealed class CycleLookupOption
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string Status { get; init; } = EvaluationCycleStatuses.Planned;
        public string DisplayLabel => $"{Title} ({Code}) — {EvidenceExecutionUiLabels.CycleStatus(Status)}";
    }

    public sealed class AssessmentLookupOption
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string DisplayLabel => $"{Title} ({Code})";
    }

    public sealed class ProjectLookupOption
    {
        public int Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string DisplayLabel => $"{Title} ({Code})";
    }

    public sealed class CompetencyLookupOption
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string DisplayLabel => $"{Title} ({Code})";
    }

    public sealed class AttemptLookupOption
    {
        public Guid Id { get; init; }
        public Guid EmployeeId { get; init; }
        public string Label { get; init; } = string.Empty;
    }

    public sealed class ExecutionWorkspaceMetrics
    {
        public int Total { get; init; }
        public int Assigned { get; init; }
        public int InProgress { get; init; }
        public int Submitted { get; init; }
        public int Overdue { get; init; }
        public int ExpiredOrCancelled { get; init; }

        public string TotalText => EvidenceExecutionUiLabels.ToPersianDigits(Total);
        public string OpenText => EvidenceExecutionUiLabels.ToPersianDigits(Assigned + InProgress);
        public string SubmittedText => EvidenceExecutionUiLabels.ToPersianDigits(Submitted);
        public string OverdueText => EvidenceExecutionUiLabels.ToPersianDigits(Overdue);
    }

    public sealed class EvidenceBarrierMetrics
    {
        public int TotalEvidence { get; init; }
        public int PendingEvidence { get; init; }
        public int VerifiedEvidence { get; init; }
        public int RejectedEvidence { get; init; }
        public int ExpiredEvidence { get; init; }
        public int ActiveExternalBarriers { get; init; }
        public int ActiveIndividualBarriers { get; init; }
        public int ResolvedBarriers { get; init; }
        public int TotalDocumentLinks { get; init; }

        public string TotalEvidenceText => EvidenceExecutionUiLabels.ToPersianDigits(TotalEvidence);
        public string VerifiedEvidenceText => EvidenceExecutionUiLabels.ToPersianDigits(VerifiedEvidence);
        public string ActiveExternalBarriersText => EvidenceExecutionUiLabels.ToPersianDigits(ActiveExternalBarriers);
        public string TotalDocumentLinksText => EvidenceExecutionUiLabels.ToPersianDigits(TotalDocumentLinks);
    }

    public sealed class ExecutionAssignmentRow
    {
        public Guid AssignmentId { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string AssessmentCode { get; init; } = string.Empty;
        public string AssessmentTitle { get; init; } = string.Empty;
        public string CycleTitle { get; init; } = EvidenceExecutionUiLabels.NoCycleLabel;
        public string ProjectTitle { get; init; } = EvidenceExecutionUiLabels.NoProjectLabel;
        public string EvaluationType { get; init; } = EvaluationTypes.Self;
        public string EvaluationTypeLabel { get; init; } = string.Empty;
        public string Status { get; init; } = AssignmentStatuses.Assigned;
        public string StatusLabel { get; init; } = string.Empty;
        public string StatusForeground { get; init; } = "#67E8F9";
        public string StatusBackground { get; init; } = "#152033";
        public DateTime DueDate { get; init; }
        public string DueDateText { get; init; } = string.Empty;
        public string ExpiresAtText { get; init; } = string.Empty;
        public bool IsOverdue { get; init; }
        public bool CanMarkInProgress { get; init; }
        public bool CanMarkAssigned { get; init; }
        public bool CanCancel { get; init; }
        public bool WriteActionsEnabled { get; set; } = true;
    }

    public sealed class EvidenceRowItem
    {
        public int Id { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string EvidenceType { get; init; } = EvidenceTypes.BehavioralExample;
        public string EvidenceTypeLabel { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string DescriptionPreview { get; init; } = string.Empty;
        public string? ReferencePathOrUrl { get; init; }
        public bool HasReference => !string.IsNullOrWhiteSpace(ReferencePathOrUrl);
        public string VerificationStatus { get; init; } = EvidenceVerificationStatuses.Pending;
        public string StatusLabel { get; init; } = string.Empty;
        public string StatusForeground { get; init; } = "#FBBF24";
        public string StatusBackground { get; init; } = "#2A2010";
        public string RecordedAtText { get; init; } = string.Empty;
        public string RecordedBy { get; init; } = string.Empty;
        public string VerifiedBy { get; init; } = string.Empty;
        public string? CriterionCode { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public string CycleTitle { get; init; } = "بدون چرخه";
        public string CriterionLabel => string.IsNullOrWhiteSpace(CriterionCode) ? "بدون کد معیار" : CriterionCode!;
        public bool CanLinkCriterion { get; init; }
        public bool CanVerify { get; init; }
        public bool CanReject { get; init; }
        public bool ReviewActionsEnabled { get; set; } = true;
        public string ReviewBlockedReason { get; init; } = string.Empty;
        public string SelfReviewHint { get; init; } = string.Empty;
        public bool HasReviewBlockedReason => !string.IsNullOrWhiteSpace(ReviewBlockedReason);
        public bool HasSelfReviewHint => !string.IsNullOrWhiteSpace(SelfReviewHint);
        public bool HistoryOpen { get; set; }
        public int HistoryLoadVersion { get; set; }
        public string HistoryToggleLabel => HistoryOpen ? "بستن تاریخچه" : "تاریخچه بررسی";
        public string HistoryMessage { get; set; } = string.Empty;
        public bool HasHistoryMessage => !string.IsNullOrWhiteSpace(HistoryMessage);
        public IReadOnlyList<AssessmentEvidenceHistoryEvent> HistoryEvents { get; set; }
            = Array.Empty<AssessmentEvidenceHistoryEvent>();
        public bool HasHistoryEvents => HistoryEvents.Count > 0;
    }

    public sealed class CriterionEvidenceLine
    {
        public int EvidenceId { get; init; }
        public string Title { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public string StatusForeground { get; init; } = "#FBBF24";
        public string StatusBackground { get; init; } = "#2A2010";
        public string? CriterionCode { get; init; }
        public string CycleTitle { get; init; } = "بدون چرخه";
        public string CriterionMeta =>
            (string.IsNullOrWhiteSpace(CriterionCode) ? "بدون کد معیار" : CriterionCode) + "  |  چرخه: " + CycleTitle;
    }

    public sealed class CriterionEvidenceGroupRow
    {
        public Guid? CompetencyId { get; init; }
        public string CriterionTitle { get; init; } = string.Empty;
        public string? CriterionCode { get; init; }
        public string? CycleTitle { get; init; }
        public string CriterionMeta
        {
            get
            {
                var code = string.IsNullOrWhiteSpace(CriterionCode) ? "بدون کد معیار" : CriterionCode;
                var cycle = string.IsNullOrWhiteSpace(CycleTitle) ? "بدون چرخه" : CycleTitle;
                return "کد معیار: " + code + "  |  چرخه: " + cycle;
            }
        }
        public IReadOnlyList<CriterionEvidenceLine> Evidence { get; init; } = Array.Empty<CriterionEvidenceLine>();
        public bool HasEvidence => Evidence.Count > 0;
        public string EmptyLabel => HasEvidence ? string.Empty : "مدرکی برای این معیار ثبت نشده است.";
    }

    public sealed class BarrierFactorRowItem
    {
        public int Id { get; init; }
        public Guid EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string Category { get; init; } = BarrierFactorCategories.External;
        public string CategoryLabel { get; init; } = string.Empty;
        public bool IsExternalSystemic { get; init; }
        public string ScopeBadgeLabel { get; init; } = string.Empty;
        public int Severity { get; init; }
        public string SeverityText { get; init; } = string.Empty;
        public string SeverityForeground { get; init; } = "#FBBF24";
        public string SeverityBackground { get; init; } = "#2A2010";
        public string Description { get; init; } = string.Empty;
        public string ImpactNote { get; init; } = string.Empty;
        public string RecordedAtText { get; init; } = string.Empty;
        public bool IsResolved { get; init; }
        public string StatusLabel { get; init; } = string.Empty;
        public string StatusForeground { get; init; } = "#F87171";
        public string StatusBackground { get; init; } = "#2B1419";
        public bool CanResolve { get; init; }
        public bool WriteActionsEnabled { get; set; } = true;
    }

    public sealed class DocumentLinkRowItem
    {
        public string SourceKind { get; init; } = "EvidenceReference";
        public string SourceKindLabel { get; init; } = string.Empty;
        public Guid? DocumentId { get; init; }
        public int? EvidenceId { get; init; }
        public Guid? EmployeeId { get; init; }
        public string EmployeeName { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string ReferencePathOrUrl { get; init; } = string.Empty;
        public string DocumentTypeLabel { get; init; } = string.Empty;
        public string SizeText { get; init; } = "—";
        public string CreatedAtText { get; init; } = string.Empty;
        public string VerificationStatusLabel { get; init; } = string.Empty;
        public bool CanRemove { get; init; }
        public bool WriteActionsEnabled { get; set; } = true;
    }

    public sealed class AssessmentEvidenceExecutionSnapshot
    {
        public bool CanManage { get; init; }
        public bool CanAttachOwnEvidence { get; init; }
        public Guid? ActiveCycleId { get; init; }
        public Guid? SelectedCycleId { get; init; }
        public Guid? SelectedEmployeeId { get; init; }
        public IReadOnlyList<CycleLookupOption> Cycles { get; init; } = Array.Empty<CycleLookupOption>();
        public IReadOnlyList<EmployeeLookupOption> Employees { get; init; } = Array.Empty<EmployeeLookupOption>();
        public IReadOnlyList<AssessmentLookupOption> Assessments { get; init; } = Array.Empty<AssessmentLookupOption>();
        public IReadOnlyList<ProjectLookupOption> Projects { get; init; } = Array.Empty<ProjectLookupOption>();
        public IReadOnlyList<CompetencyLookupOption> Competencies { get; init; } = Array.Empty<CompetencyLookupOption>();
        public IReadOnlyList<AttemptLookupOption> Attempts { get; init; } = Array.Empty<AttemptLookupOption>();
        public ExecutionWorkspaceMetrics ExecutionMetrics { get; init; } = new();
        public IReadOnlyList<ExecutionAssignmentRow> Assignments { get; init; } = Array.Empty<ExecutionAssignmentRow>();
        public EvidenceBarrierMetrics EvidenceMetrics { get; init; } = new();
        public IReadOnlyList<EvidenceRowItem> EvidenceItems { get; init; } = Array.Empty<EvidenceRowItem>();
        public IReadOnlyList<CriterionEvidenceGroupRow> CriterionEvidenceGroups { get; init; } = Array.Empty<CriterionEvidenceGroupRow>();
        public IReadOnlyList<BarrierFactorRowItem> BarrierFactors { get; init; } = Array.Empty<BarrierFactorRowItem>();
        public ExternalBarrierSummary? BarrierSummary { get; init; }
        public IReadOnlyList<DocumentLinkRowItem> DocumentLinks { get; init; } = Array.Empty<DocumentLinkRowItem>();
    }

    public static class EvidenceExecutionUiLabels
    {
        public const string AllFilter = "همه";
        public const string NoCycleLabel = "بدون چرخه";
        public const string NoProjectLabel = "عمومی";
        public const string EmptyDescription = "بدون توضیح ثبت‌شده";

        public static string CycleStatus(string? status)
            => status switch
            {
                EvaluationCycleStatuses.Active => "فعال",
                EvaluationCycleStatuses.Closed => "بسته",
                _ => "برنامه‌ریزی‌شده"
            };

        public static string AssignmentStatus(string? status)
            => AssignmentStatuses.Normalize(status) switch
            {
                AssignmentStatuses.Assigned => "اختصاص‌یافته",
                AssignmentStatuses.InProgress => "در حال انجام",
                AssignmentStatuses.Submitted => "تکمیل‌شده",
                AssignmentStatuses.Expired => "منقضی‌شده",
                AssignmentStatuses.Cancelled => "لغوشده",
                _ => "اختصاص‌یافته"
            };

        public static (string Foreground, string Background) AssignmentStatusColors(string? status, bool isOverdue)
        {
            if (isOverdue)
                return ("#F87171", "#2B1419");

            return AssignmentStatuses.Normalize(status) switch
            {
                AssignmentStatuses.Submitted => ("#34D399", "#0D2B22"),
                AssignmentStatuses.InProgress => ("#60A5FA", "#13233D"),
                AssignmentStatuses.Expired => ("#F87171", "#2B1419"),
                AssignmentStatuses.Cancelled => ("#94A3B8", "#1E293B"),
                _ => ("#FBBF24", "#2A2010")
            };
        }

        public static string EvaluationType(string? value)
            => EvaluationTypes.Normalize(value) switch
            {
                EvaluationTypes.Self => "خودارزیابی",
                EvaluationTypes.Manager => "ارزیابی مدیر",
                EvaluationTypes.Peer => "ارزیابی همتا",
                EvaluationTypes.ThreeSixty => "۳۶۰ درجه",
                EvaluationTypes.TechnicalExam => "آزمون تخصصی",
                _ => "خودارزیابی"
            };

        public static string EvidenceType(string? value)
            => value switch
            {
                EvidenceTypes.WorkSample => "نمونه کار",
                EvidenceTypes.ProjectDeliverable => "تحویل پروژه",
                EvidenceTypes.MeetingMinutes => "صورتجلسه",
                EvidenceTypes.Document => "سند و مستند",
                EvidenceTypes.Approval => "تأییدیه رسمی",
                EvidenceTypes.BehavioralExample => "شاهد رفتاری",
                _ => value ?? "مدرک"
            };

        public static string VerificationStatus(string? status)
            => status switch
            {
                EvidenceVerificationStatuses.Verified => "تأییدشده",
                EvidenceVerificationStatuses.Rejected => "ردشده",
                EvidenceVerificationStatuses.Expired => "منقضی",
                _ => "در انتظار بررسی"
            };

        public static (string Foreground, string Background) VerificationStatusColors(string? status)
            => status switch
            {
                EvidenceVerificationStatuses.Verified => ("#34D399", "#0D2B22"),
                EvidenceVerificationStatuses.Rejected => ("#F87171", "#2B1419"),
                EvidenceVerificationStatuses.Expired => ("#94A3B8", "#1E293B"),
                _ => ("#FBBF24", "#2A2010")
            };

        public static string BarrierCategory(string? category)
            => category switch
            {
                BarrierFactorCategories.Individual => "فردی",
                BarrierFactorCategories.Managerial => "مدیریتی",
                BarrierFactorCategories.Process => "فرآیندی",
                BarrierFactorCategories.Resource => "منابع و ابزار",
                BarrierFactorCategories.External => "محیطی / بیرونی",
                _ => category ?? "نامشخص"
            };

        public static (string Foreground, string Background) SeverityColors(int severity)
            => severity switch
            {
                >= 4 => ("#F87171", "#2B1419"),
                3 => ("#FBBF24", "#2A2010"),
                _ => ("#67E8F9", "#152033")
            };

        public static string FormatDate(DateTime? value)
            => value == null ? "—" : ToPersianDigits(value.Value.ToString("yyyy/MM/dd"));

        public static string FormatDateTime(DateTime? value)
            => value == null ? "—" : ToPersianDigits(value.Value.ToLocalTime().ToString("yyyy/MM/dd HH:mm"));

        public static string FormatSize(long bytes)
        {
            if (bytes <= 0)
                return "—";
            if (bytes < 1024)
                return $"{ToPersianDigits((int)bytes)} بایت";
            var kb = (int)Math.Max(1, Math.Round(bytes / 1024.0));
            return $"{ToPersianDigits(kb)} کیلوبایت";
        }

        public static string Preview(string? text, int maxLength = 95)
        {
            if (string.IsNullOrWhiteSpace(text))
                return EmptyDescription;
            var trimmed = text.Trim();
            return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength] + "…";
        }

        public static string ToPersianDigits(int value)
            => ToPersianDigits(value.ToString());

        public static string ToPersianDigits(string input)
        {
            const string fa = "۰۱۲۳۴۵۶۷۸۹";
            var chars = input.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '0' and <= '9')
                    chars[i] = fa[chars[i] - '0'];
            }

            return new string(chars);
        }
    }
}
