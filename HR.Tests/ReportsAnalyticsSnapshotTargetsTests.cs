using System.Data.Common;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Selected-cycle reports read competency gap targets from the cycle snapshot.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ReportsAnalyticsSnapshotTargetsTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private ReportsAnalyticsWorkspaceService _workspace = null!;
    private EvaluationCycleService _cycles = null!;
    private EvaluationCyclesWorkspaceService _cycleWorkspace = null!;
    private JobProfileService _profiles = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new ReportsAnalyticsWorkspaceService(_store.Factory());
        _cycles = new EvaluationCycleService(_store.Factory());
        _cycleWorkspace = new EvaluationCyclesWorkspaceService(_store.Factory());
        _profiles = new JobProfileService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task OldCycleWithoutSnapshot_KeepsPinnedLiveGapKpiSummaryAndCsv()
    {
        var seeded = await SeedPinnedOldCycleAsync();
        await using (var db = _store.Open())
            Assert.Equal(0, await db.EvaluationCycleSnapshots.CountAsync(item => item.EvaluationCycleId == seeded.CycleId));

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });
        var csv = _workspace.BuildCsv(snapshot);
        var bytes = _workspace.BuildCsvUtf8Bom(snapshot);
        var text = _workspace.BuildTextSummary(snapshot);

        Assert.Equal(2, snapshot.Headcount);
        Assert.Equal(2, snapshot.EvaluatedCount);
        Assert.Equal(100, snapshot.CompletionRate);
        Assert.Equal(69.75, snapshot.AverageCompetencyScore);
        Assert.Equal(1, snapshot.CriticalGapCount);
        Assert.Equal(0, snapshot.HighPotentialCount);
        Assert.Equal(0, snapshot.ActiveProjectCount);
        Assert.Equal(string.Empty, snapshot.CompetencyAccessNotice);
        Assert.Equal(string.Empty, snapshot.GapSnapshotNotice);
        Assert.Equal("۲ / ۲", snapshot.Kpis.Single(item => item.Title == "کارکنان ارزیابی‌شده").ValueLabel);
        Assert.Equal("۶۹.۷۵", snapshot.Kpis.Single(item => item.Title == "میانگین نمره شایستگی").ValueLabel);
        Assert.Equal("۱", snapshot.Kpis.Single(item => item.Title == "شکاف‌های بحرانی").ValueLabel);
        Assert.Equal("۰", snapshot.Kpis.Single(item => item.Title == "استعداد بالا / نه‌خانه").ValueLabel);

        Assert.Equal(2, snapshot.Gaps.Count);
        var leadership = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal("رهبری", leadership.CompetencyTitle);
        Assert.Equal("فناوری", leadership.DepartmentName);
        Assert.Equal(69, leadership.AverageScore);
        Assert.Equal(80, leadership.TargetScore);
        Assert.Equal(11, leadership.Gap);
        Assert.Equal(2, leadership.AssessedCount);
        Assert.Equal(1, leadership.BelowTargetCount);
        Assert.True(leadership.IsCriticalRequirement);
        Assert.Equal(ReportsAnalyticsUiLabels.SeverityCritical, leadership.Severity);
        Assert.Equal(string.Empty, leadership.SnapshotBasisLabel);
        var communication = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "communication");
        Assert.Equal(70.5, communication.AverageScore);
        Assert.Equal(70, communication.TargetScore);
        Assert.Equal(0, communication.Gap);
        Assert.Equal(2, communication.AssessedCount);
        Assert.Equal(1, communication.BelowTargetCount);
        Assert.False(communication.IsCriticalRequirement);
        Assert.Equal(ReportsAnalyticsUiLabels.SeverityCovered, communication.Severity);
        Assert.Equal(ReportsAnalyticsUiLabels.GapCaption, leadership.GapCaption);
        Assert.Equal(ReportsAnalyticsUiLabels.GapCaption, communication.GapCaption);
        Assert.Contains(": شکاف ۱۱ · شدت بحرانی", text);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.TargetedGapCaption, text);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.MixedGapNotice, text);

        Assert.Equal(PinnedCsv, csv);
        Assert.Equal(PinnedCsvBytesHex, Convert.ToHexString(bytes));
        Assert.Equal(PinnedText, text);
        Assert.Equal(PinnedText, snapshot.TextSummary);
        Assert.DoesNotContain("شناسنامه شغلی در این دوره ندارند", csv);
        Assert.DoesNotContain("خارج از اسنپ‌شات دوره", csv);
    }

    [Fact]
    public async Task NoCycleSelected_UsesLiveTargetsEvenWhenSnapshotExists()
    {
        var seeded = await SeedProfileCycleAsync(requiredLevel: 4, isCritical: true, leadScore: 90, commScore: 86);
        await _profiles.SetCompetencyRequirementsAsync(seeded.ProfileId, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = seeded.LeadId, RequiredLevel = 2, IsCritical = false }
        });

        var all = await _workspace.LoadSnapshotAsync();
        var leadership = Assert.Single(all.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(40, leadership.TargetScore);
        Assert.False(leadership.IsCriticalRequirement);
        Assert.Equal(string.Empty, all.GapSnapshotNotice);

        var selected = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });
        var snapshotLeadership = Assert.Single(selected.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(80, snapshotLeadership.TargetScore);
        Assert.True(snapshotLeadership.IsCriticalRequirement);
    }

    [Fact]
    public async Task SnapshotTargets_IgnoreLaterLiveRequirementAndAssignmentChanges()
    {
        var seeded = await SeedProfileCycleAsync(requiredLevel: 4, isCritical: true, leadScore: 70, commScore: 70);
        var other = await _profiles.CreateJobProfileAsync(Profile("JP-NEW", "شغل تازه"));
        await _profiles.SetCompetencyRequirementsAsync(other.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = seeded.LeadId, RequiredLevel = 1, IsCritical = false }
        });

        await _profiles.SetCompetencyRequirementsAsync(seeded.ProfileId, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = seeded.LeadId, RequiredLevel = 2, IsCritical = false }
        });
        await _profiles.SetActiveAsync(seeded.ProfileId, false);
        await using (var db = _store.Open())
        {
            var assignment = await db.EmployeeJobAssignments.SingleAsync(item => item.EmployeeId == seeded.EmployeeId);
            assignment.EffectiveTo = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        await AssignAsync(seeded.EmployeeId, other.Id);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });
        var leadership = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(80, leadership.TargetScore);
        Assert.True(leadership.IsCriticalRequirement);
        Assert.Equal(10, leadership.Gap);
        var communication = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "communication");
        Assert.Null(communication.TargetScore);
        Assert.Null(communication.Gap);
        Assert.Null(communication.BelowTargetCount);
        Assert.Equal(ReportsAnalyticsUiLabels.SeverityNoTarget, communication.Severity);
        Assert.Contains("شناسنامه دارد اما برای این شایستگی سطح تعیین نشده است", communication.SnapshotBasisLabel);
    }

    [Fact]
    public async Task EmployeeInSnapshotWithoutProfile_IsLeftOutAndNeverUsesTarget70()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var withProfile = await SeedEmployeeAsync("علی", "رضایی", dept);
        var withoutProfile = await SeedEmployeeAsync("سارا", "کریمی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-HAS", lead, 5, true);
        await AssignAsync(withProfile, profile.Id);
        var cycle = await ActivateCycleAsync("CYC-NOP", "بدون شناسنامه");
        await SeedAttemptAsync(assessment, withProfile, cycle, 90, 90, 90);
        await SeedAttemptAsync(assessment, withoutProfile, cycle, 40, 40, 40);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        var leadership = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(2, leadership.AssessedCount);
        Assert.Equal(65, leadership.AverageScore);
        Assert.Equal(100, leadership.TargetScore);
        Assert.NotEqual(70, leadership.TargetScore);
        Assert.Equal(10, leadership.Gap);
        Assert.NotEqual(leadership.TargetScore - leadership.AverageScore, leadership.Gap);
        Assert.Equal(1, leadership.BelowTargetCount);
        Assert.Equal(ReportsAnalyticsUiLabels.TargetedGapCaption, leadership.GapCaption);
        Assert.Contains("۱ نفر شناسنامه شغلی در این دوره ندارد", leadership.SnapshotBasisLabel);
        Assert.Equal("۱ نفر شناسنامه شغلی در این دوره ندارد.", snapshot.GapSnapshotNoProfileNotice);
        Assert.Contains(snapshot.GapSnapshotNoProfileNotice, snapshot.GapSnapshotNotice);
        Assert.DoesNotContain("رضایی", snapshot.GapSnapshotNotice);
        Assert.DoesNotContain("کریمی", snapshot.GapSnapshotNotice);
        Assert.Equal(2, snapshot.Headcount);
        Assert.Equal(2, snapshot.EvaluatedCount);
        Assert.Equal(65, snapshot.AverageCompetencyScore);
        var coverage = Assert.Single(snapshot.Coverage);
        Assert.Equal(2, coverage.Headcount);
        Assert.Equal(2, coverage.AssessedCount);
    }

    [Fact]
    public async Task EveryoneLeftOutForNoJobProfile_EmptyGapsWithNoticeAndNoEmptyClaim()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var first = await SeedEmployeeAsync("علی", "رضایی", dept);
        var second = await SeedEmployeeAsync("سارا", "کریمی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var cycle = await ActivateCycleAsync("CYC-ALLNOP", "همه بدون شناسنامه");
        await SeedAttemptAsync(assessment, first, cycle, 90, 90, 86);
        await SeedAttemptAsync(assessment, second, cycle, 52, 48, 55);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        Assert.NotEmpty(snapshot.Gaps);
        Assert.All(snapshot.Gaps, item =>
        {
            Assert.Null(item.TargetScore);
            Assert.Null(item.Gap);
            Assert.Null(item.BelowTargetCount);
            Assert.Equal(ReportsAnalyticsUiLabels.SeverityNoTarget, item.Severity);
            Assert.Contains("شناسنامه شغلی در این دوره ندارد", item.SnapshotBasisLabel);
        });
        Assert.Equal("۲ نفر شناسنامه شغلی در این دوره ندارد.", snapshot.GapSnapshotNoProfileNotice);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.EmptyGaps, snapshot.TextSummary);
        Assert.Contains(snapshot.GapSnapshotNoProfileNotice, snapshot.TextSummary);
        Assert.DoesNotContain("شکاف ۰", snapshot.TextSummary);
        Assert.Equal(2, snapshot.Headcount);
        Assert.Equal(69.75, snapshot.AverageCompetencyScore);
        Assert.Null(snapshot.CriticalGapCount);
        Assert.Equal(ReportsAnalyticsUiLabels.CriticalGapsUnavailableHint, snapshot.CriticalGapHint);
        var csv = _workspace.BuildCsv(snapshot);
        Assert.Contains("شکاف,شایستگی,دپارتمان,میانگین,هدف,شکاف,شدت,تعداد ارزیابی‌شده,تعداد زیر هدف", csv);
        Assert.Contains(snapshot.GapSnapshotNoProfileNotice, csv);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.EmptyGaps, csv);
        Assert.DoesNotContain(",۷۰,", csv);
    }

    [Fact]
    public async Task LateJoiner_KeepsLiveGapAndShowsLabelWithCount()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var original = await SeedEmployeeAsync("علی", "رضایی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-ORIG", lead, 4, true);
        await AssignAsync(original, profile.Id);
        var cycle = await ActivateCycleAsync("CYC-LATE", "پیوستن بعدی");
        await SeedAttemptAsync(assessment, original, cycle, 90, 90, 86);

        var later = await SeedEmployeeAsync("سارا", "کریمی", dept);
        var live = await CreateProfileAsync("JP-LIVE", lead, 3, false);
        await AssignAsync(later, live.Id);
        await SeedAttemptAsync(assessment, later, cycle, 50, 50, 50);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        var leadership = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(2, leadership.AssessedCount);
        Assert.Equal(70, leadership.AverageScore);
        Assert.Equal(70, leadership.TargetScore);
        Assert.Equal(0, leadership.Gap);
        Assert.Equal(1, leadership.BelowTargetCount);
        Assert.Contains("۱ نفر خارج از اسنپ‌شات دوره، بر اساس شغل فعلی", leadership.SnapshotBasisLabel);
        Assert.Equal(ReportsAnalyticsUiLabels.GapCaption, leadership.GapCaption);
        Assert.True(leadership.HasSnapshotBasisLabel);
        Assert.Equal("۱ نفر خارج از اسنپ‌شات دوره، بر اساس شغل فعلی.", snapshot.GapSnapshotLateJoinerNotice);
        Assert.Contains(snapshot.GapSnapshotLateJoinerNotice, snapshot.TextSummary);
        Assert.DoesNotContain("کریمی", snapshot.GapSnapshotNotice);
    }

    [Fact]
    public async Task MixedDepartment_UsesSamePeopleForAverageTargetAndCounts()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var withProfile = await SeedEmployeeAsync("علی", "رضایی", dept);
        var withoutProfile = await SeedEmployeeAsync("مینا", "نوری", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var snapshotProfile = await CreateProfileAsync("JP-MIX", lead, 4, true);
        await AssignAsync(withProfile, snapshotProfile.Id);
        var cycle = await ActivateCycleAsync("CYC-MIX", "ترکیبی");
        await SeedAttemptAsync(assessment, withProfile, cycle, 90, 90, 90);
        await SeedAttemptAsync(assessment, withoutProfile, cycle, 40, 40, 40);

        var late = await SeedEmployeeAsync("سارا", "کریمی", dept);
        var live = await CreateProfileAsync("JP-LATE", lead, 3, false);
        await AssignAsync(late, live.Id);
        await SeedAttemptAsync(assessment, late, cycle, 50, 50, 50);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        var leadership = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(3, leadership.AssessedCount);
        Assert.Equal(60, leadership.AverageScore);
        Assert.Equal(70, leadership.TargetScore);
        Assert.Equal(0, leadership.Gap);
        Assert.NotEqual(leadership.TargetScore - leadership.AverageScore, leadership.Gap);
        Assert.Equal(1, leadership.BelowTargetCount);
        Assert.Equal(ReportsAnalyticsUiLabels.TargetedGapCaption, leadership.GapCaption);
        Assert.Contains("۱ نفر شناسنامه شغلی در این دوره ندارد", leadership.SnapshotBasisLabel);
        Assert.Contains("۱ نفر خارج از اسنپ‌شات دوره، بر اساس شغل فعلی", leadership.SnapshotBasisLabel);
        Assert.Equal("۱ نفر شناسنامه شغلی در این دوره ندارد.", snapshot.GapSnapshotNoProfileNotice);
        Assert.Contains(ReportsAnalyticsUiLabels.MixedGapNotice, snapshot.GapSnapshotNotice);
        Assert.Contains("شکاف افراد دارای هدف", snapshot.TextSummary);
        Assert.Equal("۱ نفر خارج از اسنپ‌شات دوره، بر اساس شغل فعلی.", snapshot.GapSnapshotLateJoinerNotice);
        Assert.Equal(3, snapshot.Headcount);
        Assert.Equal(60, snapshot.AverageCompetencyScore);
    }

    [Fact]
    public async Task OtherCycleSnapshot_IsNotUsed()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var employee = await SeedEmployeeAsync("علی", "رضایی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var firstProfile = await CreateProfileAsync("JP-C1", lead, 4, true);
        var firstAssignment = await AssignAsync(employee, firstProfile.Id);
        var first = await ActivateCycleAsync("CYC-ONE", "چرخه یک");
        await SeedAttemptAsync(assessment, employee, first, 70, 70, 70);

        await using (var db = _store.Open())
        {
            var assignment = await db.EmployeeJobAssignments.SingleAsync(item => item.Id == firstAssignment);
            assignment.EffectiveTo = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        var secondProfile = await CreateProfileAsync("JP-C2", lead, 2, false);
        await AssignAsync(employee, secondProfile.Id);
        var second = await ActivateCycleAsync("CYC-TWO", "چرخه دو");
        await SeedAttemptAsync(assessment, employee, second, 70, 70, 70);

        var firstReport = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = first });
        var secondReport = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = second });
        Assert.Equal(80, Assert.Single(firstReport.Gaps, item => item.CompetencyCode == "leadership").TargetScore);
        Assert.Equal(40, Assert.Single(secondReport.Gaps, item => item.CompetencyCode == "leadership").TargetScore);
    }

    [Fact]
    public async Task DepartmentManagerScope_NoticesIgnorePeopleOutsideScope()
    {
        var deptA = await SeedDepartmentAsync("فناوری");
        var deptB = await SeedDepartmentAsync("مالی");
        var managerId = await SeedEmployeeAsync("مدیر", "فناوری", deptA);
        await SetDepartmentManagerAsync(deptA, managerId);
        var inside = await SeedEmployeeAsync("علی", "رضایی", deptA);
        var outside = await SeedEmployeeAsync("سارا", "کریمی", deptB);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var cycle = await ActivateCycleAsync("CYC-SCOPE", "محدوده");
        await SeedAttemptAsync(assessment, inside, cycle, 40, 40, 40);
        await SeedAttemptAsync(assessment, outside, cycle, 12.34, 12.34, 12.34);
        await SeedAttemptAsync(assessment, managerId, cycle, 55, 55, 55);

        SignInDepartmentManager(managerId);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        Assert.Equal(2, snapshot.Headcount);
        Assert.Equal("۲ نفر شناسنامه شغلی در این دوره ندارد.", snapshot.GapSnapshotNoProfileNotice);
        Assert.DoesNotContain("۳ نفر", snapshot.GapSnapshotNotice);
        Assert.DoesNotContain("کریمی", snapshot.TextSummary);
        Assert.DoesNotContain("۱۲.۳۴", snapshot.TextSummary);
        Assert.DoesNotContain("مالی", string.Join(",", snapshot.Gaps.Select(item => item.DepartmentName)));
        Assert.All(snapshot.Coverage, item => Assert.Equal(deptA, item.DepartmentId));
        var csv = _workspace.BuildCsv(snapshot);
        Assert.DoesNotContain("کریمی", csv);
        Assert.DoesNotContain("۱۲.۳۴", csv);
        Assert.DoesNotContain("مالی", csv);
        Assert.Contains(snapshot.GapSnapshotNoProfileNotice, csv);
    }

    [Fact]
    public async Task DepartmentManager_ReaderReceivesOnlyReadableEmployeeIds()
    {
        var deptA = await SeedDepartmentAsync("فناوری");
        var deptB = await SeedDepartmentAsync("مالی");
        var managerId = await SeedEmployeeAsync("مدیر", "فناوری", deptA);
        await SetDepartmentManagerAsync(deptA, managerId);
        var inside = await SeedEmployeeAsync("علی", "رضایی", deptA);
        var outside = await SeedEmployeeAsync("سارا", "کریمی", deptB);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-READ", lead, 4, true);
        await AssignAsync(managerId, profile.Id);
        await AssignAsync(inside, profile.Id);
        await AssignAsync(outside, profile.Id);
        var cycle = await ActivateCycleAsync("CYC-READ", "خواندن");
        await SeedAttemptAsync(assessment, managerId, cycle, 80, 80, 80);
        await SeedAttemptAsync(assessment, inside, cycle, 70, 70, 70);
        await SeedAttemptAsync(assessment, outside, cycle, 12.34, 12.34, 12.34);

        SignInDepartmentManager(managerId);

        var capture = new ParameterCaptureInterceptor();
        var workspace = new ReportsAnalyticsWorkspaceService(_store.Factory(capture));
        var snapshot = await workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });

        var readerCommands = capture.Commands
            .Where(item => item.Sql.Contains("EvaluationCycleEmployeeSnapshot", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(readerCommands);
        var readerIds = readerCommands.SelectMany(item => item.Guids).ToHashSet();
        Assert.Contains(managerId, readerIds);
        Assert.Contains(inside, readerIds);
        Assert.DoesNotContain(outside, readerIds);
        Assert.DoesNotContain(outside.ToString(), string.Join(",", capture.Commands.SelectMany(item => item.Guids)));

        Assert.Equal(2, snapshot.Headcount);
        Assert.All(snapshot.Gaps, item => Assert.Equal(2, item.AssessedCount));
        Assert.DoesNotContain(snapshot.Gaps, item => item.AverageScore == 12.34);
        Assert.Equal(string.Empty, snapshot.GapSnapshotNotice);
        Assert.DoesNotContain("کریمی", snapshot.TextSummary);
        Assert.DoesNotContain("۱۲.۳۴", snapshot.TextSummary);
        var csv = workspace.BuildCsv(snapshot);
        Assert.DoesNotContain("کریمی", csv);
        Assert.DoesNotContain("۱۲.۳۴", csv);
        Assert.DoesNotContain(outside.ToString(), csv);
    }

    [Fact]
    public async Task Csv_CarriesNoticeLinesAndKeepsGapHeader()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var withProfile = await SeedEmployeeAsync("علی", "رضایی", dept);
        var withoutProfile = await SeedEmployeeAsync("مینا", "نوری", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-CSV", lead, 4, true);
        await AssignAsync(withProfile, profile.Id);
        var cycle = await ActivateCycleAsync("CYC-CSV", "خروجی");
        await SeedAttemptAsync(assessment, withProfile, cycle, 90, 90, 86);
        await SeedAttemptAsync(assessment, withoutProfile, cycle, 40, 40, 40);
        var late = await SeedEmployeeAsync("سارا", "کریمی", dept);
        await AssignAsync(late, profile.Id);
        await SeedAttemptAsync(assessment, late, cycle, 50, 50, 50);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        var csv = _workspace.BuildCsv(snapshot);
        Assert.Contains("شکاف,شایستگی,دپارتمان,میانگین,هدف,شکاف,شدت,تعداد ارزیابی‌شده,تعداد زیر هدف", csv);
        Assert.Contains("شکاف,اسنپ‌شات," + snapshot.GapSnapshotNoProfileNotice + ",", csv);
        Assert.Contains("شکاف,اسنپ‌شات," + snapshot.GapSnapshotLateJoinerNotice + ",", csv);
        Assert.DoesNotContain("رضایی", snapshot.GapSnapshotNotice);
        Assert.DoesNotContain("کریمی", snapshot.GapSnapshotNotice);
        Assert.DoesNotContain("نوری", snapshot.GapSnapshotNotice);
        var headerIndex = csv.IndexOf("شکاف,شایستگی,دپارتمان,میانگین,هدف,شکاف,شدت,تعداد ارزیابی‌شده,تعداد زیر هدف", StringComparison.Ordinal);
        var noticeIndex = csv.IndexOf("شکاف,اسنپ‌شات,", StringComparison.Ordinal);
        Assert.True(noticeIndex >= 0 && noticeIndex < headerIndex);
    }

    [Fact]
    public async Task CompetencyAccessLimited_KeepsExistingNoticeAndBehaviour()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var managerId = await SeedEmployeeAsync("مدیر", "فناوری", dept);
        await SetDepartmentManagerAsync(dept, managerId);
        var other = await SeedEmployeeAsync("علی", "رضایی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-ACC", lead, 4, true);
        await AssignAsync(managerId, profile.Id);
        await AssignAsync(other, profile.Id);
        var cycle = await ActivateCycleAsync("CYC-ACC", "دسترسی");
        await SeedAttemptAsync(assessment, managerId, cycle, 52, 48, 55);
        await SeedAttemptAsync(assessment, other, cycle, 88, 90, 86);

        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "limited",
            DisplayName = "محدود",
            EmployeeId = managerId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.ReportsRead, PermissionKeys.ReportsExport }, lastAdminSafety: false);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        Assert.Null(snapshot.CriticalGapCount);
        Assert.Contains(snapshot.Gaps, item => item.AssessedCount == 1);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.TextSummary);
        Assert.Contains(ReportsAnalyticsUiLabels.CompetencyAccessNotice, _workspace.BuildCsv(snapshot));
    }

    [Fact]
    public async Task ProfileWithoutCompetencyLevel_IsNotDescribedAsMissingProfile()
    {
        var seeded = await SeedProfileCycleAsync(requiredLevel: 4, isCritical: true, leadScore: 70, commScore: 55);
        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });
        var communication = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "communication");
        Assert.Null(communication.TargetScore);
        Assert.Contains("شناسنامه دارد اما برای این شایستگی سطح تعیین نشده است", communication.SnapshotBasisLabel);
        Assert.DoesNotContain("شناسنامه شغلی در این دوره ندارد", communication.SnapshotBasisLabel);
        Assert.Equal(string.Empty, snapshot.GapSnapshotNoProfileNotice);
    }

    [Fact]
    public async Task PartialCriticalFigure_ShowsCountAndLeftOutPeople()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var withProfile = await SeedEmployeeAsync("علی", "رضایی", dept);
        var withoutProfile = await SeedEmployeeAsync("سارا", "کریمی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-PART", lead, 5, true);
        await AssignAsync(withProfile, profile.Id);
        var cycle = await ActivateCycleAsync("CYC-PART", "بخشی");
        await SeedAttemptAsync(assessment, withProfile, cycle, 40, 40, 40);
        await SeedAttemptAsync(assessment, withoutProfile, cycle, 90, 90, 90);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        Assert.NotNull(snapshot.CriticalGapCount);
        Assert.True(snapshot.CriticalGapCount > 0);
        Assert.Contains("۲ نفر در شمارش شکاف بحرانی نیامده‌اند.", snapshot.CriticalGapHint);
    }

    [Fact]
    public async Task PersonWithoutScoreOrProfile_CountsOnlyInNotice()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var scored = await SeedEmployeeAsync("علی", "رضایی", dept);
        var unscored = await SeedEmployeeAsync("سارا", "کریمی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-NOTE", lead, 4, true);
        await AssignAsync(scored, profile.Id);
        var cycle = await ActivateCycleAsync("CYC-NOTE", "بدون نمره");
        await SeedAttemptAsync(assessment, scored, cycle, 90, 90, 86);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        Assert.Equal("۱ نفر شناسنامه شغلی در این دوره ندارد.", snapshot.GapSnapshotNoProfileNotice);
        Assert.All(snapshot.Gaps, item => Assert.Equal(1, item.AssessedCount));
        Assert.DoesNotContain("کریمی", snapshot.GapSnapshotNotice);
        _ = unscored;
    }

    [Fact]
    public async Task AccessLimitedUser_LearnsNothingAboutUnreadablePeople()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var managerId = await SeedEmployeeAsync("مدیر", "فناوری", dept);
        await SetDepartmentManagerAsync(dept, managerId);
        var other = await SeedEmployeeAsync("علی", "رضایی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var cycle = await ActivateCycleAsync("CYC-HIDE", "پنهان");
        await SeedAttemptAsync(assessment, managerId, cycle, 52, 48, 55);
        await SeedAttemptAsync(assessment, other, cycle, 88, 90, 86);

        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "limited-hide",
            DisplayName = "محدود",
            EmployeeId = managerId,
            Roles = Array.Empty<string>()
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.ReportsRead, PermissionKeys.ReportsExport }, lastAdminSafety: false);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        Assert.Equal(ReportsAnalyticsUiLabels.CompetencyAccessNotice, snapshot.CompetencyAccessNotice);
        Assert.Equal("۱ نفر شناسنامه شغلی در این دوره ندارد.", snapshot.GapSnapshotNoProfileNotice);
        Assert.DoesNotContain("۲ نفر", snapshot.GapSnapshotNotice);
        Assert.DoesNotContain("رضایی", snapshot.GapSnapshotNotice);
        Assert.DoesNotContain("رضایی", snapshot.TextSummary);
        Assert.DoesNotContain("۹۰", _workspace.BuildCsv(snapshot));
    }

    [Fact]
    public async Task Csv_LeavesTargetGapAndBelowEmptyWhenRowHasNoTarget()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var employee = await SeedEmployeeAsync("علی", "رضایی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var cycle = await ActivateCycleAsync("CYC-EMPTY", "بدون هدف");
        await SeedAttemptAsync(assessment, employee, cycle, 80, 80, 70);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        var csv = _workspace.BuildCsv(snapshot);
        Assert.Contains("شکاف,شایستگی,دپارتمان,میانگین,هدف,شکاف,شدت,تعداد ارزیابی‌شده,تعداد زیر هدف", csv);
        var leadership = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(string.Empty, leadership.TargetCsv);
        Assert.Equal(string.Empty, leadership.GapCsv);
        Assert.Equal(string.Empty, leadership.BelowTargetCsv);
        Assert.Contains("شکاف,رهبری,فناوری,۸۰,,,بدون هدف,۱,", csv);
    }

    [Fact]
    public async Task RowsWithoutTarget_SortAfterRowsWithTarget()
    {
        var seeded = await SeedProfileCycleAsync(requiredLevel: 4, isCritical: false, leadScore: 90, commScore: 40);
        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleId });
        Assert.Equal("leadership", snapshot.Gaps[0].CompetencyCode);
        Assert.NotNull(snapshot.Gaps[0].TargetScore);
        Assert.Equal("communication", snapshot.Gaps[^1].CompetencyCode);
        Assert.Null(snapshot.Gaps[^1].TargetScore);
    }

    [Fact]
    public async Task MixedRowWording_AndFullTargetRowKeepsPlainGapCaption()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var withProfile = await SeedEmployeeAsync("علی", "رضایی", dept);
        var withoutProfile = await SeedEmployeeAsync("سارا", "کریمی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-WORD", lead, 4, false);
        await AssignAsync(withProfile, profile.Id);
        await using (var db = _store.Open())
        {
            // communication stays without a required level on this profile
        }

        var cycle = await ActivateCycleAsync("CYC-WORD", "واژه‌ها");
        await SeedAttemptAsync(assessment, withProfile, cycle, 90, 90, 90);
        await SeedAttemptAsync(assessment, withoutProfile, cycle, 40, 40, 40);

        var snapshot = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = cycle });
        var mixed = Assert.Single(snapshot.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(ReportsAnalyticsUiLabels.TargetedGapCaption, mixed.GapCaption);
        Assert.Contains("شکاف افراد دارای هدف", snapshot.TextSummary);
        Assert.Contains(ReportsAnalyticsUiLabels.MixedGapNotice, snapshot.TextSummary);
        Assert.Contains(ReportsAnalyticsUiLabels.MixedGapNotice, _workspace.BuildCsv(snapshot));

        var onlyTargeted = await SeedProfileCycleAsync(requiredLevel: 4, isCritical: true, leadScore: 70, commScore: 70);
        var full = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = onlyTargeted.CycleId });
        var leadership = Assert.Single(full.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Equal(ReportsAnalyticsUiLabels.GapCaption, leadership.GapCaption);
        Assert.Contains(": شکاف ", full.TextSummary);
        Assert.DoesNotContain(ReportsAnalyticsUiLabels.TargetedGapCaption, full.TextSummary);
        Assert.Equal(string.Empty, full.GapSnapshotMixedNotice);
    }

    [Fact]
    public async Task QueryCount_SnapshotPathFixed_AndNoSnapshotAddsAtMostOne()
    {
        var old = await SeedPinnedOldCycleAsync();
        var noSnapshotCount = await CountLoadCommandsAsync(old.CycleId, departmentId: null);
        Assert.Equal(23, noSnapshotCount);

        var few = await SeedEmployeesWithSnapshotAsync(2, "کم", "JP-Q2", "CYC-Q2");
        var many = await SeedEmployeesWithSnapshotAsync(50, "زیاد", "JP-Q50", "CYC-Q50");
        var fewCount = await CountLoadCommandsAsync(few.CycleId, few.DepartmentId);
        var manyCount = await CountLoadCommandsAsync(many.CycleId, many.DepartmentId);
        Assert.Equal(fewCount, manyCount);
        Assert.Equal(25, fewCount);
    }

    [Fact]
    public void Page_ShowsSnapshotNoticeAndRowLabel()
    {
        var root = FindRepoRoot();
        var pageXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ReportsAnalyticsPage.xaml"));
        var pageCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ReportsAnalyticsPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "ReportsAnalyticsWorkspaceService.cs"));
        Assert.Contains("x:Name=\"GapSnapshotNoticeText\"", pageXaml);
        Assert.Contains("SnapshotBasisLabel", pageXaml);
        Assert.Contains("HasSnapshotBasisLabel", pageXaml);
        Assert.Contains("GapSnapshotNoticeText.Text = snapshot.GapSnapshotNotice", pageCode);
        Assert.Contains("LoadForReadableEmployeesAsync", workspace);
        Assert.Contains("GapCaption", pageXaml);
        Assert.DoesNotContain("RecommendationsWorkspaceService", workspace);
    }

    private async Task<int> CountLoadCommandsAsync(Guid cycleId, short? departmentId)
    {
        var recorder = new RecordingInterceptor();
        var workspace = new ReportsAnalyticsWorkspaceService(_store.Factory(recorder));
        recorder.CommandTexts.Clear();
        await workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter
        {
            EvaluationCycleId = cycleId,
            DepartmentId = departmentId
        });
        return recorder.CommandTexts.Count;
    }

    private async Task<PinnedSeed> SeedPinnedOldCycleAsync()
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var empA = await SeedEmployeeAsync("علی", "رضایی", dept);
        var empB = await SeedEmployeeAsync("سارا", "کریمی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-PIN", lead, 4, true);
        await AssignAsync(empA, profile.Id);
        await AssignAsync(empB, profile.Id);
        var cycle = await _cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-OLD",
            Title = "دوره قدیمی",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        await using (var db = _store.Open())
        {
            var row = await db.EvaluationCycles.SingleAsync(item => item.Id == cycle.Id);
            row.Status = EvaluationCycleStatuses.Active;
            await db.SaveChangesAsync();
        }

        await SeedAttemptAsync(assessment, empA, cycle.Id, 88, 90, 86);
        await SeedAttemptAsync(assessment, empB, cycle.Id, 52, 48, 55);
        return new PinnedSeed(cycle.Id);
    }

    private async Task<ProfileCycleSeed> SeedProfileCycleAsync(int requiredLevel, bool isCritical, double leadScore, double commScore)
    {
        var dept = await SeedDepartmentAsync("فناوری");
        var employee = await SeedEmployeeAsync("علی", "رضایی", dept);
        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var assessment = await SeedAssessmentAsync(lead, comm);
        var profile = await CreateProfileAsync("JP-LIVE", lead, requiredLevel, isCritical);
        await AssignAsync(employee, profile.Id);
        var cycle = await ActivateCycleAsync("CYC-LIVE", "چرخه زنده");
        await SeedAttemptAsync(assessment, employee, cycle, leadScore, leadScore, commScore);
        return new ProfileCycleSeed(cycle, employee, profile.Id, lead);
    }

    private async Task<QuerySeed> SeedEmployeesWithSnapshotAsync(int count, string prefix, string profileCode, string cycleCode)
    {
        var dept = await SeedDepartmentAsync(prefix);
        var lead = await SeedCompetencyAsync(profileCode.ToLowerInvariant() + "-c", prefix);
        var comm = await SeedCompetencyAsync(profileCode.ToLowerInvariant() + "-d", prefix + "۲");
        var assessment = await SeedAssessmentAsync(lead, comm, profileCode);
        var profile = await CreateProfileAsync(profileCode, lead, 3, true);
        var cycle = await _cycles.CreateCycleAsync(Sample(cycleCode, prefix));
        var employeeIds = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            var employee = await SeedEmployeeAsync(prefix, prefix + i, dept);
            await AssignAsync(employee, profile.Id);
            employeeIds.Add(employee);
        }

        await _cycleWorkspace.ActivateAsync(cycle.Id);
        foreach (var employeeId in employeeIds)
            await SeedAttemptAsync(assessment, employeeId, cycle.Id, 80, 80, 80);
        return new QuerySeed(cycle.Id, dept);
    }

    private async Task<Guid> ActivateCycleAsync(string code, string title)
    {
        var cycle = await _cycles.CreateCycleAsync(Sample(code, title));
        await _cycleWorkspace.ActivateAsync(cycle.Id);
        return cycle.Id;
    }

    private async Task<JobProfileRecord> CreateProfileAsync(string code, Guid competencyId, int level, bool critical)
    {
        var profile = await _profiles.CreateJobProfileAsync(Profile(code, code));
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyId, RequiredLevel = level, IsCritical = critical }
        });
        return profile;
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = title, IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task SetDepartmentManagerAsync(short departmentId, Guid managerId)
    {
        await using var db = _store.Open();
        var dept = await db.Departments.FirstAsync(item => item.DepartmentId == departmentId);
        dept.ManagerEmployeeId = managerId;
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short departmentId)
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
        var emp = SqlitePersonnelStore.NewEmployee($"500000{seq:D4}", $"snap-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = emp.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 10000000m,
            PersonnelCode = $"S-{seq:D5}",
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> AssignAsync(Guid employeeId, Guid profileId)
    {
        await using var db = _store.Open();
        var assignment = new EmployeeJobAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            JobProfileId = profileId,
            EffectiveFrom = new DateTime(2024, 1, 1),
            IsPrimary = true
        };
        db.EmployeeJobAssignments.Add(assignment);
        await db.SaveChangesAsync();
        return assignment.Id;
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

    private async Task<AssessmentSeed> SeedAssessmentAsync(Guid leadId, Guid commId, string? code = null)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var qLead = Guid.NewGuid();
        var qComm = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = code ?? ("snap-eval-" + (++_seq)),
            Title = "ارزیابی تصویر",
            Category = "عمومی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = new List<AssessmentDimension>
            {
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = leadId, Key = "lead", Title = "رهبری", Weight = 1 },
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = commId, Key = "comm", Title = "ارتباطات", Weight = 1 }
            },
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = qLead, AssessmentId = assessmentId, Code = "QL", SortOrder = 1, QuestionType = "slider", Text = "رهبری", CountsTowardTotal = true, Weight = 1, DimensionKey = "lead" },
                new() { QuestionId = qComm, AssessmentId = assessmentId, Code = "QC", SortOrder = 2, QuestionType = "slider", Text = "ارتباطات", CountsTowardTotal = true, Weight = 1, DimensionKey = "comm" }
            }
        });
        await db.SaveChangesAsync();
        return new AssessmentSeed(assessmentId, qLead, qComm, leadId, commId);
    }

    private async Task SeedAttemptAsync(AssessmentSeed assessment, Guid employeeId, Guid cycleId, double total, double leadScore, double commScore)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        var submittedAt = DateTime.UtcNow.AddMinutes(-_seq);
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessment.AssessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = total,
            EvaluationCycleId = cycleId,
            AttemptNumber = 1,
            Answers =
            {
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = assessment.QLead, Score = leadScore },
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = assessment.QComm, Score = commScore }
            }
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "lead",
            CompetencyId = assessment.LeadId,
            RawScore = leadScore,
            MaxScore = 100,
            NormalizedScore = leadScore
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "comm",
            CompetencyId = assessment.CommId,
            RawScore = commScore,
            MaxScore = 100,
            NormalizedScore = commScore
        });
        await db.SaveChangesAsync();
    }

    private static EvaluationCycleRecord Sample(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        };

    private static JobProfileRecord Profile(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true
        };

    private static void SignInHr()
        => AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });

    private static void SignInDepartmentManager(Guid managerId)
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "dept-manager",
            DisplayName = "مدیر دپارتمان",
            EmployeeId = managerId,
            Roles = new[] { AppRoles.Viewer }
        });
        PermissionRuntime.Replace(
            userId,
            new[] { PermissionKeys.ReportsRead, PermissionKeys.EmployeesRead, PermissionKeys.ReportsExport },
            lastAdminSafety: false);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private const string PinnedCsv =
        "\uFEFFبخش,عنوان,مقدار,توضیح\n" +
        "نما,نمای منابع انسانی,منابع انسانی,نمای کامل سازمان برای تحلیل سرمایه انسانی.\n" +
        "فیلتر,چرخه ارزیابی,دوره قدیمی (CYC-OLD),همه\n" +
        "شاخص,کارکنان ارزیابی‌شده,۲ / ۲,نرخ تکمیل ۱۰۰٪\n" +
        "شاخص,میانگین نمره شایستگی,۶۹.۷۵,میانگین آخرین نمره شایستگی یا نتایج چرخه\n" +
        "شاخص,شکاف‌های بحرانی,۱,هدف پیش‌فرض شایستگی ۷۰ است؛ در صورت وجود پروفایل شغلی، سطح الزامی همان شغل استفاده می‌شود.\n" +
        "شاخص,استعداد بالا / نه‌خانه,۰,خانه‌های ۷ تا ۹ شبکه استعداد · پروژه فعال ۰\n" +
        "شکاف,شایستگی,دپارتمان,میانگین,هدف,شکاف,شدت,تعداد ارزیابی‌شده,تعداد زیر هدف\n" +
        "شکاف,رهبری,فناوری,۶۹,۸۰,۱۱,بحرانی,۲,۱\n" +
        "شکاف,ارتباطات,فناوری,۷۰.۵,۷۰,۰,پوشش‌شده,۲,۱\n" +
        "پوشش,دپارتمان,سرشمار,ارزیابی‌شده,پوشش,میانگین,پروژه فعال,پیشرفت پروژه\n" +
        "پوشش,فناوری,۲,۲,۱۰۰٪,۶۹.۷۵,۰,—\n" +
        "توزیع,بازه,تعداد,درصد\n" +
        "توزیع,نیازمند بهبود,۱,۵۰٪\n" +
        "توزیع,در حال توسعه,۰,۰٪\n" +
        "توزیع,عملکرد بالا,۱,۵۰٪\n" +
        "نه‌خانه,خانه,عنوان,تعداد\n" +
        "نه‌خانه,۱,نیازمند بهبود فوری,۰\n" +
        "نه‌خانه,۲,عملکرد مؤثر,۰\n" +
        "نه‌خانه,۳,متخصص قابل اتکا,۰\n" +
        "نه‌خانه,۴,عملکرد ناپایدار,۰\n" +
        "نه‌خانه,۵,بازیکن اصلی,۰\n" +
        "نه‌خانه,۶,عملکرد بالا,۰\n" +
        "نه‌خانه,۷,استعداد خام,۰\n" +
        "نه‌خانه,۸,استعداد بالا,۰\n" +
        "نه‌خانه,۹,ستاره,۰\n";

    private const string PinnedCsvBytesHex =
        "EFBBBFD8A8D8AED8B42CD8B9D986D988D8A7D9862CD985D982D8AFD8A7D8B12CD8AAD988D8B6DB8CD8AD0AD986D985D8A72CD986D985D8A7DB8C20D985D986D8A7D8A8D8B920D8A7D986D8B3D8A7D986DB8C2CD985D986D8A7D8A8D8B920D8A7D986D8B3D8A7D986DB8C2CD986D985D8A7DB8C20DAA9D8A7D985D98420D8B3D8A7D8B2D985D8A7D98620D8A8D8B1D8A7DB8C20D8AAD8ADD984DB8CD98420D8B3D8B1D985D8A7DB8CD98720D8A7D986D8B3D8A7D986DB8C2E0AD981DB8CD984D8AAD8B12CDA86D8B1D8AED98720D8A7D8B1D8B2DB8CD8A7D8A8DB8C2CD8AFD988D8B1D98720D982D8AFDB8CD985DB8C20284359432D4F4C44292CD987D985D9870AD8B4D8A7D8AED8B52CDAA9D8A7D8B1DAA9D986D8A7D98620D8A7D8B1D8B2DB8CD8A7D8A8DB8CE2808CD8B4D8AFD9872CDBB2202F20DBB22CD986D8B1D8AE20D8AADAA9D985DB8CD98420DBB1DBB0DBB0D9AA0AD8B4D8A7D8AED8B52CD985DB8CD8A7D986DAAFDB8CD98620D986D985D8B1D98720D8B4D8A7DB8CD8B3D8AADAAFDB8C2CDBB6DBB92EDBB7DBB52CD985DB8CD8A7D986DAAFDB8CD98620D8A2D8AED8B1DB8CD98620D986D985D8B1D98720D8B4D8A7DB8CD8B3D8AADAAFDB8C20DB8CD8A720D986D8AAD8A7DB8CD8AC20DA86D8B1D8AED9870AD8B4D8A7D8AED8B52CD8B4DAA9D8A7D981E2808CD987D8A7DB8C20D8A8D8ADD8B1D8A7D986DB8C2CDBB12CD987D8AFD98120D9BEDB8CD8B4E2808CD981D8B1D8B620D8B4D8A7DB8CD8B3D8AADAAFDB8C20DBB7DBB020D8A7D8B3D8AAD89B20D8AFD8B120D8B5D988D8B1D8AA20D988D8ACD988D8AF20D9BED8B1D988D981D8A7DB8CD98420D8B4D8BAD984DB8CD88C20D8B3D8B7D8AD20D8A7D984D8B2D8A7D985DB8C20D987D985D8A7D98620D8B4D8BAD98420D8A7D8B3D8AAD981D8A7D8AFD98720D985DB8CE2808CD8B4D988D8AF2E0AD8B4D8A7D8AED8B52CD8A7D8B3D8AAD8B9D8AFD8A7D8AF20D8A8D8A7D984D8A7202F20D986D987E2808CD8AED8A7D986D9872CDBB02CD8AED8A7D986D987E2808CD987D8A7DB8C20DBB720D8AAD8A720DBB920D8B4D8A8DAA9D98720D8A7D8B3D8AAD8B9D8AFD8A7D8AF20C2B720D9BED8B1D988DA98D98720D981D8B9D8A7D98420DBB00AD8B4DAA9D8A7D9812CD8B4D8A7DB8CD8B3D8AADAAFDB8C2CD8AFD9BED8A7D8B1D8AAD985D8A7D9862CD985DB8CD8A7D986DAAFDB8CD9862CD987D8AFD9812CD8B4DAA9D8A7D9812CD8B4D8AFD8AA2CD8AAD8B9D8AFD8A7D8AF20D8A7D8B1D8B2DB8CD8A7D8A8DB8CE2808CD8B4D8AFD9872CD8AAD8B9D8AFD8A7D8AF20D8B2DB8CD8B120D987D8AFD9810AD8B4DAA9D8A7D9812CD8B1D987D8A8D8B1DB8C2CD981D986D8A7D988D8B1DB8C2CDBB6DBB92CDBB8DBB02CDBB1DBB12CD8A8D8ADD8B1D8A7D986DB8C2CDBB22CDBB10AD8B4DAA9D8A7D9812CD8A7D8B1D8AAD8A8D8A7D8B7D8A7D8AA2CD981D986D8A7D988D8B1DB8C2CDBB7DBB02EDBB52CDBB7DBB02CDBB02CD9BED988D8B4D8B4E2808CD8B4D8AFD9872CDBB22CDBB10AD9BED988D8B4D8B42CD8AFD9BED8A7D8B1D8AAD985D8A7D9862CD8B3D8B1D8B4D985D8A7D8B12CD8A7D8B1D8B2DB8CD8A7D8A8DB8CE2808CD8B4D8AFD9872CD9BED988D8B4D8B42CD985DB8CD8A7D986DAAFDB8CD9862CD9BED8B1D988DA98D98720D981D8B9D8A7D9842CD9BEDB8CD8B4D8B1D981D8AA20D9BED8B1D988DA98D9870AD9BED988D8B4D8B42CD981D986D8A7D988D8B1DB8C2CDBB22CDBB22CDBB1DBB0DBB0D9AA2CDBB6DBB92EDBB7DBB52CDBB02CE280940AD8AAD988D8B2DB8CD8B92CD8A8D8A7D8B2D9872CD8AAD8B9D8AFD8A7D8AF2CD8AFD8B1D8B5D8AF0AD8AAD988D8B2DB8CD8B92CD986DB8CD8A7D8B2D985D986D8AF20D8A8D987D8A8D988D8AF2CDBB12CDBB5DBB0D9AA0AD8AAD988D8B2DB8CD8B92CD8AFD8B120D8ADD8A7D98420D8AAD988D8B3D8B9D9872CDBB02CDBB0D9AA0AD8AAD988D8B2DB8CD8B92CD8B9D985D984DAA9D8B1D8AF20D8A8D8A7D984D8A72CDBB12CDBB5DBB0D9AA0AD986D987E2808CD8AED8A7D986D9872CD8AED8A7D986D9872CD8B9D986D988D8A7D9862CD8AAD8B9D8AFD8A7D8AF0AD986D987E2808CD8AED8A7D986D9872CDBB12CD986DB8CD8A7D8B2D985D986D8AF20D8A8D987D8A8D988D8AF20D981D988D8B1DB8C2CDBB00AD986D987E2808CD8AED8A7D986D9872CDBB22CD8B9D985D984DAA9D8B1D8AF20D985D8A4D8ABD8B12CDBB00AD986D987E2808CD8AED8A7D986D9872CDBB32CD985D8AAD8AED8B5D8B520D982D8A7D8A8D98420D8A7D8AADAA9D8A72CDBB00AD986D987E2808CD8AED8A7D986D9872CDBB42CD8B9D985D984DAA9D8B1D8AF20D986D8A7D9BED8A7DB8CD8AFD8A7D8B12CDBB00AD986D987E2808CD8AED8A7D986D9872CDBB52CD8A8D8A7D8B2DB8CDAA9D98620D8A7D8B5D984DB8C2CDBB00AD986D987E2808CD8AED8A7D986D9872CDBB62CD8B9D985D984DAA9D8B1D8AF20D8A8D8A7D984D8A72CDBB00AD986D987E2808CD8AED8A7D986D9872CDBB72CD8A7D8B3D8AAD8B9D8AFD8A7D8AF20D8AED8A7D9852CDBB00AD986D987E2808CD8AED8A7D986D9872CDBB82CD8A7D8B3D8AAD8B9D8AFD8A7D8AF20D8A8D8A7D984D8A72CDBB00AD986D987E2808CD8AED8A7D986D9872CDBB92CD8B3D8AAD8A7D8B1D9872CDBB00A";

    private const string PinnedText =
        "گزارش‌ها و تحلیل‌های سرمایه انسانی\n" +
        "نقش: منابع انسانی\n" +
        "محدوده: نمای کامل سازمان برای تحلیل سرمایه انسانی.\n" +
        "چرخه: دوره قدیمی (CYC-OLD) · دپارتمان: همه\n" +
        "\n" +
        "شاخص‌های اجرایی\n" +
        "- کارکنان ارزیابی‌شده: ۲ / ۲ (نرخ تکمیل ۱۰۰٪)\n" +
        "- میانگین نمره شایستگی: ۶۹.۷۵ (میانگین آخرین نمره شایستگی یا نتایج چرخه)\n" +
        "- شکاف‌های بحرانی: ۱ (هدف پیش‌فرض شایستگی ۷۰ است؛ در صورت وجود پروفایل شغلی، سطح الزامی همان شغل استفاده می‌شود.)\n" +
        "- استعداد بالا / نه‌خانه: ۰ (خانه‌های ۷ تا ۹ شبکه استعداد · پروژه فعال ۰)\n" +
        "\n" +
        "شکاف‌های شایستگی\n" +
        "- رهبری / فناوری: شکاف ۱۱ · شدت بحرانی\n" +
        "- ارتباطات / فناوری: شکاف ۰ · شدت پوشش‌شده\n" +
        "\n" +
        "پوشش دپارتمان‌ها\n" +
        "- فناوری: پوشش ۱۰۰٪ · سرشمار ۲ · پروژه فعال ۰\n" +
        "\n" +
        "توزیع نتایج ارزیابی\n" +
        "- نیازمند بهبود: ۱ (۵۰٪)\n" +
        "- در حال توسعه: ۰ (۰٪)\n" +
        "- عملکرد بالا: ۱ (۵۰٪)\n" +
        "\n" +
        "خلاصه شبکه نه‌خانه‌ای\n" +
        "جایگاه نه‌خانه‌ای فقط پشتیبان تصمیم است. خانه ۹ به‌معنای ارتقای خودکار نیست و خانه ۱ به‌معنای خاتمه همکاری خودکار نیست. هر اقدام استعدادی باید توسط انسان تأیید شود.\n" +
        "- خانه ۱ · نیازمند بهبود فوری: ۰\n" +
        "- خانه ۲ · عملکرد مؤثر: ۰\n" +
        "- خانه ۳ · متخصص قابل اتکا: ۰\n" +
        "- خانه ۴ · عملکرد ناپایدار: ۰\n" +
        "- خانه ۵ · بازیکن اصلی: ۰\n" +
        "- خانه ۶ · عملکرد بالا: ۰\n" +
        "- خانه ۷ · استعداد خام: ۰\n" +
        "- خانه ۸ · استعداد بالا: ۰\n" +
        "- خانه ۹ · ستاره: ۰\n";

    private sealed record PinnedSeed(Guid CycleId);
    private sealed record ProfileCycleSeed(Guid CycleId, Guid EmployeeId, Guid ProfileId, Guid LeadId);
    private sealed record QuerySeed(Guid CycleId, short DepartmentId);
    private sealed record AssessmentSeed(Guid AssessmentId, Guid QLead, Guid QComm, Guid LeadId, Guid CommId);

    private sealed class ParameterCaptureInterceptor : DbCommandInterceptor
    {
        public List<CapturedCommand> Commands { get; } = new();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Capture(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Capture(command);
            return ValueTask.FromResult(result);
        }

        private void Capture(DbCommand command)
        {
            var guids = new List<Guid>();
            foreach (DbParameter parameter in command.Parameters)
            {
                if (parameter.Value is Guid guid)
                    guids.Add(guid);
                else if (parameter.Value is string text && Guid.TryParse(text, out var parsed))
                    guids.Add(parsed);
            }

            Commands.Add(new CapturedCommand(command.CommandText, guids));
        }
    }

    private sealed record CapturedCommand(string Sql, IReadOnlyList<Guid> Guids);
}
