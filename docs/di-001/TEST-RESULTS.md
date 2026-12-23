# نتیجه آزمون

`HR_TEST_SQL` ست نبود. `SqlServerFixture` رد شد و به پایگاه `Personnel` وصل نشد.

`dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`

ساخت موفق. ۰ هشدار. ۰ خطا.

`dotnet test HR.slnx -p:EnableWindowsTargeting=true`

۹۴ قبول، ۱۶ ردشده، ۰ رد. مجموع ۱۱۰. پایه شناخته‌شده قبل از این کار همین بود: ۹۴ و ۱۶.

آزمون factory داخل `HR.Tests` نیست. دلیل: افزودن فایل آزمون از فهرست فایل‌های مجاز خارج بود. بررسی بدون commit در `/tmp/factorycheck` روی همان `AppComposition.Build` این را نشان داد و اتصال را باز نکرد (`State=Closed` برای هر دو):

- دو بار گرفتن `IDbContextFactory<PersonnelDbContext>`: `ReferenceEquals` درست (singleton)
- دو `CreateDbContextAsync`: `ReferenceEquals` نادرست
- `Dispose` هر دو، با `await using`، بدون استثنا
- `GetService<PersonnelDbContext>()` روی provider ریشه: null، چون ثبت scoped برداشته شده است

این بررسی جزو شمارش `dotnet test` نیست.
