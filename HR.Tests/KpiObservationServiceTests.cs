using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// KPI observations with provenance: record, verify, correct, evaluate, and reproduce.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class KpiObservationServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private JobProfileService _profiles = null!;
    private EvaluationCycleService _cycles = null!;
    private EvaluationCyclesWorkspaceService _cycleWorkspace = null!;
    private KpiObservationService _observations = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        EncryptedAudit.ResetForTests();
        EncryptedAudit.Current = new ConfirmingAuditLogger(true);
        _store = await SqlitePersonnelStore.CreateAsync();
        await SeedLookupsAsync();
        _profiles = new JobProfileService(_store.Factory());
        _cycles = new EvaluationCycleService(_store.Factory());
        _cycleWorkspace = new EvaluationCyclesWorkspaceService(_store.Factory());
        _observations = new KpiObservationService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        PermissionRuntime.Clear();
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task BoundaryValues_NormalizeAtMinTargetAndMax()
    {
        var seeded = await SeedReadyCycleAsync("BND");
        var min = await RecordAndVerifyAsync(seeded, "QTY", 50m);
        Assert.Equal(0m, min.NormalizedValue);

        await _observations.CorrectAsync(min.Id, 80m, "رسیدن به هدف");
        var atTarget = await _observations.VerifyAsync(min.Id, KpiObservationStatuses.Verified, "هدف");
        Assert.Equal(80m, atTarget.RawValue);
        Assert.Equal(100m, atTarget.NormalizedValue);

        await _observations.CorrectAsync(min.Id, 100m, "سقف");
        var atMax = await _observations.VerifyAsync(min.Id, KpiObservationStatuses.Verified, "سقف");
        Assert.Equal(100m, atMax.NormalizedValue);

        await _observations.CorrectAsync(min.Id, 140m, "بالای سقف");
        var above = await _observations.VerifyAsync(min.Id, KpiObservationStatuses.Verified, "بالای سقف");
        Assert.Equal(100m, above.NormalizedValue);
    }

    [Fact]
    public async Task WrongUnit_IsRejected()
    {
        var seeded = await SeedReadyCycleAsync("UNIT");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _observations.RecordAsync(Draft(seeded, "QTY", 80m, unit: "ساعت")));
        Assert.Equal(KpiObservationService.WrongUnitMessage, error.Message);
        await using var db = _store.Open();
        Assert.Equal(0, await db.KpiObservations.CountAsync());
    }

    [Fact]
    public async Task DuplicatePeriod_IsRejected()
    {
        var seeded = await SeedReadyCycleAsync("DUP");
        await RecordAsync(seeded, "QTY", 80m);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RecordAsync(seeded, "QTY", 90m));
        Assert.Equal(KpiObservationService.DuplicatePeriodMessage, error.Message);
        await using var db = _store.Open();
        Assert.Equal(1, await db.KpiObservations.CountAsync());
    }

    [Fact]
    public async Task WrongCycle_IsRejected()
    {
        var seeded = await SeedReadyCycleAsync("CYC");
        var missingCycle = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _observations.RecordAsync(new KpiObservationDraft
            {
                EmployeeId = seeded.EmployeeId,
                EvaluationCycleId = Guid.NewGuid(),
                JobProfileVersionId = seeded.VersionId,
                KpiCode = "QTY",
                PeriodStart = seeded.PeriodStart,
                PeriodEnd = seeded.PeriodEnd,
                RawValue = 80m,
                Unit = "عدد",
                SourceKind = KpiObservationSourceKinds.Manual
            }));
        Assert.Equal(KpiObservationService.MissingCycleMessage, missingCycle.Message);

        var wrongVersion = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _observations.RecordAsync(new KpiObservationDraft
            {
                EmployeeId = seeded.EmployeeId,
                EvaluationCycleId = seeded.CycleId,
                JobProfileVersionId = Guid.NewGuid(),
                KpiCode = "QTY",
                PeriodStart = seeded.PeriodStart,
                PeriodEnd = seeded.PeriodEnd,
                RawValue = 80m,
                Unit = "عدد",
                SourceKind = KpiObservationSourceKinds.Manual
            }));
        Assert.Equal(KpiObservationService.WrongVersionMessage, wrongVersion.Message);

        var outside = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _observations.RecordAsync(new KpiObservationDraft
            {
                EmployeeId = seeded.EmployeeId,
                EvaluationCycleId = seeded.CycleId,
                KpiCode = "QTY",
                PeriodStart = seeded.PeriodStart.AddYears(-1),
                PeriodEnd = seeded.PeriodEnd.AddYears(-1),
                RawValue = 80m,
                Unit = "عدد",
                SourceKind = KpiObservationSourceKinds.Manual
            }));
        Assert.Equal(KpiObservationService.PeriodOutsideCycleMessage, outside.Message);
    }

    [Fact]
    public async Task MissingVerifiedValue_FollowsVersionMissingDataPolicy()
    {
        var zero = await SeedReadyCycleAsync("MISS-Z", JobProfileMissingDataPolicies.Zero);
        await RecordAndVerifyAsync(zero, "QTY", 80m);
        var zeroScore = await _observations.EvaluateCycleAsync(zero.EmployeeId, zero.CycleId);
        Assert.Contains("QLT", zeroScore.MissingKpiCodes);
        Assert.Equal(70m, zeroScore.WeightedScore);
        Assert.Equal(JobProfileMissingDataPolicies.Zero, zeroScore.Items.Single(item => item.Code == "QLT").MissingDataPolicy);

        var skip = await SeedReadyCycleAsync("MISS-S", JobProfileMissingDataPolicies.Skip);
        await RecordAndVerifyAsync(skip, "QTY", 80m);
        var skipScore = await _observations.EvaluateCycleAsync(skip.EmployeeId, skip.CycleId);
        Assert.Equal(100m, skipScore.WeightedScore);
        Assert.False(skipScore.Items.Single(item => item.Code == "QLT").IncludedInTotal);

        var fail = await SeedReadyCycleAsync("MISS-F", JobProfileMissingDataPolicies.Fail);
        await RecordAndVerifyAsync(fail, "QTY", 80m);
        var failScore = await _observations.EvaluateCycleAsync(fail.EmployeeId, fail.CycleId);
        Assert.Equal(0m, failScore.WeightedScore);
        Assert.False(failScore.IsComplete);
    }

    [Fact]
    public async Task Correction_InsertsAuditRowAndKeepsPreviousValue()
    {
        var seeded = await SeedReadyCycleAsync("CORR");
        var recorded = await RecordAndVerifyAsync(seeded, "QTY", 70m);
        var corrected = await _observations.CorrectAsync(recorded.Id, 90m, "اصلاح منبع");

        Assert.Equal(90m, corrected.RawValue);
        var correction = Assert.Single(corrected.Corrections);
        Assert.Equal(70m, correction.PreviousRawValue);
        Assert.Equal(90m, correction.NewRawValue);
        Assert.Equal("اصلاح منبع", correction.Reason);
        Assert.False(string.IsNullOrWhiteSpace(correction.CorrectedBy));
        Assert.False(string.IsNullOrWhiteSpace(correction.ApprovedBy));

        await using var db = _store.Open();
        var stored = await db.KpiObservations.AsNoTracking().SingleAsync(item => item.Id == recorded.Id);
        Assert.Equal(90m, stored.RawValue);
        var audit = await db.KpiObservationCorrections.AsNoTracking().SingleAsync(item => item.ObservationId == recorded.Id);
        Assert.Equal(70m, audit.PreviousRawValue);
        Assert.Equal(90m, audit.NewRawValue);
    }

    [Fact]
    public async Task DisputedAndExcluded_AreOmittedFromEvaluation()
    {
        var seeded = await SeedReadyCycleAsync("STAT");
        var qty = await RecordAsync(seeded, "QTY", 80m);
        var qlt = await RecordAsync(seeded, "QLT", 90m);
        await _observations.VerifyAsync(qty.Id, KpiObservationStatuses.Verified, "تأیید کمیت");
        await _observations.VerifyAsync(qlt.Id, KpiObservationStatuses.Disputed, "اعتراض کیفیت");

        var disputed = await _observations.EvaluateCycleAsync(seeded.EmployeeId, seeded.CycleId);
        Assert.Contains("QLT", disputed.MissingKpiCodes);
        Assert.Equal(70m, disputed.WeightedScore);

        await _observations.VerifyAsync(qlt.Id, KpiObservationStatuses.Excluded, "کنارگذاری کیفیت");
        var excluded = await _observations.EvaluateCycleAsync(seeded.EmployeeId, seeded.CycleId);
        Assert.Contains("QLT", excluded.MissingKpiCodes);
        Assert.DoesNotContain(excluded.Items, item => item.Code == "QLT" && item.ActualValue == 90m);
    }

    [Fact]
    public async Task HistoricalReproduce_UsesObservationIdsAndVersionId()
    {
        var seeded = await SeedReadyCycleAsync("HIST");
        var qty = await RecordAndVerifyAsync(seeded, "QTY", 80m);
        var qlt = await RecordAndVerifyAsync(seeded, "QLT", 90m);
        var first = await _observations.EvaluateCycleAsync(seeded.EmployeeId, seeded.CycleId);
        Assert.Equal(100m, first.WeightedScore);

        await _profiles.SetKpisAsync(seeded.ProfileId, new[]
        {
            Kpi("QTY", JobProfileKpiDimensions.Quantity, 10m, JobProfileMissingDataPolicies.Zero),
            Kpi("QLT", JobProfileKpiDimensions.Quality, 90m, JobProfileMissingDataPolicies.Zero)
        });

        var provenance = await _observations.GetProvenanceAsync(seeded.EmployeeId, seeded.CycleId);
        Assert.Equal(seeded.VersionId, provenance.JobProfileVersionId);
        Assert.Contains(qty.Id, provenance.ObservationIds);
        Assert.Contains(qlt.Id, provenance.ObservationIds);

        var reproduced = await _observations.ReproduceAsync(provenance.JobProfileVersionId, provenance.ObservationIds);
        Assert.Equal(first.WeightedScore, reproduced.WeightedScore);
        Assert.Equal(first.IsComplete, reproduced.IsComplete);

        var afterLiveEdit = await _observations.EvaluateCycleAsync(seeded.EmployeeId, seeded.CycleId);
        Assert.Equal(first.WeightedScore, afterLiveEdit.WeightedScore);
    }

    [Fact]
    public async Task Delete_IsRefusedWhenPublishedAggregateUsesCycle()
    {
        var seeded = await SeedReadyCycleAsync("DEL");
        var recorded = await RecordAndVerifyAsync(seeded, "QTY", 80m);
        await SeedPublishedAggregateAsync(seeded);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _observations.DeleteAsync(recorded.Id));
        Assert.Equal(KpiObservationService.PublishedAggregateDeleteMessage, error.Message);

        await using var db = _store.Open();
        Assert.Equal(1, await db.KpiObservations.CountAsync(item => item.Id == recorded.Id));
    }

    [Fact]
    public async Task RecordAndVerify_RequireDedicatedPermissions()
    {
        var seeded = await SeedReadyCycleAsync("PERM");
        SignIn(AppRoles.Employee, seeded.EmployeeId);
        var recordDenied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            RecordAsync(seeded, "QTY", 80m));
        Assert.Equal(PermissionService.DeniedMessage, recordDenied.Message);

        SignIn(AppRoles.Hr);
        var recorded = await RecordAsync(seeded, "QTY", 80m);
        SignIn(AppRoles.Viewer);
        var verifyDenied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _observations.VerifyAsync(recorded.Id, KpiObservationStatuses.Verified, "تأیید"));
        Assert.Equal(PermissionService.DeniedMessage, verifyDenied.Message);
    }

    [Fact]
    public async Task EmployeeRead_IsSelfScoped()
    {
        var seeded = await SeedReadyCycleAsync("SELF");
        var other = await SeedEmployeeAsync("دیگر");
        await RecordAndVerifyAsync(seeded, "QTY", 80m);

        SignIn(AppRoles.Employee, seeded.EmployeeId);
        var own = await _observations.GetProvenanceAsync(seeded.EmployeeId, seeded.CycleId);
        Assert.Equal(seeded.EmployeeId, own.EmployeeId);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _observations.GetProvenanceAsync(other.EmployeeId, seeded.CycleId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
        Assert.False(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Employee }, PermissionKeys.JobProfilesRead));
        Assert.True(PermissionCatalog.RoleDefaultAllows(new[] { AppRoles.Employee }, PermissionKeys.KpiReadSelf));
        Assert.False(KpiObservationService.CanOpenScreen && PermissionRuntime.Has(PermissionKeys.JobProfilesRead));
    }

    [Fact]
    public async Task Viewer_CannotReadAnyEmployeeProvenance()
    {
        var seeded = await SeedReadyCycleAsync("VIEW");
        await RecordAndVerifyAsync(seeded, "QTY", 80m);
        SignIn(AppRoles.Viewer);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _observations.GetProvenanceAsync(seeded.EmployeeId, seeded.CycleId));
        Assert.Equal(KpiObservationService.ReadDeniedMessage, denied.Message);
    }

    [Fact]
    public async Task DepartmentManager_ReadsOnlyOwnUnit()
    {
        var ownDept = await SeedDepartmentAsync("واحد-خود");
        var otherDept = await SeedDepartmentAsync("واحد-دیگر");
        var manager = await SeedEmployeeAsync("مدیر", ownDept);
        await using (var db = _store.Open())
        {
            var dept = await db.Departments.SingleAsync(item => item.DepartmentId == ownDept);
            dept.ManagerEmployeeId = manager.EmployeeId;
            await db.SaveChangesAsync();
        }

        var own = await SeedReadyCycleAsync("UNIT-OWN", departmentId: ownDept);
        var other = await SeedReadyCycleAsync("UNIT-OTH", departmentId: otherDept);
        await RecordAndVerifyAsync(own, "QTY", 80m);
        await RecordAndVerifyAsync(other, "QTY", 80m);

        SignIn(AppRoles.DepartmentManager, manager.EmployeeId);
        var visible = await _observations.GetProvenanceAsync(own.EmployeeId, own.CycleId);
        Assert.Equal(own.EmployeeId, visible.EmployeeId);

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _observations.GetProvenanceAsync(other.EmployeeId, other.CycleId));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, denied.Message);
    }

    [Fact]
    public async Task ReproduceAsync_AuthorizesEveryObservationAndEmptyVersionRead()
    {
        var first = await SeedReadyCycleAsync("REP-A");
        var second = await SeedReadyCycleAsync("REP-B");
        var firstObs = await RecordAndVerifyAsync(first, "QTY", 80m);
        var secondObs = await RecordAndVerifyAsync(second, "QTY", 80m);

        SignIn(AppRoles.Employee, first.EmployeeId);
        var mixed = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _observations.ReproduceAsync(first.VersionId, new[] { firstObs.Id, secondObs.Id }));
        Assert.Equal(EmployeeReadAccess.SelfScopeDeniedMessage, mixed.Message);

        var emptyForeign = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _observations.ReproduceAsync(second.VersionId, Array.Empty<Guid>()));
        Assert.Equal(KpiObservationService.VersionReadDeniedMessage, emptyForeign.Message);

        var ownEmpty = await _observations.ReproduceAsync(first.VersionId, Array.Empty<Guid>());
        Assert.Contains("QTY", ownEmpty.MissingKpiCodes);

        SignIn(AppRoles.Hr);
        var both = await _observations.ReproduceAsync(first.VersionId, new[] { firstObs.Id });
        Assert.Equal(80m, both.Items.Single(item => item.Code == "QTY").ActualValue);
    }

    [Fact]
    public async Task VerifyAsync_RollsBackWhenAuditWriteFails()
    {
        var seeded = await SeedReadyCycleAsync("AUD");
        var recorded = await RecordAsync(seeded, "QTY", 80m);
        EncryptedAudit.Current = new ConfirmingAuditLogger(false);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _observations.VerifyAsync(recorded.Id, KpiObservationStatuses.Verified, "تأیید"));
        Assert.Equal(KpiObservationService.AuditFailedMessage, error.Message);

        await using var db = _store.Open();
        var stored = await db.KpiObservations.AsNoTracking().SingleAsync(item => item.Id == recorded.Id);
        Assert.Equal(KpiObservationStatuses.PendingValidation, stored.Status);
        Assert.Null(stored.VerifiedAt);
    }

    private async Task<SeededCycle> SeedReadyCycleAsync(
        string suffix,
        string missingPolicy = JobProfileMissingDataPolicies.Zero,
        short? departmentId = null)
    {
        var employee = await SeedEmployeeAsync("شاخص-" + suffix, departmentId);
        var profile = await _profiles.CreateJobProfileAsync(new JobProfileRecord
        {
            Code = "JP-" + suffix,
            Title = "شاخص " + suffix,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            IsActive = true
        });
        await _profiles.SetKpisAsync(profile.Id, new[]
        {
            Kpi("QTY", JobProfileKpiDimensions.Quantity, 70m, missingPolicy),
            Kpi("QLT", JobProfileKpiDimensions.Quality, 30m, missingPolicy)
        });
        await _profiles.AssignEmployeeJobProfileAsync(
            employee.EmployeeId,
            profile.Id,
            new DateTime(2025, 12, 1),
            isPrimary: true);

        var cycle = await _cycles.CreateCycleAsync(Cycle("KPI-" + suffix, "چرخه " + suffix));
        await _cycleWorkspace.ActivateAsync(cycle.Id);

        await using var db = _store.Open();
        var snapshot = await db.EvaluationCycleEmployeeSnapshots.AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employee.EmployeeId);
        return new SeededCycle(
            employee.EmployeeId,
            cycle.Id,
            profile.Id,
            snapshot.JobProfileVersionId!.Value,
            cycle.StartDate,
            cycle.EndDate);
    }

    private async Task<KpiObservationRecord> RecordAsync(SeededCycle seeded, string code, decimal raw)
        => await _observations.RecordAsync(Draft(seeded, code, raw, "عدد"));

    private async Task<KpiObservationRecord> RecordAndVerifyAsync(SeededCycle seeded, string code, decimal raw)
    {
        var recorded = await RecordAsync(seeded, code, raw);
        return await _observations.VerifyAsync(recorded.Id, KpiObservationStatuses.Verified, "تأیید " + code);
    }

    private static KpiObservationDraft Draft(SeededCycle seeded, string code, decimal raw, string unit)
        => new()
        {
            EmployeeId = seeded.EmployeeId,
            EvaluationCycleId = seeded.CycleId,
            JobProfileVersionId = seeded.VersionId,
            KpiCode = code,
            PeriodStart = seeded.PeriodStart,
            PeriodEnd = seeded.PeriodEnd,
            RawValue = raw,
            Unit = unit,
            SourceKind = KpiObservationSourceKinds.Manual,
            SourceRef = "test",
            ObservedAt = seeded.PeriodEnd
        };

    private static JobProfileKpiRecord Kpi(string code, string dimension, decimal weight, string missingPolicy)
        => new()
        {
            Code = code,
            Title = code,
            Dimension = dimension,
            WeightPercent = weight,
            TargetValue = 80m,
            MinAcceptableValue = 50m,
            MaxScoreValue = 100m,
            MissingDataPolicy = missingPolicy,
            DataSource = "سامانه",
            Unit = "عدد"
        };

    private static EvaluationCycleRecord Cycle(string code, string title)
        => new()
        {
            Code = code,
            Title = title,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        };

    private async Task SeedPublishedAggregateAsync(SeededCycle seeded)
    {
        await using var db = _store.Open();
        var policyId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        db.AggregationPolicies.Add(new AggregationPolicy
        {
            Id = policyId,
            Code = "POL-" + (++_seq),
            Title = "سیاست حذف",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.AggregationPolicyVersions.Add(new AggregationPolicyVersion
        {
            Id = versionId,
            PolicyId = policyId,
            VersionNumber = 1,
            MinPeerCount = 0,
            MinCoveragePercent = 0,
            MissingSourcePolicy = AggregationMissingSourcePolicies.Skip,
            LateResponsePolicy = AggregationLateResponsePolicies.Reject,
            IsImmutable = true,
            PublishedAt = DateTime.UtcNow
        });
        db.EvaluationAggregates.Add(new EvaluationAggregate
        {
            Id = Guid.NewGuid(),
            EmployeeId = seeded.EmployeeId,
            EvaluationCycleId = seeded.CycleId,
            PolicyVersionId = versionId,
            JobProfileVersionId = seeded.VersionId,
            Score = 80,
            Status = EvaluationAggregateStatuses.Published,
            ComputedAt = DateTime.UtcNow,
            ComputedBy = "test"
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        if (await db.Genders.AnyAsync())
            return;
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        await db.SaveChangesAsync();
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = title + "-" + (++_seq), IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task<Employee> SeedEmployeeAsync(string lastName, short? departmentId = null)
    {
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (2000000000 + n).ToString(),
            $"kpi-{n}@example.com");
        employee.LastName = lastName;
        db.Employees.Add(employee);
        var deptId = departmentId ?? await db.Departments.Select(item => item.DepartmentId).FirstOrDefaultAsync();
        if (deptId == 0)
        {
            var dept = new Department { Title = "شاخص", IsActive = true };
            db.Departments.Add(dept);
            await db.SaveChangesAsync();
            deptId = dept.DepartmentId;
        }

        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            PersonnelCode = "K" + n.ToString("D6"),
            DepartmentId = deptId
        });
        await db.SaveChangesAsync();
        return employee;
    }

    private static void SignIn(string role, Guid? employeeId = null)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });

    private sealed record SeededCycle(
        Guid EmployeeId,
        Guid CycleId,
        Guid ProfileId,
        Guid VersionId,
        DateTime PeriodStart,
        DateTime PeriodEnd);

    private sealed class ConfirmingAuditLogger : IEncryptedAuditLogger
    {
        private readonly bool _confirm;
        public ConfirmingAuditLogger(bool confirm) => _confirm = confirm;
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) { }
        public Task<bool> WriteAndConfirmAsync(EncryptedAuditWrite entry, CancellationToken cancellationToken = default)
            => Task.FromResult(_confirm);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }
}
