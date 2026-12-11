# TASK-DI-006.2 — پیاده‌سازی

والد: `9006d5af61e60ae047cb2989729b9f654c352cf9`. شاخه `di-006-2/orgchart-factory-lifetime` از همان ساخته شد، نه از `fb29e79`. قبل از شروع درخت پاک بود. هش این commit داخل فایل نیست.

فقط `HR/Pages/OrgChartPage.xaml.cs` عوض شد. `DepartmentDetailPage`، `DepartmentsPage`، `MainWindow`، XAML، `AppComposition`، `LookupCache`، `LeaveService`، و `AuthService` دست نخوردند.

بار در `ReloadAsync` خط ۳۰: `await using var db = _dbContextFactory.CreateDbContext()`. همان زمینه خط ۳۱ ستاد و خط ۳۲ دپارتمان‌ها و افراد را می‌پوشاند. `new PersonnelDbContext()` از بار حذف شد. زمینه فیلد صفحه نیست.

نگهبان خطوط ۲۶–۲۷ قبل از هر `await` روشن می‌شود. بار دوم همان نمونه تا پایان بار اول برمی‌گردد. `finally` خطوط ۳۹–۴۲ در موفقیت و در خطا آن را خاموش می‌کند. شمارنده نسل و لغو اضافه نشد.

بازگشت خط ۸۱–۸۲ همان `new DepartmentsPage(_dbContextFactory)` است. زوم خط ۷۶–۷۹ پایگاه ندارد. `catch` خط ۳۵–۳۸ همان پیام استثنا را روی بورد می‌گذارد.

`EnsureHeadquartersAsync` و ترتیب آن عوض نشده است. اسکیما نیست.

محدودیت: دو نمونه صفحه، یا دو فرآیند، هنوز می‌توانند هم‌زمان ستاد مرکزی را درج کنند. نگهبان فقط بار هم‌زمان روی یک نمونه را نادیده می‌گیرد.
