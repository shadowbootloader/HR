# بازبینی عمر factory

درخت خوانده‌شده: `5794c0da9198a16f200088dccea559831ede4ac9`. نقصی دیده نشد.

## EducationInfo

`AddEmployeePage.xaml` خط ۳۵ کنترل را `PersonalEducationInfo` نامیده است. سازنده صفحه خط ۴۲ `InitializeComponent` را صدا می‌زند و خط ۴۳ `PersonalEducationInfo.DbContextFactory = _dbContextFactory` را می‌گذارد. `Loaded` صفحه خط ۴۵ ثبت می‌شود، پس مقداردهی قبل از آن است.

ویژگی داخلی در `EducationInfo.xaml.cs` خط ۲۱–۲۶ است. سازنده کنترل خط ۳۱ هنوز بی‌آرگومان است و خط ۴۶ `Loaded` را ثبت می‌کند.

`FillProvincesAsync` خط ۶۸–۶۹ اگر factory تهی باشد `InvalidOperationException` می‌دهد. `try` خط ۷۱ است، پس این بررسی بیرون `catch` خط ۸۳ است. خط ۷۳ `new GeoService(_dbContextFactory)` است.

`FillCitiesAsync` خط ۹۱–۹۲ همان بررسی را قبل از انتخاب استان و قبل از `try` خط ۱۰۴ دارد. خط ۱۰۶ همان سازنده factory است.

## چهار کنترل تنبل

هر کدام سازنده اجباری دارند و تهی بودن را با `ArgumentNullException` قبل از `InitializeComponent` رد می‌کنند:

| کلاس | فیلد | سازنده | ساخت GeoService |
| --- | --- | --- | --- |
| `TripAbroad` | خط ۱۶ | خط ۲۰–۲۲ | خط ۳۴ |
| `Citizenship` | خط ۱۵ | خط ۱۹–۲۱ | خط ۳۴ |
| `ForeignCooperation` | خط ۱۵ | خط ۱۹–۲۱ | خط ۳۴ |
| `ForeignRelatives` | خط ۱۵ | خط ۱۹–۲۱ | خط ۳۴ |

`GetOrCreate` این factory صفحه را می‌دهد: تابعیت خط ۱۴۸، همکاری خارجی خط ۱۵۱، بستگان خط ۱۵۲، سفر خط ۱۶۳. `_dbContextFactory` صفحه خط ۳۴ است و در سازنده صفحه خط ۴۱ تهی را رد می‌کند.

## بازگشت پنهان

در این هفت فایل `new GeoService()`، `new PersonnelDbContext()`، `App.Services`، و `MainWindow` هیچ تطبیقی ندارند. تنها ساخت‌ها `new GeoService(_dbContextFactory)` در خط‌های بالا هستند.
