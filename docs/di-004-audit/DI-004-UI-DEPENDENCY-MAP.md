# DI-004 — نقشه وابستگی UI

ViewModel جدا وجود ندارد. `MainWindow` و `EmployeeListPage` خودشان `INotifyPropertyChanged` هستند. شمارش: ۴ پنجره، صفحه‌هایی که سرویس یا زمینه می‌سازند، و کنترل‌هایی که `new Service` یا `new PersonnelDbContext` دارند. بقیه کنترل‌ها با جستجوی همین الگوها سرویس داده نمی‌سازند.

`GetPage` در `MainWindow.xaml.cs` خطوط ۴۹–۵۶ صفحه را تا پایان پنجره اصلی کش می‌کند.

| مؤلفه | ساخت | زمینه | locator | کش ناوبری |
| --- | --- | --- | --- | --- |
| `App` | `LoginWindow` و `MainWindow(factory)` `App.xaml.cs` ۵۳ و ۶۱–۶۳ | نه | `Services` ریشه ترکیب است | نه |
| `LoginWindow` | `AuthService(factory)` خط ۱۷ | نه در فیلد | `RequireFactory` خطوط ۲۳–۲۷ `App.Services` | گفتگوی مدال |
| `MainWindow` | صفحات با `new` در lambda | نه | factory را از سازنده دارد، نه از locator داخلی | `_pages` |
| `UsersPage` | شش `AuthService(_dbContextFactory)` | نه | factory از سازنده | بله، کلید `users` خط ۲۰۶ |
| `LeaveWindow` | فیلد `new LeaveService()` خط ۹ | بله، تا خط ۲۲ | نه | از `EmployeeRowControl` خط ۱۰۴ |
| `DashboardPage` | `new DashboardService()` خط ۳۳ | کوتاه داخل using | نه | بله |
| `EmployeeListPage` | خطوط ۱۰۹، ۱۳۶، ۱۴۷ | کوتاه | نه | بله |
| `EmployeeAssessmentCenterPage` | خطوط ۵۹، ۲۰۲، ۳۵۶، ۳۷۶، ۵۶۸ | کوتاه | نه | بله |
| `EmployeOverview` | خطوط ۴۵، ۴۶، ۱۲۳ | کوتاه | نه | نه، از ناوبری فرزند |
| `DepartmentsPage` | خط ۳۷ | کوتاه | نه | بله |
| `DepartmentDetailPage` | خطوط ۵۴، ۲۳۰، ۲۸۷ و زمینه خط ۳۴۰ | کوتاه | نه | نه |
| `AddDepartmentPage` | خطوط ۴۸، ۶۱، ۱۰۰، ۱۶۸ | کوتاه | نه | نه |
| `AddEmployeePage` | خطوط ۷۱، ۲۰۴ و دو زمینه ۸۱ و ۱۹۸ | کوتاه | نه | نه |
| `AssessmentEditorPage` | خط ۹۳ | کوتاه | نه | نه |
| `OrgChartPage` | زمینه خط ۲۴، سرویس خط ۲۵ | کوتاه، using صفحه | نه | بله |
| `EmployeeRowControl` | سه `EmployeeService` ۱۲۹، ۱۵۳، ۱۸۵ | کوتاه | نه | داخل صفحه کش‌شده |
| `BasicInfo` | زمینه خط ۶۹ | کوتاه | `LookupBinder` به کش ایستا | بخش فرم |
| `EducationInfo` و چهار کنترل جغرافیا | `new GeoService()` | کوتاه | برخی `LookupBinder` | بخش فرم |
| `InterviewInfo` | خط ۳۲ | کوتاه | نه | بخش فرم |
| `Supplementary` | خطوط ۷۹ و ۸۷ | کوتاه | نه | بخش فرم |

`UsersPage` و `MainWindow` زمینه طولانی ندارند. `LeaveWindow` تنها پنجره‌ای است که سرویس و در نتیجه زمینه را برای عمر گفتگو نگه می‌دارد.
