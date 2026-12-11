# توصیه

حکم: **ARCHITECT DECISION REQUIRED**

پیاده‌سازی تا جواب دو بند PENDING شروع نشود.

## محدوده پیشنهادی، بعد از تصویب

1. `EducationInfo`: ویژگی داخلی factory مثل `BasicInfo`. در `AddEmployeePage.xaml` خط ۳۵ `x:Name` داده شود. در سازنده صفحه، کنار خط ۴۳، همان ویژگی از `_dbContextFactory` پر شود. `FillProvincesAsync` خط ۶۱ و `FillCitiesAsync` خط ۹۱ به‌جای `new GeoService()` از `new GeoService(factory)` استفاده کنند. ترتیب `EducationInfo_Loaded` خط ۴۴–۴۷ بماند.

2. `GetOrCreate`: سازنده `Citizenship`، `ForeignCooperation`، `ForeignRelatives`، و `TripAbroad` آرگومان factory بگیرد. تنها محل ساخت خط‌های ۱۴۷، ۱۵۰، ۱۵۱ و ۱۶۲ است. `Loaded` هر کدام بعد از پیوستن به درخت است، پس factory در سازنده به‌موقع است. هر کدام فقط `GetCountriesAsync` را با `new GeoService(factory)` صدا بزند. ترتیب `TripAbroad_Loaded` و دو `try` در `ForeignCooperation_Loaded` بماند.

3. `LookupResolver` عوض نشود. `new GeoService(db)` خط ۲۴، `Dispose` خط ۹۶–۱۰۱، و `AggregateException` در صفحه خط ۹۱–۱۰۵ و ۲۳۳–۲۴۷ بمانند.

## PENDING ARCHITECT APPROVAL

- تأیید همین تقسیم: ویژگی برای `EducationInfo`، سازنده برای چهار کنترل تنبل. اگر هر پنج ویژگی باشند، مقداردهی چهار تای تنبل باید قبل از `Children.Add` خط ۱۳۲ باشد.
- اگر factory تهی بود، `new GeoService()` زده نشود و همان `catch` خالی لیست را خالی بگذارد. نشان دادن خطا بیرون از `catch` رفتار صفحه را عوض می‌کند و اینجا انتخاب نشده است.
- جدا کردن geo داخل `LookupResolver` از زمینه `LoadAsync` تصویب نشده و در این محدوده نیست.
