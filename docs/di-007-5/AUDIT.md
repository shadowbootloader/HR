# TASK-DI-007.5 — ممیزی سرویس‌های خواندنی

خواندن ایستا از `d3cc251712199ce06bb7fb643574623cdd0189e8`. کد عوض نشده است. برنامه اجرا نشد. SQL اجرا نشد. `HR_TEST_SQL` تنظیم نبود.

فهرست DI-007.1 روی والد `19d34c0` ده سازنده بی‌آرگومان با `new PersonnelDbContext()` داشت. روی این والد همان ده مورد هست. چهار ساخت مستقیم UI که DI-007.1 شمرد (`DepartmentDetailPage` چارت، دو سایت `AddEmployeePage`، `BasicInfo`) روی این والد دیگر `new PersonnelDbContext()` نیستند. آن‌ها موضوع این ممیزی نیستند.

هیچ تصمیم معماری جدیدی گرفته نشده است. هر جا راه دو شاخه دارد برچسب `PENDING ARCHITECT APPROVAL` خورده است.

## فهرست دوباره بررسی‌شده

| کلاس | فایل | ساخت زمینه | رده |
| --- | --- | --- | --- |
| `GeoService` | `HR.Core/Services/Data/GeoService.cs` | ۳۲ | خواندنی |
| `ProfileCompletenessReader` | `HR.Core/Services/Data/ProfileCompleteness.cs` | ۱۱۶ | خواندنی |
| `DashboardService` | `HR.Core/Services/Data/DashboardService.cs` | ۱۵ | خواندنی |
| `LookupService` | `HR/Services/Data/LookupService.cs` | ۲۴ | خواندنی |
| `EmployeeService` | `HR.Core/Services/Data/EmployeeService.cs` | ۳۲ | نوشتنی؛ خارج از محدوده تراکنش |
| `DepartmentService` | `HR.Core/Services/Data/DepartmentService.cs` | ۳۳ | نوشتنی |
| `AssessmentService` | `HR.Core/Services/Assessments/AssessmentService.cs` | ۱۸ | نوشتنی |
| `InterviewService` | `HR.Core/Services/Files/InterviewService.cs` | ۲۸ | نوشتنی |
| `LeaveService` | `HR.Core/Services/Data/LeaveService.cs` | ۲۰ | نوشتنی؛ سازنده factory از قبل هست |
| `AuthService` | `HR.Core/Services/Auth/AuthService.cs` | ۱۹ | نوشتنی؛ سازنده factory از قبل هست |

کلاس ایستای `ProfileCompleteness` زمینه نمی‌سازد. `DocumentLinkService` و `FileStorageService` و `LookupResolver` سازنده بی‌آرگومان با `new PersonnelDbContext()` ندارند. `LookupResolver` زمینه را از بیرون می‌گیرد و در خط ۲۴ `new GeoService(db)` می‌سازد.

جستجوی `new PersonnelDbContext()` در کد تولید همین ده خط سرویس است. آزمون‌ها options یا fixture می‌دهند و مسیر تولید نیستند.

## GeoService — خواندنی

ساخت: `GeoService()` خط ۳۲ به `GeoService(new PersonnelDbContext(), ownsContext: true)` می‌رود. سازنده خط ۲۶ زمینه را در فیلد `_db` نگه می‌دارد. `ownsContext` پیش‌فرض `false` است، پس `new GeoService(db)` در `LookupResolver` خط ۲۴ مالک زمینه نیست.

`Dispose` خط ۱۶۴–۱۶۸ فقط وقتی `_ownsContext` باشد `_db.Dispose()` را صدا می‌زند. مسیر موفق و خطا هر دو به `using` فراخوان وابسته‌اند. خود متدها `try/finally` برای بستن ندارند.

| متد | خط | اجرای کوئری روی همان `_db` |
| --- | --- | --- |
| `GetCountriesAsync` | ۳۶–۴۰ | ۱ `ToListAsync` |
| `GetProvincesAsync` | ۴۲–۵۹ | ۱ `ToListAsync`. اگر خالی بود: ۱ `FirstOrDefaultAsync` خط ۵۲ و بعد `GetChildrenAsync` |
| `GetCitiesAsync` | ۶۱–۷۰ | ۱ `FirstOrDefaultAsync`. اگر استان بود: `GetChildrenAsync` |
| `GetChildrenAsync` | ۷۲–۹۷ | تلاش خط ۷۶–۷۸ یک `ToListAsync`. اگر پرتاب شد، خط ۸۶–۸۸ یک `ToListAsync` دیگر روی همان زمینه |
| `FindCountryAsync` | ۹۹–۱۰۶ | ۱ |
| `FindCountryNodeAsync` | ۱۰۹–۱۱۳ | همان یک کوئری `FindCountryAsync` |
| `ResolveLocationNodeAsync` | ۱۱۶–۱۳۶ | `GetProvincesAsync` و در صورت شهر `GetCitiesAsync`، پشت سر هم روی همان فیلد |
| `FindLocationNodeByNameAsync` | ۱۳۸–۱۴۸ | ۱ |
| `FindLocationNameByNodeAsync` | ۱۵۰–۱۵۵ | ۱ |
| `FindCountryNameByIdAsync` | ۱۵۷–۱۶۲ | ۱ |

همه `AsNoTracking` هستند. `SaveChanges` و تراکنش نیست. کامنت خط ۱۲–۱۴ می‌گوید ردیف جدید ساخته نمی‌شود.

بدترین حالت `GetProvincesAsync` وقتی سطح استان خالی است و `GetAncestor` پرتاب می‌شود: چهار اجرا (فهرست استان، کشور، تلاش فرزند، کوئری جایگزین). `ResolveLocationNodeAsync` این زنجیره را با `GetCitiesAsync` جمع می‌کند. نتیجه در حافظه فیلتر می‌شود. ردیابی بین کوئری‌ها نیست، ولی هویت زمینه در `catch` خط ۸۰ مهم است: کوئری جایگزین روی همان `_db` است. زمینه تازه در `catch` رفتار امروز را عوض می‌کند. `PENDING ARCHITECT APPROVAL`.

امکان factory: سازنده قرضی `GeoService(PersonnelDbContext, bool)` باید بماند. یک زمینه برای هر متد عمومی، و استفاده دوباره همان زمینه در `GetChildrenAsync`، شکل امروز را نگه می‌دارد. زمینه جدا برای هر کوئری داخلی تصویب نشده است.

فراخوان‌ها:

| محل | خط | factory در همان نوع؟ |
| --- | --- | --- |
| `EducationInfo.FillProvincesAsync` | ۶۱ | نه. `using var geo = new GeoService()` |
| `EducationInfo.FillCitiesAsync` | ۹۱ | نه. سرویس تازه برای شهر |
| `TripAbroad_Loaded` | ۳۰ | نه. `GetCountriesAsync` |
| `Citizenship_Loaded` | ۳۰ | نه |
| `ForeignCooperation_Loaded` | ۳۰ | نه |
| `ForeignRelatives_Loaded` | ۳۰ | نه |
| `LookupResolver` سازنده | ۲۴ | زمینه resolver را قرض می‌گیرد |

`AddEmployeePage` فیلد `_dbContextFactory` دارد (خط ۳۴) و فقط به `PersonalBasicInfo` می‌دهد (خط ۴۳). پنج کنترل بالا factory ندارند. `EducationInfo` برای استان و شهر دو نمونه جدا می‌سازد؛ هر کدام `using` است و در `catch` خالی هم بسته می‌شود چون `using` قبل از خروج از بلوک اجرا می‌شود.

`LookupResolver.Dispose` خط ۹۶–۱۰۲ اول `_geo.Dispose()` و بعد `_db.Dispose()` است. چون geo مالک نیست، بستن دوباره پیش نمی‌آید. اگر geo مالک همان زمینه شود، بستن دوباره می‌شود. `PENDING ARCHITECT APPROVAL`.

## ProfileCompletenessReader — خواندنی

سازنده خط ۱۱۲–۱۲۳: اگر `db` تهی باشد خط ۱۱۶ `new PersonnelDbContext()` و `_owns = true`. وگرنه فیلد همان نمونه است و `_owns` false می‌ماند.

تنها متد: `ReadAllAsync` خط ۱۲۵–۱۵۳. یک `ToListAsync` روی `Employees` با پروجکشن سیگنال‌ها. `AsNoTracking`. نوشتن نیست. `Dispose` خط ۱۵۵–۱۵۸ فقط اگر `_owns`.

`DashboardService.GetAsync` خط ۸۲:

```text
new ProfileCompletenessReader(_db).ReadAllAsync()
```

این جا `using` نیست. مالکیت false است، پس `Dispose` خواننده زمینه مشترک را نمی‌بندد. اگر `ReadAllAsync` پرتاب شود، `using` داشبورد همان زمینه را می‌بندد.

آزمون `DashboardTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed` خط ۲۱۰–۲۱۹: `new ProfileCompletenessReader()`، یک `ReadAllAsync`، `Dispose`، و `ReadAllAsync` دوم باید `ObjectDisposedException` بدهد. این قرارداد عمر فیلد است. زمینه per-call که داخل متد بسته شود این انتظار را عوض می‌کند. `PENDING ARCHITECT APPROVAL`.

فراخوان UI: `EmployeeListPage.ApplyRosterMetricsAsync` خط ۱۴۳–۱۴۵، `using` و سازنده بی‌آرگومان. متد استاتیک است. صدا از `EmployeeListPage` خط ۱۲۶، `DepartmentDetailPage` خط ۲۹۳، و `EmployeeAssessmentCenterPage` خط ۶۴. دو صفحه اول factory دارند. `EmployeeAssessmentCenterPage` فیلد factory ندارد. پس این متد استاتیک امروز نمی‌تواند factory یکی از صفحه‌ها را فرض کند.

امکان factory: سازنده قرضی باید بماند تا داشبورد همان زمینه هفت کوئری را نگه دارد. `PENDING ARCHITECT APPROVAL` برای اینکه متد استاتیک امضا عوض کند یا نه.

## DashboardService — خواندنی

سازنده خط ۱۱–۲۲: `db == null` یعنی خط ۱۵ `new PersonnelDbContext()` و `_ownsContext = true`. وگرنه زمینه قرضی و مالکیت false.

`GetAsync` خط ۲۴–۱۱۵ هفت اجرا روی همان `_db`، بدون تراکنش و بدون `SaveChanges`:

| # | خط | مجموعه |
| --- | --- | --- |
| ۱ | ۲۷–۵۴ | `Employees` پروجکشن افراد |
| ۲ | ۵۶–۶۳ | `Departments` |
| ۳ | ۶۴–۶۷ | `LeaveRecords` شروع‌های باز |
| ۴ | ۶۸–۷۹ | `AssessmentAttempts` |
| ۵ | ۸۲ و ۱۲۷–۱۵۰ | `ProfileCompletenessReader` روی همان `_db` |
| ۶ | ۸۷–۹۹ | `Departments` دوباره |
| ۷ | ۱۰۰–۱۰۹ | `AssessmentAssignments` معوق |

همه `AsNoTracking` هستند. بین کوئری‌ها تراکنش نیست، پس پنجره ناسازگاری بین اجراها امروز هم هست. با این حال یک فیلد واحد است و آزمون قرضی خط ۲۲۵–۲۳۲ بعد از `Dispose` سرویس قرضی هنوز `GetAsync` را روی همان `shared` موفق می‌خواهد. `Dispose` خط ۱۱۷–۱۲۰ زمینه قرضی را نمی‌بندد.

همان آزمون خط ۲۰۰–۲۰۸: سازنده بی‌آرگومان، `GetAsync`، `Dispose`، و فراخوانی دوم باید `ObjectDisposedException` بدهد. یعنی عمر زمینه مالک تا `Dispose` سرویس است، نه تا پایان یک متد اگر کسی سرویس را نگه دارد. `DashboardPage` امروز سرویس را در `using` دور یک `GetAsync` می‌سازد (خط ۳۷–۳۸)، ولی قرارداد کلاس گسترده‌تر از آن یک فراخوان است.

`DashboardPage` خط ۲۲ factory را دارد و خط ۳۷ آن را به سرویس نمی‌دهد.

جدا کردن هفت اجرا روی هفت زمینه، هویت زمینه‌ای را که آزمون و خط ۸۲ فرض می‌کنند عوض می‌کند. `PENDING ARCHITECT APPROVAL`. یک زمینه برای کل `GetAsync` وقتی سرویس خودش زمینه می‌سازد، به رفتار امروز نزدیک‌تر است، به شرطی که سازنده بی‌آرگومان و سازنده قرضی و معنای `Dispose` دست نخورد.

## LookupService — خواندنی

سازنده خط ۲۴: `this(new PersonnelDbContext())`. سازنده خط ۱۹ زمینه را در `_db` می‌گذارد. کلاس `IDisposable` نیست. نه مسیر موفق و نه خطا زمینه را نمی‌بندد.

۳۲ متد خط ۳۰–۱۲۴ هر کدام یک `ToListAsync` با `AsNoTracking` و `OrderBy` هستند (جنسیت تا واحد مقدار). `GetGeosByLevelAsync` خط ۱۲۸–۱۲۹ یک کوئری. `SearchGeoAsync` خط ۱۳۱–۱۴۰ یک کوئری با `Take(50)`. `GetCachedAsync` خط ۱۴۵–۱۴۸ استاتیک است و `LookupCache` را می‌خواند، نه `_db`.

`SaveChanges` نیست. جستجوی `new LookupService` در مخزن فراخوان تولید یا آزمون ندارد. تا وقتی فراخوانی نیست، نشت سازنده بی‌آرگومان بالقوه است.

factory ممکن است، ولی بدون فراخوان و بدون `Dispose` تغییر این کلاس رفتار قابل مشاهده‌ای را درست نمی‌کند و اگر کسی بعداً سازنده بی‌آرگومان را صدا بزند قرارداد نشت را عوض می‌کند. برای حالا دست نزنید.

## سرویس‌های نوشتنی — فقط رده و دلیل کنار گذاشتن

جزئیات پیاده‌سازی این‌ها در این وظیفه نیست.

### EmployeeService

خط ۳۲: `this(new PersonnelDbContext(), ownsContext: true)`. فیلد تا `Dispose` خط ۸۷۹–۸۸۱ اگر مالک باشد. `CreateAsync` خط ۲۲۴ `BeginTransactionAsync` و خط ۲۲۸ `new AssessmentService(_db)`. `UpdateAsync` خط ۳۷۰ همان شکل و خط ۳۷۳ خودارزیابی روی همان زمینه. خارج از محدوده این ممیزی. factory این کلاس مرز تراکنش را عوض می‌کند.

### DepartmentService

خط ۳۳ سازنده بی‌آرگومان، مالک. `Dispose` خط ۳۵۹–۳۶۱. نوشتن: `EnsureHeadquartersAsync` خط ۴۷–۴۸، `CreateAsync`، `UpdateAsync` خط ۲۳۱–۲۳۲ با `DocumentLinkService` روی `_db`، `DeleteAsync` خط ۲۹۲–۲۹۴. خواندن‌ها یک کوئری‌اند: `GetAllAsync` ۵۲–۶۵، `GetByIdAsync` ۶۸–۷۸، `GetTreeAsync` ۸۱–۸۳، `ExistsTitleAsync` ۹۲–۹۸، `ListMembersAsync` ۲۴۲–۲۵۵، `CountMembersAsync` ۲۵۸–۲۶۴، `IsDescendantAsync` ۳۳۵–۳۳۹. کلاس خواندنی نیست.

`OrgChartPage.ReloadAsync` خط ۳۰–۳۱ زمینه factory صفحه را به `new DepartmentService(db)` می‌دهد و `EnsureHeadquartersAsync` را روی همان زمینه چارت اجرا می‌کند. زمینه جدا برای ستاد، ردیف ساخته‌شده را از کوئری بعدی همان `db` جدا می‌کند. `PENDING ARCHITECT APPROVAL` اگر بعدها این کلاس باز شود. در این موج دست نمی‌خورد.

صفحه‌هایی که factory دارند و هنوز `new DepartmentService()` می‌زنند: `DepartmentsPage` ۴۲، `DepartmentDetailPage` ۵۵ و ۲۳۱، `AddDepartmentPage` ۵۲ و ۱۰۴ و ۱۷۲، `Supplementary` ۷۹.

### AssessmentService

خط ۱۸ سازنده بی‌آرگومان، فیلد، `Dispose` خط ۵۰۱–۵۰۳ اگر مالک. نوشتن و تراکنش: `SaveAttemptAsync` خط ۲۶۵–۲۷۶ اگر `CurrentTransaction` تهی باشد تراکنش خودش را باز می‌کند وگرنه به تراکنش بیرونی (`EmployeeService`) می‌پیوندد. `EmployeeService` خط ۲۲۸ و ۳۷۳ همین اشتراک را لازم دارد.

`ListAsync` خط ۱۱۵–۱۱۸ و `GetByCodeAsync` خط ۱۲۷–۱۳۰ قبل از خواندن `EnsureManagerSeedAsync` / `EnsurePersonalityAsync` / `EnsureSelfAssessmentAsync` را صدا می‌زنند. آن متدها خط ۳۲–۳۳ و ۵۳–۶۵ و ۷۵–۸۱ می‌توانند `Add` و `SaveChangesAsync` کنند. پس فراخوان «فهرست» نوشتن هم هست.

خواندن خالص روی همین کلاس: `PendingAsync` ۱۶۹–۱۸۱ یک کوئری، `HistoryAsync` ۲۸۲–۳۰۴ یک کوئری، `ScoreAveragesAsync` ۳۰۷–۳۱۵ یک کوئری، `RecentAsync` ۳۲۱–۳۴۰ یک کوئری. جدا کردنشان از کلاس نوشتنی، پیوستن تراکنش را در همان نوع خطر می‌اندازد.

`EmployeeListPage.ApplyRosterMetricsAsync` خط ۱۵۴ `new AssessmentService()` و `ScoreAveragesAsync`. `EmployeeAssessmentCenterPage`، `AssessmentEditorPage`، و `EmployeOverview` فیلد factory ندارند.

### InterviewService

خط ۲۸ سازنده بی‌آرگومان. `ListAsync` خط ۳۸–۴۲ یک کوئری `AsNoTracking`. `ReplaceAsync` خط ۴۴–۶۵ خواندن ردیابی‌شده، `RemoveRange`، `Add`، `SaveChangesAsync`، و `Promote` فایل. `InterviewInfo.PersistAsync` خط ۳۲–۴۳ هر دو متد را روی یک نمونه و یک زمینه صدا می‌زند. کنترل factory ندارد.

### LeaveService

خط ۲۰ هنوز `new PersonnelDbContext()` در سازنده بی‌آرگومان است. سازنده factory خط ۲۹ هست. `UseAsync` خط ۱۱۴–۱۳۴ برای factory یک `await using` در هر متد می‌سازد. `RegisterCoreAsync` خط ۷۳–۹۱ دو خواندن و سپس `Add` و `SaveChangesAsync` روی همان زمینه. `EndCoreAsync` خط ۹۵–۱۰۳ خواندن ردیابی‌شده و `SaveChangesAsync`. `OpenAsync` فقط خواندن است (خط ۱۰۶–۱۱۱) ولی کلاس نوشتنی است. تولید `LeaveWindow` از factory استفاده می‌کند. `new LeaveService()` بدون آرگومان در تولید پیدا نشد. حذف سازنده بی‌آرگومان این ممیزی نیست.

### AuthService

خط ۱۹ هنوز `new PersonnelDbContext()` در سازنده تهی‌پذیر است. سازنده factory خط ۲۸ هست. `RunAsync` خط ۲۵۷–۲۷۷ یک زمینه برای هر متد وقتی factory باشد. ورود خط ۱۴۸ به بعد `SaveChangesAsync` دارد (خط ۱۷۲ و ۱۷۸). `LoginWindow` و `UsersPage` factory می‌دهند. `new AuthService()` بدون آرگومان در تولید پیدا نشد. حذف مسیر بی‌آرگومان این ممیزی نیست.

## آنچه این خواندن ثابت نکرد

`Dispose` بعد از کوئری موفق با اجرا ثابت نشد. هم‌زمانی دو فرآیند ثابت نشد. فقط متن کد و انتظار آزمون `DashboardTests` خوانده شد. `SqlServerFixture` اجرا نشد.
