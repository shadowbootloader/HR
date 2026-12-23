using System.IO.Compression;
using System.Xml.Linq;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ApprovedChartVisioIntegrationTests : IAsyncLifetime
{
    private static readonly XNamespace Visio = "http://schemas.microsoft.com/office/visio/2012/main";

    private SqlitePersonnelStore _store = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        ApprovedChartComposition.ResetOverrides();
        _store = await SqlitePersonnelStore.CreateAsync();
        SignIn(AppRoles.Admin);
        await SeedLookupsAsync();
    }

    public async Task DisposeAsync()
    {
        ApprovedChartComposition.ResetOverrides();
        AuthSession.ResetForTests();
        PermissionRuntime.Clear();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task RealServiceApprove_ThenRealExporter_MatchesSeatsReportingLinesAndVacancies()
    {
        var department = await CreateDepartmentAsync("مالی");
        var occupantId = await SeedEmployeeAsync("لیلا", "احمدی", department.DepartmentId);
        var service = ApprovedChartComposition.CreateService(_store.Factory());
        var exporter = ApprovedChartComposition.CreateExporter();
        Assert.IsType<ApprovedOrgChartService>(service);
        Assert.IsType<VisioOrgChartExporter>(exporter);

        var draft = await service.OpenDraftAsync(department.DepartmentId);
        var managerId = Guid.NewGuid();
        var vacantId = Guid.NewGuid();
        var saved = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = managerId, Title = "مدیر مالی", SortOrder = 0 },
            new OrgChartSeat { SeatId = vacantId, Title = "کارشناس بودجه", ReportsToSeatId = managerId, SortOrder = 1 }
        });
        var approved = await service.ApproveAsync(saved.Version.VersionId, saved.Version.ConcurrencyToken, "خروجی");
        await new OrgPositionService(_store.Factory()).AssignAsync(managerId, occupantId);
        approved = (await service.GetApprovedAsync(department.DepartmentId))!;

        using var stream = new MemoryStream();
        exporter.Write(new[] { approved }, stream);
        stream.Position = 0;
        using var package = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        var pages = Load(package, "visio/pages/pages.xml");
        Assert.Single(pages.Root!.Elements(Visio + "Page"));
        var pageXml = Load(package, "visio/pages/page1.xml");
        AssertPageMatches(pageXml, approved);
    }

    [Fact]
    public async Task ExportAllApprovedDepartments_WritesOnePageEach()
    {
        var finance = await CreateDepartmentAsync("مالی");
        var sales = await CreateDepartmentAsync("فروش");
        var service = ApprovedChartComposition.CreateService(_store.Factory());
        var exporter = ApprovedChartComposition.CreateExporter();

        var financeApproved = await ApproveSimpleAsync(service, finance.DepartmentId, "مدیر مالی", "کارشناس مالی");
        var salesApproved = await ApproveSimpleAsync(service, sales.DepartmentId, "مدیر فروش", "کارشناس فروش");

        var charts = await ApprovedChartExport.LoadAllApprovedAsync(service);
        Assert.Equal(2, charts.Count);
        Assert.Contains(charts, item => item.Version.DepartmentId == finance.DepartmentId);
        Assert.Contains(charts, item => item.Version.DepartmentId == sales.DepartmentId);

        using var stream = new MemoryStream();
        exporter.Write(charts, stream);
        stream.Position = 0;
        using var package = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        var pages = Load(package, "visio/pages/pages.xml");
        var pageNodes = pages.Root!.Elements(Visio + "Page").ToList();
        Assert.Equal(2, pageNodes.Count);

        for (var i = 0; i < charts.Count; i++)
        {
            var pageXml = Load(package, "visio/pages/page" + (i + 1) + ".xml");
            AssertPageMatches(pageXml, charts[i]);
        }

        Assert.Contains(financeApproved.Seats, seat => seat.Title == "مدیر مالی");
        Assert.Contains(salesApproved.Seats, seat => seat.Title == "مدیر فروش");
    }

    private static async Task<OrgChartDocument> ApproveSimpleAsync(
        IApprovedOrgChartService service,
        short departmentId,
        string rootTitle,
        string childTitle)
    {
        var draft = await service.OpenDraftAsync(departmentId);
        var root = Guid.NewGuid();
        var child = Guid.NewGuid();
        var saved = await service.SaveDraftAsync(draft.Version.VersionId, draft.Version.ConcurrencyToken, new[]
        {
            new OrgChartSeat { SeatId = root, Title = rootTitle, SortOrder = 0 },
            new OrgChartSeat { SeatId = child, Title = childTitle, ReportsToSeatId = root, SortOrder = 1 }
        });
        return await service.ApproveAsync(saved.Version.VersionId, saved.Version.ConcurrencyToken, null);
    }

    private static void AssertPageMatches(XDocument pageXml, OrgChartDocument approved)
    {
        var shapes = pageXml.Descendants(Visio + "Shape")
            .Where(shape => PropertyOrNull(shape, "SeatId") != null)
            .ToList();
        Assert.Equal(approved.Seats.Count, shapes.Count);

        foreach (var seat in approved.Seats)
        {
            var shape = Assert.Single(shapes, item => Property(item, "SeatId") == seat.SeatId.ToString("D"));
            var text = string.Concat(shape.Descendants(Visio + "Text").Select(item => item.Value));
            Assert.Contains(seat.Title, text);
            Assert.Equal(seat.ReportsToSeatId?.ToString("D") ?? "", Property(shape, "ParentSeatId"));
            Assert.Equal(seat.IsVacant ? "1" : "0", Property(shape, "IsVacant"));
            if (seat.IsVacant)
                Assert.Contains(VisioOrgChartExporter.VacantLabel, text);
            else if (!string.IsNullOrWhiteSpace(seat.OccupantName))
                Assert.Contains(seat.OccupantName, text);
        }

        var expectedEdges = approved.Seats.Count(seat => seat.ReportsToSeatId != null);
        var connects = pageXml.Descendants(Visio + "Connect").ToList();
        Assert.Equal(expectedEdges * 2, connects.Count);
    }

    private async Task<Department> CreateDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var department = new Department
        {
            Title = title + "-" + Next(),
            IsActive = true
        };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department;
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short departmentId)
    {
        await using var db = _store.Open();
        var seq = Next();
        var employee = SqlitePersonnelStore.NewEmployee($"440000{seq:D4}", $"visio-{seq}@example.com");
        employee.FirstName = firstName;
        employee.LastName = lastName;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employee.EmployeeId,
            PositionTitle = "کارمند",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            Salary = 0,
            PersonnelCode = "V-" + seq,
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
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

    private static XDocument Load(ZipArchive package, string path)
    {
        var entry = package.GetEntry(path) ?? throw new InvalidOperationException(path);
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static string Property(XElement shape, string name)
        => PropertyOrNull(shape, name) ?? throw new InvalidOperationException(name);

    private static string? PropertyOrNull(XElement shape, string name)
        => shape.Elements(Visio + "Section")
            .Where(section => (string?)section.Attribute("N") == "Property")
            .SelectMany(section => section.Elements(Visio + "Row"))
            .Where(row => (string?)row.Attribute("N") == name)
            .Select(row => (string?)row.Elements(Visio + "Cell").First(cell => (string?)cell.Attribute("N") == "Value").Attribute("V"))
            .FirstOrDefault();

    private int Next() => ++_seq;

    private static void SignIn(string role)
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
        PermissionRuntime.Clear();
    }
}
