# TASK-DI-007.6

والد: `6e9cb938a0720db960cfcc92c6511e6802ce76fa`. این شاخه push نمی‌شود.

## فایل‌ها

- `HR.Core/Services/Data/DashboardService.cs`
- `HR/Pages/DashboardPage.xaml.cs`
- `HR.Tests/DashboardServiceFactoryLifetimeTests.cs`
- `docs/di-007-6/REPORT.md`

`ProfileCompletenessReader`، `GeoService`، `LookupService`، و `ApplyRosterMetricsAsync` عوض نشده‌اند. XAML عوض نشده است.

## طرح

سازنده جدید `DashboardService(IDbContextFactory<PersonnelDbContext>)` در خط ۲۴–۳۱ یک بار `CreateDbContext` می‌زند و نتیجه را در همان فیلد `_db` می‌گذارد. `_ownsContext` در این مسیر true است. factory در فیلد ذخیره نمی‌شود و `Dispose` آن را نمی‌بندد.

سازنده بی‌آرگومان و سازنده `PersonnelDbContext?` خط ۱۱–۲۲ همان متن قبلی‌اند. `GetAsync` هنوز هر هفت اجرا را روی `_db` می‌زند. خط ۹۱ همچنان `new ProfileCompletenessReader(_db)` است و خواننده مالک زمینه نیست. `Dispose` خط ۱۲۸ فقط اگر `_ownsContext` باشد زمینه را می‌بندد.

`DashboardPage.LoadAsync` خط ۳۷ همان `using` را دارد و سرویس را با `_dbContextFactory` موجود صفحه می‌سازد. `App.Services` به کار نرفته است.

اگر factory تهی باشد سازنده `ArgumentNullException` می‌دهد، مثل سازنده‌های factory در `LeaveService` و `AuthService`.

## آزمون

`HR.Tests` به پروژه WPF ارجاع ندارد، پس خود `DashboardPage` آزمون واحد ندارد.

سه آزمون بدون `HR_TEST_SQL` و بدون `SqlServerFixture`:

- سازنده factory دقیقاً یک زمینه می‌سازد و factory را نمی‌بندد.
- `Dispose` سرویس همان زمینه را می‌بندد. `GetAsync` بعد از آن `ObjectDisposedException` می‌دهد و factory دوباره صدا زده نمی‌شود.
- سازنده قرضی بعد از `Dispose` سرویس زمینه را زنده می‌گذارد (`DisposeCalls` صفر).

`DashboardFlowTests` دست نخورده و بدون SQL همچنان skip است. هفت کوئری `GetAsync` روی SQL اجرا نشدند؛ اشتراک زمینه از این است که بدنه `GetAsync` عوض نشده و هر دو مسیر مالک و قرضی همان فیلد `_db` را می‌خوانند.

## اعتبارسنجی

`dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`: موفق، ۰ هشدار، ۰ خطا.

`dotnet test` بدون `HR_TEST_SQL`: Failed 0، Passed 131، Skipped 16، Total 147. پایه قبلی 128 / 16 / 0 بود. سه آزمون جدید اضافه‌اند. شانزده skip همان آزمون‌های SQL هستند.

`git diff --check` خروجی خالی داشت.
