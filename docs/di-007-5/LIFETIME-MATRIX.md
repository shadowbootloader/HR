# ماتریس عمر زمینه — DI-007.5

والد: `d3cc251712199ce06bb7fb643574623cdd0189e8`. فقط خواندن.

| کلاس | رده | ساخت | نگهداری | مالکیت | بستن موفق | بستن خطا | چند عمل روی یک زمینه |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `GeoService` | خواندنی | ۳۲ `new PersonnelDbContext()` | فیلد `_db` | `ownsContext: true` فقط از سازنده بی‌آرگومان | `Dispose` ۱۶۶–۱۶۷ اگر مالک؛ فراخوان‌ها `using` | همان `using` | متدهای تودرتو روی همان فیلد. `GetChildrenAsync` در `catch` همان زمینه |
| `ProfileCompletenessReader` | خواندنی | ۱۱۶ اگر آرگومان تهی | فیلد | `_owns` فقط وقتی آرگومان تهی | `Dispose` ۱۵۷ اگر مالک | `using` در `ApplyRosterMetricsAsync` ۱۴۳ | یک `ToListAsync` |
| `DashboardService` | خواندنی | ۱۵ اگر آرگومان تهی | فیلد | `_ownsContext` فقط وقتی آرگومان تهی | `Dispose` ۱۱۹ اگر مالک | `using` در `DashboardPage` ۳۷ | هفت اجرا شامل خواننده کامل‌بودن روی همان فیلد |
| `LookupService` | خواندنی | ۲۴ | فیلد | ضمنی؛ `Dispose` ندارد | بسته نمی‌شود | بسته نمی‌شود | هر متد عمومی یک کوئری؛ نمونه را کسی نمی‌سازد |
| `EmployeeService` | نوشتنی | ۳۲ | فیلد | `ownsContext: true` از سازنده بی‌آرگومان | `Dispose` ۸۸۱ اگر مالک | `using` صفحه‌ها | تراکنش ایجاد/ویرایش به‌اضافه `AssessmentService(_db)` و `DocumentLinkService` |
| `DepartmentService` | نوشتنی | ۳۳ | فیلد | `ownsContext: true` از سازنده بی‌آرگومان | `Dispose` ۳۶۱ اگر مالک | `using` صفحه‌ها | ستاد و چارت روی زمینه `OrgChartPage`؛ ویرایش لوگو با `DocumentLinkService` |
| `AssessmentService` | نوشتنی | ۱۸ | فیلد | `_ownsContext` اگر آرگومان تهی | `Dispose` ۵۰۳ اگر مالک | `using` فراخوان | `SaveAttemptAsync` به تراکنش جاری می‌پیوندد؛ `ListAsync` ممکن است seed بنویسد |
| `InterviewService` | نوشتنی | ۲۸ | فیلد | `_owns` اگر آرگومان تهی | `Dispose` ۷۸ اگر مالک | `using` در `InterviewInfo` ۳۲ | `ListAsync` و `ReplaceAsync` روی یک نمونه |
| `LeaveService` | نوشتنی | ۲۰ در مسیر بی‌آرگومان | فیلد یا factory | `_ownsContext` فقط مسیر زمینه | `Dispose` ۶۸ اگر مالک. مسیر factory: `await using` داخل `UseAsync` | همان | ثبت: دو خواندن و یک `SaveChanges` روی یک زمینه |
| `AuthService` | نوشتنی | ۱۹ در مسیر تهی | فیلد یا factory | `_ownsContext` فقط مسیر زمینه | `Dispose` ۳۱۷ اگر مالک. مسیر factory: `await using` داخل `RunAsync` | همان | هر متد عمومی یک زمینه در مسیر factory؛ ورود نوشتن هم دارد |

## قرض دادن بدون مالکیت

| سازنده | خط | کی زمینه را می‌بندد |
| --- | --- | --- |
| `GeoService(db)` از `LookupResolver` | `LookupResolver.cs` ۲۴ | `LookupResolver.Dispose` ۱۰۰–۱۰۱ زمینه را می‌بندد. `GeoService.Dispose` چون مالک نیست زمینه را نمی‌بندد |
| `ProfileCompletenessReader(_db)` از `DashboardService` | `DashboardService.cs` ۸۲ | `DashboardService` اگر مالک باشد. خواننده `using` نشده و مالک نیست |
| `DashboardService(shared)` در آزمون | `DashboardTests.cs` ۲۲۵–۲۳۲ | آزمون. `Dispose` سرویس زمینه مشترک را زنده می‌گذارد |
| `DepartmentService(db)` از `OrgChartPage` | `OrgChartPage.xaml.cs` ۳۱ | `await using` خط ۳۰ صفحه |
| `AssessmentService(_db)` از `EmployeeService` | `EmployeeService.cs` ۲۲۸ و ۳۷۳ | تراکنش و `Dispose` کارمند |

## factory که امروز به سرویس خواندنی نمی‌رسد

| دارنده factory | سرویس خواندنی که هنوز بی‌آرگومان ساخته می‌شود |
| --- | --- |
| `DashboardPage` خط ۲۲ | `DashboardService` خط ۳۷ |
| `EmployeeListPage` خط ۲۴ | `ProfileCompletenessReader` داخل متد استاتیک خط ۱۴۳ |
| `DepartmentDetailPage` خط ۲۲ | همان متد استاتیک خط ۲۹۳ |
| `AddEmployeePage` خط ۳۴ | هیچ‌کدام از پنج کنترل `GeoService`. فقط `BasicInfo` factory گرفته است |
| `EmployeeAssessmentCenterPage` | factory ندارد و خط ۶۴ همان متد استاتیک را صدا می‌زند |
