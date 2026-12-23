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
            var rows = string.Join(";", cards.Select(card => string.Join(":",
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
                card.StatusForeground)));
            return (canAdd ? "add" : "no-add") + "|" + rows;
        }

        public static string OrgChartKey(
            OrgChartSnapshot snapshot,
            string viewMode,
            bool vacantOnly,
            string vacancyKey)
        {
            var departments = string.Join(";", snapshot.Departments.Select(item => string.Join(":",
                item.Id, item.Title, item.ParentId, item.ManagerId, item.ManagerName, item.LogoPath)));
            var people = string.Join(";", snapshot.People.Select(item => string.Join(":",
                item.EmployeeId, item.DepartmentId, item.Name, item.Position, item.IsDeleted, item.PhotoPath)));
            var positions = string.Join(";", snapshot.Positions.Select(item => string.Join(":",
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
            return departments + "#" + people + "#" + positions + "|" + viewMode + "|" + vacantOnly + "|" + vacancyKey;
        }

        public static string CareerKey(
            string tab,
            string idpStatusFilter,
            string appealStatusFilter,
            NineBoxGridSnapshot? nineBox,
            IdpListSnapshot? idps,
            AppealsCalibrationSnapshot? appeals)
        {
            var boxes = nineBox == null
                ? ""
                : string.Join(";", nineBox.Boxes.Select(box =>
                    box.BoxNumber + ":" + box.Count + ":" + box.LabelFa + ":" + box.GuidanceFa + ":" +
                    string.Join(",", box.Employees.Select(CardKey))));
            var insufficient = nineBox == null
                ? ""
                : string.Join(";", nineBox.InsufficientData.Select(CardKey));
            var talent = nineBox == null
                ? ""
                : nineBox.CanViewTalent + ":" + nineBox.CanManage + ":" + nineBox.AccessMessage + ":" +
                  nineBox.GovernanceDisclaimerFa + ":" + nineBox.Metrics.PlacedCountLabel + ":" +
                  nineBox.Metrics.InsufficientDataCountLabel + ":" +
                  string.Join(",", nineBox.Cycles.Select(item => item.Id + ":" + item.Label)) + ":" +
                  string.Join(",", nineBox.Departments.Select(item => item.DepartmentId + ":" + item.Label)) + ":" +
                  string.Join(",", nineBox.Employees.Select(item => item.EmployeeId + ":" + item.Name));
            var plans = idps == null
                ? ""
                : idps.CanManage + ":" + idps.CatalogIsEmpty + ":" + idps.Metrics.ActiveIdpCountLabel + ":" +
                  string.Join(";", idps.Plans.Select(plan => string.Join(":",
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
                      string.Join(",", plan.ActionItems.Select(item => item.Description + "/" + item.ActionType + "/" + item.Status)))));
            var appealRows = appeals == null
                ? ""
                : appeals.CanManage + ":" + appeals.CanSubmitAppeal + ":" + appeals.Metrics.OpenAppealCountLabel + ":" +
                  string.Join(";", appeals.Appeals.Select(appeal => string.Join(":",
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
                      appeal.CanResolve))) + "#" +
                  string.Join(";", appeals.History.Select(row => string.Join(":",
                      row.Id, row.KindLabel, row.ScoreChangeLabel, row.Reason, row.ChangedBy, row.ApprovedBy, row.ChangedAtLabel)));
            return tab + "|" + idpStatusFilter + "|" + appealStatusFilter + "|" + talent + "|" + boxes + "|" +
                   insufficient + "|" + plans + "|" + appealRows;
        }

        private static string CardKey(NineBoxEmployeeCard card)
            => string.Join(":",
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
    }
}
