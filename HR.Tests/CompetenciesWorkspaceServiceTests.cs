using HR.Services.Assessments;
using HR.Services.Auth;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class CompetenciesWorkspaceServiceTests : IAsyncLifetime
{
    private const string PeopleDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private CompetenciesWorkspaceService _workspace = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new CompetenciesWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public void ValidateDraft_RejectsMissingFieldsAndOverlongCode()
    {
        Assert.Equal(CompetenciesWorkspaceService.MissingCodeMessage, CompetenciesWorkspaceService.ValidateDraft(null));
        Assert.Equal(CompetenciesWorkspaceService.MissingCodeMessage, CompetenciesWorkspaceService.ValidateDraft(new CompetencyFormDraft
        {
            Title = "رهبری",
            Category = "مدیریتی"
        }));
        Assert.Equal(CompetenciesWorkspaceService.CodeTooLongMessage, CompetenciesWorkspaceService.ValidateDraft(new CompetencyFormDraft
        {
            Code = new string('a', CompetenciesWorkspaceService.MaxCodeLength + 1),
            Title = "رهبری",
            Category = "مدیریتی"
        }));
        Assert.Equal(CompetenciesWorkspaceService.MissingTitleMessage, CompetenciesWorkspaceService.ValidateDraft(new CompetencyFormDraft
        {
            Code = "leadership",
            Category = "مدیریتی"
        }));
        Assert.Equal(CompetenciesWorkspaceService.MissingCategoryMessage, CompetenciesWorkspaceService.ValidateDraft(new CompetencyFormDraft
        {
            Code = "leadership",
            Title = "رهبری"
        }));
        Assert.Null(CompetenciesWorkspaceService.ValidateDraft(new CompetencyFormDraft
        {
            Code = "leadership",
            Title = "رهبری",
            Category = "مدیریتی"
        }));
        Assert.Equal("فعال", CompetencyUiLabels.Status(true));
        Assert.Equal("غیرفعال", CompetencyUiLabels.Status(false));
        Assert.Equal("بایگانی", CompetencyUiLabels.ToggleAction(true));
        Assert.Equal("۱۲", CompetencyUiLabels.ToPersianDigits(12));
        Assert.Equal(CompetencyUiLabels.EmptyDescription, CompetencyUiLabels.Preview("  "));
        Assert.EndsWith("…", CompetencyUiLabels.Preview(new string('ش', 120)));
    }

    [Fact]
    public async Task LoadList_AppliesSearchCategoryAndStatusFiltersAndComputesMetrics()
    {
        await _workspace.CreateAsync(Draft("leadership", "رهبری", "مدیریتی", "هدایت افراد"));
        await _workspace.CreateAsync(Draft("communication", "ارتباطات", "میان‌فردی", "انتقال پیام"));
        var archived = await _workspace.CreateAsync(Draft("legacy-skill", "مهارت قدیمی", "عمومی", "بایگانی"));
        await _workspace.SetActiveAsync(archived.Id, false);

        var all = await _workspace.LoadListAsync();
        Assert.True(all.CanManage);
        Assert.False(all.CatalogIsEmpty);
        Assert.Equal(3, all.Metrics.Total);
        Assert.Equal(2, all.Metrics.Active);
        Assert.Equal(1, all.Metrics.Inactive);
        Assert.Equal(3, all.Metrics.CategoryCount);
        Assert.Equal("۳", all.Metrics.TotalLabel);
        Assert.Equal(3, all.Competencies.Count);
        Assert.Contains(all.Categories, item => item.Name == CompetencyUiLabels.AllFilter && item.Count == 3);
        Assert.Contains(all.CategoryChoices, item => item == "مدیریتی");

        var active = await _workspace.LoadListAsync(new CompetencyListFilter { Status = CompetencyUiLabels.ActiveFilter });
        Assert.Equal(2, active.Competencies.Count);
        Assert.All(active.Competencies, item => Assert.True(item.IsActive));

        var inactive = await _workspace.LoadListAsync(new CompetencyListFilter { Status = CompetencyUiLabels.InactiveFilter });
        var archivedRow = Assert.Single(inactive.Competencies);
        Assert.Equal("legacy-skill", archivedRow.Code);
        Assert.Equal("غیرفعال", archivedRow.StatusLabel);
        Assert.Equal("فعال‌سازی", archivedRow.ToggleActionLabel);

        var category = await _workspace.LoadListAsync(new CompetencyListFilter { Category = "مدیریتی" });
        Assert.Equal("leadership", Assert.Single(category.Competencies).Code);

        var search = await _workspace.LoadListAsync(new CompetencyListFilter { SearchText = "پیام" });
        Assert.Equal("ارتباطات", Assert.Single(search.Competencies).Title);
        Assert.Equal("میان‌فردی", search.Competencies[0].Category);
        Assert.Contains("پیام", search.Competencies[0].DescriptionPreview);
    }

    [Fact]
    public async Task CreateUpdateToggleAndSeed_RoundTripWorkspace()
    {
        var created = await _workspace.CreateAsync(new CompetencyFormDraft
        {
            Code = "  Custom-Skill  ",
            Title = " مهارت سفارشی ",
            Category = " تخصصی ",
            Description = " توضیح رفتاری ",
            IsActive = true
        });
        Assert.Equal("custom-skill", created.Code);
        Assert.Equal("مهارت سفارشی", created.Title);

        var updated = await _workspace.UpdateAsync(new CompetencyFormDraft
        {
            Id = created.Id,
            Code = "custom-skill",
            Title = "عنوان تازه",
            Category = "تحلیلی",
            Description = "شرح تازه",
            IsActive = true
        });
        Assert.Equal("عنوان تازه", updated.Title);
        Assert.Equal("تحلیلی", updated.Category);

        var deactivated = await _workspace.SetActiveAsync(created.Id, false);
        Assert.False(deactivated.IsActive);

        var snapshot = await _workspace.LoadListAsync(new CompetencyListFilter { Status = CompetencyUiLabels.InactiveFilter });
        var row = Assert.Single(snapshot.Competencies);
        Assert.Equal("عنوان تازه", row.Title);
        Assert.Equal("#FBBF24", row.StatusForeground);

        await _workspace.SeedDefaultsAsync();
        await _workspace.SeedDefaultsAsync();
        var seeded = await _workspace.LoadListAsync();
        Assert.True(seeded.Metrics.Total >= CompetencyService.DefaultCatalog.Count);
        Assert.Contains(seeded.Competencies, item => item.Code == "leadership");
        Assert.Contains(seeded.CategoryChoices, item => item == "عمومی");
    }

    [Fact]
    public async Task Create_RejectsDuplicateNormalizedCode()
    {
        await _workspace.CreateAsync(Draft("alpha", "آلفا", "عمومی", null));
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _workspace.CreateAsync(Draft(" ALPHA ", "تکراری", "عمومی", null)));
        Assert.Equal("این شناسه شایستگی قبلاً ثبت شده است.", duplicate.Message);
    }

    [Fact]
    public async Task EmptyCatalog_ReportsEmptySnapshotWithoutSeedingOnRead()
    {
        var snapshot = await _workspace.LoadListAsync();
        Assert.True(snapshot.CatalogIsEmpty);
        Assert.Equal(0, snapshot.Metrics.Total);
        Assert.Empty(snapshot.Competencies);
        Assert.Single(snapshot.Categories);
        Assert.Equal(CompetencyUiLabels.AllFilter, snapshot.Categories[0].Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    public async Task Writes_RequirePeopleManagement_AndReadsRejectSignedOut(string? role)
    {
        if (role == null) AuthSession.SignOut();
        else SignIn(role);

        var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.CreateAsync(Draft("blocked", "ممنوع", "عمومی", null)));
        var seed = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.SeedDefaultsAsync());
        var update = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.UpdateAsync(Draft("blocked", "ممنوع", "عمومی", null, Guid.NewGuid())));
        var toggle = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _workspace.SetActiveAsync(Guid.NewGuid(), false));

        if (role == null)
        {
            Assert.Equal(SignInRequired, create.Message);
            Assert.Equal(SignInRequired, seed.Message);
            Assert.Equal(SignInRequired, update.Message);
            Assert.Equal(SignInRequired, toggle.Message);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadListAsync());
        }
        else
        {
            Assert.Equal(PeopleDenied, create.Message);
            Assert.Equal(PeopleDenied, seed.Message);
            Assert.Equal(PeopleDenied, update.Message);
            Assert.Equal(PeopleDenied, toggle.Message);
            var snapshot = await _workspace.LoadListAsync();
            Assert.False(snapshot.CanManage);
            Assert.True(snapshot.CatalogIsEmpty);
        }
    }

    [Fact]
    public async Task Viewer_CanReadCatalogWithoutManageActions()
    {
        await _workspace.CreateAsync(Draft("teamwork", "کار تیمی", "میان‌فردی", "همکاری"));
        SignIn(AppRoles.Viewer);

        var snapshot = await _workspace.LoadListAsync();
        Assert.False(snapshot.CanManage);
        var row = Assert.Single(snapshot.Competencies);
        Assert.False(row.CanManage);
        Assert.Equal("کار تیمی", row.Title);
    }

    private static CompetencyFormDraft Draft(string code, string title, string category, string? description, Guid? id = null)
        => new()
        {
            Id = id ?? Guid.Empty,
            Code = code,
            Title = title,
            Category = category,
            Description = description,
            IsActive = true
        };

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
