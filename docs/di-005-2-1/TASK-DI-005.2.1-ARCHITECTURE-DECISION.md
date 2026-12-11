# TASK-DI-005.2.1 — تصمیم معماری

وضعیت: **CANCELLED — NO CODE CHANGE**. کدی عوض نشده است. مبنای DI-005.2 همان `9006d5af61e60ae047cb2989729b9f654c352cf9` روی `di-005-2/leavewindow-factory-lifetime` می‌ماند. شاخه کد برای این پاکسازی ساخته نشد.

## تصمیم معمار

گزینه ۱ تصویب شد.

- factory در `OrgChartPage` می‌ماند و سازنده فعلی آن حفظ می‌شود.
- factory در مسیر بازگشت از `OrgChartPage` به `DepartmentsPage` حمل می‌شود.
- سازنده بدون factory برای `DepartmentsPage` اضافه نمی‌شود. ناوبری نباید صفحه‌ای بسازد که factory لازم برای صفحه‌های بعدی را ندارد.
- رفتار فعلی دکمه بازگشت و ساخت `DepartmentsPage` عوض نمی‌شود.
- ناوبری `Frame` و رفتار بازگشت عوض نمی‌شود.
- بارگذاری چارت در `OrgChartPage` با `new PersonnelDbContext()` موضوع جداست و در این وظیفه عوض نمی‌شود. اگر لازم باشد باید در وظیفه‌ای جدا بررسی شود.
- وضعیت DI-005.2.1: لغو شده، بدون تغییر کد. شاخه یا commit کد لازم نیست. commit `9006d5af61e60ae047cb2989729b9f654c352cf9` مبنای DI-005.2 می‌ماند.

## شواهد توقف

| محل | خط | چه می‌گوید |
| --- | --- | --- |
| `HR/Pages/OrgChartPage.xaml.cs` | ۱۴–۱۸ | فیلد `_dbContextFactory` و سازنده‌ای که همان factory را می‌گیرد |
| `HR/Pages/OrgChartPage.xaml.cs` | ۲۷–۲۹ | بار چارت با `new PersonnelDbContext()`، جدا از فیلد factory |
| `HR/Pages/OrgChartPage.xaml.cs` | ۷۴–۷۵ | بازگشت: `new DepartmentsPage(_dbContextFactory)` |
| `HR/Pages/DepartmentsPage.xaml.cs` | ۲۷–۲۹ | تنها سازنده، factory را اجباری می‌کند. سازنده بی‌آرگومان نیست |
| `HR/Pages/DepartmentsPage.xaml.cs` | ۱۱۲ | همان factory به `DepartmentDetailPage` می‌رسد |
| `HR/Pages/DepartmentsPage.xaml.cs` | ۱۱۹ | ساخت `OrgChartPage` با factory |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | ۳۱۴ | ردیف کارکنان همان factory را می‌گیرد |
| `HR/Pages/MainWindow.xaml.cs` | ۲۱۲ | ساخت `OrgChartPage` با factory |

اگر فیلد از چارت حذف شود، بازگشت یا باید `new DepartmentsPage()` بزند که کامپایل نمی‌شود، یا factory را به فهرست دپارتمان و بعد به ردیف کارکنان نمی‌رساند.

## گزینه‌ها

| گزینه | معنی | نتیجه |
| --- | --- | --- |
| ۱ | factory روی `OrgChartPage` بماند تا بازگشت آن را به `DepartmentsPage` بدهد | **تصویب شد.** زنجیره تا ردیف کارکنان نمی‌شکند و سازنده فعلی می‌ماند |
| ۲ | سازنده بدون factory برای `DepartmentsPage` | رد شد. آن صفحه factory لازم برای صفحه‌های بعدی را ندارد |
| ۳ | بازگشت بدون ساخت `DepartmentsPage`، مثلاً برگشت در `Frame` | رد شد. رفتار بازگشت و ناوبری `Frame` عوض می‌شود |

## کار معوق، تصمیم‌نگرفته و اجرا نشده

بار چارت در `OrgChartPage.xaml.cs` خطوط ۲۷–۲۹ هنوز `new PersonnelDbContext()` است. این پاکسازی آن را عوض نکرد. بررسی جداگانه آن برای وظیفه دیگری مانده است و اینجا تصویب یا انجام نشده است.
