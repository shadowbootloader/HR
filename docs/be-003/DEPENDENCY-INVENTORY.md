# فهرست وابستگی

وضعیت: **Proposed — pending senior-architect approval**. این فایل فقط مشاهده کد در نوک `265fe662d055f16817dcf7264f8d2f8a185252dd` است.

پروژه‌ها: `HR` به `HR.Core` ارجاع دارد و خودش هم بسته EF Core SQL Server را دارد. `HR.Tests` فقط به `HR.Core` ارجاع دارد. هیچ `ServiceCollection` یا `IServiceProvider` در مخزن نیست.

## ۱) ساخت مستقیم `PersonnelDbContext`

کلاس `HR.Data.PersonnelDbContext`. سازنده بی‌آرگومان `OnConfiguring` را با `PersonnelConnection.Resolve()` و `UseHierarchyId` پر می‌کند، فقط اگر options از قبل تنظیم نشده باشد. سازنده دوم `DbContextOptions<PersonnelDbContext>` است و در آزمون‌های SQL استفاده می‌شود.

### داخل سرویس، وقتی آرگومان context نیاید

| فایل | کلاس | رفتار |
| --- | --- | --- |
| `HR.Core/Services/Assessments/AssessmentService.cs` | `AssessmentService` | `new PersonnelDbContext()` و `_ownsContext = true` |
| `HR.Core/Services/Files/InterviewService.cs` | `InterviewService` | همین الگو |
| `HR.Core/Services/Data/DashboardService.cs` | `DashboardService` | همین الگو |
| `HR.Core/Services/Data/DepartmentService.cs` | `DepartmentService` | سازنده بی‌آرگومان: `this(new PersonnelDbContext(), ownsContext: true)` |
| `HR.Core/Services/Data/EmployeeService.cs` | `EmployeeService` | همین |
| `HR.Core/Services/Data/GeoService.cs` | `GeoService` | همین |
| `HR.Core/Services/Data/LeaveService.cs` | `LeaveService` | آرگومان تهی یعنی context تازه و مالکیت |
| `HR.Core/Services/Data/ProfileCompleteness.cs` | `ProfileCompletenessReader` | همین |
| `HR.Core/Services/Auth/AuthService.cs` | `AuthService` | همین |
| `HR.Core/Services/Data/LookupCache.cs` | `LookupCache.LoadAsync` | `new PersonnelDbContext()` و نگهداری در فیلد نمونه ایستا |
| `HR/Services/Data/LookupService.cs` | `LookupService` | سازنده بی‌آرگومان context تازه می‌سازد. در صفحات WPF فراخوانی `new LookupService` دیده نشد. پر کردن کمبو از `LookupBinder` و `LookupCache` است |

### داخل رابط، context خودش ساخته می‌شود

| فایل | کلاس | محل |
| --- | --- | --- |
| `HR/Pages/AddEmployeePage.xaml.cs` | `AddEmployeePage` | دو بار `LookupResolver.LoadAsync(new PersonnelDbContext())` |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | `DepartmentDetailPage` | `LoadChartAsync`: `await using var db = new PersonnelDbContext()` و پرس‌وجو از طریق `OrgChartPage.LoadDepartmentsAsync` / `LoadPeopleAsync` |
| `HR/Pages/OrgChartPage.xaml.cs` | `OrgChartPage` | `await using var db = new PersonnelDbContext()` سپس `new DepartmentService(db)` |
| `HR/Controls/AddEmployees/BasicInfo.xaml.cs` | `BasicInfo` | `LoadExemptionMapAsync`: `db.ExemptionTypes` و `db.ExemptionReasons` مستقیم |

### آزمون‌ها

این‌ها فقط وقتی اجرا می‌شوند که `HR_TEST_SQL` ست باشد. `SqlServerFixture.InitializeAsync` در غیر این صورت آزمون را رد می‌کند و به `Personnel` وصل نمی‌شود. ساخت context در آزمون‌ها: `AssignmentTests`، `InterviewTests`، `LeaveTests`، `LookupSeedTests`، `PhotoSelfAssessmentUpdateTests`، `AuthFlowTests`، `DashboardTests`، `EmployeeDepartmentFlowTests` (متد کمکی)، و بقیه آزمون‌های جریانی که از همان الگو استفاده می‌کنند (`DepartmentRulesTests`، `DirectManagerTests`، `EmployeeDeleteTests`، `EmployeeFileFlowTests`، `EmployeeFormFieldTests` از context همان fixture). این فهرست تولید نیست و نباید در اولین کار DI عوض شود.

## ۲) ساخت مستقیم سرویس در WPF

هیچ ViewModel جداگانه‌ای نیست. `MainWindow` و `EmployeeListPage` خودشان `INotifyPropertyChanged` هستند. `MainWindow.GetPage` صفحه را برای عمر پنجره در دیکشنری `_pages` نگه می‌دارد. صفحه context را فیلد طولانی نگه نمی‌دارد، جز دو پنجره گفتگو زیر.

| فایل | کلاس | ساخت |
| --- | --- | --- |
| `HR/App.xaml.cs` | `App` | `new LoginWindow()` و `new MainWindow()` |
| `HR/Pages/LoginWindow.xaml.cs` | `LoginWindow` | فیلد `new AuthService()` تا `Closed`، بعد `Dispose` |
| `HR/Pages/LeaveWindow.xaml.cs` | `LeaveWindow` | فیلد `new LeaveService()` تا `Closed`، بعد `Dispose` |
| `HR/Pages/AddEmployeePage.xaml.cs` | `AddEmployeePage` | `new EmployeeService()` در دو مسیر |
| `HR/Pages/AssessmentEditorPage.xaml.cs` | `AssessmentEditorPage` | `new AssessmentService()` |
| `HR/Pages/DashboardPage.xaml.cs` | `DashboardPage` | `new DashboardService()` |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | `DepartmentDetailPage` | `new DepartmentService()` دو بار، `new EmployeeService()` یک بار |
| `HR/Pages/DepartmentsPage.xaml.cs` | `DepartmentsPage` | `new DepartmentService()` |
| `HR/Pages/EmployeOverview.xaml.cs` | `EmployeOverview` | `new EmployeeService()`، دو بار `new AssessmentService()` |
| `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs` | `EmployeeAssessmentCenterPage` | `new EmployeeService()` یک بار، `new AssessmentService()` چهار بار |
| `HR/Pages/EmployeeListPage.xaml.cs` | `EmployeeListPage` | `new EmployeeService()`، `new ProfileCompletenessReader()`، `new AssessmentService()` |
| `HR/Pages/OrgChartPage.xaml.cs` | `OrgChartPage` | `new DepartmentService(db)` روی context محلی |
| `HR/Pages/UsersPage.xaml.cs` | `UsersPage` | `new AuthService()` در شش هندلر، هر کدام با `using` |
| `HR/Pages/AddDepartmentPage.xaml.cs` | `AddDepartmentPage` | `new DepartmentService()` سه بار، `new EmployeeService()` یک بار |
| `HR/Controls/EmployeeRowControl.xaml.cs` | `EmployeeRowControl` | `new EmployeeService()` سه بار |
| `HR/Controls/AddEmployees/EducationInfo.xaml.cs` | `EducationInfo` | `new GeoService()` دو بار |
| `HR/Controls/AddEmployees/InterviewInfo.xaml.cs` | `InterviewInfo` | `new InterviewService()` |
| `HR/Controls/AddEmployees/Supplementary.xaml.cs` | `Supplementary` | `new DepartmentService()` و `new EmployeeService()` |
| `HR/Controls/AddEmployees/TripAbroad.xaml.cs` | `TripAbroad` | `new GeoService()` |
| `HR/Controls/AddEmployees/Citizenship.xaml.cs` | `Citizenship` | `new GeoService()` |
| `HR/Controls/AddEmployees/ForeignCooperation.xaml.cs` | `ForeignCooperation` | `new GeoService()` |
| `HR/Controls/AddEmployees/ForeignRelatives.xaml.cs` | `ForeignRelatives` | `new GeoService()` |
| `HR/Pages/MainWindow.xaml.cs` | `MainWindow` | `NotificationService.Initialize` ایستا، نه سرویس داده |

`LookupBinder` در کنترل‌های فرم (`BasicInfo`، `EducationInfo`، `Skills`، `PhoneInfo`، `BankAccounts`، `Languages`، `TripAbroad`) سرویس نمی‌سازد. `LookupCache.GetAsync()` را صدا می‌زند.

## ۳) سرویس به سرویس

| فراخوان | ساخته‌شده | نکته |
| --- | --- | --- |
| `EmployeeService.CreateAsync` و `UpdateAsync` | `new DocumentLinkService()` و `new AssessmentService(_db)` | context کارمند به آزمون قرض داده می‌شود. `AssessmentService` مالک آن نیست |
| `EmployeeService.HardDeleteAsync` | `new DocumentLinkService().RemoveEmployeeAsync` | همان context |
| `DepartmentService` ایجاد، ویرایش، حذف | `new DocumentLinkService()` | context دپارتمان قرض داده می‌شود |
| `DocumentLinkService` | `FileStorageService.Load()` اگر آرگومان نیاید | فایل، نه EF |
| `DashboardService.GetAsync` | `new ProfileCompletenessReader(_db)` | context داشبورد قرض است و reader آن را Dispose نمی‌کند چون `_owns` نادرست می‌ماند |
| `LookupResolver` | `new GeoService(db)` | `ownsContext` پیش‌فرض false است، پس Geo context را نمی‌بندد. خود `LookupResolver.Dispose` همان context ورودی را می‌بندد |
| `LookupCache.GetAsync` | نمونه ایستا | context تا `ReloadAsync` یا مرگ فرآیند زنده است |
| `FileStorageService.Load` | `new FileStorageService(path)` | سه شاخه محیط، تنظیم، یا پوشه مشترک |

چرخه سرویس A به B و برگشت B به A در کد دیده نشد. وابستگی یک‌طرفه است: کارمند به آزمون و سند، دپارتمان به سند، داشبورد به خواننده کامل‌بودن، حل‌کننده فهرست به جغرافیا و کش.

## ۴) موجودیت، سرویس، context

موجودیت‌ها در `HR.Core/Data/Entities/` هستند و به سرویس ارجاع ندارند. `PersonnelDbContext` به موجودیت‌ها ارجاع دارد و سرویس‌ها به هر دو. رابط WPF هم به موجودیت (`using HR.Data.Entities` در فرم‌ها) و هم به EF (`HR.csproj`) ارجاع دارد. پس Presentation امروز Infrastructure را می‌شناسد.

حالت محیطی، نه وابستگی سازنده:

- `AuthSession` و `AccessGuard` در `HR.Core/Services/Auth/AppRoles.cs`. سرویس‌های آزمون، مرخصی، و سند نام عامل را از اینجا می‌خوانند.
- `PersonnelConnection` رشته اتصال ایستا است.
- `NotificationService` میزبان بصری ایستا است و به داده وصل نیست.

## ۵) مسئولیت درهم

- `EmployeeService` هم خواندن و نوشتن EF است، هم اعتبار و نرمال‌سازی، هم همگام‌سازی فایل، هم ثبت خودارزیابی.
- `AssessmentService` هم بذر، هم نمره از طریق `AssessmentAttemptScorer`، هم ذخیره تلاش، هم نگاشت `ToEntity` / `ToRecord`.
- `LookupCache` هم کش خواندنی است، هم درج Ability و Software روی context طولانی.
- `BasicInfo` و `DepartmentDetailPage` پرس‌وجوی EF را در code-behind دارند، بیرون از سرویس.
- `HR/Models/AssessmentScoringEngine.cs` قواعد نمره را دوباره دارد. بک‌اند `AssessmentAttemptScorer` منبع ذخیره است. این دوگانگی قرارداد UI است، نه چرخه کامپایل.

## پیشنهاد اجرایی جدا

کار `TASK-DI-001` در `NEXT-TASK.md` هیچ‌کدام از این `new`ها را عوض نمی‌کند. فقط وجودشان را مبنای مرحله بعد می‌گذارد.
