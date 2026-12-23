# TASK-BE-003 — گزارش یکپارچه

وضعیت همه بخش‌ها: **Proposed — pending senior-architect approval**.

این فایل همان هفت سند پوشه `docs/be-003/` است و چیزی جز آن‌ها ندارد.


---

# 1) TASK-RESULT

# TASK-BE-003 — نتیجه ارزیابی

وضعیت همه پیشنهادهای این پوشه: **Proposed — pending senior-architect approval**.

هیچ کد اجرایی، طرح پایگاه، یا رابطی عوض نشده است. شاخه `be-003/backend-architecture-di-assessment` از `265fe662d055f16817dcf7264f8d2f8a185252dd` ساخته شده و فقط همین گزارش‌ها را دارد. معماری تأییدشده همان Modular Monolith و Clean Architecture است، نه میکروسرویس.

## وضع فعلی، کوتاه

سه پروژه است: `HR` (WPF، `net10.0-windows`)، `HR.Core` (`net10.0`)، `HR.Tests`. `HR.Core` هم‌زمان موجودیت، `PersonnelDbContext`، قاعده دامنه، و سرویس برنامه‌ای است. بسته `Microsoft.Extensions.DependencyInjection` در هیچ پروژه نیست. `App` در `OnStartup` فقط فونت، ورود، و `MainWindow` را می‌سازد. صفحه‌ها و کنترل‌ها با `new` سرویس و گاهی خود `PersonnelDbContext` را می‌سازند.

بیشتر عملیات UI برای هر کلیک یک context تازه می‌سازد و با `using` رها می‌کند. سه استثنا عمر طولانی دارند: `LoginWindow` یک `AuthService` را تا بسته شدن پنجره نگه می‌دارد، `LeaveWindow` یک `LeaveService` را تا بسته شدن نگه می‌دارد، و `LookupCache` یک context ایستا را برای کل فرآیند نگه می‌دارد و با همان context ردیف Ability و Software می‌سازد.

## چه چیز آماده واحدآزمون است، بدون DI

این‌ها امروز به EF وابسته نیستند و آزمون آفلاین دارند یا می‌توانند داشته باشند: `AssessmentAttemptScorer`، `SelfAssessmentCatalog`، `EmployeeValidator`، `NationalCode`، `LoginPolicy`، `PasswordHasher`، `DashboardAggregator`، `ProfileCompleteness.Score`، `ProfileInsights`، `OrgChartLayout`، `OrgChartMapper`. جابه‌جایی فایل آن‌ها در این مرحله پیشنهاد نمی‌شود.

## اولین کار قابل صدور

`NEXT-TASK.md` همان کار است: `TASK-DI-001`. فقط ریشه ترکیب و `IDbContextFactory<PersonnelDbContext>` در `App` اضافه شود. هیچ صفحه، سازنده، یا رفتاری عوض نشود. خطر کنترل‌شده است چون مسیر `new` امروز سر جایش می‌ماند.

## تصمیم‌هایی که معمار باید بگیرد

1. اولین کار همان `TASK-DI-001` (ریشه ترکیب بدون عوض کردن call site) باشد، یا همان ابتدا `LoginWindow` به container وصل شود. این سند اولی را پیشنهاد می‌کند.
2. طول عمر context در WPF: factory به‌ازای عملیات، نه یک `DbContext` scoped برای کل پنجره. جزئیات در `DI-DESIGN.md`.
3. `LookupCache` ایستا کی از context جدا شود. این کار جزو اولین وظیفه نیست.
4. شکستن `HR.Core` به پروژه‌های Domain / Application / Infrastructure کی شروع شود. پیشنهاد: بعد از اینکه factory و یک صفحه واقعی از آن استفاده کردند، نه قبل از آن.


---

# 2) DEPENDENCY-INVENTORY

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


---

# 3) DI-DESIGN

# طراحی DI

وضعیت: **Proposed — pending senior-architect approval**.

## وضع فعلی

`App` (`HR/App.xaml.cs`) ریشه ترکیب نیست. هر صفحه سرویس را با `new` می‌سازد. سازنده‌های `HR.Core` اگر context نگیرند خودشان `PersonnelDbContext` می‌سازند و در `Dispose` فقط وقتی `_ownsContext` درست باشد آن را می‌بندند. این مالکیت دستی امروز جلوی بستن context قرضی را می‌گیرد، به شرطی که فراخوان `Dispose` را صدا بزند. `LoginWindow` و `LeaveWindow` این کار را در `Closed` می‌کنند. بقیه صفحات بیشتر `using` دارند.

`MainWindow` صفحه را تا پایان پنجره اصلی زنده نگه می‌دارد (`GetPage`). اگر یک `DbContext` داخل آن صفحه فیلد شود، change tracker برای ده‌ها دقیقه روی نخ UI می‌ماند، موجودیت کهنه نشان می‌دهد، و دو رویداد `async void` هم‌زمان روی همان نمونه ایمن نیستند. امروز بیشتر صفحه‌های کش‌شده این اشتباه را نمی‌کنند، چون context را فیلد نمی‌کنند. طراحی جدید نباید این عادت را با یک scoped context سراسری بدتر کند.

`LookupCache` خلاف این عادت است: یک context برای کل فرآیند، و `ResolveAsync` بدون قفل روی همان نمونه درج می‌کند. `GetAsync` فقط ساخت اول را با `SemaphoreSlim` محافظت می‌کند.

## وضع هدف

یک ریشه ترکیب در فرآیند WPF. context هرگز singleton یا scoped کل پنجره نباشد. هر عملیات UI یک context کوتاه از factory بگیرد، کار را تمام کند، و همان را ببندد. سرویس‌های بی‌حالت یا خالص singleton باشند. سرویس EF یا factory context بگیرد یا خودش برای یک عملیات ساخته شود و مالک context نباشد، مگر اینکه factory را داخل همان متد باز و بسته کند.

## محل ریشه ترکیب

پیشنهاد: کلاس تازه `HR/Composition/AppComposition.cs` در پروژه WPF، و نگه‌داشتن `IServiceProvider` روی `App`. `OnStartup` قبل از `ShowLogin` آن را بسازد. `HR.Core` به بسته DI وابسته نشود تا دامنه و سرویس فعلی مجبور به ارجاع میزبان WPF نشوند. ثبت در لایه Presentation است، چون عمر پنجره و dispatcher آنجاست.

گزینه ردشده برای مرحله اول: پروژه جدا `HR.Infrastructure` فقط برای ثبت DI. انتقال زودهنگام فایل‌ها با قید «جابه‌جا نکن» نمی‌خواند و خطر اولین کار را بالا می‌برد.

## ثبت و طول عمر، مخصوص این برنامه

| ثبت | طول عمر پیشنهادی | چرا در این WPF |
| --- | --- | --- |
| `IDbContextFactory<PersonnelDbContext>` | singleton | factory نخ‌امن است. هر `CreateDbContext` نمونه تازه می‌دهد. با پنجره طولانی و کلیک موازی سازگار است. `OnConfiguring` امروز اگر options آمده باشد اتصال را دوباره نمی‌گذارد، پس factory باید همان `PersonnelConnection.Resolve()` و `UseHierarchyId` را در options بگذارد |
| `PersonnelDbContext` به‌صورت scoped یا singleton | پیشنهاد نمی‌شود | scoped در WPF بدون scope به‌ازای عملیات، یا به کل پنجره می‌چسبد یا اصلاً scope ندارد. singleton ردیابی را بین صفحات قاطی می‌کند |
| `EmployeeService` و بقیه سرویس‌های EF | transient، یا بهتر: اصلاً از container به‌صورت آماده ساخته نشوند | اگر transient یک context تزریق‌شده singleton را بگیرند، همان خطای عمر طولانی برمی‌گردد. الگوی امن: متد عملیات `factory.CreateDbContext()` را در `await using` باز کند |
| `FileStorageService` | singleton | مسیر دیسک و حد حجم است، context ندارد. `Load()` امروز هم همین نقش را دارد |
| `AssessmentAttemptScorer` و بقیه کلاس‌های ایستای خالص | ثبت نمی‌شوند | تابع خالص‌اند. پوشاندنشان در DI رفتار را عوض نمی‌کند و سود آزمون ندارد |
| `AuthSession` | فعلاً ایستا بماند | عوض کردنش قرارداد همه `CreatedBy`هاست و خارج از DI اولیه است |

`IServiceScopeFactory` برای وقتی مفید است که چند سرویس باید یک context را در یک عملیات شریک شوند، مثل امروز که `EmployeeService` context خودش را به `AssessmentService` و `DocumentLinkService` می‌دهد. آن اشتراک باید مرز یک ذخیره باشد، نه مرز یک صفحه. scope را در code-behind دور همان کلیک باز کنید و در `finally` ببندید، روی dispatcher همان کلیک. context را به کنترل فرزند کش‌شده ندهید.

## تزریق به Page

WPF صفحه را با `new` در `GetPage` می‌سازد و سازنده XAML معمولاً بی‌آرگومان است. سه گزینه:

1. صفحه بی‌آرگومان بماند و داخل هندلر از `App.Services` یک factory بگیرد. کمترین تغییر XAML. پیشنهاد مرحله دوم به بعد.
2. factory صفحه در `MainWindow.GetPage` سرویس را از container بگیرد و به سازنده صفحه بدهد. XAML دیگر آن صفحه را در markup نسازد. تغییر ناوبری است و باید صفحه‌به‌صفحه باشد.
3. ViewModel تازه و `DataContext`. امروز ViewModel وجود ندارد. ساخت همزمان ViewModel برای همه صفحات بازنویسی UI است و در نقشه اولیه نیست.

پیشنهاد: گزینه ۱ تا وقتی یک صفحه الگو ثابت شود. بعد، اگر همان صفحه پایدار ماند، گزینه ۲ فقط برای همان صفحه.

`async void` در کلیک و `Loaded` امروز هست. ادامه باید `await` را تمام کند و context را قبل از برگشت به dispatcher ببندد. context را داخل `Task.Run` نفرستید. EF و اتصال SQL این کد روی نخ UI بعد از `await` ادامه پیدا می‌کنند، به شرط اینکه context را بین دو کلیک نگه نداریم.

## Dispose

- factory را با بستن برنامه رها کنید (`App.OnExit` اگر provider خودش `IDisposable` است).
- context هر عملیات را همان عملیات ببندد، حتی اگر استثنا بیاید.
- سرویسی که context را قرض گرفته `Dispose` نزند. پرچم `_ownsContext` تا روزی که call siteها به factory منتقل شوند باید بماند، وگرنه context دوبار بسته می‌شود یا زود بسته می‌شود.
- `LookupResolver.Dispose` امروز context ورودی را می‌بندد. این قرارداد با `using` در `AddEmployeePage` جور است. تغییر بی‌خبر آن نشت یا dispose دوباره است.
- `LookupCache` را در DI اولیه به singleton contextدار تبدیل نکنید. جدا کردن context از کش یک کار بعدی است، چون درج Ability روی همان نمونه است.

## کار اجرایی پیشنهادی

`TASK-DI-001` در `NEXT-TASK.md`: ساخت `AppComposition` و factory، بدون عوض کردن هیچ `new` موجود. آزمون: دو `CreateDbContext` پشت سر هم دو نمونه متفاوت‌اند، هر دو بسته می‌شوند، و `OnConfiguring` اتصال را دوباره تنظیم نمی‌کند چون options از قبل هست. آزمون‌های آفلاین فعلی باید همان تعداد قبولی را نگه دارند.

کار بعدی، جدا و بعد از تأیید نتیجه DI-001: فقط `LoginWindow` از factory یک `AuthService` کوتاه‌عمر یا یک context مخصوص پنجره ورود بگیرد و در `Closed` ببندد. بقیه صفحات دست نخورند تا الگوی dispose در یک پنجره گفتگو ثابت شود.


---

# 4) LAYER-BOUNDARY-MAP

# مرز لایه‌ها

وضعیت: **Proposed — pending senior-architect approval**.

هدف انتقال تدریجی مسئولیت است، نه تکه‌تکه کردن `HR.Core` در یک تغییر. هیچ فایلی در این ارزیابی جابه‌جا نمی‌شود.

## Domain

مسئولیت هدف: قاعده بدون EF، بدون WPF، بدون فایل و SQL. ورودی و خروجی شیء ساده.

| امروز کجاست | کلاس | وضع |
| --- | --- | --- |
| `HR.Core/Services/Assessments/AssessmentAttemptScorer.cs` | `AssessmentAttemptScorer` | خالص نسبت به WPF. هنوز نوع موجودیت EF را در امضا دارد |
| `HR.Core/Services/Assessments/SelfAssessmentCatalog.cs` | `SelfAssessmentCatalog` | باند و برچسب و DTO. ذخیره نمی‌کند |
| `HR.Core/Services/Data/EmployeeValidator.cs` | `EmployeeValidator` | قاعده طول و ایمیل |
| `HR.Core/Services/NationalCode.cs` | `NationalCode` | رقم ملی |
| `HR.Core/Services/Auth/LoginPolicy.cs` | `LoginPolicy` | قفل ورود |
| `HR.Core/Services/Auth/PasswordHasher.cs` | `PasswordHasher` | هش |
| `HR.Core/Services/Auth/AppRoles.cs` | `AppRoles` | نقش. `AuthSession` و `AccessGuard` در همین فایل حالت فرآیند هستند و دامنه خالص نیستند |
| `HR.Core/Services/Data/DashboardAggregator.cs` | `DashboardAggregator`، `RosterStatus` | تجمیع روی DTO |
| `HR.Core/Services/Data/ProfileCompleteness.cs` | `ProfileCompleteness` | بخش ایستا `Score`. `ProfileCompletenessReader` زیرساخت است |
| `HR.Core/Services/Data/ProfileInsights.cs` | `ProfileInsights` | بینش پروفایل |
| `HR.Core/Services/Data/ProfileIssues.cs` | `ProfileIssues` | فهرست نقص |
| `HR.Core/Services/Data/OverviewFacts.cs` | `OverviewFacts` | متن واقعیت |
| `HR.Core/Services/Data/EmployeeFormFields.cs` | `EmployeeFormFields` | تبدیل فیلد فرم به مقدار ذخیره |
| `HR.Core/Services/Data/SecurityLevels.cs` | `SecurityLevels` | فهرست ثابت |
| `HR.Core/Services/Org/OrgChartLayout.cs` | `OrgChartLayout` | چیدمان |
| `HR.Core/Services/Org/OrgChartMapper.cs` | `OrgChartMapper` | گره چارت |
| `HR.Core/Data/Entities/AssessmentEntities.cs` | `LevelComparisonBasisRules` | قاعده کنار موجودیت |

موجودیت‌های EF (`Employee`، `Department`، `Assessment` و بقیه در `HR.Core/Data/Entities/`) امروز مدل ذخیره هستند، نه مدل دامنه جدا. تا وقتی نگاشت جدا تأیید نشده، همین کلاس‌ها در Infrastructure می‌مانند و قاعده خالص به آن‌ها فقط به‌صورت داده ورودی نگاه می‌کند.

هدف: همین کلاس‌های خالص سر جایشان بمانند تا آزمون آفلاین نشکند. پروژه `HR.Domain` فقط وقتی فایل واقعاً هیچ `using` به EF ندارد و معمار انتقال را تأیید کرده است.

کار اجرایی جدا: هیچ انتقال فایلی در `TASK-DI-001` نیست. یک کار بعدی می‌تواند فقط `NationalCode` و `EmployeeValidator` و `LoginPolicy` را بدون تغییر رفتار به پوشه `HR.Core/Domain` منتقل کند، آن هم بعد از DI اولیه، چون انتقال پوشه با گیت و usingها شلوغ است و به DI مربوط نیست.

## Application

مسئولیت هدف: مورد کاربرد، تراکنش، ترتیب صدا زدن ذخیره‌ساز و فایل. EF را در امضای عمومی به UI نشان ندهد.

| امروز | کلاس | درهم‌آمیختگی |
| --- | --- | --- |
| `HR.Core/Services/Data/EmployeeService.cs` | `EmployeeService` ، `IEmployeeService` | مورد کاربرد کارمند، ولی امضای عمومی `Employee` موجودیت است و داخلش سند و آزمون را `new` می‌کند |
| `HR.Core/Services/Data/DepartmentService.cs` | `DepartmentService` ، `IDepartmentService` | همین برای دپارتمان |
| `HR.Core/Services/Assessments/AssessmentService.cs` | `AssessmentService` | مورد کاربرد آزمون. رابط `IAssessmentService` وجود ندارد |
| `HR.Core/Services/Data/LeaveService.cs` | `LeaveService` | مرخصی |
| `HR.Core/Services/Auth/AuthService.cs` | `AuthService` | کاربر و ورود |
| `HR.Core/Services/Data/DashboardService.cs` | `DashboardService` | خواندن نمای کلی و صدا زدن reader |
| `HR.Core/Services/Files/InterviewService.cs` | `InterviewService` | مصاحبه و فایل |
| `HR.Core/Services/Data/GeoService.cs` | `GeoService` | خواندن جغرافیا |
| `HR.Core/Services/Assessments/AssessmentModels.cs` | `AssessmentRecord` ، `AttemptSave` | DTO مورد کاربرد، نه موجودیت |

هدف: رابط برای همان سرویس‌هایی که UI لازم دارد، با همان امضای فعلی تا قرارداد نشکند. پنهان کردن `PersonnelDbContext` از امضای عمومی UI مرحله بعد از factory است. عوض کردن `Employee` در امضای `IEmployeeService` یک شکست قرارداد UI است و در نقشه DI نیست.

کار اجرایی جدا، بعد از DI-001: تعریف `IAuthService` برابر متدهای عمومی فعلی `AuthService`، بدون تغییر بدنه. فقط وقتی `LoginWindow` به آن وصل می‌شود.

## Infrastructure

مسئولیت هدف: EF، SQL، فایل، کش فهرست.

| امروز | کلاس |
| --- | --- |
| `HR.Core/Data/PersonnelDbContext.cs` | `PersonnelDbContext` |
| `HR.Core/Data/PersonnelConnection.cs` | `PersonnelConnection` |
| `HR.Core/Data/Entities/*.cs` | موجودیت‌ها و پیکربندی داخل `OnModelCreating` |
| `HR.Core/Services/Data/LookupCache.cs` | `LookupCache` |
| `HR.Core/Services/Data/LookupResolver.cs` | `LookupResolver` |
| `HR.Core/Services/Files/FileStorageService.cs` | `FileStorageService` |
| `HR.Core/Services/Files/DocumentLinkService.cs` | `DocumentLinkService` |
| `HR.Core/Services/Data/ProfileCompleteness.cs` | `ProfileCompletenessReader` |
| `HR/DB/DbScript.sql` و `HR/DB/Alter-AssessmentLevelSemantics.sql` | طرح. این ارزیابی آن‌ها را بازنویسی نمی‌کند |
| `HR/Services/Data/LookupService.cs` | `LookupService` در پروژه WPF، در حالی که داده است |

هدف: `PersonnelDbContext` و اتصال پشت factory بمانند. UI دیگر `using Microsoft.EntityFrameworkCore` نداشته باشد. این حذف using از code-behind یک کار دیرتر است، چون `BasicInfo` و `DepartmentDetailPage` و `OrgChartPage` امروز پرس‌وجو دارند. تا وقتی متد سرویس جایگزین نشده، حذف using آن صفحه را می‌شکند.

کار اجرایی جدا: استخراج `LoadExemptionMapAsync` از `BasicInfo` به یک متد روی سرویس موجود جغرافیا یا فهرست. خارج از DI-001، چون رفتار فرم را لمس می‌کند.

## Presentation

مسئولیت هدف: صفحه، کنترل، ناوبری، اعلان، نگاشت به کنترل. بدون `new PersonnelDbContext` و بدون بسته EF.

| امروز | نقش |
| --- | --- |
| `HR/App.xaml.cs` ، `HR/Pages/*.xaml.cs` ، `HR/Controls/**/*.xaml.cs` | UI و code-behind |
| `HR/Services/NotificationService.cs` | اعلان بصری |
| `HR/Services/LookupBinder.cs` | پر کردن ComboBox از کش |
| `HR/Services/Data/EmployeeMapper.cs` و `HR/Services/Data/Mapping/*` | نگاشت موجودیت به مدل فرم |
| `HR/Services/AssessmentDefinitionMapper.cs` | رکورد آزمون به مدل پوسته |
| `HR/Models/AssessmentScoringEngine.cs` و `AssessmentTestModels.cs` | موتور نمایش آزمون، جدا از اسکورر بک‌اند |
| `HR/Models/EmployeeProfile.cs` و بقیه مدل‌های پوشه `HR/Models` | مدل صفحه |

`EmployeeMapper` در WPF است ولی موجودیت EF را می‌فهمد. تا مرز Application DTO عمومی نشود، mapper باید همین‌جا بماند. انتقال زودهنگام یا UI را به Domain گره می‌زند یا دامنه را به کنترل WPF.

کار اجرایی جدا: هیچ فایل XAML در `TASK-DI-001` نیست. اولین لمس Presentation بعد از تأیید، فقط `App.xaml.cs` برای ساخت provider است، بدون تغییر پنجره و صفحه.


---

# 5) MIGRATION-ROADMAP

# نقشه مهاجرت

وضعیت: **Proposed — pending senior-architect approval**.

اصل: قابلیت موجود حذف یا پنهان نمی‌شود. هر شکاف همین‌جا ثبت می‌شود و کار جدا می‌گیرد. طرح پایگاه و اسکریپت SQL در هیچ مرحله این نقشه نیست. رابط تا مرحله‌ای که صریحاً یک صفحه نام برده شده دست نمی‌خورد.

## مرحله ۰ — همین ارزیابی

خروجی همین پوشه `docs/be-003/`. کد تولید عوض نشده است.

## مرحله ۱ — `TASK-DI-001`

ریشه ترکیب و `IDbContextFactory<PersonnelDbContext>` بدون تعویض call site. جزئیات کامل در `NEXT-TASK.md`. ریسک پایین است چون رفتار مسیر `new` همان است. آزمون آفلاین فعلی باید سبز بماند.

وابستگی: تأیید معمار روی محل `HR/Composition/AppComposition.cs` و روی اینکه `HR.Core` بسته DI نگیرد.

## مرحله ۲ — یک پنجره گفتگو

بعد از سبز شدن مرحله ۱، فقط `LoginWindow` سرویس ورود را از factory بگیرد و در `Closed` ببندد. `UsersPage` هنوز `new AuthService()` دارد تا این پنجره در استفاده واقعی ثابت شود. معیار: ورود، ساخت مدیر اولیه، و قفل همان پیام‌ها را بدهند. آزمون واحد سیاست ورود (`LoginPolicy`) که امروز خالص است نباید عوض شود.

## مرحله ۳ — یک صفحه خواندنی

`DashboardPage` به‌جای `new DashboardService()` از factory یک context کوتاه و یک `DashboardService` مهمان بسازد و با `using` ببندد. صفحه همچنان کش `MainWindow` است، ولی context فیلد صفحه نیست. اگر دو بارگذاری هم‌زمان شد، دو context جدا هستند. `ProfileCompletenessReader` همچنان context همان عملیات را قرض می‌گیرد و آن را نمی‌بندد.

## مرحله ۴ — نوشتن با context مشترک یک عملیات

`EmployeeService.CreateAsync` و `UpdateAsync` امروز context را به `AssessmentService` و `DocumentLinkService` می‌دهند. این اشتراک باید بماند تا وقتی خود ذخیره به یک scope صریح منتقل شود. مرحله ۴ آن `new`های داخلی را به پارامتر سازنده عوض می‌کند، بدون تغییر ترتیب ذخیره، بذر خودارزیابی، یا برچسب سطح. آزمون‌های آفلاین اسکورر و باند چهارسطحی دست نخورند. آزمون SQL این مرحله نیست.

## مرحله ۵ — کش فهرست

`LookupCache` context فرآیند را رها کند: بار اول با context کوتاه بخواند و لیست را در حافظه نگه دارد، و درج Ability و Software را با context تازه همان درج انجام دهد. این تغییر رفتار همزمانی است و مرحله ۱ نیست. تا آن روز کش ایستا قابلیت فعال است و حذف نمی‌شود.

## مرحله ۶ — پرس‌وجوی مانده در code-behind

`BasicInfo.LoadExemptionMapAsync` و بار چارت در `DepartmentDetailPage` و `OrgChartPage` به متد سرویس موجود بروند تا `using Microsoft.EntityFrameworkCore` از آن فایل‌ها حذف شود. متن و داده فرم همان بماند. این کار UI است و جدا از DI-001 تأیید می‌خواهد.

## مرحله ۷ — پوشه یا پروژه دامنه

فقط کلاس‌هایی که در `LAYER-BOUNDARY-MAP.md` خالص علامت خورده‌اند، آن هم بدون تغییر الگوریتم. `AssessmentScoringEngine` در WPF تا کار مالک رابط باقی می‌ماند. دوگانگی موتور نمایش و `AssessmentAttemptScorer` یک شکاف شناخته‌شده است و با DI حل نمی‌شود.

## آنچه این نقشه عمداً ندارد

- میکروسرویس، صف پیام، یا پایگاه جدا.
- یک `DbContext` برای کل `MainWindow`.
- بازنویسی ViewModel برای همه صفحات.
- تغییر `DbScript.sql` یا اجرای `ALTER`.
- عوض کردن امضای `AttemptSave` یا چهار سطح خودارزیابی.
- حذف `LookupService`، موتور پوسته آزمون، یا هر صفحه به‌خاطر ناقص بودن DI.


---

# 6) ARCHITECTURE-RISKS

# ریسک معماری

وضعیت: **Proposed — pending senior-architect approval**.

## تغییر ناخواسته رفتار سرویس

ریسک: ثبت DI که سازنده بی‌آرگومان را حذف کند، مسیر `new EmployeeService()` را می‌شکند و آزمون‌ها و صفحه‌هایی که هنوز منتقل نشده‌اند می‌شکنند. کنترل: `TASK-DI-001` سازنده فعلی را برنمی‌دارد و `_ownsContext` را عوض نمی‌کند.

ریسک: `EmployeeService` اگر context را زود ببندد، `AssessmentService(_db)` داخل همان ذخیره روی context بسته‌شده می‌نویسد. کنترل: تا مرحله ۴، مالک context همان سرویس بیرونی بماند.

## نخ WPF

ریسک: `async void` در کلیک، و ادامه EF بعد از `await` روی dispatcher. اگر یک context بین دو کلیک مشترک شود، استفاده هم‌زمان پیش می‌آید. کنترل: factory به‌ازای عملیات. context را به `Task.Run` ندهید. صفحه کش‌شده در `MainWindow._pages` context نگه ندارد.

`LookupCache.ResolveAsync` امروز بدون قفل روی context ایستا درج می‌کند. دو فرم هم‌زمان می‌توانند همان context را لمس کنند. این ریسک موجود است، نه محصول DI. مرحله ۵ آن را جدا می‌کند. مرحله ۱ آن را «درست» نکند، چون تغییر همزمانی رفتار ثبت Ability است.

## طول عمر اشتباه context

ریسک: `AddDbContext` با عمر singleton، یا یک scope که در `OnStartup` باز شود و تا خروج نبندد. ردیاب کهنه، حافظه، و قاطی شدن ذخیره دو صفحه. کنترل: فقط `IDbContextFactory`. تست DI-001 باید ثابت کند دو `CreateDbContext` یکی نیستند.

ریسک: `LoginWindow` و `LeaveWindow` امروز یک context به‌اندازه پنجره دارند. کپی کردن این الگو به `EmployeeListPage` که کش می‌شود بدتر از وضع فعلی است. کنترل: آن دو پنجره را الگوی صفحات اصلی نگیرید. انتقالشان مرحله ۲ است و هنوز context را فیلد صفحه اصلی نمی‌کند.

## منبع رهاشده

ریسک: `LookupResolver.Dispose` context را می‌بندد و `GeoService` با `ownsContext` false دوباره نمی‌بندد. اگر کسی هر دو را `using` کند، dispose دوباره است. کنترل: در مرحله‌های بعدی همان قرارداد نوشته شود. DI-001 این Dispose را عوض نمی‌کند.

ریسک: `DashboardService` یک `ProfileCompletenessReader` می‌سازد و اگر reader مالک context شود، داشبورد بعد از آن نمی‌تواند ادامه دهد. امروز `_owns` برای context قرضی false است. کنترل: این پرچم را در بازنویسی DI برنگردانید.

`LookupCache` context را تا `ReloadAsync` نگه می‌دارد. بستن آن در DI-001 بدون جایگزین، پر کردن کمبو را می‌شکند. خارج از محدوده است.

## نشت حالت بین صفحه

`AuthSession.Current` سراسری است. دو پنجره اصلی هم‌زمان طراحی نشده. `MainWindow` بعد از خروج دوباره `ShowLogin` می‌کند. اگر provider یک context کاربر را در خودش نگه دارد، کاربر بعدی داده ردیابی‌شده قبلی را می‌بیند. کنترل: context کاربر را در provider ذخیره نکنید. `AuthSession` در DI-001 همان ایستا بماند.

صفحه‌های کش‌شده فیلد لیست خودشان را دارند. این حالت UI است و با بستن context ذخیره یکی نیست. DI نباید به بهانه تازگی context، کش صفحه را خالی کند. آن کار رفتار ناوبری را عوض می‌کند.

## وابستگی UI به EF

`HR.csproj` بسته EF را دارد. `BasicInfo`، `DepartmentDetailPage` و `OrgChartPage` context می‌سازند. حذف بسته از WPF قبل از جایگزینی این سه نقطه، ساخت را می‌شکند. کنترل: مرحله ۶، نه مرحله ۱. تا آن وقت قابلیت فرم معافیت و چارت سر جایش است.

`AssessmentScoringEngine` در WPF سطح را جدا از بک‌اند حساب می‌کند. DI این اختلاف را پنهان نمی‌کند. شکاف شناخته‌شده است و کار مالک رابط می‌ماند. حذف موتور پوسته حذف قابلیت نمایش نتیجه آزمون است و مجاز نیست.

## قرارداد UI و بک‌اند

ریسک: تغییر امضای `IEmployeeService` یا DTO آزمون هنگام «مرتب‌سازی لایه». کنترل: نقشه مهاجرت امضا را عوض نمی‌کند. چهار سطح خودارزیابی و `LabelFor` خارج از محدوده DI هستند.

ریسک: آزمون SQL که `Personnel` را drop می‌کند اگر در کار DI اجرا شود. کنترل: `HR_TEST_SQL` ست نشود و `SqlServerFixture` اجرا نشود. معیار DI-001 فقط آزمون آفلاین به‌علاوه آزمون جدید factory است که به SQL وصل نمی‌شود، یا اگر options ساختگی می‌خواهد از provider حافظه‌ای استفاده نکند مگر اینکه بسته جدید تأیید شود. پیشنهاد DI-001: factory را با options پیکربندی‌شده بسازید و فقط هویت نمونه و `Dispose` را بدون `Open` اتصال تست کنید. `EnsureCreated` و کوئری ممنوع.


---

# 7) NEXT-TASK

# TASK-DI-001 — ریشه ترکیب و factory زمینه، بدون تعویض call site

وضعیت: **Proposed — pending senior-architect approval**. این تعریف آماده صدور است. تا تأیید معمار اجرا نشود.

## هدف

فرآیند WPF یک `IServiceProvider` داشته باشد که `IDbContextFactory<PersonnelDbContext>` بسازد. هیچ صفحه، کنترل، سازنده سرویس، یا آزمون موجودی رفتارش عوض نشود. مسیر `new PersonnelDbContext()` و `new XService()` سر جایش بماند.

## زمینه

`App.OnStartup` در `HR/App.xaml.cs` فقط ورود و پنجره اصلی را باز می‌کند. `PersonnelDbContext.OnConfiguring` اگر options خالی باشد `PersonnelConnection.Resolve()` و `UseHierarchyId` را می‌گذارد. بسته DI در هیچ پروژه‌ای نیست.

## محدوده

- افزودن `Microsoft.Extensions.DependencyInjection` و در صورت نیاز بسته factory متعلق به EF Core، فقط به پروژه `HR`. نسخه را با EF Core 10.0.15 همان راه‌حل هم‌خوان کنید. به `HR.Core` بسته DI اضافه نکنید.
- فایل تازه `HR/Composition/AppComposition.cs` با یک متد ایستا که `ServiceCollection` را می‌سازد و `IDbContextFactory<PersonnelDbContext>` را ثبت می‌کند.
- options کارخانه همان رشته `PersonnelConnection.Resolve()` و `UseHierarchyId` باشد تا با سازنده بی‌آرگومان یکی باشد.
- `App` فیلد provider را قبل از `ShowLogin` پر کند. اگر provider خودش disposable است، در خروج برنامه بسته شود.
- هیچ `AddDbContext` با عمر singleton یا scoped برای خود `PersonnelDbContext` ثبت نشود.

## فایل‌های هدف

- تازه: `HR/Composition/AppComposition.cs`
- ویرایش محدود: `HR/App.xaml.cs` ، `HR/HR.csproj`
- آزمون تازه در `HR.Tests` فقط اگر بدون ارجاع به WPF ممکن است. اگر آزمون باید `AppComposition` را ببیند، یا متد ثبت را به شکلی بگذارید که پروژه آزمون WPF را ارجاع ندهد، یا آزمون را در خود پروژه `HR` نگذارید و منطق ثبت connection را در یک متد کوچک قابل آزمون در `HR.Core` هم کپی نکنید. پیشنهاد: `AppComposition` در WPF بماند و آزمون آفلاین موجود فقط ثابت کند چیزی نشکسته. یک آزمون جدا که factory را با `DbContextOptionsBuilder` بدون باز کردن اتصال می‌سازد، فقط اگر بدون بسته تازه حافظه‌ای و بدون SQL ممکن است. اگر ممکن نیست، معیار پذیرش ساخت و آزمون‌های آفلاین فعلی است و باز کردن اتصال دستی ممنوع است.

## معیار پذیرش

- `dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror` با ۰ هشدار.
- `dotnet test HR.slnx` آفلاین. `HR_TEST_SQL` ست نشود. `SqlServerFixture` اجرا نشود. تعداد ردشده آزمون‌های SQL کمتر نشود و هیچ آزمون قبلاً سبز، قرمز نشود. تعداد دقیق قبولی را با خروجی همان اجرا بنویسید. پایه شناخته‌شده پیش از این کار ۹۴ قبول و ۱۶ ردشده روی نوک `265fe662` است. اگر فقط آزمون جدید بدون SQL اضافه شد، قبولی بیشتر می‌شود و ردشده باید ۱۶ بماند.
- بازرسی کد: هیچ فایل زیر `HR/Pages` و `HR/Controls` و `HR.Core/Services` در diff نباشد.
- دو بار `CreateDbContext` از factory، اگر آزمون بدون اتصال نوشته شد، `ReferenceEquals` نادرست باشد و `Dispose` استثنا ندهد. اگر این آزمون نوشته نشد، در گزارش کار صریحاً بگویید اتصال باز نشده و چرا.

## کنترل ریسک

- سازنده بی‌آرگومان `PersonnelDbContext` و پرچم `_ownsContext` دست نخورند.
- `LookupCache` ، `AuthSession` ، `LoginWindow` ، `LeaveWindow` دست نخورند.
- کوئری، `SaveChanges` ، `EnsureCreated` ، و هر SQL، از جمله روی `Personnel`، ممنوع.
- اگر factory به‌خاطر پیکربندی دوباره options با `OnConfiguring` تداخل داشت، کار را متوقف کنید و به معمار برگردانید. دور زدن `if (!optionsBuilder.IsConfigured)` ممنوع است.
- قابلیت موجودی حذف یا پنهان نشود. اگر صفحه‌ای هنوز `new` می‌کند، این نقص است و برای مرحله ۲ و ۳ می‌ماند، نه بهانه حذف صفحه.

## خارج از محدوده

- تزریق به Page، ViewModel، یا XAML.
- تغییر `EmployeeService` ، `AssessmentService` ، `DashboardService` و بقیه بدنه سرویس‌ها.
- شکستن `HR.Core` به پروژه‌های Domain و Infrastructure.
- `DbScript.sql` ، مهاجرت EF، و اسکریپت ALTER.
- چهار سطح خودارزیابی، `LabelFor` ، و `AssessmentScoringEngine`.
- جایگزین کردن `LookupCache` ایستا.
- Push به شاخه‌ای جز شاخه کار همین وظیفه، PR، و merge. این تعریف خودش اجازه اجرا نیست.

## وابستگی

تأیید همین سند توسط معمار ارشد. بدون آن، `TASK-DI-001` شروع نمی‌شود.

