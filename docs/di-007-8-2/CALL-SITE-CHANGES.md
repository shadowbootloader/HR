# محل‌های وصل‌شده

| فایل | خط | ساخت |
| --- | --- | --- |
| `AddEmployeePage.xaml.cs` | ۷۶ و ۲۵۷ | `new EmployeeService(_dbContextFactory)` |
| `EmployeeListPage.xaml.cs` | ۱۱۶ | `new EmployeeService(_dbContextFactory)` |
| `DepartmentDetailPage.xaml.cs` | ۲۸۸ | `new EmployeeService(_dbContextFactory)` |
| `AddDepartmentPage.xaml.cs` | ۶۵ | `new EmployeeService(_dbContextFactory)` |
| `EmployeeRowControl.xaml.cs` | ۱۴۳، ۱۶۷، ۱۹۹ | `new EmployeeService(RequireFactory())` |

`RequireFactory` از قبل در `EmployeeRowControl.xaml.cs` خط ۱۲۰ اگر factory نباشد خطا می‌دهد. زنجیره ناوبری عوض نشده است.

عوض نشده‌اند: `EmployeOverview.xaml.cs` خط ۴۵، `EmployeeAssessmentCenterPage.xaml.cs` خط ۵۹، `Supplementary.xaml.cs` خط ۸۷. هر سه `new EmployeeService()` بی‌آرگومان‌اند.
