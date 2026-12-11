# فهرست زمینه پایگاه — کل مخزن

والد خوانده‌شده: `19d34c005fe3c76df2b0d0dd775ecd356c87a449`. کد عوض نشده است. آزمون زمان اجرا نشده است.

## ثبت factory

| فایل | کلاس | متد | خط | مالکیت | عمر |
| --- | --- | --- | --- | --- | --- |
| `HR/Composition/AppComposition.cs` | `AppComposition` | `Build` | ۱۵ | singleton `IDbContextFactory` | فرآیند |
| همان | همان | `Build` | ۱۷–۱۹ | ثبت scoped خود `PersonnelDbContext` حذف می‌شود | تا نساخته شود |
| `HR/App.xaml.cs` | `App` | `OnStartup` | ۳۴ | factory به `LookupCache.UseFactory` | قبل از ورود |
| همان | همان | `ShowLogin` | ۶۳–۶۵ | همان factory به `MainWindow` | تا بستن پنجره اصلی |

## ساخت مستقیم `new PersonnelDbContext()` در تولید

| فایل | کلاس | متد | خط | مالکیت | عمر |
| --- | --- | --- | --- | --- | --- |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | `DepartmentDetailPage` | `LoadChartAsync` | ۳۴۱ | صفحه، `await using` | همان بار چارت |
| `HR/Pages/AddEmployeePage.xaml.cs` | `AddEmployeePage` | `LoadEmployeeForEditAsync` | ۸۴ | `LookupResolver`، `using` | همان بار ویرایش |
| همان | همان | `SaveBtn_Click` | ۲۰۱ | `LookupResolver`، `using` | همان ذخیره |
| `HR/Controls/AddEmployees/BasicInfo.xaml.cs` | `BasicInfo` | `LoadExemptionMapAsync` | ۶۹ | کنترل، `await using` | همان بار معافیت |
| `HR.Core/Services/Data/LeaveService.cs` | `LeaveService` | سازنده بی‌آرگومان | ۲۰ | سرویس اگر `db` تهی باشد | تا `Dispose` اگر `_ownsContext` |
| `HR.Core/Services/Data/EmployeeService.cs` | `EmployeeService` | سازنده بی‌آرگومان | ۳۲ | سرویس، `ownsContext: true` | تا `Dispose` خط ۸۸۱ |
| `HR.Core/Services/Data/GeoService.cs` | `GeoService` | سازنده بی‌آرگومان | ۳۲ | سرویس، `ownsContext: true` | تا `Dispose` خط ۱۶۶ |
| `HR.Core/Services/Data/ProfileCompleteness.cs` | `ProfileCompletenessReader` | سازنده | ۱۱۶ | سرویس اگر `db` تهی | تا `Dispose` خط ۱۵۷ اگر `_owns` |
| `HR.Core/Services/Files/InterviewService.cs` | `InterviewService` | سازنده | ۲۸ | سرویس اگر `db` تهی | تا `Dispose` خط ۷۸ اگر `_owns` |
| `HR.Core/Services/Assessments/AssessmentService.cs` | `AssessmentService` | سازنده | ۱۸ | سرویس اگر `db` تهی | تا `Dispose` خط ۵۰۳ |
| `HR.Core/Services/Auth/AuthService.cs` | `AuthService` | سازنده زمینه‌دار | ۱۹ | سرویس اگر `db` تهی | تا `Dispose` خط ۳۱۷ |
| `HR.Core/Services/Data/DashboardService.cs` | `DashboardService` | سازنده | ۱۵ | سرویس اگر `db` تهی | تا `Dispose` خط ۱۱۹ |
| `HR.Core/Services/Data/DepartmentService.cs` | `DepartmentService` | سازنده بی‌آرگومان | ۳۳ | سرویس، `ownsContext: true` | تا `Dispose` خط ۳۶۱ |
| `HR/Services/Data/LookupService.cs` | `LookupService` | سازنده بی‌آرگومان | ۲۴ | سرویس. `Dispose` ندارد | تا جمع شدن شیء، اگر کسی بسازد |

فراخوان `new LookupService` در مخزن پیدا نشد.

## factory در عملیات

| فایل | کلاس | متد | خط | عمر زمینه |
| --- | --- | --- | --- | --- |
| `HR.Core/Services/Auth/AuthService.cs` | `AuthService` | سازنده factory | ۲۸ | در سازنده زمینه نیست |
| همان | همان | `RunAsync` | ۲۵۹–۲۶۲ | یک `await using` برای هر متد |
| `HR/Pages/LoginWindow.xaml.cs` | `LoginWindow` | سازنده | ۱۷ | سرویس factoryدار تا `Closed` خط ۲۰. زمینه فیلد نیست |
| همان | همان | `RequireFactory` | ۲۳–۲۷ | از `App.Services` |
| `HR/Pages/UsersPage.xaml.cs` | `UsersPage` | هر عمل کاربر | ۳۴، ۱۱۵، ۱۳۸، ۱۶۰، ۱۸۲، ۲۰۳ | `using` سرویس factoryدار |
| `HR.Core/Services/Data/LeaveService.cs` | `LeaveService` | سازنده factory | ۲۹ | در سازنده زمینه نیست |
| همان | همان | `UseAsync` | ۱۱۸ و ۱۳۰ | یک زمینه برای هر متد عمومی |
| `HR/Pages/LeaveWindow.xaml.cs` | `LeaveWindow` | بار، ثبت، پایان | ۲۷ و بعد | سرویس تازه در هر عمل |
| `HR.Core/Services/Data/LookupStore.cs` | `EfLookupStore` | `OpenLoadAsync` / `OpenInsertAsync` | ۱۰۶ و ۶۱ | جلسه، `DisposeAsync` خط ۱۳۳ و ۱۶۱ |
| `HR/Pages/OrgChartPage.xaml.cs` | `OrgChartPage` | `ReloadAsync` | ۳۰ | یک `await using` برای ستاد و دو خواندن |

صفحه‌هایی که factory را فقط عبور می‌دهند و خودشان `new Service()` می‌زنند: `MainWindow`، `DashboardPage`، `DepartmentsPage`، `DepartmentDetailPage`، `AddDepartmentPage`، `EmployeeListPage`، `AddEmployeePage`. ردیف: `EmployeeRowControl` ویژگی factory برای مرخصی و ویرایش. حذف و بازگردانی ردیف هنوز `new EmployeeService()` است.

## سرویس داخل سرویس، همان زمینه

| فایل | کلاس | متد | خط | شریک |
| --- | --- | --- | --- | --- |
| `EmployeeService.cs` | `EmployeeService` | `CreateAsync` | ۲۲۰، ۲۲۴–۲۲۸ | `DocumentLinkService` و `AssessmentService(_db)` داخل یک تراکنش |
| همان | همان | `UpdateAsync` | ۳۶۶، ۳۷۰–۳۷۳ | همان الگو |
| همان | همان | `HardDeleteAsync` | ۵۳۵ | `DocumentLinkService` روی `_db` |
| `DashboardService.cs` | `DashboardService` | `GetAsync` | ۸۲ | `ProfileCompletenessReader(_db)` بدون مالکیت |
| `LookupResolver.cs` | `LookupResolver` | سازنده | ۲۴ | `GeoService(db)` بدون مالکیت زمینه. `Dispose` هر دو را می‌بندد اگر resolver مالک باشد |
| `DepartmentService.cs` | `DepartmentService` | ایجاد و ویرایش | ۱۳۱، ۲۳۱ | `DocumentLinkService` روی `_db` |

`DocumentLinkService` و `FileStorageService` زمینه خودشان را نمی‌سازند.

## آزمون‌ها

`new PersonnelDbContext` در `HR.Tests` با options یا fixture است و با `await using` یا مالک آزمون بسته می‌شود. فایل‌ها: `AssignmentTests` ۲۸، ۹۱، ۱۶۲. `AuthFlowTests` ۲۲، ۵۱. `DashboardTests` ۱۳۰، ۲۲۱. `EmployeeDepartmentFlowTests` ۱۶۰. `InterviewTests` ۲۷. `LeaveTests` ۵۴. `LookupSeedTests` ۱۷. `PhotoSelfAssessmentUpdateTests` ۳۳، ۱۳۳، ۱۴۱. این‌ها مسیر تولید نیستند. `SqlServerFixture` در این ممیزی اجرا نشد.
