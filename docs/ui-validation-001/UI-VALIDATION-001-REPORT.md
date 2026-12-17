# TASK-UI-VALIDATION-001 — گزارش اعتبارسنجی

## وضعیت نهایی: **BLOCKED**
اعتبارسنجی Windows (Build، تست، اجرای runtime) **انجام نشد**، چون این جلسه روی Linux ابری اجرا می‌شود و `dotnet`/Windows/WPF در آن نیست (`which dotnet wine mono msbuild` خالی؛ `Linux 6.18.44`). هیچ نتیجهٔ Build/تست/runtime ساخته یا فرض نشده است. بخش‌های C، D، E و F همگی **NOT TESTED** هستند.

## A. Bundle (انجام‌شد)
- منبع: `docs/ui-validation-bundle/HR-ui-validation.bundle` از شاخهٔ `docs/ui-validation-bundle` در GitHub (کلون تازه از مخزن).
- SHA-256 محاسبه‌شده: `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990` = مقدار مورد انتظار ✔
- `sha256sum -c SHA256SUMS.txt`: OK ✔
- `git bundle verify`: okay؛ ۶ ref؛ تاریخچهٔ کامل؛ hash=sha1 ✔
- کلون از Bundle: `git rev-parse --is-shallow-repository` = false؛ `git fsck --full` بدون خطا ✔

## B. Commitها و شاخه‌ها (انجام‌شد)
| شاخه | commit | نتیجه |
|---|---|---|
| baseline-b1f83b3 | b1f83b36cd8ac456728066505955cfd3c11d612d | ✔ |
| ui-004/department-static-event-lifetime | 2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b | ✔ |
| ui-005/loginwindow-constructor-injection | 49283b34f4f8c7d60c43c768eddd8b33b303d89f | ✔ |
| ui-006/department-staff-refresh | a2e8015d79de7ba62886c282655422eca81835ff | ✔ |
| ui-006/department-staff-refresh-review-fixes | b2707627914976a6d03e4bb2c4f4f67612058ea0 | ✔ |
| ui-007/department-kpi-refresh | 44f48dd7fbce96a3ca49103231f1f0858f84767b | ✔ |
- زنجیرهٔ `2fcfed7 → a2e8015 → b270762 → 44f48dd` خطی است (`merge-base --is-ancestor` تأیید شد) ✔
- `49283b3` فرزند مستقیم `b1f83b3` است و در `44f48dd` نیست (مستقل) ✔

## C. Build و تست آفلاین — NOT TESTED
- SDK/runtime: ندارد (نیاز: .NET 10 SDK؛ `HR.csproj` = `net10.0-windows`، `HR.Core` و `HR.Tests` = `net10.0`، حل: `HR.slnx`).
- دستورها و guardها در `validate-ui.ps1`:
  - اجرا را متوقف می‌کند اگر `HR_TEST_SQL` یا `HR_TEST_SQL_RECOVERY` ست باشد.
  - Build: `dotnet build HR.slnx -c Release -p:TreatWarningsAsErrors=true`.
  - تست: `dotnet test HR.Tests -c Release --no-build --filter "<حذف همهٔ کلاس‌های وابسته به SqlServerFixture>"`. این ۱۶ کلاس از grep روی `SqlServerFixture` در `HR.Tests` استخراج شدند: AssignmentTests, AuthFlowTests, DashboardFlowTests, DashboardTests, DepartmentRulesTests, DirectManagerTests, EmployeeDeleteTests, EmployeeDepartmentFlowTests, EmployeeFileFlowTests, EmployeeFormFieldFlowTests, EmployeeFormFieldRules, InterviewTests, LeaveFlowTests, LeaveTests, LookupSeedTests, PhotoSelfAssessmentUpdateTests. بدین ترتیب حتی سازنده/`InitializeAsync` فیکسچر اجرا نمی‌شود (در غیاب `HR_TEST_SQL` فقط Skip می‌شد، ولی طبق قانون اجرا هم نمی‌کنیم).
- هشدار: `SqlServerFixture.InitializeAsync` با `HR_TEST_SQL` ست‌شده دیتابیس `Personnel` را DROP/CREATE می‌کند (`SqlServerFixture.cs:14-35`).

## D. UI-007 — NOT TESTED (فقط تحلیل ایستا؛ این تأیید اجرایی نیست)
- اشتراک/لغو `NavigationRequested` و `ListRefreshRequested`: در کد جفت‌اند (`DepartmentDetailPage.xaml.cs` خطوط ~۴۷-۵۶).
- صف‌های تک‌پرواز: staff (`_staffReloading`/`_staffReloadPending`) و KPI (`_departmentBinding`/`_departmentBindPending`/`_departmentBindResetTab`).
- حفظ تب هنگام تازه‌سازی: `BindDepartmentCoreAsync(resetTab:false)` از `ShowTab(0)` پرهیز می‌کند.
- بازیابی داده هنگام شکست: snapshot در `ReloadStaffAsync` (UI-006 fix). شکست KPI: `catch` داخل `BindDepartmentCoreAsync` و `RefreshDepartmentKpisAsync`.
- مسیر اجرایی سناریوهای D1…D6 در `RUNTIME-SMOKE-CHECKLIST.md` (F4…F15).

## E. UI-005 — NOT TESTED
- ایستا: `LoginWindow(IDbContextFactory<PersonnelDbContext>)` با `ThrowIfNull`، بدون `App.Services` در `LoginWindow`؛ `App.ResolveDbContextFactory` یک بار؛ همان factory به `LoginWindow` و `MainWindow`. فقط خواندن کد است.
- Factory lifetime/disposal، Login/Logout و عدم Service Locator در runtime: **NOT TESTED** (E1…E7 در checklist).

## F. Windows runtime smoke — NOT TESTED (همهٔ F1…F15 و E1…E7)

## نقص‌ها
هیچ نقص جدیدی گزارش نمی‌شود، چون هیچ سناریویی اجرا نشده است. نبود تأیید اجرایی **مانع** (BLOCKED) تصمیم نهایی است، نه نقص کد.

## برای تکمیل (Windows با .NET 10 SDK و Git)
1. `HR-ui-validation.bundle` و `validate-ui.ps1` را از این شاخه بردارید.
2. `.\validate-ui.ps1 -Bundle .\HR-ui-validation.bundle -Work C:\hr-validate` (guardها، SHA، refs، Build و تست را اجرا و لاگ‌ها را در `C:\hr-validate\logs` می‌ریزد).
3. `RUNTIME-SMOKE-CHECKLIST.md` را روی دیتابیس آزمایشی دستی تکمیل و لاگ/اسکرین‌شات‌ها را برگردانید.
4. در صورت دریافت لاگ‌ها، همین گزارش را با نتایج واقعی به‌روز می‌کنم.
