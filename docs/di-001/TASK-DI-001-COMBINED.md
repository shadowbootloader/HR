# TASK-DI-001 — گزارش یکپارچه

این فایل متن کامل پنج سند `docs/di-001/` است.

---

# 1) TASK-RESULT

# TASK-DI-001 — نتیجه

وضعیت: انجام شد، در محدوده تأییدشده. هیچ مسیر `new PersonnelDbContext()` یا `new Service()` عوض نشد.

شاخه `di-001/composition-root-dbcontext-factory` از `6bbe264e6b18cec9a444f2f8a88ad814fd032bb6`. ریشه ترکیب در `HR/Composition/AppComposition.cs` است. `App.OnStartup` پیش از `ShowLogin` و پیش از `base.OnStartup`، `ServiceProvider` را می‌سازد و در `App.Services` نگه می‌دارد. `OnExit` همان provider را یک بار `Dispose` می‌کند.

`App.xaml` ویژگی `StartupUri` ندارد. پنجره‌ها فقط از `ShowLogin` ساخته می‌شوند: `LoginWindow` و بعد `MainWindow`. این مسیر عوض نشد. چون provider قبل از `base.OnStartup` آماده است، اگر بعداً `StartupUri` اضافه شود با provider خالی روبه‌رو نمی‌شود. امروز چنین ویژگی‌ای نیست و پنجره دومی از XAML باز نمی‌شود.

بسته افزوده‌شده، دقیق: `Microsoft.Extensions.DependencyInjection` نسخه `10.0.15`. این همان نسخه‌ای است که `Microsoft.EntityFrameworkCore` 10.0.15 از قبل به‌صورت گذرا به `HR.Core` می‌آورد. `AddDbContextFactory` از همان `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 می‌آید که در `HR.csproj` بود. `UseHierarchyId` از بسته موجود `Microsoft.EntityFrameworkCore.SqlServer.HierarchyId` 10.0.15 است. به `HR.Core` بسته DI اضافه نشد.

Factory با `ServiceLifetime.Singleton` ثبت شده است. تنظیم options عین `OnConfiguring` در حالت پیکربندی‌نشده است: `UseSqlServer(PersonnelConnection.Resolve(), sql => sql.UseHierarchyId())`. شرط `IsConfigured` و سازنده بی‌آرگومان `PersonnelDbContext` دست نخورده‌اند. چون options از factory پر می‌شود، `OnConfiguring` شاخه اتصال را دوباره اجرا نمی‌کند.

`AddDbContextFactory` علاوه بر factory، خود `PersonnelDbContext` را scoped هم ثبت می‌کند. حل کردن آن از provider ریشه، یک زمینه را به عمر فرآیند می‌چسباند. `AppComposition.Build` آن ثبت scoped را قبل از `BuildServiceProvider` برمی‌دارد. فقط factory می‌ماند. `AddDbContext` صدا زده نشده است.

آزمون `ReferenceEquals` به مجموعه `HR.Tests` اضافه نشد، چون فایل آزمون بیرون از سه فایل مجاز منبع بود و دستور کار می‌گفت در آن صورت متوقف شو و گزارش بده، نه اینکه فایل را اضافه کن. بررسی جدا، بیرون از مخزن و بدون commit، دو زمینه ساخت: factory هر دو بار همان نمونه بود، دو context یکی نبودند، وضعیت اتصال هر دو `Closed` بود، و `Dispose` بدون خطا تمام شد. هیچ کوئری و هیچ `Open`ای زده نشد. `HR_TEST_SQL` ست نبود.

ساخت با `-warnaserror`: ۰ هشدار، ۰ خطا. آزمون: ۹۴ قبول، ۱۶ ردشده، ۰ رد. همان پایه قبلی.

---

# 2) FILES-CHANGED

# فایل‌های عوض‌شده

منبع، فقط این سه تا:

- `HR/Composition/AppComposition.cs` تازه
- `HR/App.xaml.cs` نگهداری provider، ساخت قبل از ورود، بستن در خروج
- `HR/HR.csproj` بسته `Microsoft.Extensions.DependencyInjection` 10.0.15

گزارش‌ها در `docs/di-001/` هستند و کد اجرایی نیستند.

`HR.Core`، `HR/Pages`، `HR/Controls`، XAML، موجودیت، و اسکریپت SQL فرق ندارند.

اثبات در برابر `6bbe264e6b18cec9a444f2f8a88ad814fd032bb6`: `git diff --name-only` بعد از commit فقط همین سه فایل منبع به‌علاوه `docs/di-001/` را نشان می‌دهد.

---

# 3) TEST-RESULTS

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

---

# 4) DECISIONS

# تصمیم‌ها

1. بسته DI فقط روی پروژه `HR` و نسخه `10.0.15`، هم‌تراز EF Core 10.0.15. `HR.Core` به `Microsoft.Extensions.DependencyInjection` ارجاع مستقیم نگرفت.
2. ثبت با `AddDbContextFactory` و آرگومان صریح `ServiceLifetime.Singleton`. options همان `PersonnelConnection.Resolve` و `UseHierarchyId`.
3. ثبت scoped خود `PersonnelDbContext` که متد EF اضافه می‌کند حذف شد تا ریشه برنامه یک زمینه مشترک نداشته باشد. این حذف داخل `AppComposition` است و call siteهای قدیمی را عوض نمی‌کند.
4. `StartupUri` وجود ندارد و اضافه نشد. ساخت پنجره همان `ShowLogin` ماند. provider قبل از آن و قبل از `base.OnStartup` ساخته می‌شود.
5. آزمون `ReferenceEquals` به مخزن اضافه نشد. شواهدش بیرون از commit است و در `TEST-RESULTS.md` آمده است.
6. هیچ صفحه‌ای از `App.Services` استفاده نمی‌کند. مسیرهای `new` عمداً زنده ماندند.

---

# 5) NEXT-TASK

# کار بعدی

وضعیت: **Proposed — pending senior-architect approval**.

`TASK-DI-002`: فقط `LoginWindow` به‌جای فیلد `new AuthService()` از `IDbContextFactory<PersonnelDbContext>` یک context برای عمر همان پنجره گفتگو بگیرد، `AuthService` را با آن context و `ownsContext: false` بسازد، و در `Closed` هر دو را ببندد. `UsersPage` و بقیه `new AuthService()`ها در این کار نمانند تا این یک پنجره ثابت شود.

معیار: ورود، ساخت مدیر اولیه، و قفل همان پیام‌های امروز را بدهند. `HR_TEST_SQL` ست نشود. `LookupCache`، `LeaveWindow`، و سازنده بی‌آرگومان `PersonnelDbContext` دست نخورند.

تا این تأیید، DI-002 شروع نشود.
