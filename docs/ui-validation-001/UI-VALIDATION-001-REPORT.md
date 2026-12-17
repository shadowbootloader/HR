# TASK-UI-VALIDATION-001 — گزارش اعتبارسنجی (بازبینی‌شده در TASK-UI-VALIDATION-003)

## وضعیت نهایی: **BLOCKED** (اجرای Windows انجام نشده است)
Build، تست و runtime روی Windows **انجام نشد**، چون این جلسه روی Linux ابری است و `dotnet`/Windows/WPF/PowerShell ندارد. هیچ نتیجهٔ Build/تست/runtime ساخته یا فرض نشده است. بخش‌های C، D، E و F همگی **NOT TESTED** هستند. اسکریپت و چک‌لیست در VALIDATION-003 اصلاح شده‌اند، ولی **اجرا نشده‌اند**.

## جدول تفکیک سطوح اعتبارسنجی
| سطح | وضعیت | محل انجام | یادداشت |
|---|---|---|---|
| ۱. یکپارچگی Bundle | ✔ انجام‌شد (Linux) | Linux | SHA-256، `sha256sum -c`، `bundle verify`، non-shallow، fsck. روی Windows دوباره توسط اسکریپت انجام می‌شود (NOT TESTED) |
| ۲. تاریخچه/refها | ✔ انجام‌شد (Linux) | Linux | شش ref و commit، زنجیرهٔ خطی، استقلال UI-005. روی Windows توسط اسکریپت دوباره بررسی می‌شود (NOT TESTED) |
| ۳. Build | NOT TESTED | — | نیاز: Windows + .NET 10 SDK |
| ۴. تست خودکار | NOT TESTED | — | نیاز به اجرای اسکریپت روی Windows |
| ۵. Runtime Windows | NOT TESTED | — | چک‌لیست E1–E10، F1–F18 |
| ۶. اجرای اسکریپت اصلاح‌شده | NOT TESTED | — | PowerShell روی Linux نبود؛ فقط بررسی ایستا |

## A. Bundle (انجام‌شد روی Linux)
- منبع: `docs/ui-validation-bundle/HR-ui-validation.bundle` از شاخهٔ `docs/ui-validation-bundle` در GitHub.
- SHA-256: `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990` = مقدار مورد انتظار ✔
- `sha256sum -c SHA256SUMS.txt`: OK ✔ — `git bundle verify`: okay، ۶ ref، تاریخچهٔ کامل ✔
- کلون از Bundle: `--is-shallow-repository` = false؛ `git fsck --full` بدون خطا ✔

## B. Commitها و شاخه‌ها (انجام‌شد روی Linux)
| شاخه | commit | نتیجه |
|---|---|---|
| baseline-b1f83b3 | b1f83b36cd8ac456728066505955cfd3c11d612d | ✔ |
| ui-004/department-static-event-lifetime | 2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b | ✔ |
| ui-005/loginwindow-constructor-injection | 49283b34f4f8c7d60c43c768eddd8b33b303d89f | ✔ |
| ui-006/department-staff-refresh | a2e8015d79de7ba62886c282655422eca81835ff | ✔ |
| ui-006/department-staff-refresh-review-fixes | b2707627914976a6d03e4bb2c4f4f67612058ea0 | ✔ |
| ui-007/department-kpi-refresh | 44f48dd7fbce96a3ca49103231f1f0858f84767b | ✔ |
- زنجیرهٔ `2fcfed7 → a2e8015 → b270762 → 44f48dd` خطی است ✔؛ `49283b3` فرزند مستقیم `b1f83b3` و مستقل از `44f48dd` است ✔.

## C. Build و تست آفلاین — NOT TESTED
- نیاز: .NET 10 SDK، PowerShell 7 یا بالاتر، Git for Windows (`HR.slnx`؛ `HR.csproj` = `net10.0-windows`، `HR.Core` و `HR.Tests` = `net10.0`).
- اسکریپت `validate-ui.ps1` (نسخهٔ VALIDATION-003) برای **هر یک از UI-007 و UI-005 یک کلون تازهٔ مستقل** می‌سازد و مراحل زیر را با کنترل فوری exit code اجرا می‌کند: clone، HEAD، non-shallow، fsck، clean tree، اسکن SqlServerFixture، SDK/global.json، restore، build (`-p:TreatWarningsAsErrors=true --no-restore`)، discovery، تست، TRX.
- هر شکست ⇒ خروج با کد ۱. تست بعد از شکست build اجرا نمی‌شود. «موفق» بودن تست فقط با شمارش TRX (total/executed/passed=executed/failed=0، total>0) تأیید می‌شود، نه فقط exit code.
- **اصلاح یافته‌ای قبلی (مهم):** در ممیزی VALIDATION-002 نوشته شد که `AuthServiceFactoryLifetimeTests` و `LeaveServiceFactoryLifetimeTests` به فیکسچر SQL وابسته نیستند. این **نادرست** بود. این دو کلاس `[Collection("AuthSession")]` دارند و `SqlServerCollection` (`EmployeeDepartmentFlowTests.cs:201-202`) آن کالکشن را به `ICollectionFixture<SqlServerFixture>` متصل می‌کند؛ پس اجرای آن‌ها `SqlServerFixture` را می‌سازد (در نبود `HR_TEST_SQL` فقط مسیر Skip، ولی با ست بودن آن DROP/CREATE دیتابیس `Personnel`). اسکریپت جدید این دو کلاس را **صریحاً** به فهرست استثنای بازبینی‌شده اضافه کرده است (۱۸ کلاس). نتیجه: ۱۸ کلاس خارج از اجرای آفلاین‌اند و تست‌های lifetime مربوط به `AuthService`/`LeaveService` در اجرای آفلاین پوشش داده نمی‌شوند (تصمیم Architect لازم است اگر خواسته شود با ضمانت `HR_TEST_SQL` تنظیم‌نشده اجرا شوند).
- اسکن ایستا (fail-closed): هر کلاس عمومی در فایل‌هایی که به `SqlServerFixture` اشاره دارند یا عضو کالکشن وابسته‌اند، با فهرست مقایسه می‌شود؛ کلاس ناشناخته ⇒ توقف. فهرست خودکار گسترش نمی‌یابد.
- **ایزولاسیون دیتابیس (آنچه واقعاً اعمال می‌شود):** محیط فراخوان نباید `HR_TEST_SQL`، `HR_TEST_SQL_RECOVERY` یا `PERSONNEL_CONNECTION` داشته باشد. فرایند فرزند `dotnet test` (فهرست‌کردن و اجرا) `PERSONNEL_CONNECTION=Server=tcp:127.0.0.1,1;Database=HR_VALIDATION_UNREACHABLE;…Connect Timeout=1` می‌گیرد و `HR_TEST_SQL*` از آن حذف می‌شود؛ مقدار مؤثر قبل از راه‌اندازی راستی‌آزمایی می‌شود. `PersonnelConnection.Resolve()` اول متغیر محیطی را می‌خواند (`HR.Core/Data/PersonnelConnection.cs`)، پس `appsettings.json` و Fallback `Database=Personnel` برای این فرزندان استفاده نمی‌شوند. محیط والد هرگز تغییر نمی‌کند. **محدودیت:** این فایروال نیست؛ اگر چیزی روی `127.0.0.1:1` گوش دهد، به آن وصل می‌شود؛ و تست‌هایی که خودشان متغیر محیطی ست می‌کنند (کلاس‌های وابسته به فیکسچر، که خارج‌اند) پوشش داده نمی‌شوند.
- **دو تست سازندهٔ قدیمی:** `EmployeeServiceFactoryLifetimeTests.cs:78` (`new EmployeeService()`) و `GeoServiceFactoryLifetimeTests.cs:77` (`new GeoService()`). سازندهٔ بدون پارامتر `new PersonnelDbContext()` می‌سازد (`EmployeeService.cs:37`، `GeoService.cs:33`)؛ اتصال فقط در `OnConfiguring` (`PersonnelDbContext.cs:17-26`) به `PersonnelConnection.Resolve()` وصل می‌شود، آن هم هنگام اولین استفاده از context. تست بلافاصله `Dispose()` می‌کند و انتظار `ObjectDisposedException` دارد، پس **به‌صورت ایستا** هیچ پرس‌وجو/بازکردن اتصالی انجام نمی‌شود. این نتیجه از خواندن کد است، نه اجرا؛ حتی اگر رخ دهد، متغیر محیطی ایمن اعمال شده است.
- هشدار: `SqlServerFixture.InitializeAsync` با `HR_TEST_SQL` ست‌شده دیتابیس `Personnel` را DROP/CREATE می‌کند (`SqlServerFixture.cs:14-35`).

## D. UI-007 — NOT TESTED (فقط تحلیل ایستا؛ این تأیید اجرایی نیست)
- اشتراک/لغو `NavigationRequested` و `ListRefreshRequested`: در کد جفت‌اند (`HR/Pages/DepartmentDetailPage.xaml.cs`، `OnLoaded`/`OnUnloaded`).
- صف‌های تک‌پرواز: staff (`_staffReloading`/`_staffReloadPending`) و KPI (`_departmentBinding`/`_departmentBindPending`/`_departmentBindResetTab`).
- حفظ تب هنگام تازه‌سازی: `BindDepartmentCoreAsync(resetTab:false)` از `ShowTab(0)` پرهیز می‌کند.
- بازیابی داده هنگام شکست: snapshot در `ReloadStaffAsync` (اصلاح UI-006). شکست KPI: `catch` در `BindDepartmentCoreAsync` و `RefreshDepartmentKpisAsync`.
- سناریوهای اجرایی مربوط در چک‌لیست: F2–F18 (`F13` عمداً NOT TESTED، دلیل در چک‌لیست).

## E. UI-005 — NOT TESTED
- ایستا: `LoginWindow(IDbContextFactory<PersonnelDbContext>)` با `ThrowIfNull`؛ بدون `App.Services` در `LoginWindow`؛ `App.ResolveDbContextFactory` یک بار؛ همان factory به `LoginWindow` و `MainWindow`. فقط خواندن کد.
- بررسی ایستای `App.Services` اکنون **مرحلهٔ خودکار** اسکریپت است (روی ref UI-005)، ولی تا اجرای واقعی NOT TESTED است.
- Runtime: E1–E10 در چک‌لیست؛ همه NOT TESTED.

## F. Windows runtime smoke — NOT TESTED
همهٔ E1–E10 و F1–F18 NOT TESTED.

## نقص‌ها
هیچ نقص جدیدی در کد برنامه گزارش نمی‌شود، چون هیچ سناریویی اجرا نشده است. نبود تأیید اجرایی مانع تصمیم نهایی است، نه نقص کد.

## موارد Deferred (طبق TASK-UI-VALIDATION-003، عمداً خارج از محدوده)
- بیلد baseline برای مقایسهٔ هشدارها؛ خودکارسازی تأیید ancestry؛ اعتبارسنجی جداگانهٔ UI-004/UI-006 (فقط ref آن‌ها تأیید می‌شود و بیلد نمی‌شوند)؛ بهبودهای ظاهری قالب گزارش.
- پوشش مسیر شکست تازه‌سازی (F13) به ابزار/ابزارگذاری نیاز دارد؛ دستی بدون قطع SQL مشترک ممکن نیست.

## برای تکمیل (Windows با PowerShell 7+، .NET 10 SDK و Git)
1. `HR-ui-validation.bundle` و `validate-ui.ps1` را بردارید. متغیرهای `HR_TEST_SQL`، `HR_TEST_SQL_RECOVERY` و `PERSONNEL_CONNECTION` ست نباشند.
2. `pwsh -NoProfile -File .\validate-ui.ps1 -Bundle .\HR-ui-validation.bundle -Work C:\hr-validate` (پوشهٔ Work تازه و خارج از هر مخزن git). خروجی: `C:\hr-validate\logs\SUMMARY.txt` با PASS/FAIL هر ref؛ هر شکست ⇒ exit code 1.
3. `RUNTIME-SMOKE-CHECKLIST.md` را روی دیتابیس آزمایشی یکبارمصرف تکمیل و لاگ/اسکرین‌شات‌ها را برگردانید.
4. در صورت دریافت لاگ‌ها، همین گزارش با نتایج واقعی به‌روز می‌شود.
