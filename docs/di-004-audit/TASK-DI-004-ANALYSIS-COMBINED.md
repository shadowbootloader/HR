# TASK-DI-004-ANALYSIS — گزارش یکپارچه


---

# 1) DI-004-SERVICE-INVENTORY

# DI-004 — فهرست سرویس‌ها

مبنای خواندن: `4d205ae0a9734343a61dcb4d5f9d3fcd1901f99f`. رفتار زمان اجرا جز آنچه از کد برمی‌آید بررسی نشد.

## HR.Core

| سرویس | مسیر | مسئولیت | ساخت زمینه | Dispose |
| --- | --- | --- | --- | --- |
| `AuthService` | `HR.Core/Services/Auth/AuthService.cs` | ورود، کاربر، نقش | خط ۱۹ اگر `db` تهی باشد؛ یا factory خط ۲۸ | خط ۳۱۷ فقط اگر `_ownsContext` |
| `EmployeeService` | `HR.Core/Services/Data/EmployeeService.cs` | پرونده کارمند | خط ۳۲ سازنده بی‌آرگومان | خط ۸۸۱، فقط مالک |
| `DepartmentService` | `HR.Core/Services/Data/DepartmentService.cs` | دپارتمان | خط ۳۳ | خط ۳۶۱، فقط مالک |
| `DashboardService` | `HR.Core/Services/Data/DashboardService.cs` | نمای کلی | خط ۱۵ | خط ۱۱۹، فقط مالک |
| `LeaveService` | `HR.Core/Services/Data/LeaveService.cs` | مرخصی | خط ۱۹ | خط ۹۱، فقط مالک |
| `GeoService` | `HR.Core/Services/Data/GeoService.cs` | جغرافیا | خط ۳۲ | خط ۱۶۶، فقط مالک |
| `InterviewService` | `HR.Core/Services/Files/InterviewService.cs` | مصاحبه و فایل | خط ۲۸ | خط ۷۸، فقط مالک |
| `AssessmentService` | `HR.Core/Services/Assessments/AssessmentService.cs` | آزمون و تلاش | خط ۱۸ | خط ۵۰۳، فقط مالک |
| `ProfileCompletenessReader` | `HR.Core/Services/Data/ProfileCompleteness.cs` | خواندن کامل‌بودن | خط ۱۱۶ | خط ۱۵۷، فقط `_owns` |
| `LookupCache` | `HR.Core/Services/Data/LookupCache.cs` | کش فهرست و درج Ability/Software | خط ۱۱۳، فیلد ایستا | خط ۲۳۷ `_db.Dispose` فقط در `ReloadAsync` یا dispose نمونه |
| `LookupResolver` | `HR.Core/Services/Data/LookupResolver.cs` | عنوان به کلید | زمینه ورودی؛ خط ۲۴ `new GeoService(db)` | خط ۱۰۰ زمینه ورودی را می‌بندد |
| `DocumentLinkService` | `HR.Core/Services/Files/DocumentLinkService.cs` | انتقال فایل و ردیف Document | زمینه را پارامتر می‌گیرد، خط ۲۷ | Dispose ندارد |
| `FileStorageService` | `HR.Core/Services/Files/FileStorageService.cs` | دیسک | ندارد. `Load` خطوط ۶۸–۷۸ نمونه می‌سازد | Dispose ندارد |

سرویس داخل سرویس: `EmployeeService` خطوط ۲۲۰، ۲۲۸، ۳۶۶، ۳۷۳، ۵۳۵؛ `DepartmentService` خطوط ۱۳۱، ۲۳۱، ۲۹۲؛ `DashboardService` خط ۸۲.

کلاس‌های ایستای بدون زمینه، سرویس DI نیستند: `PasswordHasher`، `LoginPolicy`، `AuthSession`، `AccessGuard`، `AssessmentAttemptScorer`، `SelfAssessmentCatalog`، `DashboardAggregator`، `ProfileCompleteness.Score`، `EmployeeValidator`، `NationalCode`.

## HR

| سرویس | مسیر | وضعیت |
| --- | --- | --- |
| `LookupService` | `HR/Services/Data/LookupService.cs` خط ۲۴ | سازنده بی‌آرگومان `new PersonnelDbContext()`. در صفحات `new LookupService` دیده نشد. پر کردن کمبو از `LookupBinder` است |
| `NotificationService` | `HR/Services/NotificationService.cs` خط ۱۰ | ایستا، فقط UI. `MainWindow` خط ۳۳ `Initialize` |
| `LookupBinder` | `HR/Services/LookupBinder.cs` | ایستا. `LookupCache.GetAsync` را صدا می‌زند. زمینه خودش را نمی‌سازد |

`new PersonnelDbContext()` در کد تولید، ۱۶ نقطه است. فهرست خط‌ها در گزارش عمر زمینه است. آزمون‌ها جدا هستند و اینجا شمرده نشده‌اند.

---

# 2) DI-004-DBCONTEXT-LIFETIME-AUDIT

# DI-004 — عمر PersonnelDbContext

طبقه‌بندی از کد. اتصال واقعی زده نشد.

## Factory، کوتاه و بسته‌شونده

| محل | خط | عمر |
| --- | --- | --- |
| `AppComposition.Build` | `HR/Composition/AppComposition.cs` ۱۵ | factory به‌صورت Singleton. ثبت scoped خود زمینه حذف می‌شود، خطوط ۱۷–۱۹ |
| `AuthService.RunAsync` | `HR.Core/Services/Auth/AuthService.cs` ۲۵۹–۲۶۳ و ۲۷۱–۲۷۴ | هر متد عمومی factory یک `CreateDbContext` و `await using` |
| `LoginWindow` | `HR/Pages/LoginWindow.xaml.cs` ۱۷، ۲۳–۲۷ | سرویس تا `Closed` خط ۲۰ می‌ماند. زمینه داخل متد است، نه فیلد پنجره |
| `UsersPage` | `HR/Pages/UsersPage.xaml.cs` ۳۴، ۱۱۵، ۱۳۸، ۱۶۰، ۱۸۲، ۲۰۳ | هر `using` یک `AuthService(factory)`. زمینه داخل `RunAsync` بسته می‌شود |
| `App.ShowLogin` | `HR/App.xaml.cs` ۶۱–۶۳ | فقط factory را به `MainWindow` می‌دهد |
| `MainWindow` | `HR/Pages/MainWindow.xaml.cs` ۱۹، ۲۵–۲۷، ۲۰۶ | factory را نگه می‌دارد، زمینه نمی‌سازد |

## کوتاه و مناسب، با `new` و Dispose معلوم

سازنده‌های بی‌آرگومان وقتی UI با `using` سرویس می‌سازد، زمینه را برای همان بلوک می‌سازند و در `Dispose` سرویس می‌بندند، اگر `_ownsContext` درست باشد. این الگو در صفحات داشبورد، فهرست، دپارتمان، و کنترل‌های `using var` هست. نقص عمر نیست. فقط هنوز factory نیست.

`OrgChartPage.xaml.cs` خط ۲۴ `await using var db` و خط ۲۵ `new DepartmentService(db)` که مالک زمینه نیست. بستن با `await using` صفحه است.

`DepartmentDetailPage.xaml.cs` خط ۳۴۰ `await using var db` برای چارت. پرس‌وجو در code-behind است.

`AddEmployeePage.xaml.cs` خطوط ۸۱ و ۱۹۸: `LookupResolver.LoadAsync(new PersonnelDbContext())`. `LookupResolver.Dispose` خط ۱۰۰ زمینه را می‌بندد. صفحه خودش `using` روی resolver دارد.

`BasicInfo.xaml.cs` خط ۶۹ `await using var db` برای معافیت.

## طولانی‌تر از یک عملیات

| محل | خط | چرا |
| --- | --- | --- |
| `LeaveWindow` | `HR/Pages/LeaveWindow.xaml.cs` ۹ و ۲۲ | `LeaveService` فیلد است تا `Closed`. سازنده بی‌آرگومان زمینه را خط ۱۹ `LeaveService` می‌سازد. تا وقتی گفتگو باز است زمینه زنده است |
| `LoginWindow` | فیلد `AuthService` خط ۱۲ تا خط ۲۰ | سرویس زنده است، ولی در حالت factory زمینه را نگه نمی‌دارد |
| `LookupCache.LoadAsync` | `LookupCache.cs` ۱۱۳–۱۱۴ و ۷۹–۸۹ | یک زمینه در نمونه ایستا تا `ReloadAsync` خط ۹۸–۱۰۳ |

## مشترک بین چند عملیات

`EmployeeService.CreateAsync` / `UpdateAsync` همان `_db` را به `AssessmentService` و `DocumentLinkService` می‌دهد (خطوط ۲۲۰، ۲۲۸، ۳۶۶، ۳۷۳). این یک ذخیره است، نه چند صفحه. دو `SaveChanges` جدا نیست؛ خودارزیابی داخل همان زمینه است. شکستن آن بدون اثبات، ریسک رفتار است.

`UsersPage.SaveChanges_Click` خطوط ۱۶۰–۱۶۲ دو متد روی یک `AuthService(factory)`. هر متد زمینه خودش را می‌بندد. دو commit. زمینه مشترک نیست.

`DashboardService.GetAsync` خط ۸۲ `ProfileCompletenessReader(_db)` همان زمینه را قرض می‌دهد و reader آن را نمی‌بندد.

## مالکیت ناروشن یا Dispose غیرقطعی

`LookupCache.ResolveAsync` خطوط ۲۰۲–۲۲۷ روی `_db` ایستا می‌نویسد و زیر قفل `GetAsync` نیست. Dispose فقط وقتی `ReloadAsync` نمونه را عوض کند. اگر فرآیند بماند و reload نشود، زمینه تا خروج فرآیند باز می‌ماند. این از کد است. همزمانی واقعی اجرا نشد.

`DocumentLinkService` زمینه را نمی‌بندد. فراخوان باید ببندد. در `EmployeeService` و `DepartmentService` این درست است اگر آن‌ها مالک باشند.

تعداد `new PersonnelDbContext()` در کد تولید: ۱۶. در آزمون‌ها جدا و پشت `SqlServerFixture` است. آن آزمون‌ها در این کار اجرا نشدند.

---

# 3) DI-004-UI-DEPENDENCY-MAP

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

---

# 4) DI-004-ARCHITECTURE-FINDINGS

# DI-004 — یافته‌های معماری

معماری تأییدشده عوض نمی‌شود: مونولیت ماژولار، Clean Architecture، ریشه ترکیب در WPF، `IDbContextFactory`، زمینه کوتاه. شدت از روی مالکیت و عمر است، نه از خود `new`.

| شدت | شاهد | پیامد | پیشنهاد | وابسته به |
| --- | --- | --- | --- | --- |
| Critical | `LookupCache.cs` ۱۱۳–۱۱۴ و ۲۰۲–۲۲۷ | یک زمینه برای فرآیند، و درج همزمان بدون قفل `GetAsync` | بار خواندن و هر درج با زمینه کوتاه جدا. API عمومی `GetAsync` بماند | هیچ UI |
| High | `LeaveWindow.xaml.cs` ۹ و ۲۲، `LeaveService.cs` ۱۹ | زمینه تا بسته شدن گفتگو | هر `Open` / `Register` / `Close` زمینه خودش. پنجره factory را از سازنده بگیرد، نه از `App.Services` | زنجیره `EmployeeRow` |
| High | `EmployeeService` ۲۲۰–۲۲۸ و ۳۶۶–۳۷۳ | یک ذخیره کارمند و خودارزیابی روی یک زمینه. شکستن آن رفتار ثبت را عوض می‌کند | مرز تراکنش را در همان متد صریح کنید. سرویس‌های داخلی را تزریق کنید ولی زمینه را جدا نکنید | بعد از کش فهرست |
| Medium | code-behind با `new PersonnelDbContext` در `BasicInfo` ۶۹، `OrgChartPage` ۲۴، `DepartmentDetailPage` ۳۴۰، `AddEmployeePage` ۸۱ و ۱۹۸ | UI به EF وصل است | متد سرویس موجود، بعداً. حذف بسته EF از WPF زود است | بعد از صفحات خواندنی |
| Medium | `LoginWindow` ۲۳–۲۷ در برابر `UsersPage` که factory را از سازنده می‌گیرد | دو سبک تزریق | یکدست کردن ورود با سازنده، تصمیم معمار. این سند آن را اجرا نمی‌کند | DI-003 تمام شده |
| Low | بیشتر `using new Service()` در صفحات | عمر کوتاه و Dispose معلوم است | صفحه به صفحه مثل کاربران، نه یک حرکت سراسری | هر صفحه جدا |
| Low | `new AuthService(null)` مبهم است | امروز call site ندارد | `db: null` اگر لازم شد | هیچ |

Unit of Work سراسری وجود ندارد. هر `SaveChanges` مرز خودش است. این برای دو ذخیره کاربران عمدی است و نباید در DI-004 یکی شود.

تست‌پذیری: `PasswordHasher`، `LoginPolicy`، `AssessmentAttemptScorer`، و `EmployeeValidator` بدون EF تست می‌شوند. سرویس‌های EF یا factory جعلی می‌خواهند یا SQL. `SqlServerFixture` در این کار اجرا نشد چون می‌تواند پایگاه `Personnel` را drop کند.

---

# 5) DI-004-BACKEND-CANDIDATES

# DI-004 — سه نامزد برش عمودی

## ۱) `LookupCache` — پیشنهاد اول

چرا: تنها زمینه با عمر فرآیند است و نوشتن Ability/Software روی همان نمونه، بیرون از قفل بار اول، در خطوط ۲۰۲–۲۲۷ است. ارزش عملی دارد، نه فقط جابه‌جایی `new`.

محدوده: `HR.Core/Services/Data/LookupCache.cs` و آزمون آفلاین در `HR.Tests` اگر بدون SQL بشود. UI و `LookupBinder` اگر امضا نماند، دست نخورد.

تزریق: factory به مسیر بار و درج، یا ساخت زمینه کوتاه داخل همان کلاس بدون اینکه UI locator جدید بگیرد. سازنده فعلی نمونه، زمینه را در فیلد دارد. عوض کردن آن رفتار کش را عوض می‌کند و باید اثبات شود.

UI: نه، اگر `GetAsync` و ایندکسر بمانند. DB/Schema: نه.

ریسک رگرسیون: متوسط. درج همزمان و دیده شدن ردیف تازه در کمبوی بعدی. آزمون SQL فهرست در `LookupSeedTests` است و بدون اجازه اجرا نشود. آفلاین: می‌توان شمارش ساخت زمینه را با factory جعلی سنجید، اگر API داخلی اجازه بدهد. اگر ندهد، شکاف را بنویسید و SQL را اجرا نکنید.

حفظ رفتار: داده‌های کش‌شده در حافظه بمانند. `ReloadAsync` هنوز نمونه را عوض کند. درج Ability/Software فقط برای همان دو نوع بماند، خط ۲۳۰.

## ۲) `LeaveService` و `LeaveWindow`

چرا: زمینه گفتگو از تایپ کاربر طولانی‌تر است. سطح کوچک است.

محدوده: `LeaveService.cs`، `LeaveWindow.xaml.cs`، و سازنده در `EmployeeRowControl.xaml.cs` خط ۱۰۴. اگر factory از `EmployeeRow` بیاید، آن کنترل باید factory را از صفحه پدر بگیرد. این زنجیره UI است و ممکن است به تصمیم سازنده مثل کاربران برسد.

UI: بله. DB: نه. ریسک: متوسط، چون مرخصی باز و ثبت در یک گفتگو است. آفلاین: سیاست تاریخ در خود سرویس خالص نیست و بخش اصلی SQL است. `LeaveTests` پشت fixture است.

## ۳) مرز ذخیره `EmployeeService`

چرا: تنها جایی است که چند سرویس عمداً یک زمینه را برای یک واحد کاری شریک می‌شوند.

محدوده: `EmployeeService.cs` و سازنده‌های مهمان `AssessmentService` و `DocumentLinkService`. UI نه، اگر `new EmployeeService()` بماند.

UI: نه. DB: نه. ریسک: بالا اگر زمینه خودارزیابی جدا شود، چون `RecordSelfAssessmentAsync` روی همان `_db` است. آفلاین: اسکورر جدا تست شده. خود این اشتراک بدون SQL اثبات رفتاری ندارد.

## انتخاب

نامزد ۱. عمر اشتباه و سطح محدود در بک‌اند است. نامزد ۳ ارزشمند است ولی حفظ رفتار سخت‌تر است و نباید اولین حرکت باشد. نامزد ۲ UI را زودتر از لازم وارد DI-004 می‌کند.

---

# 6) DI-004-ROADMAP

# DI-004 — نقشه مرحله‌ای

هر مرحله یک مالک اصلی، محدوده کوچک، و برگشت با برگرداندن همان commit. Schema در هیچ مرحله نیست. معماری تأییدشده ثابت است.

| مرحله | مالک | محدوده | پذیرش | وابسته به |
| --- | --- | --- | --- | --- |
| DI-004 | بک‌اند | کوتاه کردن زمینه `LookupCache` بدون تغییر امضای UI | آفلاین اگر شد؛ `HR_TEST_SQL` خاموش؛ ۱۶ ردشده SQL بماند؛ کمبو و درج Ability همان قواعد خط ۲۳۰ | تأیید همین پیشنهاد |
| DI-005 | UI، با قرارداد بک‌اند | `LeaveWindow` و سازنده `LeaveService`، factory از `EmployeeRow` فقط اگر معمار زنجیره را مثل کاربران تصویب کند | گفتگو زمینه فیلد نداشته باشد. ثبت و بستن مرخصی همان متن‌ها | DI-004 لازم نیست، ولی همزمان با آن شلوغ است |
| DI-006 | UI | یک صفحه خواندنی، ترجیحاً `DashboardPage` خط ۳۳، factory از `MainWindow` مثل `UsersPage` | یک `using`، یک زمینه برای `GetAsync`، reader هنوز همان زمینه را قرض بگیرد و نبندد | الگوی DI-003 |
| DI-007 | بک‌اند | تزریق `DocumentLinkService` و `AssessmentService` به `EmployeeService` بدون جدا کردن زمینه ذخیره | خودارزیابی هنوز در همان ذخیره کارمند.commit شود | بعد از DI-004 تا دو تغییر context با هم قاطی نشود |
| DI-008 | UI | حذف `new PersonnelDbContext` از `BasicInfo`، `OrgChartPage`، `DepartmentDetailPage`، `AddEmployeePage` با متد سرویس موجود | XAML همان. EF از آن فایل‌ها می‌رود، نه لزوماً از کل پروژه WPF | DI-006 |

برگشت هر مرحله: revert همان commit. مرحله بعد شروع نشود اگر آزمون آفلاین مرحله قبل قرمز است.

---

# 7) DI-004-FINAL-REPORT

# DI-004 — جمع‌بندی

کد تحلیل‌شده: `4d205ae0a9734343a61dcb4d5f9d3fcd1901f99f` روی `di-003/ui-auth-user-factory`. اسناد این پوشه روی شاخه `di-004/audit-docs` در `78c092f1c63f5b51a913e2fd9f5e8b6c1a35a2eb` است. آن commit فقط سند اضافه کرد. جمله قبلی `HEAD` را با baseline یکی می‌گرفت و پوشه را untracked می‌گفت؛ در DI-004.1 اصلاح شد. جهت `LookupCache` در DI-004.1 تأیید شد و پیاده‌سازی هنوز مجاز نیست.

سرویس‌های بررسی‌شده: ۱۴ نوع در `HR.Core` به‌علاوه `LookupService`، `NotificationService`، و `LookupBinder` در `HR`. مؤلفه‌های UI که سرویس یا زمینه می‌سازند: ۴ پنجره و صفحه‌ها و کنترل‌های جدول نقشه UI. ViewModel جدا: صفر.

`new PersonnelDbContext()` در کد تولید: ۱۶. `new Service()` در code-behind تولید: ۴۴ نقطه، شامل ۶ تای factory در `UsersPage` و یکی در `LoginWindow` و فیلد `LeaveWindow`. ساخت سرویس داخل سرویس: ۱۴ نقطه در `EmployeeService`، `DepartmentService`، `DashboardService`، `LookupResolver`، و `FileStorageService.Load`. استفاده factory در تولید: ثبت در `AppComposition`، خواندن در `App.ShowLogin`، نگهداری در `MainWindow`، شش بار در `UsersPage`، و یک سرویس factory در `LoginWindow`.

بالاترین ریسک: زمینه ایستای `LookupCache`. بعد: زمینه گفتگوی مرخصی. بعد: شریک شدن زمینه در ذخیره کارمند، که باید حفظ شود نه شکسته.

سه گزینه DI-004: کش فهرست، مرخصی، ذخیره کارمند. پیشنهاد: کش فهرست.

آنچه اجرا نشد: آزمون، چون `SqlServerFixture` می‌تواند پایگاه `Personnel` را drop کند و دستور کار اجرای آن را ممنوع کرد. رفتار EF برای `Include` روی موجودیت از قبل ردیابی‌شده در دو ذخیره کاربران نیز اجرا نشد. فقط ترتیب دو `SaveChanges` از کد `UsersPage` خطوط ۱۶۰–۱۶۲ و `AuthService` خوانده شد.
