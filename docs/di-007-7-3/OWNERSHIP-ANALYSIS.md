# مالکیت

## پنج کنترل

هر کدام برای یک خواندن یک `GeoService` بی‌آرگومان می‌سازند. آن سازنده زمینه را می‌سازد و `_ownsContext` را true می‌گذارد. `using` سرویس را می‌بندد و `Dispose` سرویس زمینه را می‌بندد. استثنا داخل `try` هم `using` را اجرا می‌کند. `catch` خالی فقط لیست را خالی یا روی «—» می‌گذارد.

این مسیر factory صفحه را نمی‌بیند. مهاجرت به `new GeoService(factory)` ممکن است، چون صفحه از قبل `IDbContextFactory<PersonnelDbContext>` دارد و کنترل لازم نیست `MainWindow` یا `App.Services` را ببیند. در حالت factory، `using` سرویس زمینه را نگه نمی‌دارد. هر متد عمومی زمینه خودش را می‌سازد و می‌بندد. برای این کنترل‌ها هر `using` فقط یک متد صدا می‌زند (`GetProvincesAsync`، `GetCitiesAsync`، یا `GetCountriesAsync`)، پس شمار زمینه همان یک بار امروز است.

ترتیب بار باید بماند. `EducationInfo` هنوز اول lookup تحصیلی و بعد استان. `TripAbroad` هنوز اول کشور و بعد نوع حمل. `ForeignCooperation` هنوز کشور قبل از نوع مرکز.

## LookupResolver و زمینه مشترک

`LoadAsync` خط ۲۷–۳۰ زمینه را می‌گیرد و بعد از `LookupCache.GetAsync` resolver را می‌سازد. اگر `GetAsync` پرتاب شود، resolver ساخته نمی‌شود و زمینه پیش صفحه می‌ماند تا همان `catch` بسته شود.

`GeoService(db)` خط ۲۴ زمینه را قرض می‌گیرد. `Dispose` سرویس geo آن زمینه را نمی‌بندد. بعدش `_db.Dispose()` همان نمونه را می‌بندد. بستن دوباره پیش نمی‌آید.

متدهای جغرافیایی resolver خط ۷۰–۹۴ همان `_geo` را صدا می‌زنند: `ResolveLocationNodeAsync`، `FindCountryNodeAsync`، `FindCountryAsync`، `FindLocationNodeByNameAsync`، `FindLocationNameByNodeAsync`، `FindCountryNameByIdAsync`. در حالت قرضی همه روی زمینه `LoadAsync` هستند.

این قرارداد عوض نشود. دلیل: ذخیره کارمند زمینه دیگری در `new EmployeeService()` خط ۲۵۶ دارد. زمینه lookup فقط نگاشت و خواندن جغرافیا است. اگر geo داخل resolver به factory برود، خواندن جغرافیا از زمینه تحویل‌شده به `LoadAsync` جدا می‌شود، `Dispose` خط ۱۰۰ دیگر با مالکیت false جور نیست مگر geo در حالت factory زمینه فیلد نداشته باشد، و آزمون یا فراخوانی که همان `db` را برای دیدن کوئری جغرافیا داده است رفتارش عوض می‌شود. سودش برای پنج کنترل لازم نیست. صفحه همین حالا factory را فقط برای ساخت `lookupDb` به کار می‌برد.

اثر ندادن factory به resolver: پنج کنترل می‌توانند factory بگیرند و resolver قرضی بماند.
