using HR.Services.Auth;
using HR.Services.Org;

namespace HR.Tests;

[Collection("AuthSession")]
public class ApprovedChartEditorTests
{
    [Fact]
    public void AddMoveEditAndCyclePrevention_KeepAStableTree()
    {
        var tree = new ApprovedChartTree();
        var root = tree.AddRoot("مدیر واحد");
        var child = tree.AddChild(root, "کارشناس");
        var leaf = tree.AddChild(child, "کارمند");

        tree.Edit(child, "کارشناس بودجه", Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), "بودجه", "شرح");
        Assert.Equal("کارشناس بودجه", tree.Find(child)!.Title);
        Assert.Equal("شرح", tree.Find(child)!.Description);

        var cycle = Assert.Throws<InvalidOperationException>(() => tree.Move(root, leaf));
        Assert.Equal(ApprovedChartTree.CycleMessage, cycle.Message);
        Assert.True(tree.WouldCreateCycle(root, leaf));
        Assert.False(tree.WouldCreateCycle(leaf, root));

        tree.Move(leaf, root);
        Assert.Equal(root, tree.Find(leaf)!.ReportsToSeatId);
        Assert.Equal(2, tree.ChildrenOf(root).Count);
    }

    [Fact]
    public void DeleteWithChildren_RequiresAChoice_AndHonorsReparentOrSubtree()
    {
        var tree = new ApprovedChartTree();
        var root = tree.AddRoot("مدیر");
        var mid = tree.AddChild(root, "سرپرست");
        var leaf = tree.AddChild(mid, "کارشناس");

        var missing = Assert.Throws<InvalidOperationException>(() => tree.Delete(mid, null));
        Assert.Equal(ApprovedChartTree.DeleteModeRequiredMessage, missing.Message);

        tree.Delete(mid, ApprovedChartDeleteMode.ReparentChildren);
        Assert.Null(tree.Find(mid));
        Assert.Equal(root, tree.Find(leaf)!.ReportsToSeatId);

        var again = new ApprovedChartTree();
        var r = again.AddRoot("مدیر");
        var m = again.AddChild(r, "سرپرست");
        var l = again.AddChild(m, "کارشناس");
        again.Delete(m, ApprovedChartDeleteMode.DeleteSubtree);
        Assert.Null(again.Find(m));
        Assert.Null(again.Find(l));
        Assert.NotNull(again.Find(r));
    }

    [Fact]
    public void UndoRedo_RestoresEditsAndClearsRedoAfterANewChange()
    {
        var session = new ApprovedChartSession();
        session.Load(Document(), readOnly: false);
        var root = session.Tree.Roots()[0].SeatId;
        session.AddChild(root, "کارشناس", null, null, null);
        Assert.True(session.CanUndo);
        Assert.True(session.IsDirty);

        Assert.True(session.Undo());
        Assert.Single(session.Tree.Seats);
        Assert.True(session.CanRedo);

        Assert.True(session.Redo());
        Assert.Equal(2, session.Tree.Seats.Count);

        session.Undo();
        session.AddRoot("ریشه دوم", null, null, null);
        Assert.False(session.CanRedo);
    }

    [Fact]
    public void ReadOnlySession_RejectsEdits()
    {
        var session = new ApprovedChartSession();
        session.Load(Document(), readOnly: true);
        var error = Assert.Throws<InvalidOperationException>(() => session.AddRoot("جدید", null, null, null));
        Assert.Contains("فقط خواندنی", error.Message);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void TidyLayout_CentersParentOverChildren_AndAvoidsOverlap()
    {
        var tree = new ApprovedChartTree();
        var root = tree.AddRoot("مدیر");
        tree.AddChild(root, "الف");
        tree.AddChild(root, "ب");
        var layout = ApprovedChartLayoutEngine.Arrange(tree);
        Assert.Equal(3, layout.Nodes.Count);

        var parent = layout.Nodes.Single(item => item.SeatId == root);
        var children = layout.Nodes.Where(item => item.ParentId == root).OrderBy(item => item.X).ToList();
        Assert.Equal(2, children.Count);
        Assert.True(children[0].X + children[0].Width <= children[1].X);
        var mid = (children[0].X + children[0].Width / 2 + children[1].X + children[1].Width / 2) / 2;
        Assert.InRange(parent.X + parent.Width / 2, mid - 0.6, mid + 0.6);
        Assert.True(parent.Y < children[0].Y);
    }

    [Fact]
    public void VacantOnlyFilter_KeepsParentsOfVacantSeats()
    {
        var occupied = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var vacant = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var other = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var tree = OrgChartLayout.Build(
            new[] { new OrgDepartmentInput { Id = 2, Title = "مالی" } },
            Array.Empty<OrgPersonInput>(),
            focusDepartmentId: 2,
            positions: new[]
            {
                new OrgPositionInput { Id = occupied, DepartmentId = 2, Title = "مدیر", OccupantEmployeeId = Guid.NewGuid(), OccupantName = "نگار" },
                new OrgPositionInput { Id = vacant, DepartmentId = 2, Title = "کارشناس", ReportsToPositionId = occupied },
                new OrgPositionInput { Id = other, DepartmentId = 2, Title = "صندوقدار", OccupantEmployeeId = Guid.NewGuid(), OccupantName = "آیدا", ReportsToPositionId = occupied }
            },
            viewMode: OrgChartViewMode.Positions);

        var filtered = ApprovedChartVacancy.FilterVacantOnly(tree);
        Assert.Equal("مالی", filtered.Title);
        var manager = Assert.Single(filtered.Children, child => child.PositionId == occupied);
        Assert.Equal("position", manager.Kind);
        Assert.Single(manager.Children, child => child.PositionId == vacant);
        Assert.DoesNotContain(manager.Children, child => child.PositionId == other);
    }

    [Fact]
    public void VacancyBoard_DoesNotTreatMissingApprovedChartAsZeroVacancies()
    {
        var board = ApprovedChartVacancy.BuildBoard(
            new[]
            {
                new VacancySummaryRow { DepartmentId = 1, DepartmentTitle = "مالی", HasApprovedChart = true, ApprovedSeats = 4, VacantSeats = 0 },
                new VacancySummaryRow { DepartmentId = 2, DepartmentTitle = "حقوق", HasApprovedChart = false, ApprovedSeats = 0, VacantSeats = 0 }
            },
            Array.Empty<VacantSeatRow>());

        var finance = Assert.Single(board.Departments, item => item.DepartmentId == 1);
        var payroll = Assert.Single(board.Departments, item => item.DepartmentId == 2);
        Assert.Equal("0 خالی از 4", finance.CountLabel);
        Assert.Equal(ApprovedChartVacancy.MissingApprovedChartLabel, payroll.CountLabel);
        Assert.Equal(1, board.DepartmentsWithoutApprovedChart);
        Assert.Contains("بدون چارت مصوب", board.OrganizationLabel);
        Assert.DoesNotContain("حقوق: 0", board.OrganizationLabel);
    }

    [Fact]
    public void Access_DraftUsesDepartmentWrite_AndApprovalHasAConnectPoint()
    {
        AuthSession.SignOut();
        PermissionRuntime.Clear();
        Assert.False(ApprovedChartAccess.CanDraft());
        Assert.False(ApprovedChartAccess.CanApprove());

        SignIn(AppRoles.Viewer);
        try
        {
            Assert.True(ApprovedChartAccess.CanView());
            Assert.False(ApprovedChartAccess.CanDraft());
            Assert.False(ApprovedChartAccess.CanApprove());
        }
        finally
        {
            AuthSession.SignOut();
        }

        SignIn(AppRoles.Hr);
        try
        {
            Assert.True(ApprovedChartAccess.CanDraft());
            Assert.False(ApprovedChartAccess.CanApprove());
            Assert.Equal(PermissionKeys.DepartmentsApproveChart, ApprovedChartAccess.ApprovalPermissionKey);
        }
        finally
        {
            AuthSession.SignOut();
        }

        SignIn(AppRoles.DepartmentManager);
        try
        {
            Assert.True(ApprovedChartAccess.CanView());
            Assert.False(ApprovedChartAccess.CanDraft());
            Assert.True(ApprovedChartAccess.CanApprove());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task FakeServiceAndExporter_RoundTripDraftApproveAndWrite()
    {
        var service = new FakeApprovedOrgChartService();
        var draft = await service.OpenDraftAsync(7);
        Assert.Equal(OrgChartVersionStatus.Draft, draft.Version.Status);

        var tree = new ApprovedChartTree();
        tree.Load(draft.Seats);
        tree.AddRoot("مدیر مالی");
        var saved = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, tree.ToContract());
        Assert.Single(saved.Seats);

        var approved = await service.ApproveAsync(saved.Version.VersionId, saved.Version.ConcurrencyToken, "تأیید شد");
        Assert.Equal(OrgChartVersionStatus.Approved, approved.Version.Status);
        Assert.Equal("تأیید شد", approved.Version.ApprovalNote);

        var exporter = new FakeVisioOrgChartExporter();
        using var stream = new MemoryStream();
        exporter.Write(new[] { approved }, stream);
        Assert.True(stream.Length > 0);
        Assert.Single(exporter.Written);
    }

    [Fact]
    public void Composition_ConnectsTheRealServiceAndExporter()
    {
        ApprovedChartComposition.ResetOverrides();
        var service = ApprovedChartComposition.CreateService(new UnusedFactory());
        Assert.IsType<ApprovedOrgChartService>(service);
        Assert.IsType<VisioOrgChartExporter>(ApprovedChartComposition.CreateExporter());
        Assert.True(ApprovedChartComposition.IsServiceConnected);
        Assert.True(ApprovedChartComposition.IsExporterConnected);
    }

    [Fact]
    public void ContractFile_StaysAtTheSharedPath()
    {
        var root = FindRepoRoot();
        var path = Path.Combine(root, "HR.Core", "Services", "Org", "ApprovedChartContracts.cs");
        Assert.True(File.Exists(path));
        var text = File.ReadAllText(path);
        Assert.Contains("interface IApprovedOrgChartService", text);
        Assert.Contains("interface IVisioOrgChartExporter", text);
        Assert.DoesNotContain("class ApprovedOrgChartService", text);
        Assert.DoesNotContain("class VisioOrgChartExporter", text);
    }

    [Fact]
    public void VacantSeatCaption_UsesAMarkBeyondColour()
    {
        var vacant = new ApprovedChartSeatDraft { Title = "کارشناس" };
        var filled = new ApprovedChartSeatDraft { Title = "مدیر", OccupantEmployeeId = Guid.NewGuid(), OccupantName = "نگار" };
        Assert.Equal(ApprovedChartVacancy.VacantMark, ApprovedChartVacancy.SeatCaption(vacant));
        Assert.Contains("خالی", ApprovedChartVacancy.SeatCaption(vacant));
        Assert.Equal("نگار", ApprovedChartVacancy.SeatCaption(filled));
    }

    private static OrgChartDocument Document() => new()
    {
        Version = new OrgChartVersionInfo
        {
            VersionId = Guid.NewGuid(),
            DepartmentId = 7,
            DepartmentTitle = "مالی",
            VersionNumber = 1,
            Status = OrgChartVersionStatus.Draft,
            ConcurrencyToken = Guid.NewGuid()
        },
        Seats = new[]
        {
            new OrgChartSeat { SeatId = Guid.Parse("11111111-1111-1111-1111-111111111111"), Title = "مدیر", SortOrder = 0 }
        }
    };

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            UserId = Guid.NewGuid(),
            Username = role,
            DisplayName = role,
            Roles = new[] { role }
        });
        PermissionRuntime.Clear();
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

    private sealed class UnusedFactory : Microsoft.EntityFrameworkCore.IDbContextFactory<HR.Data.PersonnelDbContext>
    {
        public HR.Data.PersonnelDbContext CreateDbContext()
            => throw new InvalidOperationException("factory should not run");
    }
}

internal sealed class FakeApprovedOrgChartService : IApprovedOrgChartService
{
    private OrgChartDocument? _draft;
    private OrgChartDocument? _approved;
    private readonly List<OrgChartVersionInfo> _versions = new();

    public Task<OrgChartDocument?> GetApprovedAsync(short departmentId, CancellationToken ct = default)
        => Task.FromResult(_approved);

    public Task<OrgChartDocument?> GetDraftAsync(short departmentId, CancellationToken ct = default)
        => Task.FromResult(_draft);

    public Task<OrgChartDocument?> GetVersionAsync(Guid versionId, CancellationToken ct = default)
    {
        if (_draft?.Version.VersionId == versionId) return Task.FromResult<OrgChartDocument?>(_draft);
        if (_approved?.Version.VersionId == versionId) return Task.FromResult<OrgChartDocument?>(_approved);
        return Task.FromResult<OrgChartDocument?>(null);
    }

    public Task<IReadOnlyList<OrgChartVersionInfo>> ListVersionsAsync(short departmentId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<OrgChartVersionInfo>>(_versions.OrderByDescending(item => item.VersionNumber).ToList());

    public Task<OrgChartDocument> OpenDraftAsync(short departmentId, CancellationToken ct = default)
    {
        if (_draft != null)
            return Task.FromResult(_draft);
        _draft = new OrgChartDocument
        {
            Version = Info(departmentId, 1, OrgChartVersionStatus.Draft),
            Seats = _approved?.Seats ?? Array.Empty<OrgChartSeat>()
        };
        _versions.Add(_draft.Version);
        return Task.FromResult(_draft);
    }

    public Task<OrgChartDocument> SaveDraftAsync(Guid versionId, Guid concurrencyToken, IReadOnlyList<OrgChartSeat> seats, CancellationToken ct = default)
    {
        if (_draft == null || _draft.Version.VersionId != versionId)
            throw new InvalidOperationException("پیش‌نویس یافت نشد.");
        if (_draft.Version.ConcurrencyToken != concurrencyToken)
            throw new InvalidOperationException("پیش‌نویس توسط کاربر دیگری تغییر کرده است.");
        _draft = new OrgChartDocument
        {
            Version = Info(_draft.Version.DepartmentId, _draft.Version.VersionNumber, OrgChartVersionStatus.Draft, versionId),
            Seats = seats.ToList()
        };
        ReplaceVersion(_draft.Version);
        return Task.FromResult(_draft);
    }

    public Task DiscardDraftAsync(Guid versionId, Guid concurrencyToken, CancellationToken ct = default)
    {
        if (_draft == null || _draft.Version.VersionId != versionId)
            throw new InvalidOperationException("پیش‌نویس یافت نشد.");
        _draft = null;
        return Task.CompletedTask;
    }

    public Task<OrgChartDocument> ApproveAsync(Guid versionId, Guid concurrencyToken, string? note, CancellationToken ct = default)
    {
        if (_draft == null || _draft.Version.VersionId != versionId)
            throw new InvalidOperationException("پیش‌نویس یافت نشد.");
        if (_draft.Version.ConcurrencyToken != concurrencyToken)
            throw new InvalidOperationException("پیش‌نویس توسط کاربر دیگری تغییر کرده است.");
        _approved = new OrgChartDocument
        {
            Version = new OrgChartVersionInfo
            {
                VersionId = _draft.Version.VersionId,
                DepartmentId = _draft.Version.DepartmentId,
                DepartmentTitle = "مالی",
                VersionNumber = _draft.Version.VersionNumber,
                Status = OrgChartVersionStatus.Approved,
                CreatedAtUtc = _draft.Version.CreatedAtUtc,
                ApprovedAtUtc = DateTime.UtcNow,
                ApprovedBy = "آزمون",
                ApprovalNote = note,
                ConcurrencyToken = Guid.NewGuid()
            },
            Seats = _draft.Seats
        };
        _draft = null;
        ReplaceVersion(_approved.Version);
        return Task.FromResult(_approved);
    }

    public Task<IReadOnlyList<VacantSeatRow>> ListVacanciesAsync(short? departmentId = null, bool includeSubDepartments = true, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<VacantSeatRow>>(Array.Empty<VacantSeatRow>());

    public Task<IReadOnlyList<VacancySummaryRow>> GetVacancySummaryAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<VacancySummaryRow>>(Array.Empty<VacancySummaryRow>());

    private static OrgChartVersionInfo Info(short departmentId, int number, OrgChartVersionStatus status, Guid? versionId = null) => new()
    {
        VersionId = versionId ?? Guid.NewGuid(),
        DepartmentId = departmentId,
        DepartmentTitle = "مالی",
        VersionNumber = number,
        Status = status,
        CreatedAtUtc = DateTime.UtcNow,
        CreatedBy = "آزمون",
        ConcurrencyToken = Guid.NewGuid()
    };

    private void ReplaceVersion(OrgChartVersionInfo version)
    {
        _versions.RemoveAll(item => item.VersionId == version.VersionId);
        _versions.Add(version);
    }
}

internal sealed class FakeVisioOrgChartExporter : IVisioOrgChartExporter
{
    public List<OrgChartDocument> Written { get; } = new();

    public void Write(IReadOnlyList<OrgChartDocument> charts, Stream destination)
    {
        Written.AddRange(charts);
        destination.WriteByte(0x50);
        destination.WriteByte(0x4B);
    }
}
