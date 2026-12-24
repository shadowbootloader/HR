using System.Security.Cryptography;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;

namespace HR.Tests;

[Collection("AuthSession")]
public class AssessmentEvidenceServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentEvidenceService _service = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _service = new AssessmentEvidenceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task RecordAndListEvidence_CoverFiltersNormalizationAndPendingStart()
    {
        var employeeA = await SeedEmployeeAsync();
        var employeeB = await SeedEmployeeAsync();
        var attemptA = await SeedAttemptAsync(employeeA);
        var attemptB = await SeedAttemptAsync(employeeB);
        var projectA = await SeedProjectAsync("EVD-A");
        var projectB = await SeedProjectAsync("EVD-B");
        var competencyA = await SeedCompetencyAsync("lead");
        var competencyB = await SeedCompetencyAsync("comm");
        var validUntil = DateTime.UtcNow.AddDays(30);

        var first = await _service.RecordEvidenceAsync(
            employeeA,
            "  WorkSample  ",
            "  نمونه کار  ",
            attemptA,
            projectA,
            competencyA,
            "  شرح  ",
            "  https://files.example/a  ",
            validUntil);
        var second = await _service.RecordEvidenceAsync(
            employeeB,
            EvidenceTypes.Document,
            "سند ب",
            attemptB,
            projectB,
            competencyB);

        Assert.True(first.Id > 0);
        Assert.Equal(EvidenceTypes.WorkSample, first.EvidenceType);
        Assert.Equal("نمونه کار", first.Title);
        Assert.Equal("شرح", first.Description);
        Assert.Equal("https://files.example/a", first.ReferencePathOrUrl);
        Assert.Equal(EvidenceVerificationStatuses.Pending, first.VerificationStatus);
        Assert.Equal(DateTimeKind.Utc, first.RecordedAt.Kind);
        Assert.False(string.IsNullOrWhiteSpace(first.RecordedBy));
        Assert.Null(first.VerifiedBy);
        Assert.Null(first.VerifiedAt);
        Assert.Equal(validUntil, first.ValidUntil);

        var all = await _service.ListEvidenceAsync();
        Assert.Equal(new[] { first.Id, second.Id }, all.Select(item => item.Id).ToArray());
        Assert.Equal(first.Id, Assert.Single(await _service.ListEvidenceAsync(employeeId: employeeA)).Id);
        Assert.Equal(first.Id, Assert.Single(await _service.ListEvidenceAsync(attemptId: attemptA)).Id);
        Assert.Equal(second.Id, Assert.Single(await _service.ListEvidenceAsync(projectId: projectB)).Id);
        Assert.Equal(first.Id, Assert.Single(await _service.ListEvidenceAsync(competencyId: competencyA)).Id);
        Assert.Equal(2, (await _service.ListEvidenceAsync(verificationStatus: EvidenceVerificationStatuses.Pending)).Count);
        Assert.Equal(
            first.Id,
            Assert.Single(await _service.ListEvidenceAsync(
                employeeId: employeeA,
                attemptId: attemptA,
                projectId: projectA,
                competencyId: competencyA,
                verificationStatus: EvidenceVerificationStatuses.Pending)).Id);
        Assert.Empty(await _service.ListEvidenceAsync(verificationStatus: EvidenceVerificationStatuses.Verified));
    }

    [Fact]
    public async Task RecordEvidence_ValidatesEmployeeForeignKeysOwnershipTypeAndTitle()
    {
        var employee = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var attempt = await SeedAttemptAsync(employee);
        var deleted = await SeedEmployeeAsync(isDeleted: true);

        var missingEmployee = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(Guid.NewGuid(), EvidenceTypes.Document, "عنوان"));
        Assert.Equal(AssessmentEvidenceService.MissingEmployeeMessage, missingEmployee.Message);

        var deletedEmployee = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(deleted, EvidenceTypes.Document, "عنوان"));
        Assert.Equal(AssessmentEvidenceService.MissingEmployeeMessage, deletedEmployee.Message);

        var missingAttempt = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "عنوان", Guid.NewGuid()));
        Assert.Equal(AssessmentEvidenceService.MissingAttemptMessage, missingAttempt.Message);

        var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(other, EvidenceTypes.Document, "عنوان", attempt));
        Assert.Equal(AssessmentEvidenceService.AttemptEmployeeMismatchMessage, mismatch.Message);

        var missingProject = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "عنوان", projectId: 999));
        Assert.Equal(AssessmentEvidenceService.MissingProjectMessage, missingProject.Message);

        var missingCompetency = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "عنوان", competencyId: Guid.NewGuid()));
        Assert.Equal(AssessmentEvidenceService.MissingCompetencyMessage, missingCompetency.Message);

        var invalidType = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(employee, "UnknownType", "عنوان"));
        Assert.Equal(AssessmentEvidenceService.InvalidEvidenceTypeMessage, invalidType.Message);

        var emptyTitle = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "   "));
        Assert.Equal(AssessmentEvidenceService.MissingTitleMessage, emptyTitle.Message);

        var badUntil = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(
                employee,
                EvidenceTypes.Document,
                "عنوان",
                validUntil: DateTime.UtcNow.AddDays(-1)));
        Assert.Equal(AssessmentEvidenceService.InvalidValidUntilMessage, badUntil.Message);
    }

    [Fact]
    public async Task VerifyEvidence_StampsReviewerAndRejectsInvalidStatus()
    {
        var employee = await SeedEmployeeAsync();
        var pending = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Approval, "تأییدیه");
        var other = await _service.RecordEvidenceAsync(employee, EvidenceTypes.MeetingMinutes, "صورتجلسه");

        SignInReviewer();
        var verified = await _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Verified, "  بازبین  ");
        Assert.Equal(EvidenceVerificationStatuses.Verified, verified.VerificationStatus);
        Assert.Equal("بازبین مدارک", verified.VerifiedBy);
        Assert.NotNull(verified.VerifiedAt);
        Assert.Equal(DateTimeKind.Utc, verified.VerifiedAt!.Value.Kind);

        var rejected = await _service.VerifyEvidenceAsync(other.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "ناقص است");
        Assert.Equal(EvidenceVerificationStatuses.Rejected, rejected.VerificationStatus);
        Assert.False(string.IsNullOrWhiteSpace(rejected.VerifiedBy));
        Assert.NotNull(rejected.VerifiedAt);

        var pendingStatus = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Pending));
        Assert.Equal(AssessmentEvidenceService.InvalidReviewStatusMessage, pendingStatus.Message);

        var unknown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(pending.Id, "Maybe"));
        Assert.Equal(AssessmentEvidenceService.InvalidReviewStatusMessage, unknown.Message);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(999, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.MissingEvidenceMessage, missing.Message);
    }

    [Fact]
    public async Task CheckEvidenceCoverage_IgnoresRejectedAndExpiredAndHonorsThreshold()
    {
        var employee = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employee);

        var empty = await _service.CheckEvidenceCoverageAsync(attemptId);
        Assert.Equal(0, empty.TotalCount);
        Assert.False(empty.IsRequirementMet);
        Assert.Equal(1, empty.MinimumRequired);

        var pending = await _service.RecordEvidenceAsync(
            employee, EvidenceTypes.WorkSample, "در انتظار", attemptId);
        var rejected = await _service.RecordEvidenceAsync(
            employee, EvidenceTypes.Document, "رد شده", attemptId);
        SignInReviewer();
        await _service.VerifyEvidenceAsync(rejected.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "مدرک ناقص");

        var afterReject = await _service.CheckEvidenceCoverageAsync(attemptId);
        Assert.Equal(2, afterReject.TotalCount);
        Assert.Equal(1, afterReject.PendingCount);
        Assert.Equal(0, afterReject.VerifiedCount);
        Assert.Equal(1, afterReject.RejectedCount);
        Assert.Equal(0, afterReject.ActiveVerifiedCount);
        Assert.False(afterReject.IsRequirementMet);

        SignInHr();
        var verified = await _service.RecordEvidenceAsync(
            employee, EvidenceTypes.ProjectDeliverable, "تحویل", attemptId);
        SignInReviewer();
        await _service.VerifyEvidenceAsync(verified.Id, EvidenceVerificationStatuses.Verified);

        await SeedExpiredVerifiedEvidenceAsync(employee, attemptId);

        var coverage = await _service.CheckEvidenceCoverageAsync(attemptId);
        Assert.Equal(4, coverage.TotalCount);
        Assert.Equal(1, coverage.PendingCount);
        Assert.Equal(1, coverage.VerifiedCount);
        Assert.Equal(1, coverage.RejectedCount);
        Assert.Equal(1, coverage.ExpiredCount);
        Assert.Equal(1, coverage.ActiveVerifiedCount);
        Assert.True(coverage.IsRequirementMet);

        var custom = await _service.CheckEvidenceCoverageAsync(attemptId, minimumRequired: 2);
        Assert.False(custom.IsRequirementMet);
        Assert.Equal(2, custom.MinimumRequired);

        var zeroThreshold = await _service.CheckEvidenceCoverageAsync(attemptId, minimumRequired: 0);
        Assert.True(zeroThreshold.IsRequirementMet);

        var missingAttempt = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.CheckEvidenceCoverageAsync(Guid.NewGuid()));
        Assert.Equal(AssessmentEvidenceService.MissingAttemptMessage, missingAttempt.Message);

        var badMin = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.CheckEvidenceCoverageAsync(attemptId, minimumRequired: -1));
        Assert.Equal(AssessmentEvidenceService.InvalidMinimumRequiredMessage, badMin.Message);

        Assert.Equal(EvidenceVerificationStatuses.Pending, pending.VerificationStatus);
    }

    [Fact]
    public async Task RecordResolveAndListBarriers_ValidateBoundsAndCycleFilter()
    {
        var employee = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var cycleA = await SeedCycleAsync("CYC-A");
        var cycleB = await SeedCycleAsync("CYC-B");
        var attempt = await SeedAttemptAsync(employee);

        var individual = await _service.RecordBarrierFactorAsync(
            employee,
            "  Individual  ",
            2,
            "  تمرکز پایین  ",
            cycleA,
            attempt,
            "  اثر فردی  ");
        var managerial = await _service.RecordBarrierFactorAsync(
            employee, BarrierFactorCategories.Managerial, 4, "بازخورد ناکافی", cycleA);
        var process = await _service.RecordBarrierFactorAsync(
            employee, BarrierFactorCategories.Process, 3, "فرآیند طولانی", cycleB);
        var resource = await _service.RecordBarrierFactorAsync(
            other, BarrierFactorCategories.Resource, 5, "کمبود ابزار");

        Assert.Equal(BarrierFactorCategories.Individual, individual.Category);
        Assert.Equal("تمرکز پایین", individual.Description);
        Assert.Equal("اثر فردی", individual.ImpactNote);
        Assert.Null(individual.ResolvedAt);
        Assert.Equal(DateTimeKind.Utc, individual.RecordedAt.Kind);
        Assert.False(string.IsNullOrWhiteSpace(individual.RecordedBy));

        var listed = await _service.ListBarrierFactorsAsync(employee);
        Assert.Equal(new[] { individual.Id, managerial.Id, process.Id }, listed.Select(item => item.Id).ToArray());
        Assert.Equal(
            new[] { individual.Id, managerial.Id },
            (await _service.ListBarrierFactorsAsync(employee, cycleA)).Select(item => item.Id).ToArray());
        Assert.Equal(process.Id, Assert.Single(await _service.ListBarrierFactorsAsync(employee, cycleB)).Id);

        var resolved = await _service.ResolveBarrierFactorAsync(managerial.Id);
        Assert.NotNull(resolved.ResolvedAt);
        var again = await _service.ResolveBarrierFactorAsync(managerial.Id);
        Assert.Equal(resolved.ResolvedAt, again.ResolvedAt);

        var activeOnly = await _service.ListBarrierFactorsAsync(employee, includeResolved: false);
        Assert.Equal(new[] { individual.Id, process.Id }, activeOnly.Select(item => item.Id).ToArray());

        var low = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.External, 0, "شدت"));
        Assert.Equal(AssessmentEvidenceService.InvalidSeverityMessage, low.Message);
        var high = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.External, 6, "شدت"));
        Assert.Equal(AssessmentEvidenceService.InvalidSeverityMessage, high.Message);

        var badCategory = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordBarrierFactorAsync(employee, "Team", 3, "دسته"));
        Assert.Equal(AssessmentEvidenceService.InvalidCategoryMessage, badCategory.Message);

        var emptyDescription = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.External, 3, "  "));
        Assert.Equal(AssessmentEvidenceService.MissingDescriptionMessage, emptyDescription.Message);

        var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordBarrierFactorAsync(
                other, BarrierFactorCategories.External, 3, "تلاش دیگران", attemptId: attempt));
        Assert.Equal(AssessmentEvidenceService.AttemptEmployeeMismatchMessage, mismatch.Message);

        var missingCycle = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordBarrierFactorAsync(
                employee, BarrierFactorCategories.External, 3, "چرخه", Guid.NewGuid()));
        Assert.Equal(AssessmentEvidenceService.MissingCycleMessage, missingCycle.Message);

        var missingFactor = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.ResolveBarrierFactorAsync(999));
        Assert.Equal(AssessmentEvidenceService.MissingBarrierMessage, missingFactor.Message);

        Assert.Equal(resource.EmployeeId, other);
    }

    [Fact]
    public async Task GetExternalBarrierSummary_SeparatesIndividualFromSystemicCategories()
    {
        var employee = await SeedEmployeeAsync();
        var cycle = await SeedCycleAsync("CYC-SUM");
        var otherCycle = await SeedCycleAsync("CYC-OTH");

        await _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.Individual, 2, "فردی فعال", cycle);
        var resolvedIndividual = await _service.RecordBarrierFactorAsync(
            employee, BarrierFactorCategories.Individual, 4, "فردی رفع‌شده", cycle);
        await _service.ResolveBarrierFactorAsync(resolvedIndividual.Id);

        await _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.Managerial, 5, "مدیریتی", cycle);
        var resolvedProcess = await _service.RecordBarrierFactorAsync(
            employee, BarrierFactorCategories.Process, 3, "فرآیندی", cycle);
        await _service.ResolveBarrierFactorAsync(resolvedProcess.Id);
        await _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.Resource, 1, "منبع", cycle);
        await _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.External, 4, "بیرونی", cycle);
        await _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.External, 2, "چرخه دیگر", otherCycle);

        var summary = await _service.GetExternalBarrierSummaryAsync(employee, cycle);
        Assert.Equal(employee, summary.EmployeeId);
        Assert.Equal(cycle, summary.EvaluationCycleId);
        Assert.Equal(2, summary.Individual.TotalCount);
        Assert.Equal(1, summary.Individual.ActiveCount);
        Assert.Equal(1, summary.Individual.ResolvedCount);
        Assert.Equal(4, summary.Individual.MaxSeverity);
        Assert.Equal(3.0, summary.Individual.AverageSeverity);

        Assert.Equal(4, summary.ExternalSystemic.TotalCount);
        Assert.Equal(3, summary.ExternalSystemic.ActiveCount);
        Assert.Equal(1, summary.ExternalSystemic.ResolvedCount);
        Assert.Equal(5, summary.ExternalSystemic.MaxSeverity);
        Assert.Equal(3.25, summary.ExternalSystemic.AverageSeverity);
        Assert.Equal(1, summary.ManagerialCount);
        Assert.Equal(1, summary.ProcessCount);
        Assert.Equal(1, summary.ResourceCount);
        Assert.Equal(1, summary.ExternalCount);
        Assert.True(summary.HasActiveExternalBarriers);

        var allCycles = await _service.GetExternalBarrierSummaryAsync(employee);
        Assert.Equal(5, allCycles.ExternalSystemic.TotalCount);
        Assert.Equal(2, allCycles.ExternalCount);

        var onlyOther = await _service.GetExternalBarrierSummaryAsync(employee, otherCycle);
        Assert.Equal(0, onlyOther.Individual.TotalCount);
        Assert.Equal(1, onlyOther.ExternalSystemic.TotalCount);
        Assert.True(onlyOther.HasActiveExternalBarriers);

        var resolvedExternal = await _service.ListBarrierFactorsAsync(employee, cycle);
        foreach (var factor in resolvedExternal.Where(item => BarrierFactorCategories.IsExternalSystemic(item.Category)))
            await _service.ResolveBarrierFactorAsync(factor.Id);

        var cleared = await _service.GetExternalBarrierSummaryAsync(employee, cycle);
        Assert.False(cleared.HasActiveExternalBarriers);
        Assert.Equal(0, cleared.ExternalSystemic.ActiveCount);
        Assert.Equal(4, cleared.ExternalSystemic.ResolvedCount);
    }

    [Fact]
    public async Task Mutations_RequireCanManagePeople_AndReadsRequireAuthentication()
    {
        var employee = await SeedEmployeeAsync();
        var attemptId = await SeedAttemptAsync(employee);
        var evidence = await _service.RecordEvidenceAsync(
            employee, EvidenceTypes.Document, "مدرک مجوز", attemptId);
        var barrier = await _service.RecordBarrierFactorAsync(
            employee, BarrierFactorCategories.Process, 3, "مانع مجوز");

        SignInViewer();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "رد"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.VerifyEvidenceAsync(evidence.Id, EvidenceVerificationStatuses.Verified));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.RecordBarrierFactorAsync(employee, BarrierFactorCategories.Individual, 1, "رد"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ResolveBarrierFactorAsync(barrier.Id));

        Assert.NotEmpty(await _service.ListEvidenceAsync(employeeId: employee));
        Assert.False((await _service.CheckEvidenceCoverageAsync(attemptId)).IsRequirementMet);
        Assert.NotEmpty(await _service.ListBarrierFactorsAsync(employee));
        Assert.True((await _service.GetExternalBarrierSummaryAsync(employee)).HasActiveExternalBarriers);

        AuthSession.SignOut();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListEvidenceAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.CheckEvidenceCoverageAsync(attemptId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListBarrierFactorsAsync(employee));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetExternalBarrierSummaryAsync(employee));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "بدون ورود"));

        SignInHr();
        var created = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Approval, "مجاز");
        Assert.True(created.Id > 0);
    }

    [Fact]
    public void DbScript_ContainsIdempotentEvidenceAndBarrierTables()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        foreach (var table in new[] { "AssessmentEvidence", "PerformanceBarrierFactor" })
        {
            Assert.Contains("OBJECT_ID(N'dbo." + table + "'", script, StringComparison.Ordinal);
            Assert.Contains("CREATE TABLE [dbo].[" + table + "]", script, StringComparison.Ordinal);
            Assert.Contains("IF OBJECT_ID(N'dbo." + table + "', N'U') IS NULL", script, StringComparison.Ordinal);
        }

        Assert.Contains("CK_AssessmentEvidence_EvidenceType", script, StringComparison.Ordinal);
        Assert.Contains("CK_AssessmentEvidence_VerificationStatus", script, StringComparison.Ordinal);
        Assert.Contains("CK_PerformanceBarrierFactor_Category", script, StringComparison.Ordinal);
        Assert.Contains("CK_PerformanceBarrierFactor_Severity", script, StringComparison.Ordinal);
        Assert.Contains("[Severity] >= 1 AND [Severity] <= 5", script, StringComparison.Ordinal);
        Assert.Contains("FK_AssessmentEvidence_Employee_EmployeeId", script, StringComparison.Ordinal);
        Assert.Contains("FK_AssessmentEvidence_AssessmentAttempt_AttemptId", script, StringComparison.Ordinal);
        Assert.Contains("FK_AssessmentEvidence_Project_ProjectId", script, StringComparison.Ordinal);
        Assert.Contains("FK_AssessmentEvidence_Competency_CompetencyId", script, StringComparison.Ordinal);
        Assert.Contains("FK_PerformanceBarrierFactor_Employee_EmployeeId", script, StringComparison.Ordinal);
        Assert.Contains("FK_PerformanceBarrierFactor_EvaluationCycle_EvaluationCycleId", script, StringComparison.Ordinal);
        Assert.Contains("FK_PerformanceBarrierFactor_AssessmentAttempt_AttemptId", script, StringComparison.Ordinal);
        Assert.Contains("ON DELETE NO ACTION", script, StringComparison.Ordinal);
        Assert.Contains("N'WorkSample'", script, StringComparison.Ordinal);
        Assert.Contains("N'BehavioralExample'", script, StringComparison.Ordinal);
        Assert.Contains("N'Pending'", script, StringComparison.Ordinal);
        Assert.Contains("N'Managerial'", script, StringComparison.Ordinal);

        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        foreach (var batch in SqlFixtureSafety.SplitSqlBatches(script))
        {
            if (SqlFixtureSafety.ShouldSkipSchemaBatch(batch))
                continue;
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, owned, SqlFixtureSafety.LegacyDatabasePrefix);
        }
    }

    private async Task<Guid> SeedEmployeeAsync(bool isDeleted = false)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee($"300000{seq:D4}", $"evidence-{seq}@example.com");
        employee.IsDeleted = isDeleted;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedAttemptAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "EVD-" + (++_seq),
            Title = "آزمون مدرک",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        });
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            SubmittedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private async Task<int> SeedProjectAsync(string code)
    {
        await using var db = _store.Open();
        var project = new Project
        {
            Code = code + "-" + (++_seq),
            Title = "پروژه مدرک",
            Status = ProjectStatuses.Active,
            CreatedAt = DateTime.UtcNow
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    private async Task<Guid> SeedCompetencyAsync(string code)
    {
        await using var db = _store.Open();
        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code + "-" + (++_seq),
            Title = "شایستگی مدرک",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<Guid> SeedCycleAsync(string code)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code + "-" + (++_seq),
            Title = "چرخه مدرک",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            CreatedAt = DateTime.UtcNow
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    [Fact]
    public async Task ListEvidence_WithAssessmentsRead_ReturnsRequestedRows()
    {
        var employeeA = await SeedEmployeeAsync();
        var employeeB = await SeedEmployeeAsync();
        var first = await _service.RecordEvidenceAsync(employeeA, EvidenceTypes.Document, "الف");
        var second = await _service.RecordEvidenceAsync(employeeB, EvidenceTypes.WorkSample, "ب");

        SignInViewer();
        var all = await _service.ListEvidenceAsync();
        Assert.Equal(new[] { first.Id, second.Id }, all.Select(item => item.Id).ToArray());
        Assert.Equal(first.Id, Assert.Single(await _service.ListEvidenceAsync(employeeId: employeeA)).Id);

        SignInEmployeeReader(employeeA);
        Assert.Equal(first.Id, Assert.Single(await _service.ListEvidenceAsync()).Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: employeeB));
    }

    [Fact]
    public async Task ListEvidence_WithoutAssessmentsRead_SelfScoped_ReturnsOnlyOwnRows()
    {
        var own = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var attemptOwn = await SeedAttemptAsync(own);
        var attemptOther = await SeedAttemptAsync(other);
        var projectOwn = await SeedProjectAsync("OWN");
        var projectOther = await SeedProjectAsync("OTH");
        var competencyOwn = await SeedCompetencyAsync("own");
        var competencyOther = await SeedCompetencyAsync("oth");
        var ownRow = await _service.RecordEvidenceAsync(
            own, EvidenceTypes.Document, "خود", attemptOwn, projectOwn, competencyOwn);
        var otherRow = await _service.RecordEvidenceAsync(
            other, EvidenceTypes.WorkSample, "دیگر", attemptOther, projectOther, competencyOther);

        SignInSelfScoped(own);
        Assert.Equal(ownRow.Id, Assert.Single(await _service.ListEvidenceAsync()).Id);
        Assert.Equal(ownRow.Id, Assert.Single(await _service.ListEvidenceAsync(employeeId: own)).Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: other));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: other, attemptId: attemptOther));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: other, projectId: projectOther));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: other, competencyId: competencyOther));
        Assert.DoesNotContain(
            (await _service.ListEvidenceAsync(attemptId: attemptOther)).Select(item => item.Id),
            id => id == otherRow.Id);
    }

    [Fact]
    public async Task ListEvidence_WithoutAssessmentsRead_DirectoryCaller_ReturnsOnlyOwnRows()
    {
        var own = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var attemptOther = await SeedAttemptAsync(other);
        var projectOther = await SeedProjectAsync("DIR");
        var competencyOther = await SeedCompetencyAsync("dir");
        var ownRow = await _service.RecordEvidenceAsync(own, EvidenceTypes.Document, "خود");
        var otherRow = await _service.RecordEvidenceAsync(
            other, EvidenceTypes.WorkSample, "دیگر", attemptOther, projectOther, competencyOther);

        SignInDirectoryWithoutAssessmentsRead(own);
        Assert.Equal(ownRow.Id, Assert.Single(await _service.ListEvidenceAsync()).Id);
        Assert.Equal(ownRow.Id, Assert.Single(await _service.ListEvidenceAsync(employeeId: own)).Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: other));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: other, attemptId: attemptOther));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: other, projectId: projectOther));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: other, competencyId: competencyOther));
        Assert.DoesNotContain(
            (await _service.ListEvidenceAsync(attemptId: attemptOther)).Select(item => item.Id),
            id => id == otherRow.Id);
    }

    [Fact]
    public async Task ListEvidence_WithoutAssessmentsRead_Unlinked_KeepsExistingDenialOrEmpty()
    {
        var employee = await SeedEmployeeAsync();
        await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "موجود");

        SignInSelfScoped(employeeId: null);
        Assert.Empty(await _service.ListEvidenceAsync());

        SignInDirectoryWithoutAssessmentsRead(employeeId: null);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListEvidenceAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceAsync(employeeId: employee));
    }

    [Fact]
    public async Task ByCriterionAndCoverage_DoNotLeakAnotherEmployeesEvidence()
    {
        var own = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var ownAttempt = await SeedAttemptAsync(own);
        var otherAttempt = await SeedAttemptAsync(other);
        var competency = await SeedCompetencyAsync("cov");
        var ownRow = await _service.RecordEvidenceAsync(
            own, EvidenceTypes.Document, "خود", ownAttempt, competencyId: competency);
        var otherRow = await _service.RecordEvidenceAsync(
            other, EvidenceTypes.WorkSample, "دیگر", otherAttempt, competencyId: competency);

        SignInSelfScoped(own);
        var ownGroups = await _service.ListEvidenceByCriterionAsync(own);
        Assert.Contains(ownGroups.SelectMany(group => group.Evidence), item => item.EvidenceId == ownRow.Id);
        Assert.DoesNotContain(ownGroups.SelectMany(group => group.Evidence), item => item.EvidenceId == otherRow.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceByCriterionAsync(other));
        var ownCoverage = await _service.CheckEvidenceCoverageAsync(ownAttempt);
        Assert.Equal(1, ownCoverage.TotalCount);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.CheckEvidenceCoverageAsync(otherAttempt));

        SignInDirectoryWithoutAssessmentsRead(own);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceByCriterionAsync(other));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.CheckEvidenceCoverageAsync(otherAttempt));
        var directoryOwn = await _service.ListEvidenceByCriterionAsync(own);
        Assert.Contains(directoryOwn.SelectMany(group => group.Evidence), item => item.EvidenceId == ownRow.Id);
        Assert.DoesNotContain(directoryOwn.SelectMany(group => group.Evidence), item => item.EvidenceId == otherRow.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.CheckEvidenceCoverageAsync(ownAttempt));
    }

    [Fact]
    public async Task SelfReview_WorkingLogger_SavesAndWritesExactlyOneEntryWithNote()
    {
        var evidence = await SeedSelfReviewEvidenceAsync();
        var root = Path.Combine(Path.GetTempPath(), "hr-elog-ok-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owner = RSA.Create(3072);
        var store = new EncryptedLogStore(root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = owner.ExportRSAPublicKeyPem(),
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        EncryptedAudit.Current = logger;
        SignInHrLinked(evidence.EmployeeId);

        try
        {
            var reviewed = await _service.VerifyEvidenceAsync(
                evidence.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت خودبازبینی");
            Assert.Equal(EvidenceVerificationStatuses.Verified, reviewed.VerificationStatus);
            Assert.True(_service.NoteWasUsed);
            await logger.FlushAsync();
            var entries = DecryptAll(logger, owner)
                .Where(item => item.Operation == "SelfReview")
                .ToList();
            var entry = Assert.Single(entries);
            Assert.Equal("success", entry.Outcome);
            Assert.Equal(evidence.Id.ToString(), entry.EntityId);
            Assert.Equal("یادداشت خودبازبینی", entry.Context!["note"]);

            await using var db = _store.Open();
            var stored = await db.AssessmentEvidences.SingleAsync(item => item.Id == evidence.Id);
            Assert.Equal(EvidenceVerificationStatuses.Verified, stored.VerificationStatus);
            Assert.False(string.IsNullOrWhiteSpace(stored.VerifiedBy));
            Assert.NotNull(stored.VerifiedAt);
        }
        finally
        {
            EncryptedAudit.ResetForTests();
            logger.Dispose();
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }
    }

    [Fact]
    public async Task SelfReview_NullLogger_ThrowsAndLeavesRowUnchanged()
    {
        var evidence = await SeedSelfReviewEvidenceAsync();
        EncryptedAudit.Current = null;
        SignInHrLinked(evidence.EmployeeId);
        await AssertSelfReviewRefusedAndUnchangedAsync(evidence);
    }

    [Fact]
    public async Task SelfReview_LoggingDisabled_ThrowsAndLeavesRowUnchanged()
    {
        await AssertSelfReviewRefusedWithLoggerAsync(
            enabled: false,
            withKey: true,
            AssessmentEvidenceService.SelfReviewAuditLoggingDisabledMessage);
    }

    [Fact]
    public async Task SelfReview_MissingPublicKey_ThrowsAndLeavesRowUnchanged()
    {
        await AssertSelfReviewRefusedWithLoggerAsync(
            enabled: true,
            withKey: false,
            AssessmentEvidenceService.SelfReviewAuditMissingPublicKeyMessage);
    }

    [Fact]
    public async Task SelfReview_FullQueue_ThrowsAndLeavesRowUnchanged()
    {
        var evidence = await SeedSelfReviewEvidenceAsync();
        var root = Path.Combine(Path.GetTempPath(), "hr-elog-full-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owner = RSA.Create(3072);
        var store = new EncryptedLogStore(root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = owner.ExportRSAPublicKeyPem(),
            QueueCapacity = 16,
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        logger.AppendLogLine = (path, contents) =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(15)))
                throw new TimeoutException("audit worker was not released");
            File.AppendAllText(path, contents);
        };

        EncryptedAudit.Current = logger;
        SignInHrLinked(evidence.EmployeeId);
        try
        {
            logger.Write(SampleWrite("stall"));
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)), "worker should block on the append gate");
            for (var i = 0; i < 16; i++)
                logger.Write(SampleWrite("fill-" + i));
            Assert.True(logger.GetStatus().QueuedCount >= 16);

            await AssertSelfReviewRefusedAndUnchangedAsync(evidence);
            Assert.True(logger.GetStatus().DroppedCount > 0);
        }
        finally
        {
            release.Set();
            EncryptedAudit.ResetForTests();
            logger.Dispose();
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }
    }

    [Fact]
    public async Task SelfReview_WorkerWriteFailure_ThrowsAndLeavesRowUnchanged()
    {
        var evidence = await SeedSelfReviewEvidenceAsync();
        var root = Path.Combine(Path.GetTempPath(), "hr-elog-fail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owner = RSA.Create(3072);
        var store = new EncryptedLogStore(root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = true,
            PublicKeyPem = owner.ExportRSAPublicKeyPem(),
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        Directory.CreateDirectory(store.LogDirectory);
        var utcDay = DateTime.UtcNow.Date;
        Directory.CreateDirectory(Path.Combine(store.LogDirectory, $"audit-{utcDay:yyyyMMdd}.elog.jsonl"));
        Directory.CreateDirectory(Path.Combine(store.LogDirectory, $"audit-{utcDay.AddDays(1):yyyyMMdd}.elog.jsonl"));
        EncryptedAudit.Current = logger;
        SignInHrLinked(evidence.EmployeeId);

        try
        {
            await AssertSelfReviewRefusedAndUnchangedAsync(evidence);
        }
        finally
        {
            EncryptedAudit.ResetForTests();
            logger.Dispose();
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }
    }

    [Fact]
    public async Task SelfReview_CommitFailureAfterConfirm_ThrowsLeavesRowUnchangedAndWritesFollowUp()
    {
        var evidence = await SeedSelfReviewEvidenceAsync();
        var interceptor = new FailNextCommitInterceptor();
        var service = new AssessmentEvidenceService(_store.Factory(interceptor));
        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;
        SignInHrLinked(evidence.EmployeeId);
        interceptor.FailNextCommit = true;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.VerifyEvidenceAsync(
                evidence.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت خودبازبینی"));
        Assert.Equal("simulated commit failure", thrown.Message);
        Assert.False(service.NoteWasUsed);

        var followUp = Assert.Single(audit.Entries, item => item.Operation == "SelfReview" && item.Outcome == "failure");
        Assert.Equal(evidence.Id.ToString(), followUp.EntityId);
        Assert.Equal("unknown", followUp.Context!["saved"]);
        Assert.Contains(audit.Entries, item => item.Operation == "SelfReview" && item.Outcome == "success");

        await using var db = _store.Open();
        var stored = await db.AssessmentEvidences.SingleAsync(item => item.Id == evidence.Id);
        Assert.Equal(EvidenceVerificationStatuses.Pending, stored.VerificationStatus);
        Assert.Null(stored.VerifiedBy);
        Assert.Null(stored.VerifiedAt);
        EncryptedAudit.ResetForTests();
    }

    [Fact]
    public async Task OrdinaryVerifyAndReject_SucceedWithoutLogger()
    {
        var employee = await SeedEmployeeAsync();
        var pending = await _service.RecordEvidenceAsync(employee, EvidenceTypes.Approval, "تأیید عادی");
        var other = await _service.RecordEvidenceAsync(employee, EvidenceTypes.MeetingMinutes, "رد عادی");
        EncryptedAudit.Current = null;
        SignInReviewer();

        var verified = await _service.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(EvidenceVerificationStatuses.Verified, verified.VerificationStatus);
        var rejected = await _service.VerifyEvidenceAsync(
            other.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "ناقص است");
        Assert.Equal(EvidenceVerificationStatuses.Rejected, rejected.VerificationStatus);

        await using var db = _store.Open();
        Assert.Equal(EvidenceVerificationStatuses.Verified, (await db.AssessmentEvidences.SingleAsync(item => item.Id == pending.Id)).VerificationStatus);
        Assert.Equal(EvidenceVerificationStatuses.Rejected, (await db.AssessmentEvidences.SingleAsync(item => item.Id == other.Id)).VerificationStatus);
    }

    [Fact]
    public async Task ListEvidenceByCriterion_WithoutAssessmentsRead_LinkedAccount_ReturnsOwnRows()
    {
        var own = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var competency = await SeedCompetencyAsync("own-crit");
        var ownRow = await _service.RecordEvidenceAsync(
            own, EvidenceTypes.Document, "خود", competencyId: competency);
        var otherRow = await _service.RecordEvidenceAsync(
            other, EvidenceTypes.WorkSample, "دیگر", competencyId: competency);

        SignInDirectoryWithoutAssessmentsRead(own);
        var explicitOwn = await _service.ListEvidenceByCriterionAsync(own);
        Assert.Contains(explicitOwn.SelectMany(group => group.Evidence), item => item.EvidenceId == ownRow.Id);
        Assert.DoesNotContain(explicitOwn.SelectMany(group => group.Evidence), item => item.EvidenceId == otherRow.Id);

        var implicitOwn = await _service.ListEvidenceByCriterionAsync();
        Assert.Contains(implicitOwn.SelectMany(group => group.Evidence), item => item.EvidenceId == ownRow.Id);
        Assert.DoesNotContain(implicitOwn.SelectMany(group => group.Evidence), item => item.EvidenceId == otherRow.Id);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ListEvidenceByCriterionAsync(other));

        SignInDirectoryWithoutAssessmentsRead(employeeId: null);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListEvidenceByCriterionAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListEvidenceByCriterionAsync(own));
    }

    [Fact]
    public async Task ListEvidenceByCriterion_SomeoneElsesAttemptId_ReturnsNoneOfTheirEvidence()
    {
        var own = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var otherAttempt = await SeedAttemptAsync(other);
        var otherRow = await _service.RecordEvidenceAsync(
            other, EvidenceTypes.WorkSample, "تلاش دیگر", otherAttempt);

        SignInDirectoryWithoutAssessmentsRead(own);
        var groups = await _service.ListEvidenceByCriterionAsync(attemptId: otherAttempt);
        Assert.DoesNotContain(groups.SelectMany(group => group.Evidence), item => item.EvidenceId == otherRow.Id);
        Assert.Empty(groups.SelectMany(group => group.Evidence));
    }

    [Fact]
    public async Task ListEvidenceByCriterion_WithAssessmentsRead_StillReturnsRequestedRows()
    {
        var employeeA = await SeedEmployeeAsync();
        var employeeB = await SeedEmployeeAsync();
        var first = await _service.RecordEvidenceAsync(employeeA, EvidenceTypes.Document, "الف");
        var second = await _service.RecordEvidenceAsync(employeeB, EvidenceTypes.WorkSample, "ب");

        SignInViewer();
        var all = await _service.ListEvidenceByCriterionAsync();
        var ids = all.SelectMany(group => group.Evidence).Select(item => item.EvidenceId).ToArray();
        Assert.Contains(first.Id, ids);
        Assert.Contains(second.Id, ids);
        Assert.Equal(first.Id, Assert.Single((await _service.ListEvidenceByCriterionAsync(employeeA)).SelectMany(group => group.Evidence)).EvidenceId);
    }

    [Fact]
    public async Task ListEvidenceByCriterion_PermissionLostAfterLoad_IsRefused()
    {
        var own = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        await _service.RecordEvidenceAsync(own, EvidenceTypes.Document, "خود");
        var otherRow = await _service.RecordEvidenceAsync(other, EvidenceTypes.WorkSample, "دیگر");
        var userId = await SeedViewerAccountAsync("criterion-refresh", own);
        await using (var schemaDb = _store.Open())
            await PermissionSchema.EnsureAsync(schemaDb);

        AuthSession.EnableStoreRefresh();
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "criterion-refresh",
            DisplayName = "بیننده تازه‌سازی",
            EmployeeId = own,
            Roles = new[] { AppRoles.Viewer }
        });

        var factory = new SecondCreateHookFactory(_store.Factory(), async () =>
        {
            await using var db = _store.Open();
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                Id = Guid.NewGuid(),
                AppUserId = userId,
                PermissionKey = PermissionKeys.AssessmentsRead,
                Effect = PermissionOverrideEffects.Deny,
                UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });
        var service = new AssessmentEvidenceService(factory);

        var refused = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.ListEvidenceByCriterionAsync());
        Assert.Equal(PermissionService.DeniedMessage, refused.Message);
        Assert.False(PermissionRuntime.Has(PermissionKeys.AssessmentsRead));
        Assert.DoesNotContain(
            (await _service.ListEvidenceAsync(own)).Select(item => item.Id),
            id => id == otherRow.Id);
    }

    [Fact]
    public async Task ListEvidenceByCriterion_PeerAttempt_HidesAssessorAndReviewerDetails()
    {
        var own = await SeedEmployeeAsync();
        var assessor = await SeedEmployeeAsync();
        var attemptId = await SeedPeerAttemptAsync(own, assessor);
        var competency = await SeedCompetencyAsync("peer");
        SignInHr();
        var recorded = await _service.RecordEvidenceAsync(
            own, EvidenceTypes.Document, "مدرک همتا", attemptId, competencyId: competency);
        SignInReviewer();
        await _service.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);

        SignInDirectoryWithoutAssessmentsRead(own);
        var groups = await _service.ListEvidenceByCriterionAsync(own, attemptId);
        var item = Assert.Single(groups.SelectMany(group => group.Evidence), row => row.EvidenceId == recorded.Id);
        Assert.Equal("مدرک همتا", item.Title);
        var names = typeof(CriterionEvidenceItem).GetProperties().Select(property => property.Name).ToArray();
        Assert.DoesNotContain("RecordedBy", names);
        Assert.DoesNotContain("VerifiedBy", names);
        Assert.DoesNotContain("Assessor", names);
        Assert.DoesNotContain("EvaluatorEmployeeId", names);
        Assert.DoesNotContain("Note", names);
        Assert.DoesNotContain("Reviewer", names);

        var listed = Assert.Single(await _service.ListEvidenceAsync(employeeId: own, attemptId: attemptId));
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, listed.RecordedBy);
        Assert.Equal(AssessmentAssessorRules.ConfidentialAssessorLabel, listed.VerifiedBy);
    }

    [Fact]
    public async Task RecordEvidence_OwnRecordWithoutAssessmentsWrite_SavesPending()
    {
        var own = await SeedEmployeeAsync();
        SignInSelfScoped(own);

        var created = await _service.RecordEvidenceAsync(own, EvidenceTypes.Document, "شاهد خود");
        Assert.Equal(EvidenceVerificationStatuses.Pending, created.VerificationStatus);
        Assert.Equal("کاربر خود", created.RecordedBy);
        Assert.Equal(own, created.EmployeeId);
        Assert.Null(created.VerifiedBy);
    }

    [Fact]
    public async Task RecordEvidence_OtherEmployeeOrAttemptOrUnlinked_IsRefused()
    {
        var own = await SeedEmployeeAsync();
        var other = await SeedEmployeeAsync();
        var otherAttempt = await SeedAttemptAsync(other);

        SignInSelfScoped(own);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.RecordEvidenceAsync(other, EvidenceTypes.Document, "دیگری"));
        var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RecordEvidenceAsync(own, EvidenceTypes.Document, "تلاش دیگر", otherAttempt));
        Assert.Equal(AssessmentEvidenceService.AttemptEmployeeMismatchMessage, mismatch.Message);

        SignInSelfScoped(employeeId: null);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.RecordEvidenceAsync(own, EvidenceTypes.Document, "بدون پیوند"));
    }

    [Fact]
    public async Task VerifyEvidence_SubmitterWithoutWrite_IsRefused_OtherReviewerCanVerify()
    {
        var own = await SeedEmployeeAsync();
        SignInSelfScoped(own);
        var created = await _service.RecordEvidenceAsync(own, EvidenceTypes.Document, "برای تأیید");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.VerifyEvidenceAsync(created.Id, EvidenceVerificationStatuses.Verified));

        SignInReviewer();
        var verified = await _service.VerifyEvidenceAsync(created.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(EvidenceVerificationStatuses.Verified, verified.VerificationStatus);
    }

    [Fact]
    public async Task VerifyEvidence_SubmitterWithWrite_FollowsIndependentReviewerRule()
    {
        var own = await SeedEmployeeAsync();
        await SeedHrAccountAsync("evidence-hr", "مدارک منابع انسانی");
        await SeedHrAccountAsync("evidence-reviewer", "بازبین مدارک");
        SignInHrLinked(own);
        var blockedItem = await _service.RecordEvidenceAsync(own, EvidenceTypes.Document, "بازبین دیگر");

        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(blockedItem.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.SubmitterCannotReviewMessage, blocked.Message);

        await using (var db = _store.Open())
        {
            var reviewer = await db.AppUsers.SingleAsync(item => item.Username == "evidence-reviewer");
            reviewer.IsActive = false;
            await db.SaveChangesAsync();
        }

        var missingNote = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEvidenceAsync(blockedItem.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.MissingSelfReviewNoteMessage, missingNote.Message);

        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;
        var selfReviewed = await _service.VerifyEvidenceAsync(
            blockedItem.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت خودبازبینی");
        Assert.Equal(EvidenceVerificationStatuses.Verified, selfReviewed.VerificationStatus);
        var entry = Assert.Single(audit.Entries, item => item.Operation == "SelfReview" && item.Outcome == "success");
        Assert.Equal("یادداشت خودبازبینی", entry.Context!["note"]);

        SignInHrLinked(own);
        var otherItem = await _service.RecordEvidenceAsync(own, EvidenceTypes.WorkSample, "بازبین مستقل");
        await SeedHrAccountAsync("evidence-reviewer", "بازبین مدارک");
        SignInReviewer();
        var verified = await _service.VerifyEvidenceAsync(otherItem.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(EvidenceVerificationStatuses.Verified, verified.VerificationStatus);
        EncryptedAudit.ResetForTests();
    }

    [Fact]
    public async Task BarrierAndDocumentWrites_StillRequireAssessmentsWrite()
    {
        var own = await SeedEmployeeAsync();
        SignInSelfScoped(own);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.RecordBarrierFactorAsync(own, BarrierFactorCategories.External, 3, "مانع خود"));

        var workspace = new AssessmentEvidenceExecutionWorkspaceService(_store.Factory());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => workspace.AddDocumentLinkAsync(new DocumentLinkFormDraft
            {
                EmployeeId = own,
                Title = "پیوند خود",
                ReferencePathOrUrl = "https://docs.example.com/self.pdf"
            }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => workspace.SyncEmployeeDocumentsAsync(own));
    }

    private async Task<AssessmentEvidence> SeedSelfReviewEvidenceAsync()
    {
        var employee = await SeedEmployeeAsync();
        await SeedHrAccountAsync("evidence-hr", "مدارک منابع انسانی");
        SignInHrLinked(employee);
        return await _service.RecordEvidenceAsync(employee, EvidenceTypes.Document, "خودبازبینی");
    }

    private async Task AssertSelfReviewRefusedWithLoggerAsync(bool enabled, bool withKey, string expectedMessage)
    {
        var evidence = await SeedSelfReviewEvidenceAsync();
        var root = Path.Combine(Path.GetTempPath(), "hr-elog-off-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var owner = RSA.Create(3072);
        var store = new EncryptedLogStore(root);
        store.SaveSettings(new EncryptedLogSettings
        {
            Enabled = enabled,
            PublicKeyPem = withKey ? owner.ExportRSAPublicKeyPem() : null,
            MaxFileBytes = 8L * 1024 * 1024,
            RetentionDays = 30
        });
        using var logger = new EncryptedAuditLoggerService(store);
        EncryptedAudit.Current = logger;
        SignInHrLinked(evidence.EmployeeId);

        try
        {
            await AssertSelfReviewRefusedAndUnchangedAsync(evidence, expectedMessage);
        }
        finally
        {
            EncryptedAudit.ResetForTests();
            logger.Dispose();
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }
    }

    private async Task AssertSelfReviewRefusedAndUnchangedAsync(
        AssessmentEvidence evidence,
        string? expectedMessage = null)
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.VerifyEvidenceAsync(
                evidence.Id, EvidenceVerificationStatuses.Verified, rejectReason: "یادداشت خودبازبینی"));
        Assert.Equal(expectedMessage ?? AssessmentEvidenceService.SelfReviewAuditUnconfirmedMessage, refused.Message);
        Assert.False(_service.NoteWasUsed);

        await using var db = _store.Open();
        var stored = await db.AssessmentEvidences.SingleAsync(item => item.Id == evidence.Id);
        Assert.Equal(EvidenceVerificationStatuses.Pending, stored.VerificationStatus);
        Assert.Null(stored.VerifiedBy);
        Assert.Null(stored.VerifiedAt);
    }

    private async Task<Guid> SeedViewerAccountAsync(string username, Guid employeeId)
    {
        await using var db = _store.Open();
        if (!await db.Roles.AnyAsync())
        {
            db.Roles.AddRange(
                new Role { RoleId = 1, Name = AppRoles.Admin },
                new Role { RoleId = 2, Name = AppRoles.Hr },
                new Role { RoleId = 3, Name = AppRoles.Viewer },
                new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
                new Role { RoleId = 5, Name = AppRoles.Employee });
            await db.SaveChangesAsync();
        }

        var roleId = await db.Roles.Where(item => item.Name == AppRoles.Viewer).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = "بیننده تازه‌سازی",
            EmployeeId = employeeId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private async Task<Guid> SeedPeerAttemptAsync(Guid employeeId, Guid assessorId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "PEER-" + (++_seq),
            Title = "آزمون همتا",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        });
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            EvaluatorEmployeeId = assessorId,
            EvaluationType = EvaluationTypes.Peer,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            SubmittedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private static List<EncryptedAuditPayload> DecryptAll(EncryptedAuditLoggerService logger, RSA privateKey)
    {
        var list = new List<EncryptedAuditPayload>();
        if (!Directory.Exists(logger.Store.LogDirectory))
            return list;
        foreach (var file in Directory.GetFiles(logger.Store.LogDirectory, "*.elog.jsonl"))
        {
            foreach (var line in File.ReadLines(file))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                list.Add(EncryptedLogCrypto.Decrypt(EncryptedLogCrypto.DeserializeEnvelope(line), privateKey));
            }
        }

        return list;
    }

    private static EncryptedAuditWrite SampleWrite(string operation) => new()
    {
        Category = "HR.Tests",
        Operation = operation,
        Message = operation
    };

    private async Task SeedExpiredVerifiedEvidenceAsync(Guid employeeId, Guid attemptId)
    {
        await using var db = _store.Open();
        db.AssessmentEvidences.Add(new AssessmentEvidence
        {
            EmployeeId = employeeId,
            AttemptId = attemptId,
            EvidenceType = EvidenceTypes.Document,
            Title = "منقضی",
            RecordedAt = DateTime.UtcNow.AddDays(-10),
            RecordedBy = "seed",
            VerificationStatus = EvidenceVerificationStatuses.Verified,
            VerifiedBy = "seed",
            VerifiedAt = DateTime.UtcNow.AddDays(-9),
            ValidUntil = DateTime.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();
    }

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evidence-hr",
            DisplayName = "مدارک منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInReviewer()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evidence-reviewer",
            DisplayName = "بازبین مدارک",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInViewer()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evidence-viewer",
            DisplayName = "بیننده مدارک",
            Roles = new[] { AppRoles.Viewer }
        });
    }

    private static void SignInEmployeeReader(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evidence-employee",
            DisplayName = "کارمند خواننده",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Employee }
        });
    }

    private static void SignInSelfScoped(Guid? employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evidence-self",
            DisplayName = "کاربر خود",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
    }

    private static void SignInDirectoryWithoutAssessmentsRead(Guid? employeeId)
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "evidence-directory",
            DisplayName = "فهرست بدون ارزیابی",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Viewer }
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.EmployeesRead }, lastAdminSafety: false);
    }

    private static void SignInHrLinked(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evidence-hr",
            DisplayName = "مدارک منابع انسانی",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Hr }
        });
    }

    private async Task SeedHrAccountAsync(string username, string displayName)
    {
        await using var db = _store.Open();
        if (!await db.Roles.AnyAsync())
        {
            db.Roles.AddRange(
                new Role { RoleId = 1, Name = AppRoles.Admin },
                new Role { RoleId = 2, Name = AppRoles.Hr },
                new Role { RoleId = 3, Name = AppRoles.Viewer },
                new Role { RoleId = 4, Name = AppRoles.DepartmentManager },
                new Role { RoleId = 5, Name = AppRoles.Employee });
            await db.SaveChangesAsync();
        }

        if (await db.AppUsers.AnyAsync(item => item.Username == username))
        {
            var existing = await db.AppUsers.SingleAsync(item => item.Username == username);
            existing.IsActive = true;
            await db.SaveChangesAsync();
            return;
        }

        var roleId = await db.Roles.Where(item => item.Name == AppRoles.Hr).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = displayName,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
    }

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();

        public EncryptedLoggingStatus GetStatus() => new();

        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void ReloadSettings()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class FailNextCommitInterceptor : DbTransactionInterceptor
    {
        public bool FailNextCommit { get; set; }

        public override InterceptionResult TransactionCommitting(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result)
        {
            ThrowIfArmed();
            return result;
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            ThrowIfArmed();
            return ValueTask.FromResult(result);
        }

        private void ThrowIfArmed()
        {
            if (!FailNextCommit)
                return;

            FailNextCommit = false;
            throw new InvalidOperationException("simulated commit failure");
        }
    }

    private sealed class SecondCreateHookFactory : IDbContextFactory<PersonnelDbContext>
    {
        private readonly IDbContextFactory<PersonnelDbContext> _inner;
        private readonly Func<Task> _onSecond;
        private int _creates;

        public SecondCreateHookFactory(IDbContextFactory<PersonnelDbContext> inner, Func<Task> onSecond)
        {
            _inner = inner;
            _onSecond = onSecond;
        }

        public PersonnelDbContext CreateDbContext()
        {
            _creates++;
            if (_creates == 2)
                _onSecond().GetAwaiter().GetResult();
            return _inner.CreateDbContext();
        }
    }
}
