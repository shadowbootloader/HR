# تصمیم‌ها

1. بسته DI فقط روی پروژه `HR` و نسخه `10.0.15`، هم‌تراز EF Core 10.0.15. `HR.Core` به `Microsoft.Extensions.DependencyInjection` ارجاع مستقیم نگرفت.
2. ثبت با `AddDbContextFactory` و آرگومان صریح `ServiceLifetime.Singleton`. options همان `PersonnelConnection.Resolve` و `UseHierarchyId`.
3. ثبت scoped خود `PersonnelDbContext` که متد EF اضافه می‌کند حذف شد تا ریشه برنامه یک زمینه مشترک نداشته باشد. این حذف داخل `AppComposition` است و call siteهای قدیمی را عوض نمی‌کند.
4. `StartupUri` وجود ندارد و اضافه نشد. ساخت پنجره همان `ShowLogin` ماند. provider قبل از آن و قبل از `base.OnStartup` ساخته می‌شود.
5. آزمون `ReferenceEquals` به مخزن اضافه نشد. شواهدش بیرون از commit است و در `TEST-RESULTS.md` آمده است.
6. هیچ صفحه‌ای از `App.Services` استفاده نمی‌کند. مسیرهای `new` عمداً زنده ماندند.
