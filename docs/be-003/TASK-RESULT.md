# TASK-BE-003 — نتیجه ارزیابی

وضعیت همه پیشنهادهای این پوشه: **Proposed — pending senior-architect approval**.

هیچ کد اجرایی، طرح پایگاه، یا رابطی عوض نشده است. شاخه `be-003/backend-architecture-di-assessment` از `265fe662d055f16817dcf7264f8d2f8a185252dd` ساخته شده و فقط همین گزارش‌ها را دارد. معماری تأییدشده همان Modular Monolith و Clean Architecture است، نه میکروسرویس.

## وضع فعلی، کوتاه

سه پروژه است: `HR` (WPF، `net10.0-windows`)، `HR.Core` (`net10.0`)، `HR.Tests`. `HR.Core` هم‌زمان موجودیت، `PersonnelDbContext`، قاعده دامنه، و سرویس برنامه‌ای است. بسته `Microsoft.Extensions.DependencyInjection` در هیچ پروژه نیست. `App` در `OnStartup` فقط فونت، ورود، و `MainWindow` را می‌سازد. صفحه‌ها و کنترل‌ها با `new` سرویس و گاهی خود `PersonnelDbContext` را می‌سازند.

بیشتر عملیات UI برای هر کلیک یک context تازه می‌سازد و با `using` رها می‌کند. سه استثنا عمر طولانی دارند: `LoginWindow` یک `AuthService` را تا بسته شدن پنجره نگه می‌دارد، `LeaveWindow` یک `LeaveService` را تا بسته شدن نگه می‌دارد، و `LookupCache` یک context ایستا را برای کل فرآیند نگه می‌دارد و با همان context ردیف Ability و Software می‌سازد.

## چه چیز آماده واحدآزمون است، بدون DI

این‌ها امروز به EF وابسته نیستند و آزمون آفلاین دارند یا می‌توانند داشته باشند: `AssessmentAttemptScorer`، `SelfAssessmentCatalog`، `EmployeeValidator`، `NationalCode`، `LoginPolicy`، `PasswordHasher`، `DashboardAggregator`، `ProfileCompleteness.Score`، `ProfileInsights`، `OrgChartLayout`، `OrgChartMapper`. جابه‌جایی فایل آن‌ها در این مرحله پیشنهاد نمی‌شود.

## اولین کار قابل صدور

`NEXT-TASK.md` همان کار است: `TASK-DI-001`. فقط ریشه ترکیب و `IDbContextFactory<PersonnelDbContext>` در `App` اضافه شود. هیچ صفحه، سازنده، یا رفتاری عوض نشود. خطر کنترل‌شده است چون مسیر `new` امروز سر جایش می‌ماند.

## تصمیم‌هایی که معمار باید بگیرد

1. اولین کار همان `TASK-DI-001` (ریشه ترکیب بدون عوض کردن call site) باشد، یا همان ابتدا `LoginWindow` به container وصل شود. این سند اولی را پیشنهاد می‌کند.
2. طول عمر context در WPF: factory به‌ازای عملیات، نه یک `DbContext` scoped برای کل پنجره. جزئیات در `DI-DESIGN.md`.
3. `LookupCache` ایستا کی از context جدا شود. این کار جزو اولین وظیفه نیست.
4. شکستن `HR.Core` به پروژه‌های Domain / Application / Infrastructure کی شروع شود. پیشنهاد: بعد از اینکه factory و یک صفحه واقعی از آن استفاده کردند، نه قبل از آن.
