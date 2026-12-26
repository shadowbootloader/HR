using HR.Services.Assessments;
using HR.Services.Org;

namespace HR.Services.Data
{
    public readonly record struct DepartmentCardValues(
        short Id,
        string Name,
        string Manager,
        int MembersCount,
        int ProjectsCount,
        double Performance,
        double EvaluationProgress,
        double ProjectProgress,
        string Status,
        string LogoPath,
        string IconKind,
        string StatusCircle,
        string StatusBackground,
        string StatusForeground);

    /// <summary>
    /// مقایسهٔ مقدارهای دیده‌شده تا بازگشت به صفحه فقط وقتی رابط را عوض کند که داده عوض شده باشد.
    /// </summary>
    public static class DisplayedPageComparison
    {
        public static string DepartmentsKey(IReadOnlyList<DepartmentCardValues> cards, bool canAdd)
        {
            var rows = cards.Select(card => Join(
                card.Id,
                card.Name,
                card.Manager,
                card.MembersCount,
                card.ProjectsCount,
                card.Performance.ToString("0.###"),
                card.EvaluationProgress.ToString("0.###"),
                card.ProjectProgress.ToString("0.###"),
                card.Status,
                card.LogoPath,
                card.IconKind,
                card.StatusCircle,
                card.StatusBackground,
                card.StatusForeground));
            return Join(canAdd, JoinRows(rows));
        }

        public static string OrgChartKey(
            OrgChartSnapshot snapshot,
            string viewMode,
            bool vacantOnly,
            string vacancyKey)
        {
            var departments = JoinRows(snapshot.Departments.Select(item => Join(
                item.Id, item.Title, item.ParentId, item.ManagerId, item.ManagerName, item.LogoPath)));
            var people = JoinRows(snapshot.People.Select(item => Join(
                item.EmployeeId, item.DepartmentId, item.Name, item.Position, item.IsDeleted, item.PhotoPath)));
            var positions = JoinRows(snapshot.Positions.Select(item => Join(
                item.Id,
                item.DepartmentId,
                item.Title,
                item.JobProfileTitle,
                item.ReportsToPositionId,
                item.OccupantEmployeeId,
                item.OccupantName,
                item.OccupantPhotoPath,
                item.SortOrder,
                item.IsVacant)));
            return Join(departments, people, positions, viewMode, vacantOnly, vacancyKey);
        }

        public static string CareerKey(
            string tab,
            string idpStatusFilter,
            string appealStatusFilter,
            NineBoxGridSnapshot? nineBox,
            IdpListSnapshot? idps,
            AppealsCalibrationSnapshot? appeals)
        {
            return Join(
                tab,
                idpStatusFilter,
                appealStatusFilter,
                NineBoxKey(nineBox),
                IdpKey(idps),
                AppealKey(appeals));
        }

        public static string NineBoxKey(NineBoxGridSnapshot? nineBox)
        {
            if (nineBox == null)
                return "";
            var boxes = JoinRows(nineBox.Boxes.Select(box => Join(
                box.BoxNumber, box.Count, box.LabelFa, box.GuidanceFa, JoinRows(box.Employees.Select(CardKey)))));
            var insufficient = JoinRows(nineBox.InsufficientData.Select(CardKey));
            var talent = Join(
                nineBox.CanViewTalent,
                nineBox.CanManage,
                nineBox.AccessMessage,
                nineBox.GovernanceDisclaimerFa,
                nineBox.Metrics.PlacedCountLabel,
                nineBox.Metrics.InsufficientDataCountLabel,
                JoinRows(nineBox.Cycles.Select(item => Join(item.Id, item.Label))),
                JoinRows(nineBox.Departments.Select(item => Join(item.DepartmentId, item.Label))),
                JoinRows(nineBox.Employees.Select(item => Join(item.EmployeeId, item.Name))));
            return Join(talent, boxes, insufficient);
        }

        public static string IdpKey(IdpListSnapshot? idps)
        {
            if (idps == null)
                return "";
            return Join(
                idps.CanManage,
                idps.CatalogIsEmpty,
                idps.Metrics.ActiveIdpCountLabel,
                JoinRows(idps.Plans.Select(plan => Join(
                    plan.Id,
                    plan.EmployeeName,
                    plan.CycleLabel,
                    plan.TargetRoleTitle,
                    plan.CareerTrackLabel,
                    plan.ReadinessLabel,
                    plan.Status,
                    plan.StatusLabel,
                    plan.ActionSummary,
                    plan.CanManage,
                    plan.ReadinessBasisLabel,
                    plan.UncountedAttemptsNotice,
                    plan.SelfManagerDifferenceWarning,
                    JoinRows(plan.ActionItems.Select(item => Join(item.Description, item.ActionType, item.Status)))))));
        }

        public static string AppealKey(AppealsCalibrationSnapshot? appeals)
        {
            if (appeals == null)
                return "";
            return Join(
                appeals.CanManage,
                appeals.CanSubmitAppeal,
                appeals.Metrics.OpenAppealCountLabel,
                JoinRows(appeals.Appeals.Select(appeal => Join(
                    appeal.Id,
                    appeal.EmployeeName,
                    appeal.ScoreLabel,
                    appeal.ReasonPreview,
                    appeal.Status,
                    appeal.StatusLabel,
                    appeal.SubmittedLabel,
                    appeal.ReviewerLabel,
                    appeal.ScorerStatusLabel,
                    appeal.ReviewBlockedReason,
                    appeal.SelfReviewHint,
                    appeal.CanManage,
                    appeal.CanAssignReviewer,
                    appeal.CanResolve))),
                JoinRows(appeals.History.Select(row => Join(
                    row.Id, row.KindLabel, row.ScoreChangeLabel, row.Reason, row.ChangedBy, row.ApprovedBy, row.ChangedAtLabel))),
                JoinRows(appeals.Attempts.Select(attempt => Join(
                    attempt.AttemptId,
                    attempt.EmployeeId,
                    attempt.Label,
                    attempt.AppealLastAllowedDay,
                    attempt.AppealWindowPassed,
                    attempt.AppealWindowLabel))));
        }

        private static string CardKey(NineBoxEmployeeCard card)
            => Join(
                card.EmployeeId,
                card.EmployeeName,
                card.DepartmentLabel,
                card.BoxNumber,
                card.PerformanceLabel,
                card.PotentialLabel,
                card.RetentionRiskLabel,
                card.RetentionForeground,
                card.RetentionBackground,
                card.RetentionBorder,
                card.BasisLabel,
                card.UncountedAttemptsNotice,
                card.SelfManagerDifferenceWarning,
                card.InsufficientReason);

        private static string Join(params object?[] values)
            => string.Concat(values.Select(Token));

        private static string JoinRows(IEnumerable<string> rows)
            => string.Concat(rows.Select(Token));

        private static string Token(object? value)
        {
            var text = value?.ToString() ?? "";
            return text.Length.ToString() + ":" + text;
        }
    }
}
