using HR.Services.Files;
using HR.Services.Org;

namespace HR.Tests;

public class OrgChartVisualsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hr-chart-img-" + Guid.NewGuid().ToString("N"));
    private readonly FileStorageService _storage;

    public OrgChartVisualsTests()
    {
        Directory.CreateDirectory(_root);
        _storage = new FileStorageService(_root);
    }

    [Fact]
    public void AccentFor_IsStableForTheSameDepartmentAcrossCalls()
    {
        var first = OrgChartVisuals.AccentFor(12);
        var second = OrgChartVisuals.AccentFor(12);
        Assert.Equal(first, second);
        Assert.Equal(OrgChartVisuals.StableIndex(12, OrgChartVisuals.Palette.Length),
            OrgChartVisuals.StableIndex(12, OrgChartVisuals.Palette.Length));
        Assert.NotEqual(OrgChartVisuals.AccentFor(1), OrgChartVisuals.AccentFor(2));
    }

    [Fact]
    public void Initials_UsesPersianNamePartsAndVacantMark()
    {
        Assert.Equal("آت", OrgChartVisuals.Initials("آوا تست"));
        Assert.Equal("ن", OrgChartVisuals.Initials("نگار"));
        Assert.Equal(OrgChartVisuals.VacantInitials, OrgChartVisuals.Initials("کارشناس بودجه", "vacant"));
        Assert.Equal(OrgChartVisuals.DepartmentFallback, OrgChartVisuals.Initials("  ", "department"));
        Assert.Equal(OrgChartVisuals.PersonFallback, OrgChartVisuals.Initials(null, "person"));
    }

    [Fact]
    public void ImagePathFor_SkipsVacantSeatsAndBlankPaths()
    {
        Assert.Null(OrgChartVisuals.ImagePathFor(new OrgBox { Kind = "vacant", LogoPath = "files/photo.jpg" }));
        Assert.Null(OrgChartVisuals.ImagePathFor(new OrgBox { Kind = "person", LogoPath = "  " }));
        Assert.Equal("employees/1/a.png", OrgChartVisuals.ImagePathFor(new OrgBox { Kind = "person", LogoPath = " employees/1/a.png " }));
        Assert.Equal("departments/2/logo.png", OrgChartVisuals.ImagePathFor(new OrgBox { Kind = "department", LogoPath = "departments/2/logo.png" }));
    }

    [Fact]
    public void Resolve_FindsStoredRelativeImageAndRejectsMissingOrPdf()
    {
        var relative = "employees/9/portrait.png";
        var full = Path.Combine(_root, "employees", "9");
        Directory.CreateDirectory(full);
        File.WriteAllBytes(Path.Combine(full, "portrait.png"), TinyPng);

        var ready = OrgChartImagePaths.Resolve(relative, _storage);
        Assert.Equal(OrgChartImageResolveStatus.Ready, ready.Status);
        Assert.True(ready.CanLoad);
        Assert.True(File.Exists(ready.FullPath));

        Assert.Equal(OrgChartImageResolveStatus.Missing, OrgChartImagePaths.Resolve("—", _storage).Status);
        Assert.Equal(OrgChartImageResolveStatus.Missing, OrgChartImagePaths.Resolve(null, _storage).Status);
        Assert.Equal(OrgChartImageResolveStatus.NotFound, OrgChartImagePaths.Resolve("employees/9/missing.png", _storage).Status);

        var pdfRelative = "employees/9/scan.pdf";
        File.WriteAllBytes(Path.Combine(full, "scan.pdf"), "%PDF-1.4"u8.ToArray());
        Assert.Equal(OrgChartImageResolveStatus.Rejected, OrgChartImagePaths.Resolve(pdfRelative, _storage).Status);
    }

    [Fact]
    public void Layout_PutsDepartmentIdAndPhotoOnPeopleAndOccupiedSeats()
    {
        var managerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var seatId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var tree = OrgChartLayout.Build(
            new[]
            {
                new OrgDepartmentInput
                {
                    Id = 2,
                    Title = "مالی",
                    LogoPath = "departments/2/logo.png",
                    ManagerId = managerId,
                    ManagerName = "نگار کریمی"
                }
            },
            new[]
            {
                new OrgPersonInput
                {
                    EmployeeId = managerId,
                    DepartmentId = 2,
                    Name = "نگار کریمی",
                    PhotoPath = "employees/a/photo.png"
                }
            },
            focusDepartmentId: 2,
            positions: new[]
            {
                new OrgPositionInput
                {
                    Id = seatId,
                    DepartmentId = 2,
                    Title = "مدیر مالی",
                    OccupantEmployeeId = managerId,
                    OccupantName = "نگار کریمی",
                    OccupantPhotoPath = "employees/a/photo.png"
                }
            });

        Assert.Equal("departments/2/logo.png", tree.LogoPath);
        Assert.Equal((short)2, tree.DepartmentId);
        var manager = Assert.Single(tree.Children, child => child.Kind == "person");
        Assert.Equal("employees/a/photo.png", manager.LogoPath);
        var seat = Assert.Single(tree.Children, child => child.PositionId == seatId);
        Assert.Equal("employees/a/photo.png", seat.LogoPath);
    }

    [Fact]
    public void Binder_AttachesOccupantPhotosWithoutTouchingVacantSeats()
    {
        var employeeId = Guid.NewGuid();
        var occupied = new ApprovedChartSeatDraft
        {
            SeatId = Guid.NewGuid(),
            Title = "کارشناس",
            OccupantEmployeeId = employeeId,
            OccupantName = "آوا"
        };
        var vacant = new ApprovedChartSeatDraft { SeatId = Guid.NewGuid(), Title = "خالی" };
        ApprovedChartVisualBinder.AttachOccupantPhotos(
            new[] { occupied, vacant },
            new Dictionary<Guid, string?> { [employeeId] = "employees/a/photo.png" });

        Assert.Equal("employees/a/photo.png", occupied.OccupantPhotoPath);
        Assert.Null(vacant.OccupantPhotoPath);
        Assert.Equal("employees/a/photo.png", occupied.Clone().OccupantPhotoPath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
}
