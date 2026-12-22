using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class AssessmentAnalyticsServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentAnalyticsService _analytics = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _analytics = new AssessmentAnalyticsService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task GetEmployeeCompetencyProfileAsync_AggregatesLatestAverageCountAndLastAssessedDate()
    {
        var deptId = await SeedDepartmentAsync("فنی");
        var empId = await SeedEmployeeAsync("علی", "رضایی", deptId);
        var compLead = await SeedCompetencyAsync("leadership", "رهبری");
        var compComm = await SeedCompetencyAsync("communication", "ارتباطات");

        var (assessmentId, qLead1, qLead2, qComm, qText) = await SeedTwoDimensionAssessmentAsync(
            "mgr-analytics",
            "ارزیابی مدیران",
            compLead,
            compComm);

        var t1 = new DateTime(2026, 2, 1, 10, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);

        // Attempt 1: leadership = (60*2 + 90*1)/3 = 70, communication = 50, text ignored
        await SeedAttemptAsync(assessmentId, empId, t1, totalScore: 60.0, status: "Completed",
            (qLead1, 60.0), (qLead2, 90.0), (qComm, 50.0), (qText, 100.0));

        // Attempt 2: leadership = (90*2 + 90*1)/3 = 90, communication = 80
        await SeedAttemptAsync(assessmentId, empId, t2, totalScore: 85.0, status: "Completed",
            (qLead1, 90.0), (qLead2, 90.0), (qComm, 80.0));

        // Draft / unsubmitted attempt must be ignored
        await SeedAttemptAsync(assessmentId, empId, submittedAt: null, totalScore: 10.0, status: "Draft",
            (qLead1, 10.0), (qLead2, 10.0), (qComm, 10.0));

        var profile = await _analytics.GetEmployeeCompetencyProfileAsync(empId);

        Assert.Equal(empId, profile.EmployeeId);
        Assert.Equal("علی رضایی", profile.EmployeeName);
        Assert.Equal(deptId, profile.DepartmentId);
        Assert.NotNull(profile.DepartmentName);
        Assert.StartsWith("فنی", profile.DepartmentName!);
        Assert.Equal(2, profile.TotalCompletedAttempts);
        Assert.Equal(72.5, profile.OverallAverageScore);
        Assert.Equal(2, profile.Competencies.Count);

        var comm = Assert.Single(profile.Competencies, item => item.CompetencyCode == "communication");
        Assert.Equal(compComm, comm.CompetencyId);
        Assert.Equal("ارتباطات", comm.CompetencyTitle);
        Assert.Equal(80.0, comm.LatestScore);
        Assert.Equal(65.0, comm.AverageScore);
        Assert.Equal(2, comm.AttemptCount);
        Assert.Equal(t2, comm.LastAssessedAt);

        var lead = Assert.Single(profile.Competencies, item => item.CompetencyCode == "leadership");
        Assert.Equal(compLead, lead.CompetencyId);
        Assert.Equal("رهبری", lead.CompetencyTitle);
        Assert.Equal(90.0, lead.LatestScore);
        Assert.Equal(80.0, lead.AverageScore);
        Assert.Equal(2, lead.AttemptCount);
        Assert.Equal(t2, lead.LastAssessedAt);
    }

    [Fact]
    public async Task GetEmployeeCompetencyProfileAsync_HandlesUnassessedAndMissingOrDeletedEmployee()
    {
        var empId = await SeedEmployeeAsync("سارا", "کریمی", departmentId: null);
        var deletedId = await SeedEmployeeAsync("حذف", "شده", departmentId: null, isDeleted: true);

        var profile = await _analytics.GetEmployeeCompetencyProfileAsync(empId);
        Assert.Equal(empId, profile.EmployeeId);
        Assert.Equal(0, profile.TotalCompletedAttempts);
        Assert.Null(profile.OverallAverageScore);
        Assert.Empty(profile.Competencies);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _analytics.GetEmployeeCompetencyProfileAsync(Guid.Empty));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _analytics.GetEmployeeCompetencyProfileAsync(deletedId));
    }

    [Fact]
    public async Task MatchCandidatesForProjectRoleAsync_RanksMandatoryFirstThenWeightedFitAndRespectsTopN()
    {
        var deptId = await SeedDepartmentAsync("مهندسی");
        var empA = await SeedEmployeeAsync("الف", "عضو", deptId);
        var empB = await SeedEmployeeAsync("ب", "نامزد", deptId);
        var empC = await SeedEmployeeAsync("ج", "نقص‌الزامی", deptId);
        var empD = await SeedEmployeeAsync("د", "بی‌آزمون", deptId);
        var empDeleted = await SeedEmployeeAsync("ه", "حذف‌شده", deptId, isDeleted: true);

        var compTech = await SeedCompetencyAsync("technical-execution", "اجرای فنی");
        var compLead = await SeedCompetencyAsync("leadership", "رهبری");
        var compComm = await SeedCompetencyAsync("communication", "ارتباطات");

        var (assessmentId, qTech, qLead, qComm) = await SeedThreeCompetencyAssessmentAsync(
            "role-fit-eval",
            compTech,
            compLead,
            compComm);

        var now = new DateTime(2026, 4, 1, 9, 0, 0, DateTimeKind.Utc);
        await SeedAttemptAsync(assessmentId, empA, now, 85, "Completed", (qTech, 90), (qLead, 80), (qComm, 70));
        await SeedAttemptAsync(assessmentId, empB, now, 70, "Completed", (qTech, 80), (qLead, 65), (qComm, 60));
        // C has higher weighted average (85.0) than A (83.33), but misses mandatory leadership (55 < 60)
        await SeedAttemptAsync(assessmentId, empC, now, 85, "Completed", (qTech, 100), (qLead, 55), (qComm, 100));
        await SeedAttemptAsync(assessmentId, empDeleted, now, 100, "Completed", (qTech, 100), (qLead, 100), (qComm, 100));

        var projectId = await SeedProjectAsync("PRJ-FIT", "پروژه تطبیق", deptId, ProjectStatuses.Active, 30);
        await SeedProjectMemberAsync(projectId, empA, "Backend Lead", isActive: true);
        await SeedRoleRequirementsAsync(projectId, "Backend Lead",
            ("technical-execution", 75, 3m, true),
            ("leadership", 60, 2m, true),
            ("communication", 50, 1m, false));

        var allRanked = await _analytics.MatchCandidatesForProjectRoleAsync(projectId, "  backend lead  ", topN: 10);

        Assert.Equal(4, allRanked.Count); // deleted employee excluded
        Assert.DoesNotContain(allRanked, item => item.EmployeeId == empDeleted);

        Assert.Equal(new[] { empA, empB, empC, empD }, allRanked.Select(item => item.EmployeeId).ToArray());

        var matchA = allRanked[0];
        Assert.True(matchA.MeetsAllMandatory);
        Assert.True(matchA.IsAlreadyActiveProjectMember);
        Assert.Equal(83.33, matchA.WeightedFitScore);
        Assert.All(matchA.CompetencyBreakdowns, b => Assert.Equal(0.0, b.Gap));

        var matchB = allRanked[1];
        Assert.True(matchB.MeetsAllMandatory);
        Assert.False(matchB.IsAlreadyActiveProjectMember);
        Assert.Equal(71.67, matchB.WeightedFitScore);

        var matchC = allRanked[2];
        Assert.False(matchC.MeetsAllMandatory);
        Assert.Equal(85.0, matchC.WeightedFitScore);
        var leadBreakdownC = Assert.Single(matchC.CompetencyBreakdowns, item => item.CompetencyCode == "leadership");
        Assert.False(leadBreakdownC.IsMet);
        Assert.Equal(55.0, leadBreakdownC.ActualScore);
        Assert.Equal(5.0, leadBreakdownC.Gap);

        var matchD = allRanked[3];
        Assert.False(matchD.MeetsAllMandatory);
        Assert.Equal(0.0, matchD.WeightedFitScore);
        Assert.All(matchD.CompetencyBreakdowns, b =>
        {
            Assert.Null(b.ActualScore);
            Assert.False(b.IsMet);
            Assert.Equal(b.RequiredScore, b.Gap);
        });

        var topTwo = await _analytics.MatchCandidatesForProjectRoleAsync(projectId, "Backend Lead", topN: 2);
        Assert.Equal(new[] { empA, empB }, topTwo.Select(item => item.EmployeeId).ToArray());
    }

    [Fact]
    public async Task MatchCandidatesForProjectRoleAsync_HandlesEmptyRequirementsAndInvalidArguments()
    {
        var projectId = await SeedProjectAsync("PRJ-EMPTY", "پروژه بدون الزام", null, ProjectStatuses.Planned, 0);

        var empty = await _analytics.MatchCandidatesForProjectRoleAsync(projectId, "QA Engineer", topN: 5);
        Assert.Empty(empty);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _analytics.MatchCandidatesForProjectRoleAsync(projectId, "   "));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _analytics.MatchCandidatesForProjectRoleAsync(projectId, "QA Engineer", topN: 0));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _analytics.MatchCandidatesForProjectRoleAsync(999999, "QA Engineer"));
    }

    [Fact]
    public async Task GetProjectCompetencyCoverageAsync_ComputesCoveredUnderThresholdUncoveredAndReadiness()
    {
        var deptId = await SeedDepartmentAsync("محصول");
        var activeMember = await SeedEmployeeAsync("عضو", "فعال", deptId);
        var inactiveMember = await SeedEmployeeAsync("عضو", "غیرفعال", deptId);

        var compTech = await SeedCompetencyAsync("technical-execution", "اجرای فنی");
        var compLead = await SeedCompetencyAsync("leadership", "رهبری");
        var compComm = await SeedCompetencyAsync("communication", "ارتباطات");

        var (assessmentId, qTech, qLead, qComm) = await SeedThreeCompetencyAssessmentAsync(
            "coverage-eval",
            compTech,
            compLead,
            compComm);

        var when = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        // Active member: tech=90 (covers 80), lead=40 (under 80 -> 50% readiness), comm not answered
        await SeedAttemptAsync(assessmentId, activeMember, when, 65, "Completed", (qTech, 90), (qLead, 40));
        // Inactive member has 100 in everything, must be ignored
        await SeedAttemptAsync(assessmentId, inactiveMember, when, 100, "Completed", (qTech, 100), (qLead, 100), (qComm, 100));

        var projectId = await SeedProjectAsync("PRJ-COV", "پروژه پوشش", deptId, ProjectStatuses.Active, 50);
        await SeedProjectMemberAsync(projectId, activeMember, "Developer", isActive: true);
        await SeedProjectMemberAsync(projectId, inactiveMember, "Lead", isActive: false);
        await SeedRoleRequirementsAsync(projectId, "Developer",
            ("technical-execution", 80, 2m, true),
            ("leadership", 80, 1m, true));
        await SeedRoleRequirementsAsync(projectId, "Lead",
            ("communication", 60, 1m, false));

        var coverage = await _analytics.GetProjectCompetencyCoverageAsync(projectId);

        Assert.Equal(projectId, coverage.ProjectId);
        Assert.Equal("PRJ-COV", coverage.ProjectCode);
        Assert.Equal(1, coverage.ActiveMemberCount);
        Assert.Equal(3, coverage.TotalRequirements);
        Assert.Equal(1, coverage.CoveredRequirements);
        Assert.Equal(2, coverage.UncoveredRequirements);
        Assert.False(coverage.MandatoryRequirementsMet);
        // Weighted readiness = (100*2 + 50*1 + 0*1) / 4 = 62.5
        Assert.Equal(62.5, coverage.TeamReadinessScore);

        var techReq = Assert.Single(coverage.Requirements, item => item.CompetencyCode == "technical-execution");
        Assert.True(techReq.IsCovered);
        Assert.Equal(90.0, techReq.BestTeamScore);
        Assert.Equal(1, techReq.CoveringEmployeeCount);
        Assert.Equal(0.0, techReq.Gap);

        var leadReq = Assert.Single(coverage.Requirements, item => item.CompetencyCode == "leadership");
        Assert.False(leadReq.IsCovered);
        Assert.Equal(40.0, leadReq.BestTeamScore);
        Assert.Equal(0, leadReq.CoveringEmployeeCount);
        Assert.Equal(40.0, leadReq.Gap);

        var commReq = Assert.Single(coverage.Requirements, item => item.CompetencyCode == "communication");
        Assert.False(commReq.IsCovered);
        Assert.Null(commReq.BestTeamScore);
        Assert.Equal(0, commReq.CoveringEmployeeCount);
        Assert.Equal(60.0, commReq.Gap);
    }

    [Fact]
    public async Task GetProjectCompetencyCoverageAsync_HandlesNoMembersAndNoRequirements()
    {
        var projectWithReqs = await SeedProjectAsync("PRJ-NOMEM", "بدون عضو", null, ProjectStatuses.Planned, 0);
        await SeedRoleRequirementsAsync(projectWithReqs, "Dev", ("leadership", 70, 1m, true));

        var noMemberCoverage = await _analytics.GetProjectCompetencyCoverageAsync(projectWithReqs);
        Assert.Equal(0, noMemberCoverage.ActiveMemberCount);
        Assert.Equal(1, noMemberCoverage.TotalRequirements);
        Assert.Equal(0, noMemberCoverage.CoveredRequirements);
        Assert.False(noMemberCoverage.MandatoryRequirementsMet);
        Assert.Equal(0.0, noMemberCoverage.TeamReadinessScore);

        var projectNoReqs = await SeedProjectAsync("PRJ-NOREQ", "بدون الزام", null, ProjectStatuses.Active, 10);
        var noReqCoverage = await _analytics.GetProjectCompetencyCoverageAsync(projectNoReqs);
        Assert.Equal(0, noReqCoverage.TotalRequirements);
        Assert.True(noReqCoverage.MandatoryRequirementsMet);
        Assert.Equal(0.0, noReqCoverage.TeamReadinessScore);
    }

    [Fact]
    public async Task CompareEmployeesAsync_And_GetEmployeeScoreTrendAsync_ReturnExpectedAnalytics()
    {
        var deptId = await SeedDepartmentAsync("تحلیل");
        var emp1 = await SeedEmployeeAsync("نگار", "اول", deptId);
        var emp2 = await SeedEmployeeAsync("امیر", "دوم", deptId);
        var deleted = await SeedEmployeeAsync("حذف", "سوم", deptId, isDeleted: true);

        var compLead = await SeedCompetencyAsync("leadership", "رهبری");
        var compComm = await SeedCompetencyAsync("communication", "ارتباطات");

        var (evalA, qLeadA1, qLeadA2, qCommA, _) = await SeedTwoDimensionAssessmentAsync(
            "eval-a", "آزمون الف", compLead, compComm);
        var (evalB, qLeadB1, qLeadB2, qCommB, _) = await SeedTwoDimensionAssessmentAsync(
            "eval-b", "آزمون ب", compLead, compComm);

        var t1 = new DateTime(2026, 1, 10, 8, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 2, 10, 8, 0, 0, DateTimeKind.Utc);
        var t3 = new DateTime(2026, 3, 10, 8, 0, 0, DateTimeKind.Utc);

        await SeedAttemptAsync(evalA, emp1, t1, 60.0, "Completed", (qLeadA1, 60), (qLeadA2, 60), (qCommA, 60));
        await SeedAttemptAsync(evalB, emp1, t2, 80.0, "Completed", (qLeadB1, 80), (qLeadB2, 80), (qCommB, 80));
        await SeedAttemptAsync(evalA, emp1, t3, 75.0, "Completed", (qLeadA1, 90), (qLeadA2, 90), (qCommA, 50));

        await SeedAttemptAsync(evalA, emp2, t1, 50.0, "Completed", (qLeadA1, 50), (qLeadA2, 50));

        var comparison = await _analytics.CompareEmployeesAsync(new[] { emp1, emp2, emp1, deleted, Guid.Empty });
        Assert.Equal(new[] { "communication", "leadership" }, comparison.CompetencyCodes.ToArray());
        Assert.Equal(new[] { emp1, emp2 }, comparison.Employees.Select(item => item.EmployeeId).ToArray());

        Assert.Equal(90.0, comparison.Employees[0].CompetencyScores["leadership"]);
        Assert.Equal(50.0, comparison.Employees[0].CompetencyScores["communication"]);
        Assert.Equal(71.67, comparison.Employees[0].OverallAverageScore);

        Assert.Equal(50.0, comparison.Employees[1].CompetencyScores["leadership"]);
        Assert.False(comparison.Employees[1].CompetencyScores.ContainsKey("communication"));

        var emptyComparison = await _analytics.CompareEmployeesAsync(Array.Empty<Guid>());
        Assert.Empty(emptyComparison.CompetencyCodes);
        Assert.Empty(emptyComparison.Employees);

        var fullTrend = await _analytics.GetEmployeeScoreTrendAsync(emp1);
        Assert.Equal(3, fullTrend.Count);
        Assert.Equal(new[] { t1, t2, t3 }, fullTrend.Select(item => item.CompletedAt).ToArray());
        Assert.Equal(new[] { 60.0, 80.0, 75.0 }, fullTrend.Select(item => item.NormalizedScore).ToArray());
        Assert.Null(fullTrend[0].DeltaFromPrevious);
        Assert.Equal(20.0, fullTrend[1].DeltaFromPrevious);
        Assert.Equal(-5.0, fullTrend[2].DeltaFromPrevious);
        Assert.Equal(180.0, fullTrend[0].RawScore);
        Assert.Equal(300.0, fullTrend[0].MaxScore);

        var filteredTrend = await _analytics.GetEmployeeScoreTrendAsync(emp1, "EVAL-A");
        Assert.Equal(2, filteredTrend.Count);
        Assert.All(filteredTrend, point => Assert.Equal("eval-a", point.AssessmentCode));
        Assert.Null(filteredTrend[0].DeltaFromPrevious);
        Assert.Equal(15.0, filteredTrend[1].DeltaFromPrevious);

        var unassessed = await SeedEmployeeAsync("خالی", "روند", deptId);
        Assert.Empty(await _analytics.GetEmployeeScoreTrendAsync(unassessed));
    }

    [Fact]
    public async Task GetDepartmentAssessmentSummaryAsync_RollsUpEmployeesAttemptsAssignmentsAndProjects()
    {
        var deptA = await SeedDepartmentAsync("فناوری", isActive: true);
        var deptB = await SeedDepartmentAsync("خالی", isActive: true);
        var deptInactive = await SeedDepartmentAsync("غیرفعال", isActive: false);

        var empA1 = await SeedEmployeeAsync("کارمند", "یک", deptA);
        var empA2 = await SeedEmployeeAsync("کارمند", "دو", deptA);
        var empDeleted = await SeedEmployeeAsync("کارمند", "حذف", deptA, isDeleted: true);

        var compLead = await SeedCompetencyAsync("leadership", "رهبری");
        var compComm = await SeedCompetencyAsync("communication", "ارتباطات");
        var (eval1, q1, _, _, _) = await SeedTwoDimensionAssessmentAsync("dept-eval-1", "آزمون ۱", compLead, compComm);
        var (eval2, _, _, _, _) = await SeedTwoDimensionAssessmentAsync("dept-eval-2", "آزمون ۲", compLead, compComm);

        var asOf = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);

        await SeedAttemptAsync(eval1, empA1, asOf.AddDays(-5), 80.0, "Completed", (q1, 80));
        await SeedAttemptAsync(eval1, empA2, asOf.AddDays(-3), 60.0, "Completed", (q1, 60));
        await SeedAttemptAsync(eval1, empDeleted, asOf.AddDays(-2), 100.0, "Completed", (q1, 100));

        // Completed assignment (empA1 already completed eval1) -> not pending/overdue
        await SeedAssignmentAsync(empA1, eval1, asOf.AddDays(-10));
        // Pending assignment (due after asOf)
        await SeedAssignmentAsync(empA1, eval2, asOf.AddDays(5));
        // Overdue assignment (due before asOf)
        await SeedAssignmentAsync(empA2, eval2, asOf.AddDays(-1));
        // Deleted employee assignment -> ignored
        await SeedAssignmentAsync(empDeleted, eval2, asOf.AddDays(-1));

        await SeedProjectAsync("PRJ-D1", "پروژه فعال ۱", deptA, ProjectStatuses.Active, 30);
        await SeedProjectAsync("PRJ-D2", "پروژه فعال ۲", deptA, ProjectStatuses.Active, 70);
        await SeedProjectAsync("PRJ-D3", "پروژه تکمیل‌شده", deptA, ProjectStatuses.Completed, 100);

        var allSummaries = await _analytics.GetDepartmentAssessmentSummaryAsync(departmentId: null, asOfDate: asOf);
        Assert.Equal(2, allSummaries.Count);
        Assert.DoesNotContain(allSummaries, item => item.DepartmentId == deptInactive);

        var sumA = Assert.Single(allSummaries, item => item.DepartmentId == deptA);
        Assert.Equal(2, sumA.ActiveEmployeeCount);
        Assert.Equal(2, sumA.CompletedAttemptCount);
        Assert.Equal(70.0, sumA.AverageNormalizedScore);
        Assert.Equal(1, sumA.PendingAssignmentCount);
        Assert.Equal(1, sumA.OverdueAssignmentCount);
        Assert.Equal(2, sumA.ActiveProjectCount);
        Assert.Equal(50.0, sumA.AverageProjectProgress);

        var sumB = Assert.Single(allSummaries, item => item.DepartmentId == deptB);
        Assert.Equal(0, sumB.ActiveEmployeeCount);
        Assert.Equal(0, sumB.CompletedAttemptCount);
        Assert.Null(sumB.AverageNormalizedScore);
        Assert.Equal(0, sumB.PendingAssignmentCount);
        Assert.Equal(0, sumB.OverdueAssignmentCount);
        Assert.Equal(0, sumB.ActiveProjectCount);
        Assert.Null(sumB.AverageProjectProgress);

        var singleDept = await _analytics.GetDepartmentAssessmentSummaryAsync(deptA, asOf);
        Assert.Single(singleDept);
        Assert.Equal(deptA, singleDept[0].DepartmentId);

        var explicitInactive = await _analytics.GetDepartmentAssessmentSummaryAsync(deptInactive, asOf);
        Assert.Single(explicitInactive);
        Assert.Equal(deptInactive, explicitInactive[0].DepartmentId);
    }

    [Fact]
    public async Task AllMethods_RejectUnauthenticatedAndAllowViewer()
    {
        var deptId = await SeedDepartmentAsync("امنیت");
        var empId = await SeedEmployeeAsync("کاربر", "تست", deptId);
        var projectId = await SeedProjectAsync("PRJ-AUTH", "پروژه مجوز", deptId, ProjectStatuses.Active, 10);

        AuthSession.SignOut();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.GetEmployeeCompetencyProfileAsync(empId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.MatchCandidatesForProjectRoleAsync(projectId, "Dev"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.GetProjectCompetencyCoverageAsync(projectId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.CompareEmployeesAsync(new[] { empId }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.GetEmployeeScoreTrendAsync(empId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _analytics.GetDepartmentAssessmentSummaryAsync());

        SignInViewer();

        var profile = await _analytics.GetEmployeeCompetencyProfileAsync(empId);
        Assert.Equal(empId, profile.EmployeeId);
        Assert.Empty(await _analytics.MatchCandidatesForProjectRoleAsync(projectId, "Dev"));
        Assert.Equal(projectId, (await _analytics.GetProjectCompetencyCoverageAsync(projectId)).ProjectId);
        Assert.Single((await _analytics.CompareEmployeesAsync(new[] { empId })).Employees);
        Assert.Empty(await _analytics.GetEmployeeScoreTrendAsync(empId));
        Assert.Single(await _analytics.GetDepartmentAssessmentSummaryAsync(deptId));
    }

    private async Task<short> SeedDepartmentAsync(string title, bool isActive = true)
    {
        await using var db = _store.Open();
        var dept = new Department
        {
            Title = $"{title}-{++_seq}",
            IsActive = isActive
        };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Guid> SeedEmployeeAsync(
        string firstName,
        string lastName,
        short? departmentId,
        bool isDeleted = false)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var emp = SqlitePersonnelStore.NewEmployee($"200000{seq:D4}", $"analytics-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        emp.IsDeleted = isDeleted;
        db.Employees.Add(emp);

        if (departmentId.HasValue)
        {
            db.EmployeeSupplements.Add(new EmployeeSupplement
            {
                EmployeeSupplementId = Guid.NewGuid(),
                EmployeeId = emp.EmployeeId,
                PositionTitle = "کارشناس",
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = new DateTime(2024, 1, 1),
                Salary = 10000000m,
                PersonnelCode = $"P-{seq:D5}",
                DepartmentId = departmentId
            });
        }

        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var existing = await db.Competencies.FirstOrDefaultAsync(item => item.Code == code);
        if (existing != null)
            return existing.Id;

        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<(Guid AssessmentId, Guid QLead1, Guid QLead2, Guid QComm, Guid QText)> SeedTwoDimensionAssessmentAsync(
        string code,
        string title,
        Guid leadershipCompetencyId,
        Guid communicationCompetencyId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var qLead1 = Guid.NewGuid();
        var qLead2 = Guid.NewGuid();
        var qComm = Guid.NewGuid();
        var qText = Guid.NewGuid();

        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = title,
            Category = "تحلیلی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = new List<AssessmentDimension>
            {
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = leadershipCompetencyId, Key = "lead", Title = "رهبری", Weight = 1 },
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = communicationCompetencyId, Key = "comm", Title = "ارتباطات", Weight = 1 }
            },
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = qLead1, AssessmentId = assessmentId, Code = "Q1", SortOrder = 1, QuestionType = "slider", Text = "رهبری ۱", CountsTowardTotal = true, Weight = 2, DimensionKey = "lead" },
                new() { QuestionId = qLead2, AssessmentId = assessmentId, Code = "Q2", SortOrder = 2, QuestionType = "slider", Text = "رهبری ۲", CountsTowardTotal = true, Weight = 1, DimensionKey = "lead" },
                new() { QuestionId = qComm, AssessmentId = assessmentId, Code = "Q3", SortOrder = 3, QuestionType = "slider", Text = "ارتباطات", CountsTowardTotal = true, Weight = 1, DimensionKey = "comm" },
                new() { QuestionId = qText, AssessmentId = assessmentId, Code = "Q4", SortOrder = 4, QuestionType = "text", Text = "توضیحات", CountsTowardTotal = false, Weight = 1, DimensionKey = "comm" }
            }
        });

        await db.SaveChangesAsync();
        return (assessmentId, qLead1, qLead2, qComm, qText);
    }

    private async Task<(Guid AssessmentId, Guid QTech, Guid QLead, Guid QComm)> SeedThreeCompetencyAssessmentAsync(
        string code,
        Guid techId,
        Guid leadId,
        Guid commId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var qTech = Guid.NewGuid();
        var qLead = Guid.NewGuid();
        var qComm = Guid.NewGuid();

        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code,
            Title = "ارزیابی سه شایستگی",
            Category = "تخصصی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = new List<AssessmentDimension>
            {
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = techId, Key = "tech", Title = "اجرای فنی", Weight = 1 },
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = leadId, Key = "lead", Title = "رهبری", Weight = 1 },
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = commId, Key = "comm", Title = "ارتباطات", Weight = 1 }
            },
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = qTech, AssessmentId = assessmentId, Code = "QT", SortOrder = 1, QuestionType = "slider", Text = "فنی", CountsTowardTotal = true, Weight = 1, DimensionKey = "tech" },
                new() { QuestionId = qLead, AssessmentId = assessmentId, Code = "QL", SortOrder = 2, QuestionType = "slider", Text = "رهبری", CountsTowardTotal = true, Weight = 1, DimensionKey = "lead" },
                new() { QuestionId = qComm, AssessmentId = assessmentId, Code = "QC", SortOrder = 3, QuestionType = "slider", Text = "ارتباطات", CountsTowardTotal = true, Weight = 1, DimensionKey = "comm" }
            }
        });

        await db.SaveChangesAsync();
        return (assessmentId, qTech, qLead, qComm);
    }

    private async Task SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        DateTime? submittedAt,
        double? totalScore,
        string status,
        params (Guid QuestionId, double Score)[] answers)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        var attempt = new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = status,
            StartedAt = (submittedAt ?? DateTime.UtcNow).AddMinutes(-15),
            SubmittedAt = submittedAt,
            TotalScore = totalScore
        };

        foreach (var (questionId, score) in answers)
        {
            attempt.Answers.Add(new AssessmentAnswer
            {
                AnswerId = Guid.NewGuid(),
                AttemptId = attemptId,
                QuestionId = questionId,
                Score = score
            });
        }

        db.AssessmentAttempts.Add(attempt);
        await db.SaveChangesAsync();
    }

    private async Task SeedAssignmentAsync(Guid employeeId, Guid assessmentId, DateTime dueDate)
    {
        await using var db = _store.Open();
        db.AssessmentAssignments.Add(new AssessmentAssignment
        {
            AssignmentId = Guid.NewGuid(),
            EmployeeId = employeeId,
            AssessmentId = assessmentId,
            DueDate = dueDate,
            AssignedAt = dueDate.AddDays(-7),
            AssignedBy = "analytics-test"
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> SeedProjectAsync(
        string code,
        string title,
        short? departmentId,
        string status,
        int progressPercent)
    {
        await using var db = _store.Open();
        var project = new Project
        {
            Code = code,
            Title = title,
            DepartmentId = departmentId,
            Status = status,
            ProgressPercent = progressPercent,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "analytics-test"
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    private async Task SeedProjectMemberAsync(int projectId, Guid employeeId, string roleTitle, bool isActive)
    {
        await using var db = _store.Open();
        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = projectId,
            EmployeeId = employeeId,
            RoleTitle = roleTitle,
            AllocationPercent = 100,
            JoinedAt = DateTime.UtcNow.AddDays(-10),
            LeftAt = isActive ? null : DateTime.UtcNow.AddDays(-1),
            IsActive = isActive
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedRoleRequirementsAsync(
        int projectId,
        string roleTitle,
        params (string CompetencyCode, int MinimumScore, decimal Weight, bool IsMandatory)[] requirements)
    {
        await using var db = _store.Open();
        foreach (var (code, minScore, weight, isMandatory) in requirements)
        {
            db.ProjectRoleRequirements.Add(new ProjectRoleRequirement
            {
                ProjectId = projectId,
                RoleTitle = roleTitle,
                CompetencyCode = code,
                MinimumScore = minScore,
                Weight = weight,
                IsMandatory = isMandatory
            });
        }
        await db.SaveChangesAsync();
    }

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "analytics-hr",
            DisplayName = "تحلیل منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInViewer()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "analytics-viewer",
            DisplayName = "بیننده تحلیل",
            Roles = new[] { AppRoles.Viewer }
        });
    }
}
