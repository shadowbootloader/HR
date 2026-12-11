# مقایسه گزینه‌ها

هر دو گزینه زیر طراحی‌اند. این مرحله هیچ‌کدام را پیاده نمی‌کند. `ApplyRosterMetricsAsync` در این مرحله ثابت است.

## الف — سازنده factory بدون دست زدن به مسیر استاتیک

سازنده تازه روی `ProfileCompletenessReader` که `IDbContextFactory<PersonnelDbContext>` بگیرد، یک زمینه بسازد، `_owns = true` بگذارد، و factory را نگه ندارد.

اثر روی فراخوان‌های موجود اگر این مرحله به آن‌ها دست نزند:

| محل | فایل:خط | می‌تواند سازنده تازه را صدا بزند؟ |
| --- | --- | --- |
| `DashboardService.GetAsync` | `DashboardService.cs:91` | نه. B1 و B2 همان `_db` را قرض می‌دهند. factory خواننده زمینه دوم می‌سازد و مرز هفت کوئری را می‌شکند |
| `ApplyRosterMetricsAsync` | `EmployeeListPage.xaml.cs:143` | نه. این مرحله متد عوض نمی‌شود و همچنان سازنده بی‌آرگومان است |
| `DashboardFlowTests` | `DashboardTests.cs:210` | نه. قرارداد B4 روی سازنده بی‌آرگومان است |

هیچ محل دیگری `ProfileCompletenessReader` نمی‌سازد. `EmployeeListPage` و `DepartmentDetailPage` factory دارند، ولی آن را به متد استاتیک نمی‌دهند. پس سازنده factory مصرف‌کننده ندارد. کد مرده است و هنوز خط ۱۱۶ `new PersonnelDbContext()` از فهرست صدا زده می‌شود.

`EmployeeAssessmentCenterPage.LoadPeopleAsync` خط ۶۴ همین متد استاتیک را صدا می‌زند و factory ندارد. گزینه الف آن صفحه را عوض نمی‌کند و به آن factory هم نمی‌رساند.

## ب — تغییر محدود مسیر استاتیک

این کار امضای `ApplyRosterMetricsAsync` را عوض می‌کند. در این مرحله ممنوع است. اگر بعداً مطرح شود، `PENDING ARCHITECT APPROVAL` است و اینجا انتخاب نشده.

شکل ممکن، بدون پیاده‌سازی: آرگومان factory اختیاری. `null` یعنی همان سازنده بی‌آرگومان. مقدار غیرتهی یعنی یک زمینه برای همان `ReadAllAsync`، با `_owns = true`، جدا از زمینه داشبورد.

| فراخوان | فایل:خط | اثر |
| --- | --- | --- |
| `EmployeeListPage.LoadEmployeesAsync` | `EmployeeListPage.xaml.cs:126` | می‌تواند `_dbContextFactory` خط ۲۴ را بدهد |
| `DepartmentDetailPage.LoadStaffAsync` | `DepartmentDetailPage.xaml.cs:293` | می‌تواند `_dbContextFactory` خط ۲۲ را بدهد |
| `EmployeeAssessmentCenterPage.LoadPeopleAsync` | `EmployeeAssessmentCenterPage.xaml.cs:64` | factory ندارد. یا `null` می‌ماند و مسیر امروز حفظ می‌شود، یا صفحه باید factory بگیرد. دومی تزریق به صفحه‌ای است که امروز سازنده بی‌آرگومان دارد و تصویب نشده |

`GetAsync` خط ۹۱ در این گزینه هم باید قرضی بماند. عوض شدنش B1 را می‌شکند.

گزینه ب همچنین `AssessmentService` خط ۱۵۴ را داخل همان متد استاتیک دارد. رساندن factory فقط به خواننده، آن ساخت آزمون را عوض نمی‌کند. یکی کردن آن دو خارج از این طراحی است.

## نگه داشتن مسیر فعلی

مسیر امروز را می‌شود کامل نگه داشت. factory خواننده فقط جایی به کار می‌آید که سازنده خواننده همان‌جا به factory دسترسی داشته باشد. امروز آن محل وجود ندارد: داشبورد باید قرض بدهد، و تنها ساخت دیگر داخل متد استاتیکی است که این مرحله ثابت مانده است.
