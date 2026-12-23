# نتیجه آزمون

`HR_TEST_SQL` تنظیم نبود. `SqlServerFixture` اجرا نشد.

`dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`: موفق، ۰ هشدار، ۰ خطا.

`dotnet test --no-build`: Failed 0، Passed 146، Skipped 16، Total 162. پایه ۱۳۸ / ۱۶ / ۰ بود. هشت آزمون `EmployeeServiceFactoryLifetimeTests` اضافه شد.

آنچه آفلاین ثابت شد: سازنده factory زمینه‌ای نمی‌سازد و factory را نمی‌بندد. خواندن یک زمینه می‌سازد و پس از خطای مدل `HierarchyId` می‌بندد. `SearchAsync` با نام خالی فقط یک زمینه می‌سازد، چون `GetAllAsync` را داخل همان عملیات صدا می‌زند. ایجاد و ویرایش با آرگومان تهی قبل از `SaveChanges` یک زمینه می‌سازند و می‌بندند. سازنده بی‌آرگومان بعد از `Dispose` خطای `ObjectDisposedException` می‌دهد. زمینه قرضی بسته نمی‌شود. زمینه با `ownsContext: true` بسته می‌شود.

آنچه آفلاین ثابت نشد: یک ذخیره موفق، commit واقعی، و رسیدن اجرا به `RecordSelfAssessmentAsync`. برای آن SQL لازم است. اشتراک زمینه خودارزیابی از کد است: خط ۲۴۵ و ۳۹۱ همان `Db` تراکنش را می‌گیرند. این ادعا با اجرای SQL ثابت نشده است.
