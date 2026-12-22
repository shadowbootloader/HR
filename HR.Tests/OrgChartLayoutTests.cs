using HR.Services.Org;

namespace HR.Tests;

public class OrgChartLayoutTests
{
    [Fact]
    public void AlwaysOneHeadquarters_AndPeopleSitUnderTheirDepartment()
    {
        var tree = OrgChartLayout.Build(
            new[]
            {
                new OrgDepartmentInput { Id = 2, Title = "مالی", ManagerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), ManagerName = "نگار کریمی" },
                new OrgDepartmentInput { Id = 3, Title = "فناوری", ParentId = 2, ManagerName = "رضا" }
            },
            new[]
            {
                new OrgPersonInput { EmployeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), DepartmentId = 2, Name = "نگار کریمی", Position = "مدیر مالی" },
                new OrgPersonInput { EmployeeId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), DepartmentId = 2, Name = "آیدا", Position = "کارشناس" },
                new OrgPersonInput { EmployeeId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"), DepartmentId = 3, Name = "کیان" },
                new OrgPersonInput { EmployeeId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"), DepartmentId = 2, Name = "حذف", IsDeleted = true }
            });

        Assert.Equal(OrgChartLayout.HeadquartersTitle, tree.Title);
        Assert.Equal("root", tree.Kind);
        var finance = Assert.Single(tree.Children);
        Assert.Equal("مالی", finance.Title);
        Assert.Equal("نگار کریمی", finance.Children[0].Title);
        Assert.Equal("مدیر", finance.Children[0].Subtitle);
        Assert.Equal("آیدا", finance.Children[1].Title);
        Assert.Equal("فناوری", finance.Children[2].Title);
        Assert.Equal("رضا", finance.Children[2].Children[0].Title);
        Assert.Equal("کیان", finance.Children[2].Children[1].Title);
    }

    [Fact]
    public void Focus_ShowsOnlyThatDepartmentTree()
    {
        var tree = OrgChartLayout.Build(
            new[]
            {
                new OrgDepartmentInput { Id = 1, Title = OrgChartLayout.HeadquartersTitle },
                new OrgDepartmentInput { Id = 4, Title = "بازرگانی", ParentId = 1 }
            },
            focusDepartmentId: 4);

        Assert.Equal("بازرگانی", tree.Title);
        Assert.Empty(tree.Children);
    }

    [Fact]
    public void NestedUnits_ShowManagersPositionsVacancyAndUnassignedPeople()
    {
        var managerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var specialistId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var leadSeat = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var vacantSeat = Guid.Parse("22222222-2222-2222-2222-222222222222");

        var tree = OrgChartLayout.Build(
            new[]
            {
                new OrgDepartmentInput { Id = 1, Title = OrgChartLayout.HeadquartersTitle },
                new OrgDepartmentInput { Id = 2, Title = "مالی", ParentId = 1, ManagerId = managerId, ManagerName = "نگار کریمی" },
                new OrgDepartmentInput { Id = 3, Title = "حقوق", ParentId = 2, ManagerName = "رضا" },
                new OrgDepartmentInput { Id = 4, Title = "مالیات", ParentId = 3, ManagerName = "مینا" }
            },
            new[]
            {
                new OrgPersonInput { EmployeeId = managerId, DepartmentId = 2, Name = "نگار کریمی", Position = "مدیر مالی" },
                new OrgPersonInput { EmployeeId = specialistId, DepartmentId = 2, Name = "آیدا", Position = "کارشناس" }
            },
            focusDepartmentId: null,
            positions: new[]
            {
                new OrgPositionInput { Id = leadSeat, DepartmentId = 2, Title = "مدیر مالی", OccupantEmployeeId = managerId, OccupantName = "نگار کریمی" },
                new OrgPositionInput { Id = vacantSeat, DepartmentId = 2, Title = "کارشناس بودجه", ReportsToPositionId = leadSeat }
            },
            viewMode: OrgChartViewMode.Both);

        var finance = Assert.Single(tree.Children, child => child.Title == "مالی");
        Assert.Contains(finance.Children, child => child.Kind == "person" && child.Title == "نگار کریمی");
        var lead = Assert.Single(finance.Children, child => child.PositionId == leadSeat);
        Assert.Equal("position", lead.Kind);
        var vacant = Assert.Single(lead.Children, child => child.PositionId == vacantSeat);
        Assert.Equal("vacant", vacant.Kind);
        Assert.Contains(OrgChartLayout.VacantLabel, vacant.Subtitle);
        Assert.Contains(finance.Children, child => child.EmployeeId == specialistId && child.Subtitle.Contains(OrgChartLayout.UnassignedLabel));
        var payroll = Assert.Single(finance.Children, child => child.Title == "حقوق");
        Assert.Equal("مالیات", Assert.Single(payroll.Children, child => child.Kind == "department").Title);
        Assert.Contains(payroll.Children, child => child.Title == "رضا" && child.Subtitle == "مدیر");
    }
}
