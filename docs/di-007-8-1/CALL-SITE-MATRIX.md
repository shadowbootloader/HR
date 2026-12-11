# محل ساخت EmployeeService

همه فراخوان‌های تولید `new EmployeeService()` بی‌آرگومان‌اند. زمینه را خود سرویس می‌سازد و `using` آن را می‌بندد.

| محل | خط | کار | factory روی همان مسیر |
| --- | --- | --- | --- |
| `AddEmployeePage.LoadEmployeeForEditAsync` | ۷۶ | `GetByIdAsync` | صفحه `_dbContextFactory` خط ۳۴ دارد و به سرویس نمی‌دهد |
| `AddEmployeePage` ذخیره | ۲۵۷ | `Exists*` و `CreateAsync` یا `UpdateAsync` | همان |
| `EmployeeListPage.LoadEmployeesAsync` | ۱۱۶ | `GetAllAsync` | صفحه factory دارد |
| `DepartmentDetailPage.LoadStaffAsync` | ۲۸۸ | `GetAllAsync` | صفحه factory دارد |
| `AddDepartmentPage` بار | ۶۵ | `GetAllAsync` | صفحه factory دارد |
| `EmployeeRowControl` حذف نرم | ۱۴۳ | `SoftDeleteAsync` | کنترل ویژگی factory دارد |
| `EmployeeRowControl` بازگردانی | ۱۶۷ | `RestoreAsync` | همان |
| `EmployeeRowControl` حذف سخت | ۱۹۹ | `HardDeleteAsync` | همان |
| `EmployeOverview` | ۴۵ | `GetByIdAsync` | این صفحه factory ندارد |
| `EmployeeAssessmentCenterPage.LoadPeopleAsync` | ۵۹ | `GetAllAsync` | این صفحه factory ندارد |
| `Supplementary` | ۸۷ | `ListDirectManagerOptionsAsync` | کنترل factory ندارد. صفحه والد دارد و به این کنترل نداده است |

آزمون‌ها `new EmployeeService(db)` می‌زنند و زمینه را شریک می‌کنند. `ownsContext` پیش‌فرض false می‌ماند. نمونه: `DashboardTests` خط ۲۲۶، `EmployeeDepartmentFlowTests` خط ۷۱، `PhotoSelfAssessmentUpdateTests` خط ۱۳۷. تغییر یا حذف سازنده زمینه‌دار این آزمون‌ها را می‌شکند.

اگر فقط سازنده بی‌آرگومان عوض شود، هر سطر جدول تولید بالا باید factory را همان‌جا داشته باشد. `EmployeOverview` و `EmployeeAssessmentCenterPage` امروز factory ندارند. `Supplementary` هم ندارد.
