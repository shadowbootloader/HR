using System.Globalization;
using System.Text;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// منطق صفحه گزارش‌ها و تحلیل سرمایه انسانی: فیلتر چرخه و دپارتمان، KPI، شکاف، پوشش، توزیع و خروجی.
    /// هر عملیات زمینه را از <see cref="IDbContextFactory{TContext}"/> می‌سازد.
    /// </summary>
    public sealed class ReportsAnalyticsWorkspaceService
    {
        public const double DefaultTargetScore = 70;
        public const string CompletedStatus = "Completed";
        public const string ExportDeniedMessage = "برای خروجی گرفتن از گزارش‌ها مجوز خروجی گزارش‌ها لازم است.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public ReportsAnalyticsWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanViewNineBox => PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite)
            || PermissionRuntime.Has(PermissionKeys.ReportsExport);

        public async Task<ReportsAnalyticsSnapshot> LoadSnapshotAsync(ReportsAnalyticsFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new ReportsAnalyticsFilter();

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var scope = await ResolveScopeAsync(db);
            var cycles = await LoadCycleOptionsAsync();
            var departments = await LoadDepartmentOptionsAsync(scope);

            var selectedCycleId = NormalizeCycle(filter.EvaluationCycleId, cycles);
            var selectedDepartmentId = NormalizeDepartment(filter.DepartmentId, departments, scope);

            var employees = await LoadScopedEmployeesAsync(db, scope, selectedDepartmentId);
            var employeeIds = employees.Select(item => item.EmployeeId).ToList();

            var analytics = new AssessmentAnalyticsService(_factory);
            var departmentSummaries = await analytics.GetDepartmentAssessmentSummaryAsync(selectedDepartmentId);
            departmentSummaries = departmentSummaries
                .Where(item => scope.AllowsDepartment(item.DepartmentId))
                .ToList();

            var projects = new ProjectService(_factory);
            var projectSummaries = await projects.GetDepartmentProjectSummaryAsync(selectedDepartmentId);
            projectSummaries = projectSummaries
                .Where(item => item.DepartmentId == null || scope.AllowsDepartment(item.DepartmentId.Value))
                .ToList();

            var attempts = await LoadCompletedAttemptsAsync(db, employeeIds, selectedCycleId);
            var competencyLoad = await LoadCompetencyScoresAsync(db, analytics, employees, attempts, selectedCycleId);
            var competencyScores = competencyLoad.Rows;
            var competencyScoresLimited = competencyLoad.EmployeesLeftOut;
            var managerScoreCompare = await LoadManagerScoreDifferenceAsync(
                db,
                employees,
                attempts,
                selectedCycleId,
                selectedDepartmentId,
                competencyScoresLimited);
            var targetLoad = await LoadCompetencyTargetsForReportAsync(db, employeeIds, selectedCycleId);
            var gaps = BuildGaps(employees, competencyScores, targetLoad, selectedDepartmentId);
            var readableIds = ReadableNoticeIds(employeeIds, competencyScoresLimited);
            var snapshotNotice = BuildGapSnapshotNotice(targetLoad, competencyScores, readableIds, gaps);
            var criticalLoad = BuildCriticalGapFigure(gaps, competencyScores, targetLoad, competencyScoresLimited);
            var coverage = BuildCoverage(
                employees,
                attempts,
                competencyScores,
                departmentSummaries,
                projectSummaries,
                selectedDepartmentId,
                competencyScoresLimited);
            var distribution = BuildDistribution(attempts);
            var nineBox = await LoadNineBoxAsync(scope, selectedDepartmentId);

            var headcount = employees.Count;
            var evaluated = employees.Count(employee => attempts.Any(attempt => attempt.EmployeeId == employee.EmployeeId));
            var completion = headcount == 0 ? 0 : Math.Round(evaluated * 100.0 / headcount, 2);
            var averageScore = competencyScoresLimited
                ? AverageAttemptScore(attempts)
                : competencyScores.Count > 0
                    ? Math.Round(competencyScores.Average(item => item.Score), 2)
                    : AverageAttemptScore(attempts);
            int? criticalGaps = criticalLoad.Count;
            int? highPotential = nineBox.Available
                ? nineBox.Cells.Where(item => item.BoxNumber is 7 or 8 or 9).Sum(item => item.Count)
                : competencyScoresLimited
                    ? null
                    : competencyScores
                        .GroupBy(item => item.EmployeeId)
                        .Count(group => group.Average(item => item.Score) >= 80);
            var activeProjects = projectSummaries.Sum(item => item.Active);
            var competencyAccessNotice = competencyScoresLimited
                ? ReportsAnalyticsUiLabels.CompetencyAccessNotice
                : string.Empty;

            var selectedCycleLabel = cycles.FirstOrDefault(item => item.Id == selectedCycleId)?.Label
                ?? ReportsAnalyticsUiLabels.AllFilter;
            var selectedDepartmentLabel = departments.FirstOrDefault(item => item.Id == selectedDepartmentId)?.Label
                ?? ReportsAnalyticsUiLabels.AllFilter;

            var snapshot = new ReportsAnalyticsSnapshot
            {
                CanViewOrganization = scope.CanViewOrganization,
                CanViewNineBox = nineBox.Available,
                CanExport = PermissionRuntime.Has(PermissionKeys.ReportsExport),
                ViewKind = scope.ViewKind,
                RoleBadge = scope.RoleBadge,
                ScopeHint = scope.ScopeHint,
                SelectedCycleId = selectedCycleId,
                SelectedDepartmentId = selectedDepartmentId,
                SelectedCycleLabel = selectedCycleLabel,
                SelectedDepartmentLabel = selectedDepartmentLabel,
                Cycles = cycles,
                Departments = departments,
                Kpis = BuildKpis(evaluated, headcount, completion, averageScore, criticalGaps, highPotential, activeProjects, nineBox.Available, criticalLoad.Hint),
                Gaps = gaps,
                Coverage = coverage,
                Distribution = distribution,
                NineBox = nineBox.Cells,
                NineBoxHint = nineBox.Hint,
                Headcount = headcount,
                EvaluatedCount = evaluated,
                CompletionRate = completion,
                AverageCompetencyScore = averageScore,
                CriticalGapCount = criticalGaps,
                HighPotentialCount = highPotential,
                ActiveProjectCount = activeProjects,
                CompetencyAccessNotice = competencyAccessNotice,
                GapSnapshotNotice = snapshotNotice.Combined,
                GapSnapshotNoProfileNotice = snapshotNotice.NoProfile,
                GapSnapshotLateJoinerNotice = snapshotNotice.LateJoiner,
                GapSnapshotMixedNotice = snapshotNotice.Mixed,
                CriticalGapHint = criticalLoad.Hint,
                ManagerScoreCompareNotice = managerScoreCompare.CompareNotice,
                ManagerScoreWarnings = managerScoreCompare.Warnings,
                ManagerScoreInsufficientNotice = managerScoreCompare.InsufficientNotice,
                ManagerScoreNeutralNotice = managerScoreCompare.NeutralNotice,
                IsEmpty = headcount == 0 && attempts.Count == 0 && gaps.Count == 0,
                EmptyTitle = headcount == 0
                    ? "در محدوده دسترسی شما کارمندی برای تحلیل وجود ندارد."
                    : "برای این فیلتر هنوز نتیجه ارزیابی ثبت نشده است.",
                EmptyHint = "چرخه ارزیابی یا دپارتمان را تغییر دهید، یا پس از ثبت نتایج دوباره تازه‌سازی کنید."
            };

            return CloneWithSummary(snapshot, ComposeTextSummary(snapshot));
        }

        public string BuildCsv(ReportsAnalyticsSnapshot snapshot)
        {
            RequireExportPermission();
            ArgumentNullException.ThrowIfNull(snapshot);
            var builder = new StringBuilder();
            builder.Append('\uFEFF');
            builder.AppendLine("بخش,عنوان,مقدار,توضیح");
            builder.AppendLine(Csv("نما", snapshot.ViewKind, snapshot.RoleBadge, snapshot.ScopeHint));
            builder.AppendLine(Csv("فیلتر", "چرخه ارزیابی", snapshot.SelectedCycleLabel, snapshot.SelectedDepartmentLabel));
            foreach (var kpi in snapshot.Kpis)
                builder.AppendLine(Csv("شاخص", kpi.Title, kpi.ValueLabel, kpi.Hint));

            if (!string.IsNullOrWhiteSpace(snapshot.CompetencyAccessNotice))
                builder.AppendLine(Csv("شکاف", "دسترسی", snapshot.CompetencyAccessNotice, string.Empty));
            if (!string.IsNullOrWhiteSpace(snapshot.GapSnapshotNoProfileNotice))
                builder.AppendLine(Csv("شکاف", "اسنپ‌شات", snapshot.GapSnapshotNoProfileNotice, string.Empty));
            if (!string.IsNullOrWhiteSpace(snapshot.GapSnapshotLateJoinerNotice))
                builder.AppendLine(Csv("شکاف", "اسنپ‌شات", snapshot.GapSnapshotLateJoinerNotice, string.Empty));
            if (!string.IsNullOrWhiteSpace(snapshot.GapSnapshotMixedNotice))
                builder.AppendLine(Csv("شکاف", "اسنپ‌شات", snapshot.GapSnapshotMixedNotice, string.Empty));

            builder.AppendLine("شکاف,شایستگی,دپارتمان,میانگین,هدف,شکاف,شدت,تعداد ارزیابی‌شده,تعداد زیر هدف");
            foreach (var gap in snapshot.Gaps)
            {
                builder.AppendLine(string.Join(",",
                    Escape("شکاف"),
                    Escape(gap.CompetencyTitle),
                    Escape(gap.DepartmentName),
                    Escape(gap.AverageScoreLabel),
                    Escape(gap.TargetCsv),
                    Escape(gap.GapCsv),
                    Escape(gap.Severity),
                    Escape(gap.AssessedCountLabel),
                    Escape(gap.BelowTargetCsv)));
            }

            builder.AppendLine("پوشش,دپارتمان,سرشمار,ارزیابی‌شده,پوشش,میانگین,پروژه فعال,پیشرفت پروژه");
            foreach (var row in snapshot.Coverage)
            {
                builder.AppendLine(string.Join(",",
                    Escape("پوشش"),
                    Escape(row.DepartmentName),
                    Escape(row.HeadcountLabel),
                    Escape(row.AssessedCountLabel),
                    Escape(row.CoverageLabel),
                    Escape(row.AverageScoreLabel),
                    Escape(row.ActiveProjectCountLabel),
                    Escape(row.AverageProjectProgressLabel)));
            }

            AppendManagerScoreCsv(builder, snapshot);

            builder.AppendLine("توزیع,بازه,تعداد,درصد");
            foreach (var band in snapshot.Distribution)
            {
                builder.AppendLine(string.Join(",",
                    Escape("توزیع"),
                    Escape(band.Band),
                    Escape(band.CountLabel),
                    Escape(band.PercentLabel)));
            }

            if (snapshot.CanViewNineBox)
            {
                builder.AppendLine("نه‌خانه,خانه,عنوان,تعداد");
                foreach (var cell in snapshot.NineBox)
                {
                    builder.AppendLine(string.Join(",",
                        Escape("نه‌خانه"),
                        Escape(ReportsAnalyticsUiLabels.ToPersianDigits(cell.BoxNumber)),
                        Escape(cell.Label),
                        Escape(cell.CountLabel)));
                }
            }

            return builder.ToString();
        }

        public byte[] BuildCsvUtf8Bom(ReportsAnalyticsSnapshot snapshot)
        {
            var csv = BuildCsv(snapshot);
            var payload = csv.StartsWith('\uFEFF') ? csv[1..] : csv;
            var preamble = Encoding.UTF8.GetPreamble();
            var body = Encoding.UTF8.GetBytes(payload);
            var bytes = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, bytes, preamble.Length, body.Length);
            return bytes;
        }

        public string BuildTextSummary(ReportsAnalyticsSnapshot snapshot)
        {
            RequireExportPermission();
            return ComposeTextSummary(snapshot);
        }

        private static void RequireExportPermission()
        {
            AccessGuard.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.ReportsExport))
            {
                var denied = new UnauthorizedAccessException(ExportDeniedMessage);
                HR.Services.Logging.EncryptedAudit.AccessDenied(
                    "ReportsAnalyticsWorkspaceService.RequireExportPermission",
                    denied);
                throw denied;
            }
        }

        private static string ComposeTextSummary(ReportsAnalyticsSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            var builder = new StringBuilder();
            builder.AppendLine(ReportsAnalyticsUiLabels.PageTitle);
            builder.AppendLine("نقش: " + snapshot.RoleBadge);
            builder.AppendLine("محدوده: " + snapshot.ScopeHint);
            builder.AppendLine("چرخه: " + snapshot.SelectedCycleLabel + " · دپارتمان: " + snapshot.SelectedDepartmentLabel);
            builder.AppendLine();
            builder.AppendLine("شاخص‌های اجرایی");
            foreach (var kpi in snapshot.Kpis)
                builder.AppendLine("- " + kpi.Title + ": " + kpi.ValueLabel + " (" + kpi.Hint + ")");

            builder.AppendLine();
            builder.AppendLine("شکاف‌های شایستگی");
            if (!string.IsNullOrWhiteSpace(snapshot.CompetencyAccessNotice))
                builder.AppendLine("- " + snapshot.CompetencyAccessNotice);
            if (!string.IsNullOrWhiteSpace(snapshot.GapSnapshotNoProfileNotice))
                builder.AppendLine("- " + snapshot.GapSnapshotNoProfileNotice);
            if (!string.IsNullOrWhiteSpace(snapshot.GapSnapshotLateJoinerNotice))
                builder.AppendLine("- " + snapshot.GapSnapshotLateJoinerNotice);
            if (!string.IsNullOrWhiteSpace(snapshot.GapSnapshotMixedNotice))
                builder.AppendLine("- " + snapshot.GapSnapshotMixedNotice);
            if (snapshot.Gaps.Count == 0)
            {
                builder.AppendLine("- " + ReportsAnalyticsUiLabels.EmptyGaps);
            }
            else
            {
                foreach (var gap in snapshot.Gaps.Take(8))
                {
                    if (gap.Gap is double)
                    {
                        builder.AppendLine("- " + gap.CompetencyTitle + " / " + gap.DepartmentName
                            + ": " + gap.GapCaption + " " + gap.GapLabel + " · شدت " + gap.Severity);
                    }
                    else
                    {
                        builder.AppendLine("- " + gap.CompetencyTitle + " / " + gap.DepartmentName
                            + ": " + gap.Severity
                            + (string.IsNullOrWhiteSpace(gap.SnapshotBasisLabel) ? string.Empty : " · " + gap.SnapshotBasisLabel));
                    }
                }
            }

            builder.AppendLine();
            builder.AppendLine("پوشش دپارتمان‌ها");
            if (snapshot.Coverage.Count == 0)
            {
                builder.AppendLine("- " + ReportsAnalyticsUiLabels.EmptyCoverage);
            }
            else
            {
                foreach (var row in snapshot.Coverage)
                {
                    builder.AppendLine("- " + row.DepartmentName + ": پوشش " + row.CoverageLabel
                        + " · سرشمار " + row.HeadcountLabel
                        + " · پروژه فعال " + row.ActiveProjectCountLabel);
                }
            }

            AppendManagerScoreText(builder, snapshot);

            builder.AppendLine();
            builder.AppendLine("توزیع نتایج ارزیابی");
            if (snapshot.Distribution.All(item => item.Count == 0))
            {
                builder.AppendLine("- " + ReportsAnalyticsUiLabels.EmptyDistribution);
            }
            else
            {
                foreach (var band in snapshot.Distribution)
                    builder.AppendLine("- " + band.Band + ": " + band.CountLabel + " (" + band.PercentLabel + ")");
            }

            if (snapshot.CanViewNineBox)
            {
                builder.AppendLine();
                builder.AppendLine("خلاصه شبکه نه‌خانه‌ای");
                builder.AppendLine(NineBoxCatalog.GovernanceDisclaimerFa);
                foreach (var cell in snapshot.NineBox)
                    builder.AppendLine("- خانه " + ReportsAnalyticsUiLabels.ToPersianDigits(cell.BoxNumber) + " · " + cell.Label + ": " + cell.CountLabel);
            }
            else if (!string.IsNullOrWhiteSpace(snapshot.NineBoxHint))
            {
                builder.AppendLine();
                builder.AppendLine(snapshot.NineBoxHint);
            }

            return builder.ToString().TrimEnd() + Environment.NewLine;
        }

        public static string EscapeCsv(string? value) => Escape(value);

        private static ReportsAnalyticsSnapshot CloneWithSummary(ReportsAnalyticsSnapshot snapshot, string textSummary)
            => new()
            {
                CanViewOrganization = snapshot.CanViewOrganization,
                CanViewNineBox = snapshot.CanViewNineBox,
                CanExport = snapshot.CanExport,
                ViewKind = snapshot.ViewKind,
                RoleBadge = snapshot.RoleBadge,
                ScopeHint = snapshot.ScopeHint,
                SelectedCycleId = snapshot.SelectedCycleId,
                SelectedDepartmentId = snapshot.SelectedDepartmentId,
                SelectedCycleLabel = snapshot.SelectedCycleLabel,
                SelectedDepartmentLabel = snapshot.SelectedDepartmentLabel,
                Cycles = snapshot.Cycles,
                Departments = snapshot.Departments,
                Kpis = snapshot.Kpis,
                Gaps = snapshot.Gaps,
                Coverage = snapshot.Coverage,
                Distribution = snapshot.Distribution,
                NineBox = snapshot.NineBox,
                NineBoxHint = snapshot.NineBoxHint,
                Headcount = snapshot.Headcount,
                EvaluatedCount = snapshot.EvaluatedCount,
                CompletionRate = snapshot.CompletionRate,
                AverageCompetencyScore = snapshot.AverageCompetencyScore,
                CriticalGapCount = snapshot.CriticalGapCount,
                HighPotentialCount = snapshot.HighPotentialCount,
                ActiveProjectCount = snapshot.ActiveProjectCount,
                CompetencyAccessNotice = snapshot.CompetencyAccessNotice,
                GapSnapshotNotice = snapshot.GapSnapshotNotice,
                GapSnapshotNoProfileNotice = snapshot.GapSnapshotNoProfileNotice,
                GapSnapshotLateJoinerNotice = snapshot.GapSnapshotLateJoinerNotice,
                GapSnapshotMixedNotice = snapshot.GapSnapshotMixedNotice,
                CriticalGapHint = snapshot.CriticalGapHint,
                ManagerScoreCompareNotice = snapshot.ManagerScoreCompareNotice,
                ManagerScoreWarnings = snapshot.ManagerScoreWarnings,
                ManagerScoreInsufficientNotice = snapshot.ManagerScoreInsufficientNotice,
                ManagerScoreNeutralNotice = snapshot.ManagerScoreNeutralNotice,
                IsEmpty = snapshot.IsEmpty,
                EmptyTitle = snapshot.EmptyTitle,
                EmptyHint = snapshot.EmptyHint,
                TextSummary = textSummary
            };

        private async Task<AnalyticsScope> ResolveScopeAsync(PersonnelDbContext db)
        {
            var current = AuthSession.Current!;
            var managed = current.EmployeeId is Guid employeeId
                ? await db.Departments.AsNoTracking()
                    .Where(item => item.ManagerEmployeeId == employeeId)
                    .Select(item => item.DepartmentId)
                    .ToListAsync()
                : new List<short>();

            if (current.IsAdmin)
            {
                return AnalyticsScope.Organization(
                    ReportsAnalyticsUiLabels.ViewExecutive,
                    "مدیر اجرایی",
                    "نمای کامل سازمان برای تصمیم‌گیری اجرایی.",
                    canViewNineBox: true);
            }

            if (current.CanManagePeople)
            {
                return AnalyticsScope.Organization(
                    ReportsAnalyticsUiLabels.ViewHumanResources,
                    "منابع انسانی",
                    "نمای کامل سازمان برای تحلیل سرمایه انسانی.",
                    canViewNineBox: true);
            }

            if (managed.Count > 0)
            {
                return AnalyticsScope.Departments(
                    ReportsAnalyticsUiLabels.ViewDepartmentManager,
                    "مدیر دپارتمان",
                    "نمای محدود به دپارتمان‌های تحت مدیریت شما.",
                    managed);
            }

            if (current.IsViewer)
            {
                return AnalyticsScope.Organization(
                    ReportsAnalyticsUiLabels.ViewViewer,
                    "بیننده",
                    "نمای سازمانی فقط‌خواندنی بدون داده محرمانه استعداد.",
                    canViewNineBox: false);
            }

            return AnalyticsScope.Self(
                ReportsAnalyticsUiLabels.ViewSelf,
                current.RoleLabel,
                "فقط نتایج خودتان در این گزارش نمایش داده می‌شود.",
                current.EmployeeId);
        }

        private async Task<IReadOnlyList<ReportsCycleOption>> LoadCycleOptionsAsync()
        {
            var cycles = new EvaluationCycleService(_factory);
            var rows = await cycles.ListCyclesAsync(includeInactive: true);
            var options = new List<ReportsCycleOption>
            {
                new() { Id = null, Label = ReportsAnalyticsUiLabels.AllFilter }
            };
            options.AddRange(rows.Select(item => new ReportsCycleOption
            {
                Id = item.Id,
                Label = item.Title + " (" + item.Code + ")"
            }));
            return options;
        }

        private async Task<IReadOnlyList<ReportsDepartmentOption>> LoadDepartmentOptionsAsync(AnalyticsScope scope)
        {
            using var departments = new DepartmentService(_factory);
            var rows = await departments.GetAllAsync(onlyActive: true);
            var options = new List<ReportsDepartmentOption>();
            if (scope.CanViewOrganization || scope.ManagedDepartmentIds.Count != 1)
                options.Add(new ReportsDepartmentOption { Id = null, Label = ReportsAnalyticsUiLabels.AllFilter });

            options.AddRange(rows
                .Where(item => scope.AllowsDepartment(item.DepartmentId))
                .Select(item => new ReportsDepartmentOption
                {
                    Id = item.DepartmentId,
                    Label = item.Title
                }));
            return options;
        }

        private static Guid? NormalizeCycle(Guid? cycleId, IReadOnlyList<ReportsCycleOption> cycles)
        {
            if (cycleId is Guid id && cycles.Any(item => item.Id == id))
                return id;
            return null;
        }

        private static short? NormalizeDepartment(
            short? departmentId,
            IReadOnlyList<ReportsDepartmentOption> departments,
            AnalyticsScope scope)
        {
            if (departmentId is short id && departments.Any(item => item.Id == id) && scope.AllowsDepartment(id))
                return id;
            if (!scope.CanViewOrganization && scope.ManagedDepartmentIds.Count == 1)
                return scope.ManagedDepartmentIds[0];
            return null;
        }

        private static async Task<List<EmployeeScopeRow>> LoadScopedEmployeesAsync(
            PersonnelDbContext db,
            AnalyticsScope scope,
            short? departmentId)
        {
            var query = db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted)
                .Select(item => new EmployeeScopeRow(
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    item.Supplement != null ? item.Supplement.DepartmentId : null,
                    item.Supplement != null && item.Supplement.Department != null
                        ? item.Supplement.Department.Title
                        : null));

            var rows = await query.ToListAsync();
            IEnumerable<EmployeeScopeRow> scoped = rows.Where(item => scope.AllowsEmployee(item.EmployeeId, item.DepartmentId));
            if (departmentId is short selected)
                scoped = scoped.Where(item => item.DepartmentId == selected);
            return scoped
                .OrderBy(item => item.LastName, StringComparer.Ordinal)
                .ThenBy(item => item.FirstName, StringComparer.Ordinal)
                .ToList();
        }

        private static async Task<List<AttemptScopeRow>> LoadCompletedAttemptsAsync(
            PersonnelDbContext db,
            IReadOnlyList<Guid> employeeIds,
            Guid? cycleId)
        {
            if (employeeIds.Count == 0)
                return new List<AttemptScopeRow>();

            var rows = await db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => employeeIds.Contains(item.EmployeeId) && item.SubmittedAt != null)
                .Select(item => new AttemptScopeRow(
                    item.AttemptId,
                    item.EmployeeId,
                    item.AssessmentId,
                    item.Status,
                    item.SubmittedAt!.Value,
                    item.TotalScore,
                    item.EvaluationCycleId,
                    item.EvaluationType))
                .ToListAsync();

            return rows
                .Where(item => string.Equals(item.Status?.Trim(), CompletedStatus, StringComparison.OrdinalIgnoreCase))
                .Where(item => cycleId == null || item.EvaluationCycleId == cycleId)
                .ToList();
        }

        private static async Task<CompetencyScoreLoad> LoadCompetencyScoresAsync(
            PersonnelDbContext db,
            AssessmentAnalyticsService analytics,
            IReadOnlyList<EmployeeScopeRow> employees,
            IReadOnlyList<AttemptScopeRow> attempts,
            Guid? cycleId)
        {
            if (employees.Count == 0)
                return CompetencyScoreLoad.Empty;

            if (cycleId == null)
            {
                var readable = ReadableComparisonIds(employees.Select(item => item.EmployeeId));
                if (readable.Ids.Count == 0)
                    return new CompetencyScoreLoad(new List<CompetencyScoreRow>(), readable.LeftOut);

                var comparison = await analytics.CompareEmployeesAsync(readable.Ids);
                var rows = new List<CompetencyScoreRow>();
                foreach (var employee in comparison.Employees)
                {
                    foreach (var competency in employee.Profile.Competencies)
                    {
                        rows.Add(new CompetencyScoreRow(
                            employee.EmployeeId,
                            employee.DepartmentId,
                            employee.DepartmentName,
                            competency.CompetencyCode,
                            competency.CompetencyTitle,
                            competency.LatestScore));
                    }
                }

                return new CompetencyScoreLoad(rows, readable.LeftOut);
            }

            var attemptIds = attempts.Select(item => item.AttemptId).ToList();
            if (attemptIds.Count == 0)
                return CompetencyScoreLoad.Empty;

            var storedReadable = ReadableComparisonIds(attempts.Select(item => item.EmployeeId).Distinct());
            var hasStoredScores = await db.AttemptDimensionScores.AsNoTracking()
                .AnyAsync(item => attemptIds.Contains(item.AttemptId) && item.CompetencyId != null);

            if (hasStoredScores)
            {
                var readableAttemptIds = attempts
                    .Where(item => storedReadable.Ids.Contains(item.EmployeeId))
                    .Select(item => item.AttemptId)
                    .ToList();
                var latest = new Dictionary<(Guid EmployeeId, Guid CompetencyId), CompetencyScoreRow>();
                if (readableAttemptIds.Count > 0)
                {
                    var dimensionScores = await db.AttemptDimensionScores.AsNoTracking()
                        .Where(item => readableAttemptIds.Contains(item.AttemptId) && item.CompetencyId != null)
                        .Select(item => new StoredDimensionScoreRow(
                            item.AttemptId,
                            item.DimensionKey,
                            item.CompetencyId!.Value,
                            item.NormalizedScore,
                            item.Competency != null ? item.Competency.Code : string.Empty,
                            item.Competency != null ? item.Competency.Title : string.Empty))
                        .ToListAsync();

                    var readableAssessmentIds = attempts
                        .Where(item => storedReadable.Ids.Contains(item.EmployeeId))
                        .Select(item => item.AssessmentId)
                        .Distinct()
                        .ToList();
                    var dimensionWeights = readableAssessmentIds.Count == 0
                        ? new List<DimensionWeightRow>()
                        : await db.AssessmentDimensions.AsNoTracking()
                            .Where(item => readableAssessmentIds.Contains(item.AssessmentId))
                            .Select(item => new DimensionWeightRow(item.AssessmentId, item.Key, item.Weight))
                            .ToListAsync();

                    var storedAnswers = await StoredDimensionAnswerRule.LoadAsync(db, readableAttemptIds);

                    latest = CombineStoredCompetencyScores(
                        dimensionScores,
                        dimensionWeights,
                        attempts,
                        employees,
                        storedAnswers);
                }

                return new CompetencyScoreLoad(latest.Values.ToList(), storedReadable.LeftOut);
            }

            if (storedReadable.Ids.Count == 0)
                return new CompetencyScoreLoad(new List<CompetencyScoreRow>(), storedReadable.LeftOut);

            var fallback = await analytics.CompareEmployeesAsync(storedReadable.Ids);
            var fallbackRows = new List<CompetencyScoreRow>();
            foreach (var employee in fallback.Employees)
            {
                foreach (var competency in employee.Profile.Competencies)
                {
                    fallbackRows.Add(new CompetencyScoreRow(
                        employee.EmployeeId,
                        employee.DepartmentId,
                        employee.DepartmentName,
                        competency.CompetencyCode,
                        competency.CompetencyTitle,
                        competency.LatestScore));
                }
            }

            return new CompetencyScoreLoad(fallbackRows, storedReadable.LeftOut);
        }

        private static Dictionary<(Guid EmployeeId, Guid CompetencyId), CompetencyScoreRow> CombineStoredCompetencyScores(
            IReadOnlyList<StoredDimensionScoreRow> dimensionScores,
            IReadOnlyList<DimensionWeightRow> dimensionWeights,
            IReadOnlyList<AttemptScopeRow> attempts,
            IReadOnlyList<EmployeeScopeRow> employees,
            IReadOnlyList<StoredDimensionAnswerRule.StoredAnswer> storedAnswers)
        {
            var latest = new Dictionary<(Guid EmployeeId, Guid CompetencyId), CompetencyScoreRow>();
            var attemptById = attempts.ToDictionary(item => item.AttemptId);
            var employeeMap = employees.ToDictionary(item => item.EmployeeId);
            var answerIndex = StoredDimensionAnswerRule.Index(storedAnswers);
            var weightsByAssessment = new Dictionary<Guid, Dictionary<string, double>>();
            foreach (var dimension in dimensionWeights)
            {
                var dimKey = dimension.Key?.Trim() ?? string.Empty;
                if (dimKey.Length == 0)
                    continue;
                if (!weightsByAssessment.TryGetValue(dimension.AssessmentId, out var byKey))
                {
                    byKey = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    weightsByAssessment[dimension.AssessmentId] = byKey;
                }

                byKey[dimKey] = dimension.Weight;
            }

            var rowsByAttemptCompetency = new Dictionary<(Guid AttemptId, Guid CompetencyId), List<StoredDimensionScoreRow>>();
            foreach (var score in dimensionScores)
            {
                if (!attemptById.ContainsKey(score.AttemptId))
                    continue;
                if (StoredDimensionAnswerRule.LeaveOutDimension(
                    score.AttemptId,
                    score.DimensionKey,
                    answerIndex.AttemptsWithAnswers,
                    answerIndex.AnsweredDimensions))
                    continue;

                var groupKey = (score.AttemptId, score.CompetencyId);
                if (!rowsByAttemptCompetency.TryGetValue(groupKey, out var bucket))
                {
                    bucket = new List<StoredDimensionScoreRow>();
                    rowsByAttemptCompetency[groupKey] = bucket;
                }

                bucket.Add(score);
            }

            var chosen = new Dictionary<(Guid EmployeeId, Guid CompetencyId), (DateTime SubmittedAt, Guid AttemptId)>();
            foreach (var pair in rowsByAttemptCompetency)
            {
                if (!attemptById.TryGetValue(pair.Key.AttemptId, out var attempt))
                    continue;
                if (!employeeMap.TryGetValue(attempt.EmployeeId, out var employee))
                    continue;

                var orderedRows = pair.Value
                    .OrderBy(item => (item.DimensionKey ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.DimensionKey ?? string.Empty, StringComparer.Ordinal)
                    .ToList();
                var label = orderedRows[0];
                weightsByAssessment.TryGetValue(attempt.AssessmentId, out var assessmentWeights);
                var combined = AssessmentAnalyticsService.ComputeWeightedAverage(
                    orderedRows.Select(item => (
                        item.NormalizedScore,
                        StoredDimensionWeight(assessmentWeights, item.DimensionKey))));
                var row = new CompetencyScoreRow(
                    attempt.EmployeeId,
                    employee.DepartmentId,
                    employee.DepartmentName,
                    string.IsNullOrWhiteSpace(label.Code) ? pair.Key.CompetencyId.ToString("N") : label.Code,
                    string.IsNullOrWhiteSpace(label.Title) ? label.Code : label.Title,
                    Math.Round(combined, 2));

                var competencyKey = (attempt.EmployeeId, pair.Key.CompetencyId);
                if (!chosen.TryGetValue(competencyKey, out var current)
                    || attempt.SubmittedAt > current.SubmittedAt
                    || (attempt.SubmittedAt == current.SubmittedAt && attempt.AttemptId.CompareTo(current.AttemptId) > 0))
                {
                    chosen[competencyKey] = (attempt.SubmittedAt, attempt.AttemptId);
                    latest[competencyKey] = row;
                }
            }

            return latest;
        }

        private static double StoredDimensionWeight(
            Dictionary<string, double>? assessmentWeights,
            string? dimensionKey)
        {
            var key = dimensionKey?.Trim() ?? string.Empty;
            if (assessmentWeights != null
                && key.Length > 0
                && assessmentWeights.TryGetValue(key, out var weight)
                && weight > 0)
            {
                return weight;
            }

            return 1.0;
        }

        private static (List<Guid> Ids, bool LeftOut) ReadableComparisonIds(IEnumerable<Guid> employeeIds)
        {
            var ids = employeeIds.Where(id => id != Guid.Empty).Distinct().ToList();
            if (EmployeeReadAccess.CanReadDirectory)
                return (ids, false);

            var selfId = AuthSession.Current?.EmployeeId;
            var readable = selfId is Guid own && ids.Contains(own)
                ? new List<Guid> { own }
                : new List<Guid>();
            var leftOut = ids.Any(id => selfId != id);
            return (readable, leftOut);
        }

        private static async Task<Dictionary<(Guid EmployeeId, string Code), CompetencyTarget>> LoadCompetencyTargetsAsync(
            PersonnelDbContext db,
            IReadOnlyList<Guid> employeeIds)
        {
            var map = new Dictionary<(Guid, string), CompetencyTarget>();
            if (employeeIds.Count == 0)
                return map;

            var now = DateTime.UtcNow;
            var assignments = await db.EmployeeJobAssignments.AsNoTracking()
                .Where(item => employeeIds.Contains(item.EmployeeId)
                    && item.IsPrimary
                    && item.EffectiveFrom <= now
                    && (item.EffectiveTo == null || item.EffectiveTo > now)
                    && item.JobProfile.IsActive)
                .Select(item => new
                {
                    item.EmployeeId,
                    Requirements = item.JobProfile.CompetencyRequirements.Select(req => new
                    {
                        Code = req.Competency.Code,
                        req.RequiredLevel,
                        req.IsCritical
                    }).ToList()
                })
                .ToListAsync();

            foreach (var assignment in assignments)
            {
                foreach (var requirement in assignment.Requirements)
                {
                    if (string.IsNullOrWhiteSpace(requirement.Code))
                        continue;
                    map[(assignment.EmployeeId, requirement.Code.Trim())] = new CompetencyTarget(
                        Math.Clamp(requirement.RequiredLevel, 1, 5) * 20.0,
                        requirement.IsCritical);
                }
            }

            return map;
        }

        private static async Task<CompetencyTargetLoad> LoadCompetencyTargetsForReportAsync(
            PersonnelDbContext db,
            IReadOnlyList<Guid> employeeIds,
            Guid? cycleId)
        {
            if (cycleId is not Guid selectedCycleId)
                return CompetencyTargetLoad.FromLive(await LoadCompetencyTargetsAsync(db, employeeIds));

            var snapshot = await EvaluationCycleSnapshotReader.LoadForReadableEmployeesAsync(
                db,
                selectedCycleId,
                employeeIds);
            if (!snapshot.HasSnapshot)
                return CompetencyTargetLoad.FromLive(await LoadCompetencyTargetsAsync(db, employeeIds));

            var map = new Dictionary<(Guid, string), CompetencyTarget>();
            var noProfile = new HashSet<Guid>();
            var withProfile = new HashSet<Guid>();
            var lateJoiners = new HashSet<Guid>();
            var liveIds = new List<Guid>();
            foreach (var employeeId in employeeIds)
            {
                if (!snapshot.Employees.TryGetValue(employeeId, out var answer)
                    || answer.Kind == EvaluationCycleEmployeeSnapshotReadKind.NotInSnapshot
                    || answer.Kind == EvaluationCycleEmployeeSnapshotReadKind.CycleHasNoSnapshot)
                {
                    lateJoiners.Add(employeeId);
                    liveIds.Add(employeeId);
                    continue;
                }

                if (answer.Kind == EvaluationCycleEmployeeSnapshotReadKind.InSnapshotWithoutJobProfile)
                {
                    noProfile.Add(employeeId);
                    continue;
                }

                withProfile.Add(employeeId);
                foreach (var requirement in answer.Requirements)
                {
                    if (string.IsNullOrWhiteSpace(requirement.Code))
                        continue;
                    map[(employeeId, requirement.Code.Trim())] = new CompetencyTarget(
                        Math.Clamp(requirement.RequiredLevel, 1, 5) * 20.0,
                        requirement.IsCritical);
                }
            }

            if (liveIds.Count > 0)
            {
                var live = await LoadLiveTargetsAndProfilesAsync(db, liveIds);
                foreach (var pair in live.Targets)
                    map[pair.Key] = pair.Value;
                foreach (var employeeId in live.ProfileEmployeeIds)
                    withProfile.Add(employeeId);
            }

            return new CompetencyTargetLoad(map, noProfile, withProfile, lateJoiners, true);
        }

        private static async Task<LiveTargetLoad> LoadLiveTargetsAndProfilesAsync(
            PersonnelDbContext db,
            IReadOnlyList<Guid> employeeIds)
        {
            var map = new Dictionary<(Guid, string), CompetencyTarget>();
            var profiles = new HashSet<Guid>();
            if (employeeIds.Count == 0)
                return new LiveTargetLoad(map, profiles);

            var now = DateTime.UtcNow;
            var assignments = await db.EmployeeJobAssignments.AsNoTracking()
                .Where(item => employeeIds.Contains(item.EmployeeId)
                    && item.IsPrimary
                    && item.EffectiveFrom <= now
                    && (item.EffectiveTo == null || item.EffectiveTo > now)
                    && item.JobProfile.IsActive)
                .Select(item => new
                {
                    item.EmployeeId,
                    Requirements = item.JobProfile.CompetencyRequirements.Select(req => new
                    {
                        Code = req.Competency.Code,
                        req.RequiredLevel,
                        req.IsCritical
                    }).ToList()
                })
                .ToListAsync();

            foreach (var assignment in assignments)
            {
                profiles.Add(assignment.EmployeeId);
                foreach (var requirement in assignment.Requirements)
                {
                    if (string.IsNullOrWhiteSpace(requirement.Code))
                        continue;
                    map[(assignment.EmployeeId, requirement.Code.Trim())] = new CompetencyTarget(
                        Math.Clamp(requirement.RequiredLevel, 1, 5) * 20.0,
                        requirement.IsCritical);
                }
            }

            return new LiveTargetLoad(map, profiles);
        }

        private static IReadOnlyList<Guid> ReadableNoticeIds(IReadOnlyList<Guid> employeeIds, bool competencyScoresLimited)
        {
            if (!competencyScoresLimited)
                return employeeIds;
            return ReadableComparisonIds(employeeIds).Ids;
        }

        private static GapSnapshotNotice BuildGapSnapshotNotice(
            CompetencyTargetLoad targetLoad,
            IReadOnlyList<CompetencyScoreRow> scores,
            IReadOnlyList<Guid> readableIds,
            IReadOnlyList<ReportsCompetencyGapRow> gaps)
        {
            if (!targetLoad.UsesSnapshotRules)
                return GapSnapshotNotice.Empty;

            var readable = readableIds.ToHashSet();
            var noProfileCount = targetLoad.NoProfileEmployeeIds.Count(readable.Contains);
            var scored = scores.Select(item => item.EmployeeId).ToHashSet();
            var lateJoinerCount = targetLoad.LateJoinerIds.Count(id => readable.Contains(id) && scored.Contains(id));
            var noProfile = noProfileCount == 0
                ? string.Empty
                : ReportsAnalyticsUiLabels.ToPersianDigits(noProfileCount)
                    + ReportsAnalyticsUiLabels.SnapshotNoJobProfileNoticeSuffix;
            var lateJoiner = lateJoinerCount == 0
                ? string.Empty
                : ReportsAnalyticsUiLabels.ToPersianDigits(lateJoinerCount)
                    + ReportsAnalyticsUiLabels.SnapshotLateJoinerNoticeSuffix;
            var mixed = gaps.Any(item => item.GapCaption == ReportsAnalyticsUiLabels.TargetedGapCaption)
                ? ReportsAnalyticsUiLabels.MixedGapNotice
                : string.Empty;
            var combined = string.Join(" ", new[] { noProfile, lateJoiner, mixed }.Where(item => item.Length > 0));
            return new GapSnapshotNotice(combined, noProfile, lateJoiner, mixed);
        }

        private static CriticalGapFigure BuildCriticalGapFigure(
            IReadOnlyList<ReportsCompetencyGapRow> gaps,
            IReadOnlyList<CompetencyScoreRow> scores,
            CompetencyTargetLoad targetLoad,
            bool competencyScoresLimited)
        {
            if (competencyScoresLimited)
                return new CriticalGapFigure(null, ReportsAnalyticsUiLabels.DefaultTargetHint);

            if (!targetLoad.UsesSnapshotRules)
            {
                return new CriticalGapFigure(
                    gaps.Count(item => item.Severity == ReportsAnalyticsUiLabels.SeverityCritical),
                    ReportsAnalyticsUiLabels.DefaultTargetHint);
            }

            var scoredPairs = scores
                .Select(item => (item.EmployeeId, Code: item.CompetencyCode))
                .Distinct()
                .ToList();
            if (scoredPairs.Count == 0)
                return new CriticalGapFigure(0, ReportsAnalyticsUiLabels.DefaultTargetHint);

            var leftOut = scoredPairs
                .Where(item => !targetLoad.Targets.ContainsKey((item.EmployeeId, item.Code)))
                .Select(item => item.EmployeeId)
                .Distinct()
                .Count();
            var anyRealTarget = scoredPairs.Any(item => targetLoad.Targets.ContainsKey((item.EmployeeId, item.Code)));
            if (!anyRealTarget)
                return new CriticalGapFigure(null, ReportsAnalyticsUiLabels.CriticalGapsUnavailableHint);

            var count = gaps.Count(item => item.TargetScore.HasValue
                && item.Severity == ReportsAnalyticsUiLabels.SeverityCritical);
            var hint = leftOut == 0
                ? ReportsAnalyticsUiLabels.DefaultTargetHint
                : ReportsAnalyticsUiLabels.ToPersianDigits(leftOut) + ReportsAnalyticsUiLabels.CriticalGapsLeftOutHintSuffix;
            return new CriticalGapFigure(count, hint);
        }

        private static IReadOnlyList<ReportsCompetencyGapRow> BuildGaps(
            IReadOnlyList<EmployeeScopeRow> employees,
            IReadOnlyList<CompetencyScoreRow> scores,
            CompetencyTargetLoad targetLoad,
            short? departmentId)
        {
            var targets = targetLoad.Targets;
            if (scores.Count == 0)
                return Array.Empty<ReportsCompetencyGapRow>();

            var employeeDept = employees.ToDictionary(item => item.EmployeeId);
            var groups = scores
                .GroupBy(item => (
                    Code: item.CompetencyCode,
                    Title: item.CompetencyTitle,
                    DepartmentId: departmentId ?? item.DepartmentId,
                    DepartmentName: departmentId.HasValue
                        ? employees.FirstOrDefault(emp => emp.DepartmentId == departmentId)?.DepartmentName
                            ?? item.DepartmentName
                            ?? ReportsAnalyticsUiLabels.AllFilter
                        : item.DepartmentName ?? "بدون دپارتمان"))
                .ToList();

            var rows = new List<ReportsCompetencyGapRow>();
            foreach (var group in groups)
            {
                var assessed = group.Select(item => item.EmployeeId).Distinct().Count();
                var average = Math.Round(group.Average(item => item.Score), 2);
                var departmentName = group.Key.DepartmentName;
                if (string.IsNullOrWhiteSpace(departmentName) && group.Key.DepartmentId is short dept
                    && employeeDept.Values.FirstOrDefault(item => item.DepartmentId == dept) is { } match)
                {
                    departmentName = match.DepartmentName ?? ReportsAnalyticsUiLabels.Unassigned;
                }

                if (!targetLoad.UsesSnapshotRules)
                {
                    var targetValues = group
                        .Select(item => targets.TryGetValue((item.EmployeeId, item.CompetencyCode), out var target)
                            ? target
                            : new CompetencyTarget(DefaultTargetScore, false))
                        .ToList();
                    var liveTarget = Math.Round(targetValues.Average(item => item.TargetScore), 2);
                    var liveCritical = targetValues.Any(item => item.IsCritical);
                    var liveBelow = group.Count(item =>
                    {
                        var target = targets.TryGetValue((item.EmployeeId, item.CompetencyCode), out var found)
                            ? found.TargetScore
                            : DefaultTargetScore;
                        return item.Score < target;
                    });
                    var liveGap = Math.Round(Math.Max(0, liveTarget - average), 2);
                    var liveSeverity = ReportsAnalyticsUiLabels.ClassifySeverity(liveGap, average, liveCritical);
                    var liveTone = ReportsAnalyticsUiLabels.SeverityTone(liveSeverity);
                    rows.Add(GapRow(
                        group.Key.Code,
                        group.Key.Title,
                        group.Key.DepartmentId,
                        departmentName,
                        assessed,
                        liveBelow,
                        average,
                        liveTarget,
                        liveGap,
                        liveCritical,
                        liveSeverity,
                        liveTone,
                        string.Empty));
                    continue;
                }

                var targeted = group
                    .Where(item => targets.ContainsKey((item.EmployeeId, item.CompetencyCode)))
                    .ToList();
                var reason = SnapshotRowReason(group, targetLoad);
                if (targeted.Count == 0)
                {
                    var noneTone = ReportsAnalyticsUiLabels.SeverityTone(ReportsAnalyticsUiLabels.SeverityNoTarget);
                    rows.Add(GapRow(
                        group.Key.Code,
                        group.Key.Title,
                        group.Key.DepartmentId,
                        departmentName,
                        assessed,
                        null,
                        average,
                        null,
                        null,
                        false,
                        ReportsAnalyticsUiLabels.SeverityNoTarget,
                        noneTone,
                        reason));
                    continue;
                }

                var targetScore = Math.Round(targeted.Average(item => targets[(item.EmployeeId, item.CompetencyCode)].TargetScore), 2);
                var targetedAverage = Math.Round(targeted.Average(item => item.Score), 2);
                var critical = targeted.Any(item => targets[(item.EmployeeId, item.CompetencyCode)].IsCritical);
                var below = targeted.Count(item => item.Score < targets[(item.EmployeeId, item.CompetencyCode)].TargetScore);
                var gap = Math.Round(Math.Max(0, targetScore - targetedAverage), 2);
                var severity = ReportsAnalyticsUiLabels.ClassifySeverity(gap, targetedAverage, critical);
                var tone = ReportsAnalyticsUiLabels.SeverityTone(severity);
                var mixed = targeted.Select(item => item.EmployeeId).Distinct().Count()
                    < group.Select(item => item.EmployeeId).Distinct().Count();
                rows.Add(GapRow(
                    group.Key.Code,
                    group.Key.Title,
                    group.Key.DepartmentId,
                    departmentName,
                    assessed,
                    below,
                    average,
                    targetScore,
                    gap,
                    critical,
                    severity,
                    tone,
                    reason,
                    mixed ? ReportsAnalyticsUiLabels.TargetedGapCaption : ReportsAnalyticsUiLabels.GapCaption));
            }

            return rows
                .OrderBy(item => item.TargetScore.HasValue ? 0 : 1)
                .ThenByDescending(item => SeverityRank(item.Severity))
                .ThenByDescending(item => item.Gap ?? -1)
                .ThenBy(item => item.CompetencyTitle, StringComparer.Ordinal)
                .ThenBy(item => item.DepartmentName, StringComparer.Ordinal)
                .ToList();
        }

        private static ReportsCompetencyGapRow GapRow(
            string code,
            string title,
            short? departmentId,
            string? departmentName,
            int assessed,
            int? below,
            double average,
            double? targetScore,
            double? gap,
            bool critical,
            string severity,
            (string Foreground, string Background, string Border) tone,
            string reason,
            string? gapCaption = null)
        {
            var targetLabel = ReportsAnalyticsUiLabels.FormatScore(targetScore);
            var gapLabel = ReportsAnalyticsUiLabels.FormatScore(gap);
            var belowLabel = below is int belowCount
                ? ReportsAnalyticsUiLabels.ToPersianDigits(belowCount)
                : ReportsAnalyticsUiLabels.Unassigned;
            return new ReportsCompetencyGapRow
            {
                CompetencyCode = code,
                CompetencyTitle = title,
                DepartmentId = departmentId,
                DepartmentName = string.IsNullOrWhiteSpace(departmentName) ? "بدون دپارتمان" : departmentName,
                AssessedCount = assessed,
                BelowTargetCount = below,
                AverageScore = average,
                TargetScore = targetScore,
                Gap = gap,
                IsCriticalRequirement = critical,
                Severity = severity,
                AverageScoreLabel = ReportsAnalyticsUiLabels.FormatScore(average),
                TargetScoreLabel = targetLabel,
                GapLabel = gapLabel,
                GapCaption = gapCaption ?? ReportsAnalyticsUiLabels.GapCaption,
                AssessedCountLabel = ReportsAnalyticsUiLabels.ToPersianDigits(assessed),
                BelowTargetCountLabel = belowLabel,
                SnapshotBasisLabel = reason,
                HasSnapshotBasisLabel = !string.IsNullOrWhiteSpace(reason),
                TargetCsv = targetScore.HasValue ? targetLabel : string.Empty,
                GapCsv = gap.HasValue ? gapLabel : string.Empty,
                BelowTargetCsv = below.HasValue ? belowLabel : string.Empty,
                SeverityForeground = tone.Foreground,
                SeverityBackground = tone.Background,
                SeverityBorder = tone.Border
            };
        }

        private static string SnapshotRowReason(
            IEnumerable<CompetencyScoreRow> group,
            CompetencyTargetLoad targetLoad)
        {
            var people = group.Select(item => item.EmployeeId).Distinct().ToList();
            var code = group.First().CompetencyCode;
            var noProfile = people.Count(id => targetLoad.NoProfileEmployeeIds.Contains(id));
            var noLevel = people.Count(id =>
                targetLoad.ProfileEmployeeIds.Contains(id)
                && !targetLoad.Targets.ContainsKey((id, code)));
            var late = people.Count(targetLoad.LateJoinerIds.Contains);
            var parts = new List<string>();
            if (noProfile > 0)
                parts.Add(ReportsAnalyticsUiLabels.ToPersianDigits(noProfile) + ReportsAnalyticsUiLabels.SnapshotNoJobProfileRowSuffix);
            if (noLevel > 0)
                parts.Add(ReportsAnalyticsUiLabels.ToPersianDigits(noLevel) + ReportsAnalyticsUiLabels.SnapshotNoLevelRowSuffix);
            var leftOut = people.Count(id => !targetLoad.Targets.ContainsKey((id, code)));
            if (leftOut > 0 && leftOut < people.Count)
                parts.Add(ReportsAnalyticsUiLabels.ToPersianDigits(leftOut) + ReportsAnalyticsUiLabels.SnapshotLeftOutOfTargetSuffix);
            if (late > 0)
                parts.Add(ReportsAnalyticsUiLabels.ToPersianDigits(late) + ReportsAnalyticsUiLabels.SnapshotLateJoinerRowSuffix);
            return string.Join(" · ", parts);
        }

        private static IReadOnlyList<ReportsCoverageRow> BuildCoverage(
            IReadOnlyList<EmployeeScopeRow> employees,
            IReadOnlyList<AttemptScopeRow> attempts,
            IReadOnlyList<CompetencyScoreRow> scores,
            IReadOnlyList<DepartmentAssessmentSummary> summaries,
            IReadOnlyList<DepartmentProjectSummary> projects,
            short? departmentId,
            bool competencyScoresLimited)
        {
            var departments = employees
                .Where(item => item.DepartmentId.HasValue)
                .GroupBy(item => item.DepartmentId!.Value)
                .Select(group => new
                {
                    DepartmentId = group.Key,
                    DepartmentName = group.Select(item => item.DepartmentName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                        ?? ("دپارتمان " + group.Key),
                    Headcount = group.Count()
                })
                .ToList();

            if (departmentId is short selected && departments.All(item => item.DepartmentId != selected))
            {
                var summary = summaries.FirstOrDefault(item => item.DepartmentId == selected);
                if (summary != null)
                {
                    departments.Add(new
                    {
                        summary.DepartmentId,
                        DepartmentName = summary.DepartmentName,
                        Headcount = summary.ActiveEmployeeCount
                    });
                }
            }

            var rows = new List<ReportsCoverageRow>();
            foreach (var dept in departments.OrderBy(item => item.DepartmentName, StringComparer.Ordinal))
            {
                var deptEmployees = employees.Where(item => item.DepartmentId == dept.DepartmentId).Select(item => item.EmployeeId).ToHashSet();
                var assessed = competencyScoresLimited
                    ? deptEmployees.Count(id => attempts.Any(attempt => attempt.EmployeeId == id))
                    : deptEmployees.Count(id =>
                        attempts.Any(attempt => attempt.EmployeeId == id) ||
                        scores.Any(score => score.EmployeeId == id));
                var coverage = dept.Headcount == 0 ? 0 : Math.Round(assessed * 100.0 / dept.Headcount, 2);
                var deptScores = scores.Where(item => item.DepartmentId == dept.DepartmentId).Select(item => item.Score).ToList();
                var summary = summaries.FirstOrDefault(item => item.DepartmentId == dept.DepartmentId);
                var project = projects.FirstOrDefault(item => item.DepartmentId == dept.DepartmentId);
                var averageScore = competencyScoresLimited
                    ? summary?.AverageNormalizedScore
                    : deptScores.Count > 0
                        ? Math.Round(deptScores.Average(), 2)
                        : summary?.AverageNormalizedScore;
                var activeProjects = project?.Active ?? summary?.ActiveProjectCount ?? 0;
                var progress = project != null
                    ? Math.Round(project.AverageProgress, 2)
                    : summary?.AverageProjectProgress;
                var fill = Math.Clamp(coverage, 0, 100);
                var rest = Math.Max(0, 100 - fill);

                rows.Add(new ReportsCoverageRow
                {
                    DepartmentId = dept.DepartmentId,
                    DepartmentName = dept.DepartmentName,
                    Headcount = dept.Headcount,
                    AssessedCount = assessed,
                    CoveragePercent = coverage,
                    AverageScore = averageScore,
                    ActiveProjectCount = activeProjects,
                    AverageProjectProgress = progress,
                    PendingAssignmentCount = summary?.PendingAssignmentCount ?? 0,
                    OverdueAssignmentCount = summary?.OverdueAssignmentCount ?? 0,
                    HeadcountLabel = ReportsAnalyticsUiLabels.ToPersianDigits(dept.Headcount),
                    AssessedCountLabel = ReportsAnalyticsUiLabels.ToPersianDigits(assessed),
                    CoverageLabel = ReportsAnalyticsUiLabels.FormatPercent(coverage),
                    AverageScoreLabel = ReportsAnalyticsUiLabels.FormatScore(averageScore),
                    ActiveProjectCountLabel = ReportsAnalyticsUiLabels.ToPersianDigits(activeProjects),
                    AverageProjectProgressLabel = ReportsAnalyticsUiLabels.FormatPercent(progress),
                    PendingLabel = ReportsAnalyticsUiLabels.ToPersianDigits(summary?.PendingAssignmentCount ?? 0),
                    OverdueLabel = ReportsAnalyticsUiLabels.ToPersianDigits(summary?.OverdueAssignmentCount ?? 0),
                    CoverageFillStar = fill.ToString("0.##", CultureInfo.InvariantCulture) + "*",
                    CoverageRestStar = rest.ToString("0.##", CultureInfo.InvariantCulture) + "*"
                });
            }

            return rows;
        }

        private static IReadOnlyList<ReportsScoreBandRow> BuildDistribution(IReadOnlyList<AttemptScopeRow> attempts)
        {
            var scores = attempts
                .Where(item => item.TotalScore.HasValue)
                .Select(item => item.TotalScore!.Value)
                .ToList();
            var total = scores.Count;
            var bands = new[]
            {
                (ReportsAnalyticsUiLabels.BandLow, "#F87171", scores.Count(score => score < 60)),
                (ReportsAnalyticsUiLabels.BandMid, "#FBBF24", scores.Count(score => score >= 60 && score < 80)),
                (ReportsAnalyticsUiLabels.BandHigh, "#00E5D4", scores.Count(score => score >= 80))
            };

            return bands.Select(item =>
            {
                var percent = total == 0 ? 0 : Math.Round(item.Item3 * 100.0 / total, 2);
                var fill = Math.Clamp(percent, 0, 100);
                return new ReportsScoreBandRow
                {
                    Band = item.Item1,
                    Count = item.Item3,
                    Percent = percent,
                    CountLabel = ReportsAnalyticsUiLabels.ToPersianDigits(item.Item3),
                    PercentLabel = ReportsAnalyticsUiLabels.FormatPercent(percent),
                    FillStar = fill.ToString("0.##", CultureInfo.InvariantCulture) + "*",
                    RestStar = Math.Max(0, 100 - fill).ToString("0.##", CultureInfo.InvariantCulture) + "*",
                    Accent = item.Item2
                };
            }).ToList();
        }

        private async Task<NineBoxLoad> LoadNineBoxAsync(AnalyticsScope scope, short? departmentId)
        {
            if (!scope.CanViewNineBox)
            {
                return new NineBoxLoad(
                    false,
                    Array.Empty<ReportsNineBoxCell>(),
                    ReportsAnalyticsUiLabels.NineBoxHidden);
            }

            try
            {
                var talent = new NineBoxTalentService(_factory);
                var result = await talent.GetOrganizationNineBoxAsync(departmentId);
                var cells = Enumerable.Range(1, 9).Select(box =>
                {
                    var labels = NineBoxCatalog.Describe(box);
                    var count = result.BoxCounts.TryGetValue(box, out var value) ? value : 0;
                    return new ReportsNineBoxCell
                    {
                        BoxNumber = box,
                        Label = labels.Fa,
                        Count = count,
                        CountLabel = ReportsAnalyticsUiLabels.ToPersianDigits(count),
                        Accent = box is 7 or 8 or 9 ? "#00E5D4" : box is 1 or 2 or 4 ? "#FBBF24" : "#3B82F6"
                    };
                }).ToList();

                return new NineBoxLoad(true, cells, NineBoxCatalog.GovernanceDisclaimerFa);
            }
            catch (UnauthorizedAccessException)
            {
                return new NineBoxLoad(false, Array.Empty<ReportsNineBoxCell>(), ReportsAnalyticsUiLabels.NineBoxHidden);
            }
        }

        private static IReadOnlyList<ReportsKpiCard> BuildKpis(
            int evaluated,
            int headcount,
            double completion,
            double? averageScore,
            int? criticalGaps,
            int? highPotential,
            int activeProjects,
            bool nineBoxAvailable,
            string criticalHint)
        {
            return
            [
                new ReportsKpiCard
                {
                    Title = "کارکنان ارزیابی‌شده",
                    ValueLabel = ReportsAnalyticsUiLabels.ToPersianDigits(evaluated) + " / " + ReportsAnalyticsUiLabels.ToPersianDigits(headcount),
                    Hint = "نرخ تکمیل " + ReportsAnalyticsUiLabels.FormatPercent(completion),
                    Accent = "#3B82F6",
                    ValueForeground = "White"
                },
                new ReportsKpiCard
                {
                    Title = "میانگین نمره شایستگی",
                    ValueLabel = ReportsAnalyticsUiLabels.FormatScore(averageScore),
                    Hint = "میانگین آخرین نمره شایستگی یا نتایج چرخه",
                    Accent = "#00E5D4",
                    ValueForeground = "#67E8F9"
                },
                new ReportsKpiCard
                {
                    Title = "شکاف‌های بحرانی",
                    ValueLabel = criticalGaps is int criticalCount
                        ? ReportsAnalyticsUiLabels.ToPersianDigits(criticalCount)
                        : ReportsAnalyticsUiLabels.Unassigned,
                    Hint = criticalHint,
                    Accent = "#FBBF24",
                    ValueForeground = "#FDE68A"
                },
                new ReportsKpiCard
                {
                    Title = nineBoxAvailable ? "استعداد بالا / نه‌خانه" : "پروژه‌های فعال",
                    ValueLabel = nineBoxAvailable
                        ? highPotential is int highCount
                            ? ReportsAnalyticsUiLabels.ToPersianDigits(highCount)
                            : ReportsAnalyticsUiLabels.Unassigned
                        : ReportsAnalyticsUiLabels.ToPersianDigits(activeProjects),
                    Hint = nineBoxAvailable
                        ? "خانه‌های ۷ تا ۹ شبکه استعداد · پروژه فعال " + ReportsAnalyticsUiLabels.ToPersianDigits(activeProjects)
                        : "پروژه‌های فعال در محدوده فیلتر",
                    Accent = "#A78BFA",
                    ValueForeground = "#C4B5FD"
                }
            ];
        }

        private static double? AverageAttemptScore(IReadOnlyList<AttemptScopeRow> attempts)
        {
            var scores = attempts.Where(item => item.TotalScore.HasValue).Select(item => item.TotalScore!.Value).ToList();
            return scores.Count == 0 ? null : Math.Round(scores.Average(), 2);
        }

        private static int SeverityRank(string severity) => severity switch
        {
            ReportsAnalyticsUiLabels.SeverityCritical => 4,
            ReportsAnalyticsUiLabels.SeverityHigh => 3,
            ReportsAnalyticsUiLabels.SeverityMedium => 2,
            ReportsAnalyticsUiLabels.SeverityLow => 1,
            _ => 0
        };

        private static async Task<ManagerScoreCompareLoad> LoadManagerScoreDifferenceAsync(
            PersonnelDbContext db,
            IReadOnlyList<EmployeeScopeRow> employees,
            IReadOnlyList<AttemptScopeRow> attempts,
            Guid? cycleId,
            short? departmentId,
            bool employeesLeftOut)
        {
            if (employeesLeftOut)
                return ManagerScoreCompareLoad.Hidden;

            var departments = InScopeDepartments(employees);
            if (departmentId != null || departments.Count <= 1)
                return ManagerScoreCompareLoad.Hidden;

            if (cycleId == null)
            {
                return new ManagerScoreCompareLoad(
                    ReportsAnalyticsUiLabels.ManagerScoreCompareSelectCycle,
                    Array.Empty<ReportsDepartmentScoreDifferenceWarning>(),
                    string.Empty,
                    string.Empty);
            }

            var people = await LoadManagerPersonScoresAsync(db, employees, attempts);
            var compared = DepartmentManagerScoreDifferenceRules.Compare(departments, people);
            return new ManagerScoreCompareLoad(
                ReportsAnalyticsUiLabels.ManagerScoreCompareOnlyManagers,
                compared.Warnings,
                compared.InsufficientNotice,
                compared.NeutralNotice);
        }

        private static List<DepartmentManagerScoreDepartment> InScopeDepartments(
            IReadOnlyList<EmployeeScopeRow> employees)
        {
            return employees
                .Where(item => item.DepartmentId.HasValue)
                .GroupBy(item => item.DepartmentId!.Value)
                .Select(group => new DepartmentManagerScoreDepartment(
                    group.Key,
                    group.Select(item => item.DepartmentName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                        ?? ("دپارتمان " + group.Key)))
                .ToList();
        }

        private static async Task<List<DepartmentManagerScorePerson>> LoadManagerPersonScoresAsync(
            PersonnelDbContext db,
            IReadOnlyList<EmployeeScopeRow> employees,
            IReadOnlyList<AttemptScopeRow> attempts)
        {
            var managerAttempts = attempts
                .Where(item => string.Equals(
                    EvaluationTypes.Normalize(item.EvaluationType),
                    EvaluationTypes.Manager,
                    StringComparison.Ordinal))
                .ToList();
            if (managerAttempts.Count == 0)
                return new List<DepartmentManagerScorePerson>();

            var readable = ReadableComparisonIds(managerAttempts.Select(item => item.EmployeeId).Distinct());
            var readableAttemptIds = managerAttempts
                .Where(item => readable.Ids.Contains(item.EmployeeId))
                .Select(item => item.AttemptId)
                .ToList();
            if (readableAttemptIds.Count == 0)
                return new List<DepartmentManagerScorePerson>();

            var dimensionScores = await db.AttemptDimensionScores.AsNoTracking()
                .Where(item => readableAttemptIds.Contains(item.AttemptId) && item.CompetencyId != null)
                .Select(item => new StoredDimensionScoreRow(
                    item.AttemptId,
                    item.DimensionKey,
                    item.CompetencyId!.Value,
                    item.NormalizedScore,
                    item.Competency != null ? item.Competency.Code : string.Empty,
                    item.Competency != null ? item.Competency.Title : string.Empty))
                .ToListAsync();
            if (dimensionScores.Count == 0)
                return new List<DepartmentManagerScorePerson>();

            var readableAssessmentIds = managerAttempts
                .Where(item => readable.Ids.Contains(item.EmployeeId))
                .Select(item => item.AssessmentId)
                .Distinct()
                .ToList();
            var dimensionWeights = readableAssessmentIds.Count == 0
                ? new List<DimensionWeightRow>()
                : await db.AssessmentDimensions.AsNoTracking()
                    .Where(item => readableAssessmentIds.Contains(item.AssessmentId))
                    .Select(item => new DimensionWeightRow(item.AssessmentId, item.Key, item.Weight))
                    .ToListAsync();

            var readableManagerAttempts = managerAttempts
                .Where(item => readable.Ids.Contains(item.EmployeeId))
                .ToList();
            var storedAnswers = await StoredDimensionAnswerRule.LoadAsync(db, readableAttemptIds);
            var latest = CombineStoredCompetencyScores(
                dimensionScores,
                dimensionWeights,
                readableManagerAttempts,
                employees,
                storedAnswers);

            return latest.Values
                .GroupBy(item => item.EmployeeId)
                .Select(group => new DepartmentManagerScorePerson(
                    group.Key,
                    group.Select(item => item.DepartmentId).First(),
                    group.Average(item => item.Score)))
                .ToList();
        }

        private static void AppendManagerScoreCsv(StringBuilder builder, ReportsAnalyticsSnapshot snapshot)
        {
            if (!string.IsNullOrWhiteSpace(snapshot.ManagerScoreCompareNotice))
                builder.AppendLine(Csv("پوشش", "مقایسه ارزیابی مدیران", snapshot.ManagerScoreCompareNotice, string.Empty));

            foreach (var warning in snapshot.ManagerScoreWarnings)
                builder.AppendLine(Csv("پوشش", warning.DepartmentName, warning.Line, string.Empty));

            if (!string.IsNullOrWhiteSpace(snapshot.ManagerScoreInsufficientNotice))
                builder.AppendLine(Csv("پوشش", "مقایسه ارزیابی مدیران", snapshot.ManagerScoreInsufficientNotice, string.Empty));
            if (!string.IsNullOrWhiteSpace(snapshot.ManagerScoreNeutralNotice))
                builder.AppendLine(Csv("پوشش", "مقایسه ارزیابی مدیران", snapshot.ManagerScoreNeutralNotice, string.Empty));
        }

        private static void AppendManagerScoreText(StringBuilder builder, ReportsAnalyticsSnapshot snapshot)
        {
            if (!string.IsNullOrWhiteSpace(snapshot.ManagerScoreCompareNotice))
                builder.AppendLine("- " + snapshot.ManagerScoreCompareNotice);
            foreach (var warning in snapshot.ManagerScoreWarnings)
                builder.AppendLine("- " + warning.Line);
            if (!string.IsNullOrWhiteSpace(snapshot.ManagerScoreInsufficientNotice))
                builder.AppendLine("- " + snapshot.ManagerScoreInsufficientNotice);
            if (!string.IsNullOrWhiteSpace(snapshot.ManagerScoreNeutralNotice))
                builder.AppendLine("- " + snapshot.ManagerScoreNeutralNotice);
        }

        private static string Csv(string section, string title, string value, string hint)
            => string.Join(",", Escape(section), Escape(title), Escape(value), Escape(hint));

        private static string Escape(string? value)
        {
            var text = value ?? string.Empty;
            if (text.Contains('"') || text.Contains(',') || text.Contains('\n') || text.Contains('\r'))
                return "\"" + text.Replace("\"", "\"\"") + "\"";
            return text;
        }

        private sealed class AnalyticsScope
        {
            public bool CanViewOrganization { get; init; }
            public bool CanViewNineBox { get; init; }
            public string ViewKind { get; init; } = ReportsAnalyticsUiLabels.ViewSelf;
            public string RoleBadge { get; init; } = string.Empty;
            public string ScopeHint { get; init; } = string.Empty;
            public IReadOnlyList<short> ManagedDepartmentIds { get; init; } = Array.Empty<short>();
            public Guid? SelfEmployeeId { get; init; }

            public bool AllowsDepartment(short departmentId)
                => CanViewOrganization || ManagedDepartmentIds.Contains(departmentId);

            public bool AllowsEmployee(Guid employeeId, short? departmentId)
            {
                if (CanViewOrganization)
                    return true;
                if (SelfEmployeeId == employeeId)
                    return true;
                return departmentId is short id && ManagedDepartmentIds.Contains(id);
            }

            public static AnalyticsScope Organization(string view, string badge, string hint, bool canViewNineBox)
                => new()
                {
                    CanViewOrganization = true,
                    CanViewNineBox = canViewNineBox,
                    ViewKind = view,
                    RoleBadge = badge,
                    ScopeHint = hint
                };

            public static AnalyticsScope Departments(string view, string badge, string hint, IReadOnlyList<short> departmentIds)
                => new()
                {
                    CanViewOrganization = false,
                    CanViewNineBox = false,
                    ViewKind = view,
                    RoleBadge = badge,
                    ScopeHint = hint,
                    ManagedDepartmentIds = departmentIds
                };

            public static AnalyticsScope Self(string view, string badge, string hint, Guid? employeeId)
                => new()
                {
                    CanViewOrganization = false,
                    CanViewNineBox = false,
                    ViewKind = view,
                    RoleBadge = string.IsNullOrWhiteSpace(badge) ? ReportsAnalyticsUiLabels.ViewSelf : badge,
                    ScopeHint = hint,
                    SelfEmployeeId = employeeId
                };
        }

        private sealed record EmployeeScopeRow(
            Guid EmployeeId,
            string FirstName,
            string LastName,
            short? DepartmentId,
            string? DepartmentName);

        private sealed record AttemptScopeRow(
            Guid AttemptId,
            Guid EmployeeId,
            Guid AssessmentId,
            string Status,
            DateTime SubmittedAt,
            double? TotalScore,
            Guid? EvaluationCycleId,
            string EvaluationType);

        private sealed record CompetencyScoreRow(
            Guid EmployeeId,
            short? DepartmentId,
            string? DepartmentName,
            string CompetencyCode,
            string CompetencyTitle,
            double Score);

        private sealed record StoredDimensionScoreRow(
            Guid AttemptId,
            string DimensionKey,
            Guid CompetencyId,
            double NormalizedScore,
            string Code,
            string Title);

        private sealed record DimensionWeightRow(
            Guid AssessmentId,
            string Key,
            double Weight);

        private sealed record CompetencyTarget(double TargetScore, bool IsCritical);

        private sealed record CompetencyTargetLoad(
            IReadOnlyDictionary<(Guid EmployeeId, string Code), CompetencyTarget> Targets,
            IReadOnlySet<Guid> NoProfileEmployeeIds,
            IReadOnlySet<Guid> ProfileEmployeeIds,
            IReadOnlySet<Guid> LateJoinerIds,
            bool UsesSnapshotRules)
        {
            public static CompetencyTargetLoad FromLive(
                IReadOnlyDictionary<(Guid EmployeeId, string Code), CompetencyTarget> targets)
                => new(targets, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), false);
        }

        private sealed record LiveTargetLoad(
            IReadOnlyDictionary<(Guid EmployeeId, string Code), CompetencyTarget> Targets,
            IReadOnlySet<Guid> ProfileEmployeeIds);

        private sealed record CriticalGapFigure(int? Count, string Hint);

        private sealed record GapSnapshotNotice(string Combined, string NoProfile, string LateJoiner, string Mixed)
        {
            public static GapSnapshotNotice Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty);
        }

        private sealed record CompetencyScoreLoad(IReadOnlyList<CompetencyScoreRow> Rows, bool EmployeesLeftOut)
        {
            public static CompetencyScoreLoad Empty { get; } = new(Array.Empty<CompetencyScoreRow>(), false);
        }

        private sealed record NineBoxLoad(bool Available, IReadOnlyList<ReportsNineBoxCell> Cells, string Hint);

        private sealed record ManagerScoreCompareLoad(
            string CompareNotice,
            IReadOnlyList<ReportsDepartmentScoreDifferenceWarning> Warnings,
            string InsufficientNotice,
            string NeutralNotice)
        {
            public static ManagerScoreCompareLoad Hidden { get; } = new(
                string.Empty,
                Array.Empty<ReportsDepartmentScoreDifferenceWarning>(),
                string.Empty,
                string.Empty);
        }
    }
}
