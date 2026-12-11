# توصیه — DI-007.5

والد: `d3cc251712199ce06bb7fb643574623cdd0189e8`. پیاده‌سازی در این وظیفه نیست. هیچ مورد زیر تصویب نشده است. موردی که راه را معمار باید ببندد `PENDING ARCHITECT APPROVAL` است.

شمار: BLOCKING ۴، PARALLEL-SAFE ۳، DEFERRED ۷.

## BLOCKING

این چهار تا پیش از هر تغییر factory در سرویس‌های خواندنی باید بسته شوند. تا جواب معمار نیاید پیاده‌سازی این ناحیه شروع نمی‌شود.

| شناسه | موضوع | برچسب |
| --- | --- | --- |
| B1 | `DashboardService.GetAsync` هفت اجرا را روی یک زمینه نگه دارد، از جمله `ProfileCompletenessReader(_db)` خط ۸۲. جدا کردن کوئری‌ها تصویب نشده است | `PENDING ARCHITECT APPROVAL` |
| B2 | `ProfileCompletenessReader` وقتی زمینه می‌گیرد مالک آن نباشد. خط ۸۲ امروز `using` ندارد و به همین مالکیت false تکیه دارد | `PENDING ARCHITECT APPROVAL` |
| B3 | `GeoService(db)` داخل `LookupResolver` خط ۲۴ مالک نباشد. `GetChildrenAsync` خط ۷۲–۹۷ تلاش و catch را روی یک زمینه نگه دارد. `ResolveLocationNodeAsync` استان و شهر را روی همان فیلد حل کند | `PENDING ARCHITECT APPROVAL` |
| B4 | معنای `Dispose` سازنده بی‌آرگومان و سازنده قرضی عوض نشود. آزمون `DashboardTests` خط ۲۰۰–۲۳۴: مالک بعد از `Dispose` فراخوانی دوم را با `ObjectDisposedException` رد می‌کند؛ قرضی بعد از `Dispose` زمینه مشترک را زنده می‌گذارد | `PENDING ARCHITECT APPROVAL` |

## PARALLEL-SAFE

این سه تا به تراکنش `EmployeeService`، نوشتن دپارتمان، تراکنش آزمون، و مصاحبه دست نمی‌زنند. هر کدام فقط بعد از قبول B1 تا B4 قابل بررسی است و خودشان هنوز تصویب نشده‌اند. در یک تغییر با هم قاطی نشوند.

| شناسه | موضوع | قید |
| --- | --- | --- |
| P1 | سازنده اضافه factory برای `DashboardService` که کل `GetAsync` را روی یک زمینه تازه بگذارد. سازنده بی‌آرگومان و سازنده `PersonnelDbContext` بمانند. `DashboardPage` خط ۲۲ factory دارد و خط ۳۷ آن را نمی‌دهد | `PENDING ARCHITECT APPROVAL`. سیم‌کشی صفحه جدا از خود سازنده بماند |
| P2 | سازنده اضافه factory برای `ProfileCompletenessReader` که `ReadAllAsync` را روی یک زمینه بگذارد. سازنده قرضی بماند. `ApplyRosterMetricsAsync` در همان تغییر دست نخورد | `PENDING ARCHITECT APPROVAL`. متد استاتیک سه فراخوان دارد و یکی از صفحه‌ها factory ندارد |
| P3 | سازنده اضافه factory برای `GeoService` که هر متد عمومی یک زمینه داشته باشد و متد خصوصی همان زمینه را ببیند. `GeoService(PersonnelDbContext, bool)` بماند. پنج کنترل در همان تغییر factory نگیرند | `PENDING ARCHITECT APPROVAL`. رساندن factory به کنترل، تصمیم جدا از سازنده سرویس است |

P1 و P2 و P3 به هم وابسته نیستند، به شرط B1 تا B4. P2 نباید زمینه داشبورد را مالک شود. P3 نباید زمینه `LookupResolver` را مالک شود.

## DEFERRED

| شناسه | موضوع | چرا الان نه |
| --- | --- | --- |
| D1 | `EmployeeService` و هر دو تراکنش خط ۲۲۴ و ۳۷۰ | خارج از محدوده. شریک `AssessmentService(_db)` و `DocumentLinkService` |
| D2 | `DepartmentService` | کلاس نوشتنی است. `OrgChartPage` خط ۳۱ ستاد را روی زمینه چارت می‌سازد. ویرایش لوگو روی همان `_db` به `DocumentLinkService` می‌رود |
| D3 | `AssessmentService` | `SaveAttemptAsync` خط ۲۶۵ به تراکنش جاری می‌پیوندد. `ListAsync` می‌تواند seed بنویسد. متد خواندنی `ScoreAveragesAsync` دلیل کافی برای factory روی کل کلاس نیست |
| D4 | `InterviewService` | `PersistAsync` فهرست و جایگزینی را روی یک نمونه انجام می‌دهد و فایل را ارتقا می‌دهد |
| D5 | حذف `new PersonnelDbContext()` داخل سازنده بی‌آرگومان `LeaveService` خط ۲۰ | مسیر factory خط ۲۹ از قبل هست. تولید پنجره مرخصی از آن استفاده می‌کند. حذف مسیر قدیمی تصمیم جداست |
| D6 | حذف `new PersonnelDbContext()` داخل سازنده تهی `AuthService` خط ۱۹ | مسیر factory خط ۲۸ از قبل هست. `LoginWindow` و `UsersPage` از آن استفاده می‌کنند |
| D7 | `LookupService` | خواندنی است و `Dispose` ندارد، ولی `new LookupService` در مخزن نیست. تا برگشتن فراخوان دست نزنید |

## دست نزنید

- امضای متدهای موجود، XAML، اسکیما، و `SqlServerFixture`.
- `App.Services` به‌عنوان راه رساندن factory به سرویس خواندنی.
- یکی کردن زمینه `LookupResolver` با زمینه `EmployeeService` در ذخیره کارمند. امروز جدا هستند.
