# تحلیل ریسک عمر زمینه

فقط از خواندن کد روی `19d34c0`. رفتار زمان اجرا و قفل واقعی پایگاه اثبات نشد.

## سالم، نسبت به قاعده عمر کوتاه

| مورد | دلیل |
| --- | --- |
| DI-001 `AppComposition.Build` ۱۵–۱۹ | factory یکتا است و زمینه scoped از ریشه برداشته شده |
| DI-002 `AuthService.RunAsync` ۲۵۹–۲۶۲ | هر متد زمینه خودش را می‌سازد و در موفقیت و خطا می‌بندد. سازنده factory خط ۲۸ زمینه نمی‌سازد |
| DI-003 `UsersPage` | شش `using new AuthService(factory)`. زمینه فیلد صفحه نیست |
| DI-004 `LookupCache` | بار و درج از درگاه. زمینه فرآیند نگه داشته نمی‌شود. نبود factory خطا می‌دهد |
| DI-005 `LeaveWindow` | هر بار و ثبت و پایان سرویس factoryدار تازه. فیلد زمینه نیست. دکمه XAML هنوز کامنت است |
| DI-006 `OrgChartPage.ReloadAsync` ۳۰–۴۲ | یک زمینه factory برای هر بار. نگهبان همان نمونه. بازگشت خط ۸۲ factory را به `DepartmentsPage` می‌دهد |
| بیشتر `using new Service()` در UI | هر کلیک یا بار، سرویس تازه‌ای است که با `Dispose` زمینه مالک‌شده را می‌بندد |

`LoginWindow` خط ۱۲ سرویس را تا بستن پنجره نگه می‌دارد، نه زمینه را، چون factory است. `Closed` خط ۲۰ فقط `Dispose` سرویس را می‌زند و آن مسیر factory زمینه را نمی‌بندد.

## ریسک بالاتر

| مورد | دلیل |
| --- | --- |
| `DepartmentDetailPage.LoadChartAsync` ۳۴۱ | هنوز `new PersonnelDbContext()` مستقیم. `await using` عمر را کوتاه می‌کند، ولی از factory صفحه که خط ۲۲ هست استفاده نمی‌کند |
| `AddEmployeePage` ۸۴ و ۲۰۱ | دو `new PersonnelDbContext()` برای `LookupResolver`. عمر با `using` کوتاه است. ذخیره کارمند خط ۲۰۷ سرویس جدا دارد و با این زمینه یکی نیست |
| `BasicInfo.LoadExemptionMapAsync` ۶۹ | `new` مستقیم. `await using` هست. خطا بلعیده می‌شود |
| سازنده‌های بی‌آرگومان ده سرویس | UI با `new Service()` هنوز از factory صفحه رد نمی‌شود. اگر جایی `using` فراموش شود، زمینه تا `Dispose` یا جمع‌شدن می‌ماند |
| `EmployeeService.CreateAsync` ۲۲۴–۲۲۸ و `UpdateAsync` ۳۷۰–۳۷۳ | یک زمینه و یک تراکنش با خودارزیابی. شکستن این اشتراک، مرز ذخیره را عوض می‌کند |
| درج هم‌زمان ستاد | `EnsureHeadquartersAsync` ۳۷–۴۹. نگهبان چارت فقط یک نمونه صفحه است. دو نمونه یا دو فرآیند هنوز می‌توانند دو ردیف بسازند |
| `LookupCache` بین دو فرآیند | `Software.Title` ایندکس یکتا ندارد. داخل یک فرآیند قفل هست |

## مالکیت مبهم

| مورد | دلیل |
| --- | --- |
| `LoginWindow.RequireFactory` ۲۳–۲۷ | factory از `App.Services` است، نه سازنده. با مسیر `UsersPage` یکی نیست |
| `LookupService` ۱۷–۲۶ | زمینه را نگه می‌دارد و `Dispose` ندارد. فراخوان تولید پیدا نشد، پس نشت فعال دیده نشد |
| `DashboardService.GetAsync` ۸۲ | `ProfileCompletenessReader(_db)` را `Dispose` نمی‌کند. `_owns` خواننده نادرست است، پس زمینه داشبورد را نمی‌بندد. خود شیء خواننده رها می‌شود |
| `DepartmentService(db)` در چارت خط ۳۱ | `ownsContext` پیش‌فرض false است و `Dispose` سرویس صدا زده نمی‌شود. بستن با `await using` صفحه است. اگر کسی بعداً سرویس را مالک کند، دو بار بستن ممکن است |
| `AssessmentService(_db)` داخل ذخیره کارمند | زمینه مال `EmployeeService` است. `Dispose` آزمون آن را نمی‌بندد چون `_ownsContext` نادرست است. درست است فقط تا وقتی کسی `Dispose` آزمون را روی زمینه مشترک صدا نزند |

## هم‌زمانی

دو کلیک UI دو `using` جدا می‌سازند. زمینه مشترک بین آن‌ها نیست. خطر داده است، نه استفاده هم‌زمان از یک نمونه `DbContext`.

`OrgChartPage` خط ۲۶ بار دوم همان نمونه را نادیده می‌گیرد. `EmployeeListPage.LoadEmployeesAsync` خط ۱۱۰ با `_isLoading` همین کار را برای لیست می‌کند.

`LookupCache` درج را با دروازه ردیف می‌کند. خواندن رونوشت قفل زمینه نیست.

هیچ فیلد UI الان `PersonnelDbContext` نگه نمی‌دارد. این از خواندن `readonly` در `HR/` است، نه از اجرای برنامه.
