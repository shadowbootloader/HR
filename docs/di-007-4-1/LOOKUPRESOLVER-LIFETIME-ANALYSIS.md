# عمر LookupResolver

`LookupResolver` زمینه را نمی‌سازد. `LoadAsync` خط ۲۷–۳۰ نمونه را می‌گیرد و با `LookupCache.GetAsync` در سازنده خصوصی خط ۲۰–۲۴ نگه می‌دارد. `GeoService` خط ۲۴ با همان زمینه و `ownsContext` پیش‌فرض false ساخته می‌شود. `GeoService.Dispose` خط ۱۶۶ زمینه را نمی‌بندد. `LookupResolver.Dispose` خط ۹۶–۱۰۱ اول geo و بعد خود زمینه را می‌بندد. پس بستن زمینه مال resolver است، نه geo.

عنوان‌ها از `LookupCache` می‌روند (`ByteFromTitleAsync` خط ۳۶، `IdFromTitleAsync` خط ۴۵). آن کش زمینه خودش را جدا می‌سازد. زمینه resolver برای جغرافیا است: `LocationByNameAsync`، `CountryAsync`، و برعکس در `ToProfileAsync` (`EmployeeMapper.cs` ۴۹۱–۴۹۳ و ۵۱۰–۵۲۸).

دو سایت صفحه یکی نیستند و به هم وصل نیستند.

| سایت | خط | کار | اشتراک |
| --- | --- | --- | --- |
| بار ویرایش | ۸۵ | `ToProfileAsync` بعد از `GetByIdAsync` | با زمینه `EmployeeService` خط ۷۵ یکی نیست. هر دو `using` تا پایان متد زنده‌اند، ولی دو نمونه جدا هستند |
| ذخیره | ۲۰۲ | `ToEntityAsync` قبل از `new EmployeeService()` خط ۲۰۸ | توضیح خط ۲۰۶–۲۰۷ می‌خواهد ذخیره زمینه تازه داشته باشد تا گراف ناموفق در تلاش بعدی نماند |

عمر لازم همان نگاشت است، نه عمر صفحه. بعد از `using`، resolver و زمینه‌اش بسته‌اند.

موفقیت: `using` متد `Dispose` را صدا می‌زند و زمینه بسته می‌شود.

خطا بعد از ساخته شدن resolver: `using` و `catch` صفحه (۸۹ یا ۲۴۵) زمینه را می‌بندند.

شکاف مالکیت: آرگومان `new PersonnelDbContext()` قبل از `await LoadAsync` ساخته می‌شود. اگر `LookupCache.GetAsync` داخل `LoadAsync` خطا بدهد، resolver برنمی‌گردد و صفحه `Dispose` زمینه را صدا نمی‌زند. این مسیر در کد بسته نیست.

`PENDING ARCHITECT APPROVAL`: اگر ساخت مستقیم با factory عوض شود، آیا همین شکاف هم باید با `try/finally` دور `LoadAsync` بسته شود. این ممیزی آن را اجرا نمی‌کند.
