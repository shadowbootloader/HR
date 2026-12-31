using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-L03 evidence requirements per criterion. SQLite is not SQL Server.
/// Insufficient evidence is not a score of zero and this package does not close cycles.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class EvidenceRequirementServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentEvidenceService _evidence = null!;
    private EvidenceRequirementService _requirements = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _evidence = new AssessmentEvidenceService(_store.Factory());
        _requirements = new EvidenceRequirementService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AssessmentEvidenceService.TestHookAfterRelatedCycleLoad = null;
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task StatusMatrix_NotRequired_Insufficient_AndSatisfied()
    {
        var ctx = await SeedCycleContextAsync();
        Assert.Equal(
            CriterionEvidenceStatus.NotRequired,
            await _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));

        await _requirements.ReplaceForProfileVersionAsync(ctx.VersionId, new[]
        {
            new EvidenceRequirementDraft
            {
                CriterionCode = "LEAD",
                MinimumCount = 1,
                RequiresVerification = true
            }
        }, CancellationToken.None);

        Assert.Equal(
            CriterionEvidenceStatus.InsufficientEvidence,
            await _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));

        var pending = await RecordLinkedAsync(ctx, "در انتظار");
        Assert.Equal(
            CriterionEvidenceStatus.InsufficientEvidence,
            await _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));

        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(pending.Id, EvidenceVerificationStatuses.Verified);
        Assert.Equal(
            CriterionEvidenceStatus.Satisfied,
            await _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));

        var rejected = await RecordAsHrAsync(ctx, "ردشده");
        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(rejected.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "ناقص");
        SignInHr();
        Assert.Equal(
            CriterionEvidenceStatus.Satisfied,
            await _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));
    }

    [Fact]
    public async Task ExpiredVerifiedEvidence_DoesNotSatisfyRequirement()
    {
        var ctx = await SeedCycleContextAsync();
        await ReplaceLeadAsync(ctx.VersionId, minimum: 1, maxAgeDays: 30);

        var recorded = await RecordLinkedAsync(ctx, "منقضی", validUntil: DateTime.UtcNow.AddDays(10));
        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);

        await using (var db = _store.Open())
        {
            var row = await db.AssessmentEvidences.SingleAsync(item => item.Id == recorded.Id);
            row.ValidUntil = DateTime.UtcNow.AddDays(-1);
            await db.SaveChangesAsync();
        }

        SignInHr();
        Assert.Equal(
            CriterionEvidenceStatus.InsufficientEvidence,
            await _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));
    }

    [Fact]
    public async Task MaxAgeDays_ExcludesOldVerifiedEvidence()
    {
        var ctx = await SeedCycleContextAsync();
        await ReplaceLeadAsync(ctx.VersionId, minimum: 1, maxAgeDays: 7);

        var recorded = await RecordLinkedAsync(ctx, "قدیمی");
        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified);

        await using (var db = _store.Open())
        {
            var row = await db.AssessmentEvidences.SingleAsync(item => item.Id == recorded.Id);
            row.RecordedAt = DateTime.UtcNow.AddDays(-10);
            await db.SaveChangesAsync();
        }

        SignInHr();
        Assert.Equal(
            CriterionEvidenceStatus.InsufficientEvidence,
            await _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));
    }

    [Fact]
    public async Task ConflictedVerifier_CannotReviewAssessedEmployeeEvidence()
    {
        var ctx = await SeedCycleContextAsync();
        var recorded = await RecordLinkedAsync(ctx, "تعارض");

        SignInHrLinked(ctx.EmployeeId, "conflicted-hr", "بازبین متعارض");
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.ConflictedVerifierMessage, refused.Message);

        await using var db = _store.Open();
        var stored = await db.AssessmentEvidences.AsNoTracking().SingleAsync(item => item.Id == recorded.Id);
        Assert.Equal(EvidenceVerificationStatuses.Pending, stored.VerificationStatus);
    }

    [Fact]
    public async Task DuplicateLink_IsRejected_AndSecondCriterionNeedsExplicitAction()
    {
        var ctx = await SeedCycleContextAsync();
        var recorded = await RecordLinkedAsync(ctx, "یک فایل");

        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.LinkEvidenceToCriterionAsync(recorded.Id, "LEAD", ctx.CycleId));
        Assert.Equal(AssessmentEvidenceService.DuplicateCriterionLinkMessage, duplicate.Message);

        var second = await _evidence.LinkEvidenceToCriterionAsync(recorded.Id, "COMM", ctx.CycleId);
        Assert.Equal("COMM", second.CriterionCode);

        await using var db = _store.Open();
        Assert.Equal(2, await db.AssessmentEvidenceCriterionLinks.CountAsync(item => item.EvidenceId == recorded.Id));
    }

    [Fact]
    public async Task InsufficientCoverage_DoesNotChangeTotalScore()
    {
        var ctx = await SeedCycleContextAsync();
        await ReplaceLeadAsync(ctx.VersionId, minimum: 2);
        var attemptId = await SeedAttemptAsync(ctx.EmployeeId, ctx.CycleId, totalScore: 81.5);

        var first = await RecordLinkedAsync(ctx, "پوشش یک");
        SignInReviewer();
        await _evidence.VerifyEvidenceAsync(first.Id, EvidenceVerificationStatuses.Verified);

        SignInHr();
        Assert.Equal(
            CriterionEvidenceStatus.InsufficientEvidence,
            await _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));

        await using var db = _store.Open();
        var attempt = await db.AssessmentAttempts.AsNoTracking().SingleAsync(item => item.AttemptId == attemptId);
        Assert.Equal(81.5, attempt.TotalScore);
        Assert.NotEqual(0, attempt.TotalScore);
    }

    [Fact]
    public async Task Reject_RetriesWhenRelatedCycleAppears_AndRefusesIfThatCycleIsFinalized()
    {
        var ctx = await SeedCycleContextAsync();
        var recorded = await _evidence.RecordEvidenceAsync(
            ctx.EmployeeId,
            EvidenceTypes.Document,
            "مدرک بدون چرخه");
        var hooked = 0;
        AssessmentEvidenceService.TestHookAfterRelatedCycleLoad = async () =>
        {
            if (Interlocked.Increment(ref hooked) != 1)
                return;
            await using var db = _store.Open();
            var evidence = await db.AssessmentEvidences.SingleAsync(item => item.Id == recorded.Id);
            evidence.EvaluationCycleId = ctx.CycleId;
            db.AssessmentEvidenceCriterionLinks.Add(new AssessmentEvidenceCriterionLink
            {
                Id = Guid.NewGuid(),
                EvidenceId = evidence.Id,
                CriterionCode = "LEAD",
                EvaluationCycleId = ctx.CycleId,
                EmployeeId = evidence.EmployeeId
            });
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == ctx.CycleId);
            cycle.Status = EvaluationCycleStatuses.Closed;
            cycle.LifecycleStatus = EvaluationCycleLifecycleStatuses.Finalized;
            cycle.IsActive = false;
            await db.SaveChangesAsync();
        };
        try
        {
            SignInReviewer();
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _evidence.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Rejected, rejectReason: "رد پس از پیوند"));
            Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, refused.Message);
        }
        finally
        {
            AssessmentEvidenceService.TestHookAfterRelatedCycleLoad = null;
        }

        await using var check = _store.Open();
        Assert.Equal(EvidenceVerificationStatuses.Pending,
            (await check.AssessmentEvidences.AsNoTracking().SingleAsync(item => item.Id == recorded.Id)).VerificationStatus);
        Assert.True(hooked >= 2);
    }

    [Fact]
    public async Task Link_RetriesWhenRelatedCycleSetChanges_AndRefusesIfNewCycleIsFinalized()
    {
        var ctx = await SeedCycleContextAsync();
        var otherCycleId = await SeedClosedCycleAsync();
        await using (var db = _store.Open())
        {
            var other = await db.EvaluationCycles.SingleAsync(item => item.Id == otherCycleId);
            other.Status = EvaluationCycleStatuses.Active;
            other.LifecycleStatus = EvaluationCycleLifecycleStatuses.Open;
            other.IsActive = true;
            await db.SaveChangesAsync();
        }

        var recorded = await _evidence.RecordEvidenceAsync(
            ctx.EmployeeId,
            EvidenceTypes.Document,
            "مدرک برای پیوند دوباره");
        var hooked = 0;
        AssessmentEvidenceService.TestHookAfterRelatedCycleLoad = async () =>
        {
            if (Interlocked.Increment(ref hooked) != 1)
                return;
            await using var db = _store.Open();
            db.AssessmentEvidenceCriterionLinks.Add(new AssessmentEvidenceCriterionLink
            {
                Id = Guid.NewGuid(),
                EvidenceId = recorded.Id,
                CriterionCode = "COMM",
                EvaluationCycleId = otherCycleId,
                EmployeeId = recorded.EmployeeId
            });
            var other = await db.EvaluationCycles.SingleAsync(item => item.Id == otherCycleId);
            other.Status = EvaluationCycleStatuses.Closed;
            other.LifecycleStatus = EvaluationCycleLifecycleStatuses.Finalized;
            other.IsActive = false;
            await db.SaveChangesAsync();
        };
        try
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _evidence.LinkEvidenceToCriterionAsync(recorded.Id, "LEAD", ctx.CycleId));
            Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, refused.Message);
        }
        finally
        {
            AssessmentEvidenceService.TestHookAfterRelatedCycleLoad = null;
        }

        await using var check = _store.Open();
        Assert.False(await check.AssessmentEvidenceCriterionLinks.AsNoTracking()
            .AnyAsync(item => item.EvidenceId == recorded.Id && item.CriterionCode == "LEAD"));
        Assert.True(hooked >= 2);
    }

    [Fact]
    public async Task StatusChangeAfterFinalize_IsRejected()
    {
        var ctx = await SeedCycleContextAsync();
        var recorded = await RecordLinkedAsync(ctx, "پس از بستن");

        await using (var db = _store.Open())
        {
            var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == ctx.CycleId);
            cycle.Status = EvaluationCycleStatuses.Closed;
            cycle.LifecycleStatus = EvaluationCycleLifecycleStatuses.Finalized;
            await db.SaveChangesAsync();
        }

        SignInReviewer();
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _evidence.VerifyEvidenceAsync(recorded.Id, EvidenceVerificationStatuses.Verified));
        Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, refused.Message);

        await using var check = _store.Open();
        var stored = await check.AssessmentEvidences.AsNoTracking().SingleAsync(item => item.Id == recorded.Id);
        Assert.Equal(EvidenceVerificationStatuses.Pending, stored.VerificationStatus);
        var cycleAfter = await check.EvaluationCycles.AsNoTracking().SingleAsync(item => item.Id == ctx.CycleId);
        Assert.Equal(EvaluationCycleStatuses.Closed, cycleAfter.Status);
    }

    [Fact]
    public async Task UpsertSecondRequirement_KeepsTheFirst()
    {
        var ctx = await SeedCycleContextAsync();
        await _requirements.UpsertForCriterionAsync(ctx.VersionId, new EvidenceRequirementDraft
        {
            CriterionCode = "LEAD",
            MinimumCount = 1,
            RequiresVerification = true
        }, CancellationToken.None);
        await _requirements.UpsertForCriterionAsync(ctx.VersionId, new EvidenceRequirementDraft
        {
            CriterionCode = "COMM",
            MinimumCount = 2,
            RequiresVerification = true
        }, CancellationToken.None);

        var rows = await _requirements.ListForProfileVersionAsync(ctx.VersionId);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, item => item.CriterionCode == "LEAD" && item.MinimumCount == 1);
        Assert.Contains(rows, item => item.CriterionCode == "COMM" && item.MinimumCount == 2);
    }

    [Fact]
    public async Task UpsertExistingCriterion_PreservesOtherSettings_AndDoesNotMergeRows()
    {
        var ctx = await SeedCycleContextAsync();
        await _requirements.ReplaceForProfileVersionAsync(ctx.VersionId, new[]
        {
            new EvidenceRequirementDraft
            {
                CriterionCode = "LEAD",
                EvidenceType = EvidenceTypes.WorkSample,
                MinimumCount = 2,
                MaxAgeDays = 14,
                RequiresVerification = false,
                Sensitivity = "High"
            },
            new EvidenceRequirementDraft
            {
                CriterionCode = "LEAD",
                EvidenceType = EvidenceTypes.Document,
                MinimumCount = 1,
                MaxAgeDays = 30,
                RequiresVerification = true,
                Sensitivity = "Normal"
            }
        }, CancellationToken.None);

        var ambiguous = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _requirements.UpsertForCriterionAsync(ctx.VersionId, new EvidenceRequirementDraft
            {
                CriterionCode = "LEAD",
                MinimumCount = 2,
                RequiresVerification = true
            }, CancellationToken.None));
        Assert.Equal(EvidenceRequirementService.AmbiguousCriterionRequirementMessage, ambiguous.Message);

        var rows = await _requirements.ListForProfileVersionAsync(ctx.VersionId);
        Assert.Equal(2, rows.Count);
        var workSample = Assert.Single(rows, item => item.EvidenceType == EvidenceTypes.WorkSample);
        Assert.Equal("LEAD", workSample.CriterionCode);
        Assert.Equal(2, workSample.MinimumCount);
        Assert.Equal(14, workSample.MaxAgeDays);
        Assert.False(workSample.RequiresVerification);
        Assert.Equal("High", workSample.Sensitivity);
        var document = Assert.Single(rows, item => item.EvidenceType == EvidenceTypes.Document);
        Assert.Equal("LEAD", document.CriterionCode);
        Assert.Equal(1, document.MinimumCount);
        Assert.Equal(30, document.MaxAgeDays);
        Assert.True(document.RequiresVerification);
        Assert.Equal("Normal", document.Sensitivity);

        await _requirements.ReplaceForProfileVersionAsync(ctx.VersionId, new[]
        {
            new EvidenceRequirementDraft
            {
                CriterionCode = "COMM",
                EvidenceType = EvidenceTypes.MeetingMinutes,
                MinimumCount = 3,
                MaxAgeDays = 21,
                RequiresVerification = false,
                Sensitivity = "Restricted"
            }
        }, CancellationToken.None);
        await _requirements.UpsertForCriterionAsync(ctx.VersionId, new EvidenceRequirementDraft
        {
            CriterionCode = "COMM",
            MinimumCount = 3,
            RequiresVerification = true
        }, CancellationToken.None);

        var single = Assert.Single(await _requirements.ListForProfileVersionAsync(ctx.VersionId));
        Assert.Equal("COMM", single.CriterionCode);
        Assert.Equal(EvidenceTypes.MeetingMinutes, single.EvidenceType);
        Assert.Equal(3, single.MinimumCount);
        Assert.Equal(21, single.MaxAgeDays);
        Assert.False(single.RequiresVerification);
        Assert.Equal("Restricted", single.Sensitivity);
    }

    [Fact]
    public async Task UiStyleSave_OnMultiRowCriterion_DoesNotReportSuccess()
    {
        var ctx = await SeedCycleContextAsync();
        await _requirements.ReplaceForProfileVersionAsync(ctx.VersionId, new[]
        {
            new EvidenceRequirementDraft
            {
                CriterionCode = "LEAD",
                EvidenceType = EvidenceTypes.WorkSample,
                MinimumCount = 2,
                MaxAgeDays = 10,
                RequiresVerification = true,
                Sensitivity = "High"
            },
            new EvidenceRequirementDraft
            {
                CriterionCode = "LEAD",
                EvidenceType = EvidenceTypes.Approval,
                MinimumCount = 1,
                MaxAgeDays = 5,
                RequiresVerification = false,
                Sensitivity = "Normal"
            }
        }, CancellationToken.None);

        var workspace = new AssessmentEvidenceExecutionWorkspaceService(_store.Factory());
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workspace.UpsertEvidenceRequirementAsync(ctx.VersionId, new EvidenceRequirementDraft
            {
                CriterionCode = "LEAD",
                MinimumCount = 4,
                RequiresVerification = true
            }));
        Assert.Equal(EvidenceRequirementService.AmbiguousCriterionRequirementMessage, refused.Message);

        var rows = await _requirements.ListForProfileVersionAsync(ctx.VersionId);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, item => item.EvidenceType == EvidenceTypes.WorkSample && item.MinimumCount == 2 && item.MaxAgeDays == 10);
        Assert.Contains(rows, item => item.EvidenceType == EvidenceTypes.Approval && item.MinimumCount == 1 && item.MaxAgeDays == 5);
    }

    [Fact]
    public async Task StatusChange_ChecksEveryRelatedCycle_NotOnlyTheFirst()
    {
        var ctx = await SeedCycleContextAsync();
        var closedCycleId = await SeedClosedCycleAsync();
        var attemptId = await SeedAttemptAsync(ctx.EmployeeId, closedCycleId, totalScore: 70);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _evidence.RecordEvidenceAsync(
                ctx.EmployeeId,
                EvidenceTypes.WorkSample,
                "چرخه دوم بسته",
                attemptId: attemptId,
                evaluationCycleId: ctx.CycleId,
                criterionCode: "LEAD"));
        Assert.Equal(AssessmentEvidenceService.FinalizedCycleStatusChangeMessage, refused.Message);

        await using var db = _store.Open();
        Assert.False(await db.AssessmentEvidences.AsNoTracking().AnyAsync(item => item.Title == "چرخه دوم بسته"));
        var openCycle = await db.EvaluationCycles.AsNoTracking().SingleAsync(item => item.Id == ctx.CycleId);
        Assert.Equal(EvaluationCycleStatuses.Active, openCycle.Status);
    }

    [Fact]
    public async Task ReplaceRequirements_RequiresJobProfilesWrite()
    {
        var ctx = await SeedCycleContextAsync();
        SignInViewer();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _requirements.ReplaceForProfileVersionAsync(ctx.VersionId, Array.Empty<EvidenceRequirementDraft>(), CancellationToken.None));
    }

    [Fact]
    public async Task EvaluateCriterion_SelfScopeCannotReadAnotherEmployee()
    {
        var ctx = await SeedCycleContextAsync();
        var other = await SeedEmployeeAsync();
        SignInEmployee(other);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _requirements.EvaluateCriterionAsync(ctx.EmployeeId, ctx.CycleId, "LEAD", CancellationToken.None));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
    }

    [Fact]
    public async Task RecordEvidence_SetsContentVersionAndKeepsCompetency()
    {
        var ctx = await SeedCycleContextAsync();
        var competencyId = await SeedCompetencyAsync();
        var recorded = await _evidence.RecordEvidenceAsync(
            ctx.EmployeeId,
            EvidenceTypes.Document,
            "با شایستگی",
            competencyId: competencyId,
            evaluationCycleId: ctx.CycleId,
            criterionCode: "LEAD");

        Assert.Equal(competencyId, recorded.CompetencyId);
        Assert.Equal(ctx.CycleId, recorded.EvaluationCycleId);
        Assert.Equal(ctx.VersionId, recorded.JobProfileVersionId);
        Assert.Equal("LEAD", recorded.CriterionCode);
        Assert.Equal(1, recorded.ContentVersion);
    }

    private async Task ReplaceLeadAsync(Guid versionId, int minimum, int? maxAgeDays = null)
        => await _requirements.ReplaceForProfileVersionAsync(versionId, new[]
        {
            new EvidenceRequirementDraft
            {
                CriterionCode = "LEAD",
                MinimumCount = minimum,
                MaxAgeDays = maxAgeDays,
                RequiresVerification = true
            }
        }, CancellationToken.None);

    private async Task<AssessmentEvidence> RecordLinkedAsync(
        CycleContext ctx,
        string title,
        DateTime? validUntil = null)
        => await _evidence.RecordEvidenceAsync(
            ctx.EmployeeId,
            EvidenceTypes.WorkSample,
            title,
            validUntil: validUntil,
            evaluationCycleId: ctx.CycleId,
            criterionCode: "LEAD");

    private async Task<AssessmentEvidence> RecordAsHrAsync(CycleContext ctx, string title)
    {
        SignInHr();
        return await RecordLinkedAsync(ctx, title);
    }

    private async Task<CycleContext> SeedCycleContextAsync()
    {
        var employeeId = await SeedEmployeeAsync();
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var profileId = Guid.NewGuid();
        db.JobProfiles.Add(new JobProfile
        {
            Id = profileId,
            Code = "JP-L03-" + (++_seq),
            Title = "شناسنامه الزام",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        var versionId = Guid.NewGuid();
        db.JobProfileVersions.Add(new JobProfileVersion
        {
            Id = versionId,
            JobProfileId = profileId,
            VersionNumber = 1,
            Code = "JP-L03-" + _seq,
            Title = "نسخه الزام",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 3,
            PublishedAt = DateTime.UtcNow,
            PublishedBy = "test"
        });
        var cycleId = Guid.NewGuid();
        db.EvaluationCycles.Add(new EvaluationCycle
        {
            Id = cycleId,
            Code = "CY-L03-" + _seq,
            Title = "چرخه الزام",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = EvaluationCycleStatuses.Active,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        var snapshotId = Guid.NewGuid();
        db.EvaluationCycleSnapshots.Add(new EvaluationCycleSnapshot
        {
            Id = snapshotId,
            EvaluationCycleId = cycleId,
            TakenAt = DateTime.UtcNow,
            TakenBy = "test"
        });
        db.EvaluationCycleEmployeeSnapshots.Add(new EvaluationCycleEmployeeSnapshot
        {
            Id = Guid.NewGuid(),
            CycleSnapshotId = snapshotId,
            EmployeeId = employeeId,
            JobProfileVersionId = versionId
        });
        await db.SaveChangesAsync();
        return new CycleContext(employeeId, cycleId, versionId);
    }

    private async Task<Guid> SeedClosedCycleAsync()
    {
        await using var db = _store.Open();
        var cycleId = Guid.NewGuid();
        db.EvaluationCycles.Add(new EvaluationCycle
        {
            Id = cycleId,
            Code = "CY-L03-CL-" + (++_seq),
            Title = "چرخه بسته الزام",
            StartDate = new DateTime(2025, 1, 1),
            EndDate = new DateTime(2025, 12, 31),
            Status = EvaluationCycleStatuses.Closed,
            LifecycleStatus = EvaluationCycleLifecycleStatuses.Finalized,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return cycleId;
    }

    private async Task<Guid> SeedEmployeeAsync()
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
        var employee = SqlitePersonnelStore.NewEmployee($"410000{seq:D4}", $"l03-{seq}@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync()
    {
        await using var db = _store.Open();
        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = "lead-l03-" + (++_seq),
            Title = "رهبری الزام",
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "l03"
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<Guid> SeedAttemptAsync(Guid employeeId, Guid cycleId, double totalScore)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "L03-" + (++_seq),
            Title = "آزمون الزام",
            Category = "عمومی",
            CreatedAt = DateTime.UtcNow
        });
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            EvaluationCycleId = cycleId,
            EvaluationType = EvaluationTypes.Manager,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-20),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = totalScore
        });
        await db.SaveChangesAsync();
        return attemptId;
    }

    private static void SignInHr()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "l03-hr",
            DisplayName = "منابع انسانی الزام",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInReviewer()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "l03-reviewer",
            DisplayName = "بازبین الزام",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInHrLinked(Guid employeeId, string username, string displayName)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = username,
            DisplayName = displayName,
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInViewer()
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "l03-viewer",
            DisplayName = "بیننده الزام",
            Roles = new[] { AppRoles.Viewer }
        });
    }

    private static void SignInEmployee(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "l03-employee",
            DisplayName = "کارمند الزام",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Employee }
        });
    }

    private sealed record CycleContext(Guid EmployeeId, Guid CycleId, Guid VersionId);
}
