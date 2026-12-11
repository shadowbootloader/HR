# ریسک‌ها و وابستگی‌ها — DI-007.5

والد: `d3cc251712199ce06bb7fb643574623cdd0189e8`. تصمیم جدید گرفته نشده است.

## ریسک عمر

1. **هفت کوئری داشبورد یک فیلد هستند.** `DashboardService.GetAsync` خط ۲۷ تا ۱۰۹ و `ProfileCompletenessReader` خط ۸۲. تراکنش دورشان نیست، ولی آزمون خط ۲۲۵–۲۳۲ فرض می‌کند `Dispose` سرویس قرضی زمینه مشترک را نمی‌کشد و `GetAsync` بعد از آن هنوز کار می‌کند. زمینه جدا برای خواننده کامل‌بودن این فرض را می‌شکند. `PENDING ARCHITECT APPROVAL`.

2. **قرارداد `ObjectDisposedException`.** `DashboardTests` خط ۲۰۰–۲۰۸ و ۲۱۰–۲۱۹: بعد از `Dispose` سازنده بی‌آرگومان، فراخوانی دوم باید `ObjectDisposedException` بدهد. اگر زمینه فقط داخل متد ساخته و بسته شود، فراخوانی دوم خطای دیگری می‌دهد یا موفق می‌شود. این تغییر رفتار قابل مشاهده است. `PENDING ARCHITECT APPROVAL`.

3. **`GetChildrenAsync` در catch همان زمینه را دوباره به کار می‌برد.** `GeoService.cs` خط ۸۰–۸۸. کوئری جایگزین بعد از پرتاب `GetAncestor` روی `_db` جاری است. زمینه تازه در شاخه catch رفتار خطای امروز را عوض می‌کند. `PENDING ARCHITECT APPROVAL`.

4. **بستن دوباره در `LookupResolver`.** خط ۲۴ `new GeoService(db)` با مالکیت پیش‌فرض false. `Dispose` خط ۱۰۰–۱۰۱ اول geo و بعد زمینه. اگر geo مالک شود، `Dispose` زمینه را دو بار می‌بندد. `PENDING ARCHITECT APPROVAL`.

5. **`LookupService` هرگز بسته نمی‌شود.** خط ۲۴ زمینه می‌سازد و کلاس `Dispose` ندارد. فراخوانی در مخزن نیست. ریسک امروز بالقوه است. اضافه کردن `Dispose` بدون فراخوان، قراردادی می‌سازد که هنوز کسی به آن تکیه نکرده است.

6. **`DashboardService` خط ۸۲ خواننده را `using` نمی‌کند.** چون مالک نیست، نشت زمینه از این خط نیست. اگر خواننده بعدها مالک زمینه خودش شود و این خط همین شکل بماند، آن زمینه تازه نشت می‌کند.

## ریسک مرز رفتار

7. **`EmployeeService` خارج از محدوده است.** تراکنش خط ۲۲۴ و ۳۷۰ زمینه را با `AssessmentService` و `DocumentLinkService` شریک می‌کند. هیچ توصیه این سند به آن سازنده یا آن تراکنش دست نمی‌زند.

8. **`AssessmentService.SaveAttemptAsync` خط ۲۶۵ به تراکنش جاری می‌پیوندد.** factory که برای هر متد زمینه تازه بسازد، این پیوستن را از بین می‌برد، حتی اگر فقط متدهای خواندنی (`ScoreAveragesAsync` خط ۳۰۷) از UI صدا زده شوند. کلاس واحد است.

9. **`ListAsync` نوشتن پنهان دارد.** خط ۱۱۵–۱۱۸ سه `Ensure*` را صدا می‌زند که می‌توانند `SaveChangesAsync` کنند (خط ۳۳، ۶۵، ۷۶، ۸۱). ظاهر خواندن در UI با رده کلاس یکی نیست.

10. **`InterviewInfo.PersistAsync` خط ۳۳ و ۴۳ یک نمونه است.** `ListAsync` و `ReplaceAsync` یک فیلد را می‌بینند. `ReplaceAsync` ردیف را دوباره می‌خواند (`AsNoTracking` نیست، خط ۴۷) و فایل را `Promote` می‌کند. دو زمینه برای این دو متد، ردیابی حذف/درج را از هم جدا می‌کند.

11. **ستاد مرکزی روی زمینه چارت است.** `OrgChartPage` خط ۳۰–۳۱ `DepartmentService(db)` داخل `await using` همان بار چارت. `EnsureHeadquartersAsync` خط ۴۷–۴۸ روی همان نمونه `SaveChangesAsync` می‌کند. زمینه دیگر، موجودیت اضافه‌شده را از دو خواندن بعدی همان `db` جدا می‌کند.

12. **`GeoService.ResolveLocationNodeAsync` چند کوئری را در حافظه به هم وصل می‌کند.** خط ۱۲۱ و ۱۲۹. استان و شهر باید از یک خواندن سازگار روی یک زمینه بیایند تا شناسه استان همان فهرستی باشد که شهر از آن ساخته شده. زمینه جدا بین `GetProvincesAsync` و `GetCitiesAsync` این پیوند را سست می‌کند. `PENDING ARCHITECT APPROVAL`.

## وابستگی فراخوان و factory

13. **پنج کنترل Geo factory ندارند.** `EducationInfo` ۶۱ و ۹۱، `TripAbroad` ۳۰، `Citizenship` ۳۰، `ForeignCooperation` ۳۰، `ForeignRelatives` ۳۰. والد `AddEmployeePage` factory دارد ولی آن را به این کنترل‌ها نمی‌دهد. رساندن factory به کنترل، تغییر UI است و الگوی `BasicInfo` را تکرار می‌کند. آن الگو اینجا تصویب نشده است. `PENDING ARCHITECT APPROVAL`.

14. **`ApplyRosterMetricsAsync` استاتیک است.** `EmployeeListPage` ۱۴۱. سه فراخوان: همان صفحه ۱۲۶ (factory دارد)، `DepartmentDetailPage` ۲۹۳ (factory دارد)، `EmployeeAssessmentCenterPage` ۶۴ (factory ندارد). عوض کردن امضای استاتیک هر سه را درگیر می‌کند. `PENDING ARCHITECT APPROVAL`.

15. **صفحه‌های آزمون factory ندارند.** `EmployeeAssessmentCenterPage`، `AssessmentEditorPage`، `EmployeOverview` هنوز `new AssessmentService()` یا `new EmployeeService()` می‌سازند. این ممیزی به آن صفحه‌ها factory اضافه نمی‌کند.

16. **آزمون‌ها سازنده زمینه‌دار را لازم دارند.** `DashboardTests`، `AssignmentTests`، `LeaveTests`، `InterviewTests` و بقیه سرویس را با `PersonnelDbContext` آزمون می‌سازند. حذف سازنده قرضی آن آزمون‌ها را می‌شکند. سازنده factory اگر اضافه شود باید کنار این سازنده‌ها باشد، نه به‌جای آن‌ها. خود این جایگزینی هنوز `PENDING ARCHITECT APPROVAL` است. الگوی موجود `LeaveService` و `AuthService` است و این سند آن را برای سرویس خواندنی تصویب نمی‌کند.

17. **service locator پیشنهاد نشده است.** `LoginWindow` هنوز factory را از `App.Services` می‌خواند. این ممیزی آن را گسترش نمی‌دهد و به سرویس خواندنی وصل نمی‌کند.

## آنچه اگر دست نخورد پایدار می‌ماند

مسیر موفق خواندنی‌ها امروز با `using` فراخوان بسته می‌شود، به‌جز `LookupService` که فراخوان ندارد و به‌جز خواننده داخل `GetAsync` که مالک نیست. `AsNoTracking` در هر چهار سرویس خواندنی یعنی کوئری بعدی به ردیاب کوئری قبلی وابسته نیست. وابستگی واقعی، هویت یک زمینه در زنجیره تودرتو و قرارداد `Dispose` آزمون است، نه کش ردیابی.
