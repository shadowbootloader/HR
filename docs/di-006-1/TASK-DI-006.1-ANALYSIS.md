# TASK-DI-006.1 — تحلیل عمر زمینه در چارت سازمانی

خوانده شده روی `9006d5af61e60ae047cb2989729b9f654c352cf9`. کد عوض نشده است. سند تصمیم `2ccb6b3` فقط خوانده شد و والد این شاخه نیست.

## ساخت زمینه

در `OrgChartPage` فقط یک `new PersonnelDbContext()` هست.

| محل | خط | عمر |
| --- | --- | --- |
| `ReloadAsync` | ۲۷ | `await using`. از شروع بار تا پایان `try`، در موفقیت و در خطا |
| فیلد صفحه | ۱۴–۱۸ | factory است، نه زمینه. فقط بازگشت خط ۷۵ آن را به `DepartmentsPage` می‌دهد |
| `Zoom_Changed` | ۶۹–۷۲ | پایگاه ندارد |
| `Back_Click` | ۷۴–۷۵ | زمینه چارت نمی‌سازد |

`Unloaded` نیست. زمینه فیلد صفحه نیست. اگر صفحه وسط `await` از درخت برود، همان `await using` وقتی عملیات تمام یا خطا شود زمینه را می‌بندد. لغو با بستن صفحه تعریف نشده است.

`new PersonnelDbContext()` اگر خودش خطا بدهد، زمینه‌ای برای بستن نمی‌ماند.

## عملیات روی همان زمینه

همه داخل یک `ReloadAsync` و پشت سر هم:

| ترتیب | خط | کار |
| --- | --- | --- |
| ۱ | ۲۸ | `new DepartmentService(db)` و `EnsureHeadquartersAsync` |
| ۲ | ۲۹ و ۳۸–۵۱ | `LoadDepartmentsAsync`: `AsNoTracking` روی `Departments` |
| ۳ | ۲۹ و ۵۳–۶۷ | `LoadPeopleAsync`: `AsNoTracking` روی `EmployeeSupplements` |
| ۴ | ۳۰ | `OrgChartLayout.Build` و `Board.Show`. پایگاه ندارد |

`EnsureHeadquartersAsync` در `DepartmentService.cs` ۳۷–۴۹ ممکن است یک `Add` و یک `SaveChangesAsync` بزند. مقدار برگشتی در صفحه دور ریخته می‌شود. سرویس با `ownsContext: false` ساخته می‌شود (سازنده ۲۷–۳۰) و `Dispose` سرویس صدا زده نمی‌شود. بستن زمینه با `await using` صفحه است، نه با `DepartmentService.Dispose` خط ۳۵۹–۳۶۲.

`LookupCache` در این صفحه نیست. `OrgChartLayout` فقط ورودی حافظه می‌گیرد (`OrgChartLayout.cs` ۳۸).

## بار، تازه‌سازی، بازگشت

XAML دکمه تازه‌سازی ندارد. تنها بار، `Loaded` خط ۲۰ است. `GetPage` در `MainWindow.xaml.cs` ۴۹–۵۶ نمونه را با کلید `orgchart` نگه می‌دارد. ورود دوباره از منو همان نمونه است (خط ۲۱۲). هر بار که `Loaded` دوباره اجرا شود، `ReloadAsync` دیگری شروع می‌شود. هر کدام زمینه خودش را دارد. دو بار هم‌زمان روی یک زمینه نیست. دو `EnsureHeadquartersAsync` هم‌زمان می‌توانند هر دو ستاد را نیابند و هر دو درج کنند. قفلی در کد نیست.

بازگشت صفحه چارت، `GoBack` فریم نیست. صفحه تازه `DepartmentsPage` می‌سازد و factory را می‌دهد (۷۴–۷۵). دکمه فریم `MainWindow` خط ۱۲۴–۱۲۸ جداست و این صفحه آن را صدا نمی‌زند.

## فراخوان‌ها

| محل | خط | آرگومان |
| --- | --- | --- |
| `MainWindow.xaml.cs` | ۲۱۲ | `new OrgChartPage(_dbContextFactory)` داخل `GetPage` |
| `DepartmentsPage.xaml.cs` | ۱۱۹ | `new OrgChartPage(_dbContextFactory)` |

`DepartmentDetailPage.xaml.cs` ۳۳۸–۳۴۷ همان دو متد ایستا را با `new PersonnelDbContext()` خودش صدا می‌زند. زمینه صفحه چارت را شریک نمی‌کند. `EnsureHeadquartersAsync` آنجا نیست.

## زمینه مشترک لازم است؟

نه به شکل ذخیره کارمند. سه مرحله پشت سر هم هستند. خواندن‌ها `AsNoTracking` هستند و موجودیت برگشتی ستاد را مصرف نمی‌کنند. اگر `SaveChanges` ستاد تمام شده باشد، خواندن بعدی حتی روی زمینه دیگر همان ردیف ذخیره‌شده را می‌بیند. اشتراک امروز فقط به این دلیل است که هر سه در یک `await using` هستند.

## حالت خطا و بستن صفحه

استثنا بعد از ساخته شدن زمینه، قبل از `catch` خط ۳۲–۳۵، توسط `await using` بسته می‌شود. `catch` فقط پیام را روی بورد می‌گذارد. زمینه روی صفحه نمی‌ماند.
