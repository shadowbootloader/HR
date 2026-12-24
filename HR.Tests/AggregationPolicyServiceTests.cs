using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Aggregation policy publish, versioning, validation, and authorization.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AggregationPolicyServiceTests : IAsyncLifetime
{
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";
    private const string PermissionDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";

    private SqlitePersonnelStore _store = null!;
    private AggregationPolicyService _policies = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _policies = new AggregationPolicyService(_store.Factory());
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task PublishAndGet_RoundTrip_UsesStartingDraftWeights()
    {
        var draft = AggregationPolicyDraft.CreateStartingDraft("  AGG-START  ", "  سیاست شروع  ");
        var published = await _policies.PublishVersionAsync(draft);

        Assert.Equal("AGG-START", published.Code);
        Assert.Equal("سیاست شروع", published.Title);
        Assert.Equal(1, published.VersionNumber);
        Assert.True(published.IsImmutable);
        Assert.True(published.IsActive);
        Assert.NotNull(published.PublishedAt);
        Assert.False(string.IsNullOrWhiteSpace(published.PublishedBy));
        Assert.Equal(AggregationPolicyScopes.All, published.EvaluationTypeScope);
        Assert.Equal(3, published.MinPeerCount);
        Assert.Equal(0m, published.MinCoveragePercent);
        Assert.Equal(AggregationMissingSourcePolicies.Fail, published.MissingSourcePolicy);
        Assert.Equal(AggregationLateResponsePolicies.Reject, published.LateResponsePolicy);
        Assert.Null(published.DisagreementThreshold);
        Assert.Equal(new[] { EvaluationTypes.Self, EvaluationTypes.Manager, EvaluationTypes.Peer },
            published.Sources.Select(item => item.EvaluationType).ToArray());
        Assert.Equal(new[] { 20m, 50m, 30m }, published.Sources.Select(item => item.WeightPercent).ToArray());

        var loaded = await _policies.GetPublishedAsync("AGG-START");
        Assert.NotNull(loaded);
        Assert.Equal(published.VersionId, loaded!.VersionId);
        Assert.Equal(1, loaded.VersionNumber);
        Assert.Null(await _policies.GetPublishedAsync("missing-code"));
        Assert.Null(await _policies.GetPublishedAsync("   "));
    }

    [Fact]
    public async Task Publish_IncrementsVersion_AndLeavesEarlierVersionUntouched()
    {
        var first = await _policies.PublishVersionAsync(Sample("AGG-VER", "نسخه"));
        var secondDraft = Sample("AGG-VER", "نسخه");
        secondDraft.Sources = new[]
        {
            new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 40m },
            new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Manager, WeightPercent = 60m }
        };
        secondDraft.MinPeerCount = 0;
        var second = await _policies.PublishVersionAsync(secondDraft);

        Assert.Equal(1, first.VersionNumber);
        Assert.Equal(2, second.VersionNumber);
        Assert.NotEqual(first.VersionId, second.VersionId);

        var latest = await _policies.GetPublishedAsync("AGG-VER");
        Assert.Equal(2, latest!.VersionNumber);
        Assert.Equal(new[] { 40m, 60m }, latest.Sources.Select(item => item.WeightPercent).ToArray());

        await using var db = _store.Open();
        var old = await db.AggregationPolicyVersions.AsNoTracking()
            .SingleAsync(item => item.Id == first.VersionId);
        Assert.Equal(1, old.VersionNumber);
        Assert.Equal(first.MinPeerCount, old.MinPeerCount);
        Assert.Equal(first.PublishedAt, old.PublishedAt);
        Assert.True(old.IsImmutable);
        var oldWeights = await db.AggregationPolicySourceWeights.AsNoTracking()
            .Where(item => item.PolicyVersionId == first.VersionId)
            .OrderBy(item => item.EvaluationType)
            .ToListAsync();
        Assert.Equal(3, oldWeights.Count);
        Assert.Equal(20m, oldWeights.Single(item => item.EvaluationType == EvaluationTypes.Self).WeightPercent);
        Assert.Equal(50m, oldWeights.Single(item => item.EvaluationType == EvaluationTypes.Manager).WeightPercent);
        Assert.Equal(30m, oldWeights.Single(item => item.EvaluationType == EvaluationTypes.Peer).WeightPercent);
    }

    [Fact]
    public async Task Publish_RejectsDifferentTitle_AndInactivePolicy()
    {
        await _policies.PublishVersionAsync(Sample("AGG-TITLE", "عنوان اصلی"));
        var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _policies.PublishVersionAsync(Sample("AGG-TITLE", "عنوان دیگر")));
        Assert.Equal(AggregationPolicyService.TitleMismatchMessage, mismatch.Message);

        await using (var db = _store.Open())
        {
            var policy = await db.AggregationPolicies.SingleAsync(item => item.Code == "AGG-TITLE");
            policy.IsActive = false;
            await db.SaveChangesAsync();
        }

        var inactive = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _policies.PublishVersionAsync(Sample("AGG-TITLE", "عنوان اصلی")));
        Assert.Equal(AggregationPolicyService.InactivePolicyMessage, inactive.Message);

        await using var fresh = _store.Open();
        Assert.Equal(1, await fresh.AggregationPolicyVersions.CountAsync());
    }

    [Fact]
    public async Task Publish_RejectsEachValidationRule_WithItsOwnMessage()
    {
        await AssertMessage(AggregationPolicyRules.MissingCodeMessage, draft => draft.Code = "  ");
        await AssertMessage(AggregationPolicyRules.CodeTooLongMessage, draft => draft.Code = new string('A', 65));
        await AssertMessage(AggregationPolicyRules.MissingTitleMessage, draft => draft.Title = "   ");
        await AssertMessage(AggregationPolicyRules.TitleTooLongMessage, draft => draft.Title = new string('ب', 201));
        await AssertMessage(AggregationPolicyRules.InvalidScopeMessage, draft => draft.EvaluationTypeScope = "Self");
        await AssertMessage(AggregationPolicyRules.MissingSourcesMessage, draft => draft.Sources = Array.Empty<AggregationPolicySourceWeightDraft>());
        await AssertMessage(AggregationPolicyRules.BlankSourceTypeMessage, draft =>
        {
            draft.Sources = new[]
            {
                new AggregationPolicySourceWeightDraft { EvaluationType = "  ", WeightPercent = 100m }
            };
            draft.MinPeerCount = 0;
        });
        await AssertMessage(AggregationPolicyRules.UnknownSourceTypeMessage, draft =>
        {
            draft.Sources = new[]
            {
                new AggregationPolicySourceWeightDraft { EvaluationType = "Boss", WeightPercent = 100m }
            };
            draft.MinPeerCount = 0;
        });
        await AssertMessage(AggregationPolicyRules.DuplicateSourceMessage, draft =>
        {
            draft.Sources = new[]
            {
                new AggregationPolicySourceWeightDraft { EvaluationType = "Peer", WeightPercent = 50m },
                new AggregationPolicySourceWeightDraft { EvaluationType = "peer", WeightPercent = 50m }
            };
            draft.MinPeerCount = 1;
        });
        await AssertMessage(AggregationPolicyRules.WeightOutOfRangeMessage, draft =>
        {
            draft.Sources = new[]
            {
                new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 0m },
                new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Manager, WeightPercent = 100m }
            };
            draft.MinPeerCount = 0;
        });
        await AssertMessage(AggregationPolicyRules.WeightOutOfRangeMessage, draft =>
        {
            draft.Sources = new[]
            {
                new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 100.0001m }
            };
            draft.MinPeerCount = 0;
        });
        await AssertMessage(AggregationPolicyRules.WeightDecimalsMessage, draft =>
        {
            draft.Sources = new[]
            {
                new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 33.33333m },
                new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Manager, WeightPercent = 66.66667m }
            };
            draft.MinPeerCount = 0;
        });
        await AssertMessage(AggregationPolicyRules.WeightSumMessage, draft =>
        {
            draft.Sources = new[]
            {
                new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 40m },
                new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Manager, WeightPercent = 40m }
            };
            draft.MinPeerCount = 0;
        });
        await AssertMessage(AggregationPolicyRules.CoverageOutOfRangeMessage, draft => draft.MinCoveragePercent = -0.0001m);
        await AssertMessage(AggregationPolicyRules.CoverageOutOfRangeMessage, draft => draft.MinCoveragePercent = 100.0001m);
        await AssertMessage(AggregationPolicyRules.CoverageDecimalsMessage, draft => draft.MinCoveragePercent = 10.12345m);
        await AssertMessage(AggregationPolicyRules.ThresholdOutOfRangeMessage, draft => draft.DisagreementThreshold = -1m);
        await AssertMessage(AggregationPolicyRules.ThresholdOutOfRangeMessage, draft => draft.DisagreementThreshold = 100.0001m);
        await AssertMessage(AggregationPolicyRules.ThresholdDecimalsMessage, draft => draft.DisagreementThreshold = 1.23456m);
        await AssertMessage(AggregationPolicyRules.InvalidMissingSourcePolicyMessage, draft => draft.MissingSourcePolicy = "Zero");
        await AssertMessage(AggregationPolicyRules.InvalidLateResponsePolicyMessage, draft => draft.LateResponsePolicy = "Ignore");
        await AssertMessage(AggregationPolicyRules.PeerMinCountRequiredMessage, draft => draft.MinPeerCount = 0);
        await AssertPublishMessage(AggregationPolicyRules.SkipPublishRefusedMessage, draft =>
            draft.MissingSourcePolicy = AggregationMissingSourcePolicies.Skip);
        await AssertMessage(AggregationPolicyRules.PeerMinCountMustBeZeroMessage, draft =>
        {
            draft.Sources = new[]
            {
                new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 100m }
            };
            draft.MinPeerCount = 1;
        });

        Assert.Equal(0, await CountVersionsAsync());
    }

    [Fact]
    public async Task Publish_LowPeerCount_RequiresConfirmation_AndRecordsIt()
    {
        var draft = Sample("AGG-LOW", "همتای کم");
        draft.ConfirmLowPeerCount = false;
        draft.MinPeerCount = 2;
        var refused = await Assert.ThrowsAsync<LowPeerCountConfirmationRequiredException>(() =>
            _policies.PublishVersionAsync(draft));
        Assert.Equal(AggregationPolicyRules.LowPeerCountWarningMessage, refused.Message);

        draft.MinPeerCount = 1;
        refused = await Assert.ThrowsAsync<LowPeerCountConfirmationRequiredException>(() =>
            _policies.PublishVersionAsync(draft));
        Assert.Equal(AggregationPolicyRules.LowPeerCountWarningMessage, refused.Message);

        draft.ConfirmLowPeerCount = true;
        var published = await _policies.PublishVersionAsync(draft);
        Assert.Equal(1, published.MinPeerCount);

        var three = Sample("AGG-THREE", "سه همتا");
        three.MinPeerCount = 3;
        Assert.Equal(3, (await _policies.PublishVersionAsync(three)).MinPeerCount);

        var noPeer = Sample("AGG-NOPEER", "بدون همتا");
        noPeer.Sources = new[]
        {
            new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 100m }
        };
        noPeer.MinPeerCount = 0;
        Assert.Equal(1, (await _policies.PublishVersionAsync(noPeer)).VersionNumber);

        var confirmedLow = Sample("AGG-AUD", "ممیزی");
        confirmedLow.MinPeerCount = 2;
        confirmedLow.ConfirmLowPeerCount = true;
        Assert.True(AggregationPolicyService.LowPeerWarningWasConfirmed(confirmedLow));

        var confirmedHigh = Sample("AGG-AUD3", "ممیزی سه");
        confirmedHigh.MinPeerCount = 3;
        confirmedHigh.ConfirmLowPeerCount = true;
        Assert.False(AggregationPolicyService.LowPeerWarningWasConfirmed(confirmedHigh));
    }

    [Fact]
    public async Task Publish_CaseInsensitiveCode_KeepsStoredCode_AndCreatesNextVersion()
    {
        var first = await _policies.PublishVersionAsync(Sample("AGG-1", "سیاست"));
        var second = await _policies.PublishVersionAsync(Sample("agg-1", "سیاست"));
        Assert.Equal(1, first.VersionNumber);
        Assert.Equal(2, second.VersionNumber);
        Assert.Equal("AGG-1", second.Code);
        Assert.Equal(first.PolicyId, second.PolicyId);

        var loaded = await _policies.GetPublishedAsync("Agg-1");
        Assert.Equal(second.VersionId, loaded!.VersionId);
        Assert.Equal("AGG-1", loaded.Code);

        await using var db = _store.Open();
        Assert.Equal(1, await db.AggregationPolicies.CountAsync());
        Assert.Equal("AGG-1", (await db.AggregationPolicies.SingleAsync()).Code);
    }

    [Fact]
    public async Task Publish_AcceptsBoundaryWeightsCoverageAndThreshold()
    {
        var draft = Sample("AGG-BOUND", "مرز");
        draft.MinCoveragePercent = 100m;
        draft.DisagreementThreshold = 0m;
        draft.Sources = new[]
        {
            new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 0.0001m },
            new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Manager, WeightPercent = 99.9999m }
        };
        draft.MinPeerCount = 0;
        var published = await _policies.PublishVersionAsync(draft);
        Assert.Equal(100m, published.MinCoveragePercent);
        Assert.Equal(0m, published.DisagreementThreshold);
        Assert.Equal(0.0001m, published.Sources.Single(item => item.EvaluationType == EvaluationTypes.Self).WeightPercent);
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Hr)]
    public async Task HrAndAdmin_CanPublishAndRead(string role)
    {
        SignIn(role);
        var published = await _policies.PublishVersionAsync(Sample("AGG-" + role, "نقش"));
        Assert.Equal(1, published.VersionNumber);
        Assert.NotNull(await _policies.GetPublishedAsync("AGG-" + role));
    }

    [Theory]
    [InlineData(AppRoles.DepartmentManager)]
    [InlineData(AppRoles.Employee)]
    [InlineData(AppRoles.Viewer)]
    public async Task NonHrRoles_AreRejected(string role)
    {
        SignIn(role);
        var publish = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _policies.PublishVersionAsync(Sample("AGG-NO", "ممنوع")));
        var read = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _policies.GetPublishedAsync("AGG-NO"));
        Assert.Equal(PermissionDenied, publish.Message);
        Assert.Equal(PermissionDenied, read.Message);
    }

    [Fact]
    public async Task SignedOut_IsRejected()
    {
        AuthSession.SignOut();
        var publish = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _policies.PublishVersionAsync(Sample("AGG-OUT", "خروج")));
        Assert.Equal(SignInRequired, publish.Message);
    }

    [Fact]
    public async Task HrWithoutEvaluationCyclesWrite_IsRejected()
    {
        SignIn(AppRoles.Hr);
        PermissionRuntime.Replace(
            Guid.Empty,
            PermissionKeys.All.Where(key => key != PermissionKeys.EvaluationCyclesWrite),
            lastAdminSafety: false);

        var publish = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _policies.PublishVersionAsync(Sample("AGG-NOPERM", "بدون مجوز")));
        Assert.Equal(PermissionDenied, publish.Message);
    }

    [Fact]
    public async Task DepartmentManager_WithWritePermission_StillNeedsHrOrAdminRole()
    {
        SignIn(AppRoles.DepartmentManager);
        PermissionRuntime.Replace(
            Guid.Empty,
            new[] { PermissionKeys.EvaluationCyclesWrite, PermissionKeys.EvaluationCyclesRead },
            lastAdminSafety: false);
        Assert.True(PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite));
        Assert.True(AuthSession.Current!.CanManagePeople);
        Assert.False(AppRoles.CanManagePeople(AuthSession.Current.Roles));

        var publish = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _policies.PublishVersionAsync(Sample("AGG-DM", "مدیر دپارتمان")));
        Assert.Equal(AggregationPolicyService.RoleDeniedMessage, publish.Message);
    }

    [Fact]
    public void UniquenessConflict_MapsOnlyPublishTargets()
    {
        var unique = new DbUpdateException(
            "save failed",
            new InvalidOperationException("UNIQUE constraint failed: AggregationPolicy.Code"));
        Assert.True(AggregationPolicyService.IsPublishUniquenessConflict(unique));

        var version = new DbUpdateException(
            "save failed",
            new InvalidOperationException("UNIQUE constraint failed: AggregationPolicyVersion.PolicyId, AggregationPolicyVersion.VersionNumber"));
        Assert.True(AggregationPolicyService.IsPublishUniquenessConflict(version));

        var unrelated = new DbUpdateException(
            "save failed",
            new InvalidOperationException("UNIQUE constraint failed: JobProfile.Code"));
        Assert.False(AggregationPolicyService.IsPublishUniquenessConflict(unrelated));

        var other = new DbUpdateException(
            "save failed",
            new InvalidOperationException("FOREIGN KEY constraint failed"));
        Assert.False(AggregationPolicyService.IsPublishUniquenessConflict(other));
    }

    [Fact]
    public async Task ConcurrentPublish_LoserGetsPublishAgainMessage()
    {
        var first = _policies.PublishVersionAsync(Sample("AGG-RACE", "رقابت"));
        var second = new AggregationPolicyService(_store.Factory())
            .PublishVersionAsync(Sample("AGG-RACE", "رقابت"));

        var outcomes = await Task.WhenAll(Wrap(first), Wrap(second));
        var successes = outcomes.Where(item => item.Record != null).ToList();
        var failures = outcomes.Where(item => item.Error != null).ToList();

        Assert.True(successes.Count >= 1);
        if (failures.Count > 0)
        {
            Assert.All(failures, item =>
            {
                var invalid = Assert.IsType<InvalidOperationException>(item.Error);
                Assert.Equal(AggregationPolicyService.ConcurrentPublishMessage, invalid.Message);
            });
        }

        var published = await _policies.GetPublishedAsync("AGG-RACE");
        Assert.NotNull(published);
        Assert.InRange(published!.VersionNumber, 1, 2);

        await using var db = _store.Open();
        Assert.Equal(1, await db.AggregationPolicies.CountAsync(item => item.Code == "AGG-RACE"));
        var versions = await db.AggregationPolicyVersions.CountAsync();
        Assert.Equal(successes.Count, versions);
    }

    private static async Task<(AggregationPolicyVersionRecord? Record, Exception? Error)> Wrap(
        Task<AggregationPolicyVersionRecord> task)
    {
        try
        {
            return (await task, null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

    private async Task AssertMessage(string expected, Action<AggregationPolicyDraft> mutate)
        => await AssertPublishMessage(expected, mutate);

    private async Task AssertPublishMessage(string expected, Action<AggregationPolicyDraft> mutate)
    {
        var draft = Sample("AGG-VAL", "اعتبار");
        mutate(draft);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _policies.PublishVersionAsync(draft));
        Assert.Equal(expected, error.Message);
    }

    private async Task<int> CountVersionsAsync()
    {
        await using var db = _store.Open();
        return await db.AggregationPolicyVersions.CountAsync();
    }

    private static AggregationPolicyDraft Sample(string code, string title)
    {
        var draft = AggregationPolicyDraft.CreateStartingDraft(code, title);
        draft.ConfirmLowPeerCount = true;
        return draft;
    }

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
