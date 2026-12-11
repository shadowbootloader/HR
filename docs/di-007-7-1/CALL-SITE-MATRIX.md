# محل‌های خواندن ProfileCompletenessReader

والد: `41f4dbe5244dd7d86e447da2e7238007f734ec9c`. کد عوض نشده است.

## ساخت مستقیم

| فایل | کلاس | متد | خط | سازنده | مالک زمینه؟ |
| --- | --- | --- | --- | --- | --- |
| `HR.Core/Services/Data/DashboardService.cs` | `DashboardService` | `GetAsync` | ۹۱ | `new ProfileCompletenessReader(_db)` | نه. `_owns` false می‌ماند |
| `HR/Pages/EmployeeListPage.xaml.cs` | `EmployeeListPage` | `ApplyRosterMetricsAsync` | ۱۴۳ | `new ProfileCompletenessReader()` | بله. `using` تا پایان خواندن |
| `HR.Tests/DashboardTests.cs` | `DashboardFlowTests` | `MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed` | ۲۱۰ | `new ProfileCompletenessReader()` | بله. `Dispose` خط ۲۱۲ |

جستجوی `new ProfileCompletenessReader` در مخزن همین سه خط است.

## غیرمستقیم از داشبورد

`GetAsync` خط ۹۱ را این‌ها صدا می‌زنند. هیچ‌کدام خود خواننده را نمی‌سازند.

| فایل | کلاس | متد | خط |
| --- | --- | --- | --- |
| `HR/Pages/DashboardPage.xaml.cs` | `DashboardPage` | `LoadAsync` | ۳۷–۳۸ `new DashboardService(_dbContextFactory)` سپس `GetAsync` |
| `HR.Tests/DashboardTests.cs` | `DashboardFlowTests` | `DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople` | ۱۳۵ و ۱۷۶ |
| `HR.Tests/DashboardTests.cs` | `DashboardFlowTests` | `MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed` | ۲۰۱ |
| `HR.Tests/AssignmentTests.cs` | `AssignmentTests` | `DeletedEmployee_DropsOutOfAssessmentLists` | ۱۳۷ |
| `HR.Tests/EmployeeDeleteTests.cs` | `EmployeeDeleteTests` | `SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows` | ۲۹، ۱۱۱، ۱۲۷ |
| `HR.Tests/LeaveTests.cs` | `LeaveFlowTests` | `RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister` | ۹۳ |

هفت اجرای `GetAsync` روی همان `_db`: کارکنان خط ۶۳، دپارتمان خط ۷۲، شروع مرخصی خط ۷۶، تلاش آزمون خط ۸۸، `ReadAllAsync` خواننده خط ۹۱ (یک `ToListAsync` در `ProfileCompleteness.cs` خط ۱۵۰)، دپارتمان دوباره خط ۱۰۸، تکلیف معوق خط ۱۱۸.

## غیرمستقیم از فهرست

`ApplyRosterMetricsAsync` خط ۱۴۱ استاتیک است. سه فراخوان:

| فایل | کلاس | متد | خط | factory در همان صفحه؟ |
| --- | --- | --- | --- | --- |
| `HR/Pages/EmployeeListPage.xaml.cs` | `EmployeeListPage` | `LoadEmployeesAsync` | ۱۲۶ | بله. فیلد خط ۲۴، سازنده خط ۷۰ |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | `DepartmentDetailPage` | `LoadStaffAsync` | ۲۹۳ | بله. فیلد خط ۲۲، سازنده خط ۳۱ |
| `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs` | `EmployeeAssessmentCenterPage` | `LoadPeopleAsync` | ۶۴ | نه. سازنده خط ۳۸ بدون آرگومان است |

متد استاتیک factory صفحه را نمی‌بیند. این مرحله امضای آن عوض نمی‌شود.

## صفحه‌ها و factory

factory دارند و خواننده را مستقیم نمی‌سازند: `MainWindow`، `DashboardPage`، `DepartmentsPage`، `DepartmentDetailPage`، `AddDepartmentPage`، `OrgChartPage`، `EmployeeListPage`، `AddEmployeePage`، `UsersPage`، `LeaveWindow`، `EmployeeRowControl`، `BasicInfo`.

factory ندارند: `EmployeeAssessmentCenterPage`، `AssessmentEditorPage` (سازنده خط ۱۲)، `EmployeOverview` (سازنده خط ۱۷)، `AssessmentTestShellPage`. فقط اولی خواننده را از راه متد استاتیک صدا می‌زند.
