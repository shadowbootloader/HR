# نتیجه آزمون

`HR_TEST_SQL` تنظیم نبود. `SqlServerFixture` اجرا نشد.

`dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`: موفق، ۰ هشدار، ۰ خطا.

`dotnet test` بدون آن متغیر: Failed 0، Passed 138، Skipped 16، Total 154. پایه قبلی 131 / 16 / 0 بود. هفت آزمون جدید `GeoServiceFactoryLifetimeTests` اضافه‌اند. شانزده skip همان آزمون‌های SQL هستند.

آزمون‌های جدید:

- سازنده factory زمینه‌ای نمی‌سازد و `Dispose` سرویس factory را نمی‌بندد.
- ورودی خالی برای کشور، گره کشور، حل مکان، نام مکان، و گره تهی، `CreateDbContext` نمی‌زند.
- نه متد عمومی که کوئری دارند هر کدام دقیقاً یک زمینه می‌سازند. کوئری آفلاین با خطای مدل `HierarchyId` می‌افتد، بعد زمینه بسته می‌شود، و factory بسته نمی‌شود. این خواندن موفق داده نیست.
- `Dispose` سرویس در حالت factory عملیات بعدی را از ساخت زمینه تازه باز نمی‌دارد.
- سازنده بی‌آرگومان بعد از `Dispose` روی `GetCountriesAsync` و `GetProvincesAsync` خطای `ObjectDisposedException` می‌دهد. اتصال باز نشد، چون زمینه بسته‌شده قبل از پیکربندی اتصال خطا می‌دهد.
- زمینه قرضی بعد از `Dispose` سرویس زنده است. زمینه با `ownsContext: true` با سرویس بسته می‌شود.

شاخه دوم `GetChildrenAsync` و خواندن موفق ردیف Geo آفلاین پوشش داده نشد.
