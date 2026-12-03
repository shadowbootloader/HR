# TASK-DI-001 — ریشه ترکیب و factory زمینه، بدون تعویض call site

وضعیت: **Proposed — pending senior-architect approval**. این تعریف آماده صدور است. تا تأیید معمار اجرا نشود.

## هدف

فرآیند WPF یک `IServiceProvider` داشته باشد که `IDbContextFactory<PersonnelDbContext>` بسازد. هیچ صفحه، کنترل، سازنده سرویس، یا آزمون موجودی رفتارش عوض نشود. مسیر `new PersonnelDbContext()` و `new XService()` سر جایش بماند.

## زمینه

`App.OnStartup` در `HR/App.xaml.cs` فقط ورود و پنجره اصلی را باز می‌کند. `PersonnelDbContext.OnConfiguring` اگر options خالی باشد `PersonnelConnection.Resolve()` و `UseHierarchyId` را می‌گذارد. بسته DI در هیچ پروژه‌ای نیست.

## محدوده

- افزودن `Microsoft.Extensions.DependencyInjection` و در صورت نیاز بسته factory متعلق به EF Core، فقط به پروژه `HR`. نسخه را با EF Core 10.0.15 همان راه‌حل هم‌خوان کنید. به `HR.Core` بسته DI اضافه نکنید.
- فایل تازه `HR/Composition/AppComposition.cs` با یک متد ایستا که `ServiceCollection` را می‌سازد و `IDbContextFactory<PersonnelDbContext>` را ثبت می‌کند.
- options کارخانه همان رشته `PersonnelConnection.Resolve()` و `UseHierarchyId` باشد تا با سازنده بی‌آرگومان یکی باشد.
- `App` فیلد provider را قبل از `ShowLogin` پر کند. اگر provider خودش disposable است، در خروج برنامه بسته شود.
- هیچ `AddDbContext` با عمر singleton یا scoped برای خود `PersonnelDbContext` ثبت نشود.

## فایل‌های هدف

- تازه: `HR/Composition/AppComposition.cs`
- ویرایش محدود: `HR/App.xaml.cs` ، `HR/HR.csproj`
- آزمون تازه در `HR.Tests` فقط اگر بدون ارجاع به WPF ممکن است. اگر آزمون باید `AppComposition` را ببیند، یا متد ثبت را به شکلی بگذارید که پروژه آزمون WPF را ارجاع ندهد، یا آزمون را در خود پروژه `HR` نگذارید و منطق ثبت connection را در یک متد کوچک قابل آزمون در `HR.Core` هم کپی نکنید. پیشنهاد: `AppComposition` در WPF بماند و آزمون آفلاین موجود فقط ثابت کند چیزی نشکسته. یک آزمون جدا که factory را با `DbContextOptionsBuilder` بدون باز کردن اتصال می‌سازد، فقط اگر بدون بسته تازه حافظه‌ای و بدون SQL ممکن است. اگر ممکن نیست، معیار پذیرش ساخت و آزمون‌های آفلاین فعلی است و باز کردن اتصال دستی ممنوع است.

## معیار پذیرش

- `dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror` با ۰ هشدار.
- `dotnet test HR.slnx` آفلاین. `HR_TEST_SQL` ست نشود. `SqlServerFixture` اجرا نشود. تعداد ردشده آزمون‌های SQL کمتر نشود و هیچ آزمون قبلاً سبز، قرمز نشود. تعداد دقیق قبولی را با خروجی همان اجرا بنویسید. پایه شناخته‌شده پیش از این کار ۹۴ قبول و ۱۶ ردشده روی نوک `265fe662` است. اگر فقط آزمون جدید بدون SQL اضافه شد، قبولی بیشتر می‌شود و ردشده باید ۱۶ بماند.
- بازرسی کد: هیچ فایل زیر `HR/Pages` و `HR/Controls` و `HR.Core/Services` در diff نباشد.
- دو بار `CreateDbContext` از factory، اگر آزمون بدون اتصال نوشته شد، `ReferenceEquals` نادرست باشد و `Dispose` استثنا ندهد. اگر این آزمون نوشته نشد، در گزارش کار صریحاً بگویید اتصال باز نشده و چرا.

## کنترل ریسک

- سازنده بی‌آرگومان `PersonnelDbContext` و پرچم `_ownsContext` دست نخورند.
- `LookupCache` ، `AuthSession` ، `LoginWindow` ، `LeaveWindow` دست نخورند.
- کوئری، `SaveChanges` ، `EnsureCreated` ، و هر SQL، از جمله روی `Personnel`، ممنوع.
- اگر factory به‌خاطر پیکربندی دوباره options با `OnConfiguring` تداخل داشت، کار را متوقف کنید و به معمار برگردانید. دور زدن `if (!optionsBuilder.IsConfigured)` ممنوع است.
- قابلیت موجودی حذف یا پنهان نشود. اگر صفحه‌ای هنوز `new` می‌کند، این نقص است و برای مرحله ۲ و ۳ می‌ماند، نه بهانه حذف صفحه.

## خارج از محدوده

- تزریق به Page، ViewModel، یا XAML.
- تغییر `EmployeeService` ، `AssessmentService` ، `DashboardService` و بقیه بدنه سرویس‌ها.
- شکستن `HR.Core` به پروژه‌های Domain و Infrastructure.
- `DbScript.sql` ، مهاجرت EF، و اسکریپت ALTER.
- چهار سطح خودارزیابی، `LabelFor` ، و `AssessmentScoringEngine`.
- جایگزین کردن `LookupCache` ایستا.
- Push به شاخه‌ای جز شاخه کار همین وظیفه، PR، و merge. این تعریف خودش اجازه اجرا نیست.

## وابستگی

تأیید همین سند توسط معمار ارشد. بدون آن، `TASK-DI-001` شروع نمی‌شود.
