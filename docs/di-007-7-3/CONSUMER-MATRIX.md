# مصرف‌کننده‌های GeoService

والد: `65ade06cee2b22d3b48887fb4ad311896a7c4d97`. کد عوض نشده است.

همه از `AddEmployeePage` می‌آیند. آن صفحه فیلد `_dbContextFactory` خط ۳۴ و سازنده خط ۳۹–۴۳ را دارد. `MainWindow` را صدا نمی‌زنند و `App.Services` را نمی‌خوانند.

| مصرف‌کننده | ساخت | زمینه | مالک | Dispose | factory روی همین مسیر |
| --- | --- | --- | --- | --- | --- |
| `EducationInfo` | `new GeoService()` خط ۶۱ و ۹۱ | سازنده بی‌آرگومان، `new PersonnelDbContext()` داخل سرویس | سرویس مالک زمینه است. `using` در کنترل مالک سرویس است | `using` هر دو را می‌بندد. `catch` خالی خط ۷۱ و ۹۸ بعد از `using` است | صفحه factory دارد. کنترل در XAML است و نام ندارد، پس امروز نمی‌گیرد |
| `TripAbroad` | `new GeoService()` خط ۳۰ | همان | همان | `using` داخل `try` خط ۲۸–۴۲ | صفحه factory دارد. کنترل را کد می‌سازد و factory نمی‌دهد |
| `Citizenship` | `new GeoService()` خط ۳۰ | همان | همان | `using` داخل `try` خط ۲۸–۴۰ | همان |
| `ForeignCooperation` | `new GeoService()` خط ۳۰ | همان | همان | `using` داخل `try` خط ۲۸–۴۲ | همان |
| `ForeignRelatives` | `new GeoService()` خط ۳۰ | همان | همان | `using` داخل `try` خط ۲۸–۴۰ | همان |
| `LookupResolver` | `new GeoService(db)` خط ۲۴ | زمینه ورودی `LoadAsync` | `ownsContext` پیش‌فرض false. resolver مالک زمینه است | `Dispose` خط ۹۶–۱۰۱ اول `_geo.Dispose()` سپس `_db.Dispose()`. geo زمینه را نمی‌بندد | صفحه factory دارد و با آن `lookupDb` را می‌سازد. resolver factory جدا نمی‌گیرد |

## مسیر هر کنترل

`EducationInfo` در `AddEmployeePage.xaml` خط ۳۵–۳۷ بدون `x:Name` است. سازنده‌اش خط ۲۲–۳۸ `Loaded` را ثبت می‌کند. `EducationInfo_Loaded` خط ۴۰–۴۷ اول دو `LookupBinder` و بعد `FillProvincesAsync`. تغییر استان خط ۵۰–۵۲ `FillCitiesAsync` را صدا می‌زند. هر بار یک `GeoService` تازه است.

چهار کنترل دیگر در XAML صفحه نیستند. `AddEmployeePage.GetOrCreate` خط ۱۳۸–۱۶۷ آن‌ها را با سازنده بی‌آرگومان می‌سازد: تابعیت خط ۱۴۷، همکاری خارجی خط ۱۵۰، بستگان خط ۱۵۱، سفر خط ۱۶۲. `LoadRemainingSectionsAsync` خط ۱۲۲–۱۳۵ این را از `AddEmployeePage_Loaded` خط ۵۹ صدا می‌زند و بعد کنترل را به `DataContainerST` اضافه می‌کند. `Loaded` کنترل بعد از اضافه شدن به درخت اجرا می‌شود.

`TripAbroad_Loaded` خط ۲۴–۴۰ اول کشورها و بعد `LookupBinder` نوع حمل را پر می‌کند. `ForeignCooperation_Loaded` خط ۲۴–۵۶ کشورها را در `try` اول و نوع مرکز را در `try` دوم از `LookupCache` می‌خواند.

## LookupResolver

تنها فراخوان `LoadAsync`: `AddEmployeePage.LoadEmployeeForEditAsync` خط ۸۵–۱۱۱ و `SaveBtn_Click` خط ۲۲۷–۲۵۱.

صفحه `lookupDb` را با `_dbContextFactory.CreateDbContext()` می‌سازد. اگر `LoadAsync` قبل از برگرداندن resolver پرتاب شود، صفحه `DisposeAsync` می‌زند. اگر بستن هم پرتاب شود، `AggregateException` با `loadException` به‌عنوان اولین استثنای درونی ساخته می‌شود و متنش `LookupResolver loading failed and DbContext disposal also failed.` است. اگر بستن موفق باشد، `throw;` همان خطای بار را پرتاب می‌کند. در موفقیت، `using (lookups)` مالک resolver است و resolver مالک `lookupDb`.
