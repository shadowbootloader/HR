using System.Globalization;
using System.Reflection;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Job profile version publish, content hash, batch writer, and authorization.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class JobProfileVersionServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";

    private SqlitePersonnelStore _store = null!;
    private JobProfileService _profiles = null!;
    private JobProfileVersionService _versions = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _profiles = new JobProfileService(_store.Factory());
        _versions = new JobProfileVersionService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task FirstPublish_CopiesEveryLiveField()
    {
        var deptId = await SeedDepartmentAsync("نسخه");
        var competencyId = await SeedCompetencyAsync("lead-copy", "رهبری نسخه");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-COPY", "کپی کامل", deptId));
        await _profiles.UpdateJobProfileAsync(new JobProfileRecord
        {
            Id = profile.Id,
            Code = "JP-COPY",
            Title = "کپی کامل",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Project,
            Level = 6,
            Purpose = "هدف کامل",
            Responsibilities = "مسئولیت کامل",
            AuthorityLimits = "حدود کامل",
            DepartmentId = deptId,
            IsActive = true
        });
        var kpis = await _profiles.SetKpisAsync(profile.Id, FourDimensionKpis());
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyId, RequiredLevel = 4, IsCritical = true }
        });

        var published = await _versions.PublishAsync(profile.Id);
        Assert.True(published.Created);
        Assert.Equal(1, published.VersionNumber);
        Assert.Equal(64, published.ContentHash!.Length);
        Assert.Equal(published.ContentHash, published.ContentHash.ToLowerInvariant());
        Assert.False(string.IsNullOrWhiteSpace(published.PublishedBy));
        Assert.NotNull(published.PublishedAt);

        await using var db = _store.Open();
        var live = await db.JobProfiles.AsNoTracking().SingleAsync(item => item.Id == profile.Id);
        var version = await db.JobProfileVersions.AsNoTracking().SingleAsync(item => item.Id == published.Id);
        AssertCopiedProfileFields(live, version);

        var liveKpis = await db.JobProfileKpis.AsNoTracking()
            .Where(item => item.JobProfileId == profile.Id)
            .OrderBy(item => item.Code)
            .ToListAsync();
        var versionKpis = await db.JobProfileVersionKpis.AsNoTracking()
            .Where(item => item.JobProfileVersionId == version.Id)
            .OrderBy(item => item.Code)
            .ToListAsync();
        Assert.Equal(liveKpis.Count, versionKpis.Count);
        Assert.Equal(kpis.Count, versionKpis.Count);
        for (var i = 0; i < liveKpis.Count; i++)
            AssertCopiedKpiFields(liveKpis[i], versionKpis[i]);

        var liveRequirements = await db.JobProfileCompetencies.AsNoTracking()
            .Where(item => item.JobProfileId == profile.Id)
            .OrderBy(item => item.CompetencyId)
            .ToListAsync();
        var versionRequirements = await db.JobProfileVersionCompetencies.AsNoTracking()
            .Where(item => item.JobProfileVersionId == version.Id)
            .OrderBy(item => item.CompetencyId)
            .ToListAsync();
        Assert.Equal(liveRequirements.Count, versionRequirements.Count);
        for (var i = 0; i < liveRequirements.Count; i++)
            AssertCopiedCompetencyFields(liveRequirements[i], versionRequirements[i]);
    }

    [Fact]
    public async Task SecondPublish_WithUnchangedContent_AddsNothing()
    {
        var profile = await SeedCompleteProfileAsync("JP-SAME", "بدون تغییر");
        var first = await _versions.PublishAsync(profile.Id);
        var second = await _versions.PublishAsync(profile.Id);

        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.VersionNumber, second.VersionNumber);
        Assert.Equal(first.ContentHash, second.ContentHash);

        await using var db = _store.Open();
        Assert.Equal(1, await db.JobProfileVersions.CountAsync(item => item.JobProfileId == profile.Id));
    }

    [Fact]
    public async Task PublishAsync_LogsReuseWhenLatestVersionIsUnchanged()
    {
        var profile = await SeedCompleteProfileAsync("JP-REUSE-LOG", "ثبت استفاده دوباره");
        var logger = new CapturingAuditLogger();
        EncryptedAudit.Current = logger;
        try
        {
            var first = await _versions.PublishAsync(profile.Id);
            var second = await _versions.PublishAsync(profile.Id);
            Assert.True(first.Created);
            Assert.False(second.Created);
            Assert.Equal(1, logger.Entries.Count(item => item.Operation == "Publish" && item.Outcome == "success"));
            Assert.Equal(1, logger.Entries.Count(item => item.Operation == "Reuse" && item.Outcome == "success"));
        }
        finally
        {
            EncryptedAudit.ResetForTests();
        }
    }

    [Fact]
    public async Task SetKpisAsync_SameDefinitions_DoesNotCreateANewVersion()
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-KPI-ID", "شناسه شاخص"));
        var firstKpis = await _profiles.SetKpisAsync(profile.Id, FourDimensionKpis());
        var first = await _versions.PublishAsync(profile.Id);

        var secondKpis = await _profiles.SetKpisAsync(profile.Id, FourDimensionKpis());
        Assert.NotEqual(firstKpis.Select(item => item.Id).OrderBy(id => id), secondKpis.Select(item => item.Id).OrderBy(id => id));

        var second = await _versions.PublishAsync(profile.Id);
        Assert.False(second.Created);
        Assert.Equal(first.Id, second.Id);

        await using var db = _store.Open();
        Assert.Equal(1, await db.JobProfileVersions.CountAsync(item => item.JobProfileId == profile.Id));
        var versionKpis = await db.JobProfileVersionKpis.AsNoTracking()
            .Where(item => item.JobProfileVersionId == first.Id)
            .ToListAsync();
        Assert.Equal(
            firstKpis.Select(item => item.Id).OrderBy(id => id),
            versionKpis.Select(item => item.SourceKpiId!.Value).OrderBy(id => id));
    }

    [Fact]
    public async Task ContentChange_CreatesNextVersion_AndLeavesOlderRowsUnchanged()
    {
        var competencyA = await SeedCompetencyAsync("chg-a", "شایستگی الف");
        var competencyB = await SeedCompetencyAsync("chg-b", "شایستگی ب");
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-CHG", "تغییر محتوا"));
        await _profiles.SetKpisAsync(profile.Id, FourDimensionKpis());
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyA, RequiredLevel = 3, IsCritical = false }
        });

        var first = await _versions.PublishAsync(profile.Id);
        var snapshot = await SnapshotVersionAsync(first.Id);

        await _profiles.UpdateJobProfileAsync(CloneProfile(profile, title: "عنوان تازه"));
        var afterTitle = await _versions.PublishAsync(profile.Id);
        Assert.True(afterTitle.Created);
        Assert.Equal(2, afterTitle.VersionNumber);
        await AssertVersionUnchangedAsync(snapshot);

        await _profiles.SetKpisAsync(profile.Id, new[]
        {
            SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 50m),
            SampleKpi("QLT", JobProfileKpiDimensions.Quality, 50m)
        });
        var afterKpi = await _versions.PublishAsync(profile.Id);
        Assert.Equal(3, afterKpi.VersionNumber);
        await AssertVersionUnchangedAsync(snapshot);

        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyA, RequiredLevel = 5, IsCritical = false }
        });
        var afterLevel = await _versions.PublishAsync(profile.Id);
        Assert.Equal(4, afterLevel.VersionNumber);
        await AssertVersionUnchangedAsync(snapshot);

        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyA, RequiredLevel = 5, IsCritical = true }
        });
        var afterCritical = await _versions.PublishAsync(profile.Id);
        Assert.Equal(5, afterCritical.VersionNumber);
        await AssertVersionUnchangedAsync(snapshot);

        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyA, RequiredLevel = 5, IsCritical = true },
            new JobProfileCompetencyRecord { CompetencyId = competencyB, RequiredLevel = 2, IsCritical = false }
        });
        var afterAdd = await _versions.PublishAsync(profile.Id);
        Assert.Equal(6, afterAdd.VersionNumber);
        await AssertVersionUnchangedAsync(snapshot);

        await _profiles.SetKpisAsync(profile.Id, new[]
        {
            SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 100m)
        });
        var afterRemove = await _versions.PublishAsync(profile.Id);
        Assert.Equal(7, afterRemove.VersionNumber);
        await AssertVersionUnchangedAsync(snapshot);
    }

    [Fact]
    public async Task ChangeFromAToBThenBackToA_CreatesVersion3()
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-ABA", "بازگشت"));
        var first = await _versions.PublishAsync(profile.Id);
        Assert.Equal(1, first.VersionNumber);

        await _profiles.UpdateJobProfileAsync(CloneProfile(profile, title: "نسخه ب"));
        var second = await _versions.PublishAsync(profile.Id);
        Assert.Equal(2, second.VersionNumber);

        await _profiles.UpdateJobProfileAsync(CloneProfile(profile, title: "بازگشت"));
        var third = await _versions.PublishAsync(profile.Id);
        Assert.True(third.Created);
        Assert.Equal(3, third.VersionNumber);
        Assert.Equal(first.ContentHash, third.ContentHash);
        Assert.NotEqual(first.Id, third.Id);
    }

    [Fact]
    public void ContentHash_IgnoresRowOrderCultureAndTrailingDecimalZeros()
    {
        var profile = SampleLiveProfile();
        var kpiA = SampleLiveKpi(profile.Id, "QTY", 20m);
        var kpiB = SampleLiveKpi(profile.Id, "QLT", 80m);
        var competencyA = SampleLiveCompetency(profile.Id, Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), 3, true);
        var competencyB = SampleLiveCompetency(profile.Id, Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), 2, false);

        var baseline = JobProfileVersionContentHash.Compute(
            profile,
            new[] { kpiA, kpiB },
            new[] { competencyA, competencyB });
        var reordered = JobProfileVersionContentHash.Compute(
            profile,
            new[] { kpiB, kpiA },
            new[] { competencyB, competencyA });
        Assert.Equal(baseline, reordered);

        var scaled = SampleLiveKpi(profile.Id, "QTY", 20.0000m);
        scaled.TargetValue = 80.0000m;
        scaled.MinAcceptableValue = 50.0000m;
        scaled.MaxScoreValue = 100.0000m;
        var trailing = JobProfileVersionContentHash.Compute(
            profile,
            new[] { scaled, kpiB },
            new[] { competencyA, competencyB });
        Assert.Equal(baseline, trailing);

        var originalCulture = CultureInfo.CurrentCulture;
        var originalUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fa-IR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fa-IR");
            var fa = JobProfileVersionContentHash.Compute(
                profile,
                new[] { kpiA, kpiB },
                new[] { competencyA, competencyB });

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var en = JobProfileVersionContentHash.Compute(
                profile,
                new[] { kpiA, kpiB },
                new[] { competencyA, competencyB });

            Assert.Equal(baseline, fa);
            Assert.Equal(baseline, en);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    [Fact]
    public void ContentHash_ChangesForEveryCopiedContentField_AndIgnoresNonContentFields()
    {
        var profile = SampleLiveProfile();
        profile.CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        profile.CreatedBy = "سازنده";
        profile.UpdatedAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        profile.UpdatedBy = "ویرایشگر";
        var kpi = SampleLiveKpi(profile.Id, "QTY", 100m);
        var competency = SampleLiveCompetency(
            profile.Id,
            Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            3,
            true);
        var baseline = HashOf(profile, kpi, competency);

        AssertCopiedFieldsChangeHash(
            typeof(JobProfileVersion),
            CloneLiveProfile(profile),
            new HashSet<string>(StringComparer.Ordinal)
            {
                nameof(JobProfileVersion.Id),
                nameof(JobProfileVersion.JobProfileId),
                nameof(JobProfileVersion.VersionNumber),
                nameof(JobProfileVersion.PublishedAt),
                nameof(JobProfileVersion.PublishedBy),
                nameof(JobProfileVersion.ContentHash)
            },
            mutated => HashOf((JobProfile)mutated, kpi, competency),
            baseline);

        AssertCopiedFieldsChangeHash(
            typeof(JobProfileVersionKpi),
            CloneLiveKpi(kpi),
            new HashSet<string>(StringComparer.Ordinal)
            {
                nameof(JobProfileVersionKpi.Id),
                nameof(JobProfileVersionKpi.JobProfileVersionId),
                nameof(JobProfileVersionKpi.SourceKpiId)
            },
            mutated => HashOf(profile, (JobProfileKpi)mutated, competency),
            baseline);

        AssertCopiedFieldsChangeHash(
            typeof(JobProfileVersionCompetency),
            CloneLiveCompetency(competency),
            new HashSet<string>(StringComparer.Ordinal)
            {
                nameof(JobProfileVersionCompetency.Id),
                nameof(JobProfileVersionCompetency.JobProfileVersionId)
            },
            mutated => HashOf(profile, kpi, (JobProfileCompetency)mutated),
            baseline);

        var inactive = CloneLiveProfile(profile);
        inactive.IsActive = !profile.IsActive;
        Assert.Equal(baseline, HashOf(inactive, kpi, competency));

        var stamped = CloneLiveProfile(profile);
        stamped.CreatedAt = profile.CreatedAt.AddDays(3);
        stamped.CreatedBy = "سازنده دیگر";
        stamped.UpdatedAt = profile.UpdatedAt!.Value.AddDays(3);
        stamped.UpdatedBy = "ویرایشگر دیگر";
        Assert.Equal(baseline, HashOf(stamped, kpi, competency));

        var kpiRowId = CloneLiveKpi(kpi);
        kpiRowId.Id = Guid.NewGuid();
        Assert.Equal(baseline, HashOf(profile, kpiRowId, competency));

        var requirementRowId = CloneLiveCompetency(competency);
        requirementRowId.Id = Guid.NewGuid();
        Assert.Equal(baseline, HashOf(profile, kpi, requirementRowId));
    }

    [Fact]
    public void ContentHash_DiffersWhenTextCrossesAFieldBoundary_AndWhenNullVersusEmpty()
    {
        var left = SampleLiveProfile();
        left.Title = "ab";
        left.Purpose = "c";
        var right = SampleLiveProfile();
        right.Id = left.Id;
        right.Title = "a";
        right.Purpose = "bc";

        var empty = SampleLiveProfile();
        empty.Id = left.Id;
        empty.Title = left.Title;
        empty.Purpose = string.Empty;
        var missing = SampleLiveProfile();
        missing.Id = left.Id;
        missing.Title = left.Title;
        missing.Purpose = null;

        var kpis = Array.Empty<JobProfileKpi>();
        var competencies = Array.Empty<JobProfileCompetency>();
        Assert.NotEqual(
            JobProfileVersionContentHash.Compute(left, kpis, competencies),
            JobProfileVersionContentHash.Compute(right, kpis, competencies));
        Assert.NotEqual(
            JobProfileVersionContentHash.Compute(empty, kpis, competencies),
            JobProfileVersionContentHash.Compute(missing, kpis, competencies));
        Assert.Contains(JobProfileVersionContentHash.FormatMarker, JobProfileVersionContentHash.BuildCanonicalText(left, kpis, competencies));
    }

    [Fact]
    public async Task ProfileWithoutKpisOrCompetencies_Publishes()
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-EMPTY", "بدون فرزند"));
        var published = await _versions.PublishAsync(profile.Id);
        Assert.True(published.Created);
        Assert.Equal(1, published.VersionNumber);

        await using var db = _store.Open();
        Assert.Empty(await db.JobProfileVersionKpis.Where(item => item.JobProfileVersionId == published.Id).ToListAsync());
        Assert.Empty(await db.JobProfileVersionCompetencies.Where(item => item.JobProfileVersionId == published.Id).ToListAsync());
    }

    [Fact]
    public async Task Batch_HandlesSeveralProfiles_DuplicateIds_UnknownIds_AndFixedQueryCount()
    {
        var unchanged = await SeedCompleteProfileAsync("JP-B1", "ثابت");
        var fresh = await SeedCompleteProfileAsync("JP-B2", "تازه");
        await _versions.PublishAsync(unchanged.Id);

        await using (var db = _store.Open())
        {
            var results = await JobProfileVersionWriter.PublishAsync(
                db,
                new[] { unchanged.Id, fresh.Id, unchanged.Id },
                "آزمون دسته",
                new DateTime(2026, 12, 24, 8, 0, 0, DateTimeKind.Utc));
            await db.SaveChangesAsync();

            Assert.Equal(2, results.Count);
            var same = Assert.Single(results, item => item.JobProfileId == unchanged.Id);
            var created = Assert.Single(results, item => item.JobProfileId == fresh.Id);
            Assert.False(same.Created);
            Assert.True(created.Created);
            Assert.Equal(1, created.VersionNumber);
        }

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var db = _store.Open();
            await JobProfileVersionWriter.PublishAsync(
                db,
                new[] { fresh.Id, Guid.NewGuid() },
                "آزمون",
                DateTime.UtcNow);
        });
        Assert.Equal(JobProfileService.MissingProfileMessage, missing.Message);

        var twoIds = await SeedProfilesAsync(2, "Q2");
        var twentyIds = await SeedProfilesAsync(20, "Q20");
        var twoCount = await CountWriterQueriesAsync(twoIds);
        var twentyCount = await CountWriterQueriesAsync(twentyIds);
        Assert.Equal(twoCount, twentyCount);
        Assert.True(twoCount > 0);
    }

    [Fact]
    public async Task CallerRollbackOrUnsavedContext_LeavesNoVersionRow()
    {
        var profile = await SeedCompleteProfileAsync("JP-TX", "تراکنش");

        await using (var db = _store.Open())
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var added = await JobProfileVersionWriter.PublishAsync(
                db,
                new[] { profile.Id },
                "آزمون",
                DateTime.UtcNow);
            Assert.True(Assert.Single(added).Created);
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        }

        await using (var db = _store.Open())
        {
            await JobProfileVersionWriter.PublishAsync(
                db,
                new[] { profile.Id },
                "آزمون",
                DateTime.UtcNow);
        }

        await using (var db = _store.Open())
        {
            Assert.Equal(0, await db.JobProfileVersions.CountAsync());
            Assert.Equal(0, await db.JobProfileVersionKpis.CountAsync());
            Assert.Equal(0, await db.JobProfileVersionCompetencies.CountAsync());
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task PublishAsync_RequiresJobProfilesWrite_AndWritesNothing(string? role)
    {
        var profile = await SeedCompleteProfileAsync("JP-AUTH", "مجوز نسخه");
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _versions.PublishAsync(profile.Id));

        SignIn(AppRoles.Hr);
        await using var db = _store.Open();
        Assert.Equal(0, await db.JobProfileVersions.CountAsync());
    }

    [Fact]
    public async Task PublishAsync_RevokedSession_WritesNothing()
    {
        var profile = await SeedCompleteProfileAsync("JP-REV", "نشست باطل");
        var userId = await SeedAccountAsync("version-revoked", AppRoles.Hr);
        AuthSession.EnableStoreRefresh();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "version-revoked",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });

        await using (var db = _store.Open())
        {
            var user = await db.AppUsers.SingleAsync(item => item.AppUserId == userId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        var revoked = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _versions.PublishAsync(profile.Id));
        Assert.Equal(EmployeeReadAccess.SessionRevokedMessage, revoked.Message);

        await using (var db = _store.Open())
            Assert.Equal(0, await db.JobProfileVersions.CountAsync());
    }

    [Fact]
    public async Task PublishRace_WhenContentIsIdentical_KeepsOneVersion()
    {
        var profile = await SeedCompleteProfileAsync("JP-RACE", "رقابت");
        var interceptor = new InsertCompetingVersionInterceptor(_store, profile.Id);
        var racing = new JobProfileVersionService(_store.Factory(interceptor));

        var published = await racing.PublishAsync(profile.Id);
        Assert.False(published.Created);
        Assert.Equal(1, published.VersionNumber);
        Assert.Equal(interceptor.WinnerVersionId, published.Id);

        await using var db = _store.Open();
        Assert.Equal(1, await db.JobProfileVersions.CountAsync(item => item.JobProfileId == profile.Id));
    }

    [Fact]
    public async Task InactiveProfile_CanStillBePublished()
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile("JP-OFF", "غیرفعال نسخه"));
        await _profiles.SetActiveAsync(profile.Id, false);
        var published = await _versions.PublishAsync(profile.Id);
        Assert.True(published.Created);
        Assert.Equal(1, published.VersionNumber);
    }

    [Fact]
    public async Task PublishAsync_OtherDatabaseError_SurfacesUnchanged()
    {
        var profile = await SeedCompleteProfileAsync("JP-ERR", "خطای پایگاه");
        var failing = new JobProfileVersionService(_store.Factory(new FailOnSaveChangesInterceptor(1)));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.PublishAsync(profile.Id));
        Assert.Equal("forced-assessment-persistence-failure", error.Message);

        await using var db = _store.Open();
        Assert.Equal(0, await db.JobProfileVersions.CountAsync());
    }

    private static string HashOf(JobProfile profile, JobProfileKpi kpi, JobProfileCompetency competency)
        => JobProfileVersionContentHash.Compute(profile, new[] { kpi }, new[] { competency });

    private static void AssertCopiedFieldsChangeHash(
        Type versionType,
        object liveTemplate,
        HashSet<string> skip,
        Func<object, string> hashAfterChange,
        string baseline)
    {
        foreach (var versionProperty in versionType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (skip.Contains(versionProperty.Name))
                continue;

            var liveProperty = liveTemplate.GetType().GetProperty(versionProperty.Name);
            Assert.NotNull(liveProperty);
            Assert.True(liveProperty!.CanWrite, versionProperty.Name);

            var mutated = CloneLive(liveTemplate);
            liveProperty.SetValue(mutated, ChangedValue(liveProperty.PropertyType, liveProperty.GetValue(mutated), versionProperty.Name));
            Assert.NotEqual(baseline, hashAfterChange(mutated));
        }
    }

    private static object CloneLive(object source)
        => source switch
        {
            JobProfile profile => CloneLiveProfile(profile),
            JobProfileKpi kpi => CloneLiveKpi(kpi),
            JobProfileCompetency competency => CloneLiveCompetency(competency),
            _ => throw new InvalidOperationException("Unknown live type: " + source.GetType().FullName)
        };

    private static JobProfile CloneLiveProfile(JobProfile source)
        => new()
        {
            Id = source.Id,
            Code = source.Code,
            Title = source.Title,
            JobFamily = source.JobFamily,
            CareerTrack = source.CareerTrack,
            Level = source.Level,
            Purpose = source.Purpose,
            Responsibilities = source.Responsibilities,
            AuthorityLimits = source.AuthorityLimits,
            DepartmentId = source.DepartmentId,
            IsActive = source.IsActive,
            CreatedAt = source.CreatedAt,
            CreatedBy = source.CreatedBy,
            UpdatedAt = source.UpdatedAt,
            UpdatedBy = source.UpdatedBy
        };

    private static JobProfileKpi CloneLiveKpi(JobProfileKpi source)
        => new()
        {
            Id = source.Id,
            JobProfileId = source.JobProfileId,
            Code = source.Code,
            Title = source.Title,
            Dimension = source.Dimension,
            WeightPercent = source.WeightPercent,
            IsReverseScored = source.IsReverseScored,
            TargetValue = source.TargetValue,
            MinAcceptableValue = source.MinAcceptableValue,
            MaxScoreValue = source.MaxScoreValue,
            DataSource = source.DataSource,
            Unit = source.Unit,
            MissingDataPolicy = source.MissingDataPolicy
        };

    private static JobProfileCompetency CloneLiveCompetency(JobProfileCompetency source)
        => new()
        {
            Id = source.Id,
            JobProfileId = source.JobProfileId,
            CompetencyId = source.CompetencyId,
            RequiredLevel = source.RequiredLevel,
            IsCritical = source.IsCritical
        };

    private static object ChangedValue(Type type, object? current, string propertyName)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying == typeof(string))
            return (current as string ?? string.Empty) + "-changed";
        if (underlying == typeof(int))
            return ((int?)current ?? 0) + 1;
        if (underlying == typeof(short))
            return (short)(((short?)current ?? 0) + 1);
        if (underlying == typeof(bool))
            return current is not true;
        if (underlying == typeof(decimal))
            return ((decimal?)current ?? 0m) + 1m;
        if (underlying == typeof(Guid))
            return Guid.NewGuid();

        Assert.Fail("The hash coverage test does not know how to change " + propertyName + " of type " + type.FullName + ".");
        return current!;
    }

    private static void AssertCopiedProfileFields(JobProfile live, JobProfileVersion version)
    {
        var skip = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(JobProfileVersion.Id),
            nameof(JobProfileVersion.JobProfileId),
            nameof(JobProfileVersion.VersionNumber),
            nameof(JobProfileVersion.PublishedAt),
            nameof(JobProfileVersion.PublishedBy),
            nameof(JobProfileVersion.ContentHash)
        };
        foreach (var property in typeof(JobProfileVersion).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (skip.Contains(property.Name))
                continue;
            var liveProperty = typeof(JobProfile).GetProperty(property.Name);
            Assert.NotNull(liveProperty);
            Assert.Equal(liveProperty!.GetValue(live), property.GetValue(version));
        }

        Assert.Equal(live.Id, version.JobProfileId);
    }

    private static void AssertCopiedKpiFields(JobProfileKpi live, JobProfileVersionKpi version)
    {
        var skip = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(JobProfileVersionKpi.Id),
            nameof(JobProfileVersionKpi.JobProfileVersionId),
            nameof(JobProfileVersionKpi.SourceKpiId)
        };
        foreach (var property in typeof(JobProfileVersionKpi).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (skip.Contains(property.Name))
                continue;
            var liveProperty = typeof(JobProfileKpi).GetProperty(property.Name);
            Assert.NotNull(liveProperty);
            Assert.Equal(liveProperty!.GetValue(live), property.GetValue(version));
        }

        Assert.Equal(live.Id, version.SourceKpiId);
    }

    private static void AssertCopiedCompetencyFields(JobProfileCompetency live, JobProfileVersionCompetency version)
    {
        var skip = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(JobProfileVersionCompetency.Id),
            nameof(JobProfileVersionCompetency.JobProfileVersionId)
        };
        foreach (var property in typeof(JobProfileVersionCompetency).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (skip.Contains(property.Name))
                continue;
            var liveProperty = typeof(JobProfileCompetency).GetProperty(property.Name);
            Assert.NotNull(liveProperty);
            Assert.Equal(liveProperty!.GetValue(live), property.GetValue(version));
        }
    }

    private async Task<VersionSnapshot> SnapshotVersionAsync(Guid versionId)
    {
        await using var db = _store.Open();
        var version = await db.JobProfileVersions.AsNoTracking().SingleAsync(item => item.Id == versionId);
        var kpis = await db.JobProfileVersionKpis.AsNoTracking()
            .Where(item => item.JobProfileVersionId == versionId)
            .OrderBy(item => item.Code)
            .ToListAsync();
        var competencies = await db.JobProfileVersionCompetencies.AsNoTracking()
            .Where(item => item.JobProfileVersionId == versionId)
            .OrderBy(item => item.CompetencyId)
            .ToListAsync();
        return new VersionSnapshot(version, kpis, competencies);
    }

    private async Task AssertVersionUnchangedAsync(VersionSnapshot snapshot)
    {
        await using var db = _store.Open();
        var version = await db.JobProfileVersions.AsNoTracking().SingleAsync(item => item.Id == snapshot.Version.Id);
        Assert.Equal(snapshot.Version.VersionNumber, version.VersionNumber);
        Assert.Equal(snapshot.Version.Title, version.Title);
        Assert.Equal(snapshot.Version.ContentHash, version.ContentHash);
        Assert.Equal(snapshot.Version.PublishedAt, version.PublishedAt);
        Assert.Equal(snapshot.Version.PublishedBy, version.PublishedBy);

        var kpis = await db.JobProfileVersionKpis.AsNoTracking()
            .Where(item => item.JobProfileVersionId == snapshot.Version.Id)
            .OrderBy(item => item.Code)
            .ToListAsync();
        Assert.Equal(snapshot.Kpis.Count, kpis.Count);
        for (var i = 0; i < kpis.Count; i++)
        {
            Assert.Equal(snapshot.Kpis[i].Id, kpis[i].Id);
            Assert.Equal(snapshot.Kpis[i].Code, kpis[i].Code);
            Assert.Equal(snapshot.Kpis[i].WeightPercent, kpis[i].WeightPercent);
            Assert.Equal(snapshot.Kpis[i].SourceKpiId, kpis[i].SourceKpiId);
        }

        var competencies = await db.JobProfileVersionCompetencies.AsNoTracking()
            .Where(item => item.JobProfileVersionId == snapshot.Version.Id)
            .OrderBy(item => item.CompetencyId)
            .ToListAsync();
        Assert.Equal(snapshot.Competencies.Count, competencies.Count);
        for (var i = 0; i < competencies.Count; i++)
        {
            Assert.Equal(snapshot.Competencies[i].Id, competencies[i].Id);
            Assert.Equal(snapshot.Competencies[i].RequiredLevel, competencies[i].RequiredLevel);
            Assert.Equal(snapshot.Competencies[i].IsCritical, competencies[i].IsCritical);
        }
    }

    private async Task<int> CountWriterQueriesAsync(IReadOnlyList<Guid> ids)
    {
        var recorder = new RecordingInterceptor();
        await using var db = _store.Open(recorder);
        recorder.CommandTexts.Clear();
        await JobProfileVersionWriter.PublishAsync(db, ids, "شمارش", DateTime.UtcNow);
        return recorder.CommandTexts.Count;
    }

    private async Task<JobProfileRecord> SeedCompleteProfileAsync(string code, string title)
    {
        var profile = await _profiles.CreateJobProfileAsync(SampleProfile(code, title));
        await _profiles.SetKpisAsync(profile.Id, FourDimensionKpis());
        var competencyId = await SeedCompetencyAsync(code.ToLowerInvariant() + "-c", title);
        await _profiles.SetCompetencyRequirementsAsync(profile.Id, new[]
        {
            new JobProfileCompetencyRecord { CompetencyId = competencyId, RequiredLevel = 3, IsCritical = true }
        });
        return profile;
    }

    private async Task<List<Guid>> SeedProfilesAsync(int count, string prefix)
    {
        var ids = new List<Guid>(count);
        for (var i = 0; i < count; i++)
        {
            var profile = await _profiles.CreateJobProfileAsync(SampleProfile($"{prefix}-{i:D2}", $"{prefix} {i}"));
            ids.Add(profile.Id);
        }

        return ids;
    }

    private static JobProfileRecord SampleProfile(string code, string title, short? departmentId = null)
        => new()
        {
            Code = code,
            Title = title,
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            Purpose = "هدف",
            DepartmentId = departmentId,
            IsActive = true
        };

    private static JobProfileRecord CloneProfile(JobProfileRecord source, string title)
        => new()
        {
            Id = source.Id,
            Code = source.Code,
            Title = title,
            JobFamily = source.JobFamily,
            CareerTrack = source.CareerTrack,
            Level = source.Level,
            Purpose = source.Purpose,
            Responsibilities = source.Responsibilities,
            AuthorityLimits = source.AuthorityLimits,
            DepartmentId = source.DepartmentId,
            IsActive = source.IsActive
        };

    private static JobProfileKpiRecord SampleKpi(string code, string dimension, decimal weight)
        => new()
        {
            Code = code,
            Title = code,
            Dimension = dimension,
            WeightPercent = weight,
            TargetValue = 80m,
            MinAcceptableValue = 50m,
            MaxScoreValue = 100m,
            MissingDataPolicy = JobProfileMissingDataPolicies.Zero,
            DataSource = "سامانه"
        };

    private static JobProfileKpiRecord[] FourDimensionKpis()
        =>
        [
            SampleKpi("QTY", JobProfileKpiDimensions.Quantity, 40m),
            SampleKpi("QLT", JobProfileKpiDimensions.Quality, 30m),
            SampleKpi("TIM", JobProfileKpiDimensions.Timeliness, 20m),
            SampleKpi("IMP", JobProfileKpiDimensions.OrganizationalImpact, 10m)
        ];

    private static JobProfile SampleLiveProfile()
        => new()
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Code = "JP-HASH",
            Title = "اثر انگشت",
            JobFamily = JobFamilies.Technical,
            CareerTrack = CareerTracks.Specialist,
            Level = 4,
            Purpose = "هدف",
            Responsibilities = "مسئولیت",
            AuthorityLimits = "حدود",
            DepartmentId = 7,
            IsActive = true
        };

    private static JobProfileKpi SampleLiveKpi(Guid profileId, string code, decimal weight)
        => new()
        {
            Id = Guid.NewGuid(),
            JobProfileId = profileId,
            Code = code,
            Title = code,
            Dimension = code == "QTY" ? JobProfileKpiDimensions.Quantity : JobProfileKpiDimensions.Quality,
            WeightPercent = weight,
            TargetValue = 80m,
            MinAcceptableValue = 50m,
            MaxScoreValue = 100m,
            DataSource = "سامانه",
            MissingDataPolicy = JobProfileMissingDataPolicies.Zero
        };

    private static JobProfileCompetency SampleLiveCompetency(Guid profileId, Guid competencyId, int level, bool critical)
        => new()
        {
            Id = Guid.NewGuid(),
            JobProfileId = profileId,
            CompetencyId = competencyId,
            RequiredLevel = level,
            IsCritical = critical
        };

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department { Title = $"{title}-{++_seq}", IsActive = true };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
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
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "job-profile-version-test"
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<Guid> SeedAccountAsync(string username, string roleName)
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

        var roleId = await db.Roles.Where(item => item.Name == roleName).Select(item => item.RoleId).SingleAsync();
        var userId = Guid.NewGuid();
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = username,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            PasswordHash = new byte[32],
            PasswordSalt = new byte[16]
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = roleId });
        await db.SaveChangesAsync();
        return userId;
    }

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private sealed record VersionSnapshot(
        JobProfileVersion Version,
        IReadOnlyList<JobProfileVersionKpi> Kpis,
        IReadOnlyList<JobProfileVersionCompetency> Competencies);

    private sealed class InsertCompetingVersionInterceptor : SaveChangesInterceptor
    {
        private readonly SqlitePersonnelStore _store;
        private readonly Guid _profileId;
        private bool _inserted;

        public InsertCompetingVersionInterceptor(SqlitePersonnelStore store, Guid profileId)
        {
            _store = store;
            _profileId = profileId;
        }

        public Guid WinnerVersionId { get; private set; }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            InsertWinnerIfNeeded(eventData.Context);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await InsertWinnerIfNeededAsync(eventData.Context, cancellationToken);
            return result;
        }

        private void InsertWinnerIfNeeded(DbContext? context)
        {
            if (!ShouldInsert(context))
                return;
            InsertWinnerIfNeededAsync(context, CancellationToken.None).GetAwaiter().GetResult();
        }

        private async Task InsertWinnerIfNeededAsync(DbContext? context, CancellationToken cancellationToken)
        {
            if (!ShouldInsert(context))
                return;

            _inserted = true;
            await using var db = _store.Open();
            var published = await JobProfileVersionWriter.PublishAsync(
                db,
                new[] { _profileId },
                "برنده رقابت",
                DateTime.UtcNow,
                cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            WinnerVersionId = published[0].VersionId;
        }

        private bool ShouldInsert(DbContext? context)
        {
            if (_inserted || context == null)
                return false;
            return context.ChangeTracker.Entries<JobProfileVersion>().Any(entry => entry.State == EntityState.Added);
        }
    }

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }
}
