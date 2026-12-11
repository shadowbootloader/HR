# TASK-RESULT — TASK-DI-003-UI-001

## اعتبارسنجی Baseline (قبل از هر تغییر)
| کنترل | نتیجه |
|---|---|
| SHA-256 بسته | `30e44a08f82d29fef215976d95801f79345881dc416b92cce96f79784ee9b08d` — **برابر مقدار Task** |
| `git bundle verify` | `okay`؛ یک ref: `3af0766d… refs/heads/di-002/login-authservice-factory`؛ تاریخچه کامل؛ sha1 |
| Clone مستقل از Bundle | `/home/claude/hr-di003`، شاخهٔ `di-002/login-authservice-factory` |
| `git rev-parse HEAD` | `3af0766d5843b5b7cae17462e9b92d838c19ffc5` — **برابر** (۱۴۳ Commit قابل‌دسترس) |

## نتیجه
- شاخهٔ مستقل: `di-003/ui-auth-user-factory-injection` (از Baseline)
- **یک Commit نهایی:** `91a87d0` — `refactor(ui): inject the context factory into login, main window and users page`
- ۴ فایل، ۳۵ خط اضافه، ۲۲ خط حذف
- **Push / PR / Merge انجام نشد.** (Remote Clone همان فایل Bundle است.)
- `HR_TEST_SQL` تنظیم نشد؛ هیچ تست یا اسکریپت SQL اجرا نشد.

## وضعیت صادقانه
**Build با صفر Warning/Error و اجرای تست‌ها انجام نشد** — در این محیط (Linux) `dotnet` وجود ندارد و پروژهٔ `net10.0-windows` اینجا Build نمی‌شود. تغییرها ایستا بازبینی شدند (TEST-RESULTS.md). «Build سبز» را ادعا نمی‌کنم؛ پیش از Merge باید روی Windows اجرا شود.

## تغییرها نسبت به الزامات Task
| الزام | وضعیت |
|---|---|
| ۱. LoginWindow: ctor با `IDbContextFactory<PersonnelDbContext>`؛ `RequireFactory` و دسترسی به `App.Services` حذف | انجام شد |
| ۲. MainWindow: ctor با Factory؛ نگهداری در طول عمر؛ بدون ساخت DbContext | انجام شد (`_dbContextFactory`) |
| ۳. UsersPage: ctor با Factory؛ هر ۶ `new AuthService()` → `new AuthService(_dbContextFactory)`؛ بدون DbContext مستقیم | انجام شد |
| ۴. SaveChanges_Click: یک AuthService، توالی `UpdateDisplayNameAsync` → `AssignRolesAsync` | حفظ شد (کد بدنهٔ متد دست‌نخورده) |
| ۵. App: Factory را از Composition Root می‌گیرد و به LoginWindow/MainWindow می‌دهد؛ بدون Service Locator در Window/Page | انجام شد (`App.ResolveDbContextFactory()`) |
| محدودیت‌ها: بدون تغییر XAML، AuthService، Business Logic، Database، Package، Navigation/Cache | رعایت شد |
| مالکیت/Dispose Factory فقط در App | حفظ شد (`OnExit` همچنان `_services.Dispose()`) |

## مانع معماری یا نیاز به تغییر Backend
هیچ. `AuthService(IDbContextFactory<…>)` از DI-002 موجود است و قرارداد عمومی آن تغییر نکرد.
