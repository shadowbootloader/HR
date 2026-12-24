using HR.Services.Assessments;
using HR.Services.Data;
using HR.Services.Org;

namespace HR.Tests;

public class DisplayedPageComparisonTests
{
    [Fact]
    public void Departments_ChangeWhenAnyShownValueOrAddPermissionChanges()
    {
        var baseline = Department("مالی", "علی رضایی", 4, "فعال", "logo.png", canAdd: true);
        Assert.Equal(baseline, Department("مالی", "علی رضایی", 4, "فعال", "logo.png", canAdd: true));
        Assert.NotEqual(baseline, Department("فروش", "علی رضایی", 4, "فعال", "logo.png", canAdd: true));
        Assert.NotEqual(baseline, Department("مالی", "مریم احمدی", 4, "فعال", "logo.png", canAdd: true));
        Assert.NotEqual(baseline, Department("مالی", "علی رضایی", 5, "فعال", "logo.png", canAdd: true));
        Assert.NotEqual(baseline, Department("مالی", "علی رضایی", 4, "غیرفعال", "logo.png", canAdd: true));
        Assert.NotEqual(baseline, Department("مالی", "علی رضایی", 4, "فعال", "other.png", canAdd: true));
        Assert.NotEqual(baseline, Department("مالی", "علی رضایی", 4, "فعال", "logo.png", canAdd: false));
        Assert.NotEqual(
            Department("مالی:فروش", "علی", 4, "فعال", "logo.png", canAdd: true),
            Department("مالی", "فروش:علی", 4, "فعال", "logo.png", canAdd: true));
    }

    [Fact]
    public void OrgChart_ChangeWhenNamePhotoPositionManagerVacancyOrViewChanges()
    {
        var baseline = Chart();
        Assert.Equal(baseline, Chart());
        Assert.NotEqual(baseline, Chart(departmentTitle: "فروش"));
        Assert.NotEqual(baseline, Chart(manager: "مریم احمدی"));
        Assert.NotEqual(baseline, Chart(logo: "other.png"));
        Assert.NotEqual(baseline, Chart(personName: "سارا"));
        Assert.NotEqual(baseline, Chart(personPhoto: "b.png"));
        Assert.NotEqual(baseline, Chart(position: "کارشناس"));
        Assert.NotEqual(baseline, Chart(vacant: true));
        Assert.NotEqual(baseline, Chart(viewMode: "People"));
        Assert.NotEqual(baseline, Chart(vacantOnly: true));
        Assert.NotEqual(baseline, Chart(vacancyKey: "1 خالی"));
    }

    [Fact]
    public void Career_ChangeWhenCardPlanAppealOrActionPermissionChanges()
    {
        var baseline = Career();
        Assert.Equal(baseline, Career());
        Assert.NotEqual(baseline, Career(employeeName: "سارا"));
        Assert.NotEqual(baseline, Career(department: "فروش"));
        Assert.NotEqual(baseline, Career(performance: "۸۰"));
        Assert.NotEqual(baseline, Career(boxCount: 2));
        Assert.NotEqual(baseline, Career(canViewTalent: false));
        Assert.NotEqual(baseline, Career(idpStatus: "فعال"));
        Assert.NotEqual(baseline, Career(targetRole: "مدیر"));
        Assert.NotEqual(baseline, Career(canManage: false));
        Assert.NotEqual(baseline, Career(appealStatus: "پذیرفته"));
        Assert.NotEqual(baseline, Career(appealReason: "نمره"));
        Assert.NotEqual(baseline, Career(attemptLabel: "آزمون تازه"));
        Assert.NotEqual(baseline, Career(attemptWindow: "آخرین روز ثبت اعتراض: ۱۴۰۵/۰۱/۱۵"));
    }

    private static string Department(string name, string manager, int members, string status, string logo, bool canAdd)
        => DisplayedPageComparison.DepartmentsKey(
        [
            new DepartmentCardValues(1, name, manager, members, 0, 0, 0, 0, status, logo, "Cash", "Blue", "#1E3A5F", "#93C5FD")
        ], canAdd);

    private static string Chart(
        string departmentTitle = "مالی",
        string manager = "علی رضایی",
        string logo = "logo.png",
        string personName = "علی رضایی",
        string personPhoto = "a.png",
        string position = "مدیر",
        bool vacant = false,
        string viewMode = "Both",
        bool vacantOnly = false,
        string vacancyKey = "۰ خالی")
    {
        Guid? occupant = vacant ? null : Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var snapshot = new OrgChartSnapshot
        {
            Departments =
            [
                new OrgDepartmentInput { Id = 1, Title = departmentTitle, ManagerName = manager, LogoPath = logo }
            ],
            People =
            [
                new OrgPersonInput
                {
                    EmployeeId = occupant ?? Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                    DepartmentId = 1,
                    Name = personName,
                    Position = position,
                    PhotoPath = personPhoto
                }
            ],
            Positions =
            [
                new OrgPositionInput
                {
                    Id = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
                    DepartmentId = 1,
                    Title = position,
                    OccupantEmployeeId = occupant,
                    OccupantName = occupant == null ? null : personName,
                    OccupantPhotoPath = occupant == null ? null : personPhoto
                }
            ]
        };
        return DisplayedPageComparison.OrgChartKey(snapshot, viewMode, vacantOnly, vacancyKey);
    }

    private static string Career(
        string employeeName = "علی رضایی",
        string department = "مالی",
        string performance = "۷۰",
        int boxCount = 1,
        bool canViewTalent = true,
        string idpStatus = "پیش‌نویس",
        string targetRole = "کارشناس",
        bool canManage = true,
        string appealStatus = "ثبت‌شده",
        string appealReason = "اعتراض",
        string attemptLabel = "ارزیابی قبلی",
        string attemptWindow = "")
    {
        var card = new NineBoxEmployeeCard
        {
            EmployeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
            EmployeeName = employeeName,
            DepartmentLabel = department,
            BoxNumber = 5,
            PerformanceLabel = performance,
            PotentialLabel = "متوسط"
        };
        var nineBox = new NineBoxGridSnapshot
        {
            CanViewTalent = canViewTalent,
            CanManage = canManage,
            Boxes =
            [
                new NineBoxCellSnapshot
                {
                    BoxNumber = 5,
                    Count = boxCount,
                    Employees = [card]
                }
            ]
        };
        var idps = new IdpListSnapshot
        {
            CanManage = canManage,
            Plans =
            [
                new IdpListRow
                {
                    Id = 1,
                    EmployeeName = employeeName,
                    StatusLabel = idpStatus,
                    TargetRoleTitle = targetRole,
                    CanManage = canManage
                }
            ]
        };
        var appeals = new AppealsCalibrationSnapshot
        {
            CanManage = canManage,
            Appeals =
            [
                new AppealListRow
                {
                    Id = 2,
                    EmployeeName = employeeName,
                    StatusLabel = appealStatus,
                    ReasonPreview = appealReason,
                    CanManage = canManage
                }
            ],
            Attempts =
            [
                new CareerAttemptOption
                {
                    AttemptId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"),
                    EmployeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                    Label = attemptLabel,
                    AppealWindowLabel = attemptWindow
                }
            ]
        };
        return DisplayedPageComparison.CareerKey("ninebox", "همه", "همه", nineBox, idps, appeals);
    }
}
