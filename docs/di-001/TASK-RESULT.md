# TASK-DI-001 — نتیجه

وضعیت: انجام شد، در محدوده تأییدشده. هیچ مسیر `new PersonnelDbContext()` یا `new Service()` عوض نشد.

شاخه `di-001/composition-root-dbcontext-factory` از `6bbe264e6b18cec9a444f2f8a88ad814fd032bb6`. ریشه ترکیب در `HR/Composition/AppComposition.cs` است. `App.OnStartup` پیش از `ShowLogin` و پیش از `base.OnStartup`، `ServiceProvider` را می‌سازد و در `App.Services` نگه می‌دارد. `OnExit` همان provider را یک بار `Dispose` می‌کند.

`App.xaml` ویژگی `StartupUri` ندارد. پنجره‌ها فقط از `ShowLogin` ساخته می‌شوند: `LoginWindow` و بعد `MainWindow`. این مسیر عوض نشد. چون provider قبل از `base.OnStartup` آماده است، اگر بعداً `StartupUri` اضافه شود با provider خالی روبه‌رو نمی‌شود. امروز چنین ویژگی‌ای نیست و پنجره دومی از XAML باز نمی‌شود.

بسته افزوده‌شده، دقیق: `Microsoft.Extensions.DependencyInjection` نسخه `10.0.15`. این همان نسخه‌ای است که `Microsoft.EntityFrameworkCore` 10.0.15 از قبل به‌صورت گذرا به `HR.Core` می‌آورد. `AddDbContextFactory` از همان `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 می‌آید که در `HR.csproj` بود. `UseHierarchyId` از بسته موجود `Microsoft.EntityFrameworkCore.SqlServer.HierarchyId` 10.0.15 است. به `HR.Core` بسته DI اضافه نشد.

Factory با `ServiceLifetime.Singleton` ثبت شده است. تنظیم options عین `OnConfiguring` در حالت پیکربندی‌نشده است: `UseSqlServer(PersonnelConnection.Resolve(), sql => sql.UseHierarchyId())`. شرط `IsConfigured` و سازنده بی‌آرگومان `PersonnelDbContext` دست نخورده‌اند. چون options از factory پر می‌شود، `OnConfiguring` شاخه اتصال را دوباره اجرا نمی‌کند.

`AddDbContextFactory` علاوه بر factory، خود `PersonnelDbContext` را scoped هم ثبت می‌کند. حل کردن آن از provider ریشه، یک زمینه را به عمر فرآیند می‌چسباند. `AppComposition.Build` آن ثبت scoped را قبل از `BuildServiceProvider` برمی‌دارد. فقط factory می‌ماند. `AddDbContext` صدا زده نشده است.

آزمون `ReferenceEquals` به مجموعه `HR.Tests` اضافه نشد، چون فایل آزمون بیرون از سه فایل مجاز منبع بود و دستور کار می‌گفت در آن صورت متوقف شو و گزارش بده، نه اینکه فایل را اضافه کن. بررسی جدا، بیرون از مخزن و بدون commit، دو زمینه ساخت: factory هر دو بار همان نمونه بود، دو context یکی نبودند، وضعیت اتصال هر دو `Closed` بود، و `Dispose` بدون خطا تمام شد. هیچ کوئری و هیچ `Open`ای زده نشد. `HR_TEST_SQL` ست نبود.

ساخت با `-warnaserror`: ۰ هشدار، ۰ خطا. آزمون: ۹۴ قبول، ۱۶ ردشده، ۰ رد. همان پایه قبلی.
