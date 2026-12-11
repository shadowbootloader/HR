# TASK-DI-007.7.4

والد: `65ade06cee2b22d3b48887fb4ad311896a7c4d97`. این شاخه push نمی‌شود.

`EducationInfo` در XAML نام `PersonalEducationInfo` گرفت. ویژگی داخلی `DbContextFactory` بعد از `InitializeComponent` و قبل از `Loaded` از factory صفحه پر می‌شود. `FillProvincesAsync` و `FillCitiesAsync` اگر factory تهی باشد بیرون از `catch` با `InvalidOperationException` می‌ایستند و `new GeoService(factory)` می‌سازند. ترتیب lookup تحصیلی و بعد استان مانده است.

`TripAbroad`، `Citizenship`، `ForeignCooperation`، و `ForeignRelatives` سازنده اجباری factory دارند. `null` یعنی `ArgumentNullException`. `GetOrCreate` همان factory صفحه را می‌دهد، قبل از اضافه شدن به `DataContainerST`. ترتیب ساخت بخش‌ها، اضافه شدن به درخت، و `Loaded` عوض نشده است. کشورها با `new GeoService(factory)` خوانده می‌شوند. سفر هنوز کشور را قبل از نوع حمل می‌خواند. همکاری خارجی دو `try` جدا دارد. تابعیت و بستگان همان یک خواندن کشور را دارند.

هیچ‌کدام `new GeoService()` یا `new PersonnelDbContext()` ندارند. `App.Services` و `MainWindow` از کنترل صدا زده نمی‌شود.

`LookupResolver`، `GeoService`، و `LookupCache` در diff نسبت به والد خالی‌اند.

`HR.Tests` به پروژه WPF ارجاع ندارد. ارجاع اضافه نشد، پس آزمون واحد این کنترل‌ها نوشته نشد.
