# TASK-DI-005.2 — خلاصه تغییر

والد `4a27a3d0bdf3bfeff505a83e88c8572d455cc4e1`. یک commit روی `di-005-2/leavewindow-factory-lifetime`.

| فایل | چرا |
| --- | --- |
| `HR.Core/Services/Data/LeaveService.cs` | سازنده factory و زمینه کوتاه برای هر متد. سازنده قدیمی مانده است |
| `HR/Pages/LeaveWindow.xaml.cs` | factory در سازنده. فیلد سرویس بلندمدت حذف شد |
| `HR/Controls/EmployeeRowControl.xaml.cs` | ویژگی factory و گذر به پنجره مرخصی و ویرایش |
| `HR/Pages/EmployeeListPage.xaml` | Binding با `RelativeSource` |
| `HR/Pages/EmployeeListPage.xaml.cs` | factory از `MainWindow` و گذر به افزودن کارمند |
| `HR/Pages/MainWindow.xaml.cs` | گذر factory به داشبورد، فهرست کارکنان، دپارتمان، و چارت |
| `HR/Pages/DashboardPage.xaml.cs` | گذر به جزئیات دپارتمان |
| `HR/Pages/DepartmentsPage.xaml.cs` | گذر به جزئیات، افزودن، و چارت |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | ست کردن factory روی ردیف کارکنان |
| `HR/Pages/AddDepartmentPage.xaml.cs` | انصراف به فهرست دپارتمان با همان factory |
| `HR/Pages/AddEmployeePage.xaml.cs` | انصراف به فهرست کارکنان با همان factory |
| `HR/Pages/OrgChartPage.xaml.cs` | بازگشت به فهرست دپارتمان با همان factory |
| `HR.Tests/LeaveServiceFactoryLifetimeTests.cs` | L1 تا L6 |
| `docs/di-005-2/` | همین سه گزارش |

`EmployeeRowControl.xaml`، `EmployeeAssessmentCenterPage`، `AppComposition`، `AuthService`، `LookupCache`، و `PersonnelDbContext` عوض نشده‌اند.

مسیر تا پنجره: `App` → `MainWindow` → `EmployeeListPage` یا `DepartmentsPage`/`DashboardPage`/`OrgChartPage`/`AddDepartmentPage`/`AddEmployeePage` → `DepartmentDetailPage` در مسیر دپارتمان → `EmployeeRowControl` → `LeaveWindow`.
