# DI-004 — گزارش تحویل برای معمار ارشد

هدف DI-004 در این مرحله فقط ممیزی و طراحی بود: فهرست سرویس‌ها، عمر `PersonnelDbContext`، نقشه UI، شدت یافته‌ها، سه نامزد برش بعدی، و نقشه مرحله‌ای. پیاده‌سازی متوقف است. جهت انتخاب `LookupCache` به‌عنوان اولین برش، در DI-004.1 تأیید شد. خود پیاده‌سازی هنوز مجاز نیست و قرارداد اجرا در `docs/di-004-1/` است.

## تطبیق با git

کد تحلیل‌شده: `4d205ae0a9734343a61dcb4d5f9d3fcd1901f99f` روی `di-003/ui-auth-user-factory`. اسناد ممیزی: شاخه `di-004/audit-docs`، commit `78c092f1c63f5b51a913e2fd9f5e8b6c1a35a2eb`. این دو یکی نیستند. commit اسناد فقط `docs/di-004-audit/` را اضافه کرد و کد را عوض نکرد.

بسته بازبینی که این گزارش را ساخت: `3dd244c3c8cf525e5232595d08340b1acf54f382` روی `di-004/review-package`. `DI-004-AUDIT-PACKAGE.zip` همان snapshot است و در DI-004.1 بازسازی نشد. متن داخل زیپ هنوز می‌گوید جهت `LookupCache` برچسب `PENDING ARCHITECT APPROVAL` دارد. جدول هش پایین، بایت‌های همان commit `78c092f` است، نه بایت‌های بعد از اصلاح جمله وضعیت.

`git ls-remote origin di-004/audit-docs` قبل از این بسته: `78c092f1c63f5b51a913e2fd9f5e8b6c1a35a2eb`.

`git status` روی `di-004/audit-docs` پیش از ساخت شاخه بازبینی: خالی، جز اینکه فایل‌های این پوشه هنوز commit نشده بودند.

## فایل‌های commit `78c092f`

همه نسبت به `4d205ae` با وضعیت `A` اضافه شده‌اند. کد، XAML، و SQL در آن commit نیست.

| فایل | بایت | sha256 |
| --- | --- | --- |
| `docs/di-004-audit/DI-004-ARCHITECTURE-FINDINGS.md` | 2855 | `6852fb15d0d366b253c52da95fa244c1b316df6c3958fa2965d12a8e53a650cc` |
| `docs/di-004-audit/DI-004-BACKEND-CANDIDATES.md` | 3344 | `2d7eeb5fb35cb42e1dc27c1ae0e089f38c58544fb65a96f024132f1598d58899` |
| `docs/di-004-audit/DI-004-DBCONTEXT-LIFETIME-AUDIT.md` | 4625 | `4938555e52f77f40d59e057a701d0dffac5b29a5450cf0550487b0b56eeb1e1f` |
| `docs/di-004-audit/DI-004-FINAL-REPORT.md` | 2012 | `6b7cb6df6a13bd4d6bee1ecaf12280b7a6e8f09e74d3a2756da4b69283ade963` |
| `docs/di-004-audit/DI-004-ROADMAP.md` | 2077 | `68c792cd89c46d419dd33b234ca19e3a1cf884d59818595f41054ca8dc8068f4` |
| `docs/di-004-audit/DI-004-SERVICE-INVENTORY.md` | 3746 | `9c78d1d0568c581152f323768f0c03b1e49bd5b9b56caaab82b264e4b3c0803f` |
| `docs/di-004-audit/DI-004-UI-DEPENDENCY-MAP.md` | 3091 | `106e1498158ca00477e64dcf385cff3bb4e2566646db656a383d31521f1b5f2b` |
| `docs/di-004-audit/README.md` | 841 | `e6df3d06f9c9d668096f6cdf7222809683923972e7e5d05adaefaed61c7abfb8` |
| `docs/di-004-audit/TASK-DI-004-ANALYSIS-COMBINED.md` | 22060 | `e986488c88b4fee4790d143bbd4b71e86fae9dfe5bc38424ba77309cd3067fe1` |

## یافته‌ها، بدون تصمیم تازه

تأییدشده از کد روی baseline: ۱۶ بار `new PersonnelDbContext()` در کد تولید. ۴۴ بار `new Service()` در code-behind. factory در `App`، `MainWindow`، شش نقطه `UsersPage`، و `LoginWindow`. ریشه provider زمینه مشترک ندارد. دو ذخیره نام و نقش در `UsersPage` جدا مانده‌اند. `EmployeeService` زمینه ذخیره کارمند را با خودارزیابی شریک می‌کند. `LeaveWindow` سرویس و زمینه را تا بستن گفتگو نگه می‌دارد. `LookupCache` یک زمینه ایستا تا `ReloadAsync` دارد و درج Ability/Software بیرون از قفل بار اول است.

جهت شروع از `LookupCache` تأیید شد. پیاده‌سازی هنوز `PENDING ARCHITECT APPROVAL` است، چون تعارض‌های قرارداد DI-004.1 باز است. مرخصی و شکستن زمینه ذخیره کارمند در این برش نیستند.

`PENDING ARCHITECT APPROVAL`: یکدست کردن `LoginWindow` که هنوز `App.Services` را می‌خواند، با سازنده مثل `UsersPage`.

`PENDING ARCHITECT APPROVAL`: دادن factory به `LeaveWindow` از مسیر `EmployeeRow`، چون ناوبری را لمس می‌کند.

`PENDING ARCHITECT APPROVAL`: مراحل DI-005 تا DI-008 در نقشه. هیچ‌کدام اجرا نشده است.

## ریسک و وابستگی

ریسک اصلی اگر `LookupCache` بدون آزمون همزمانی عوض شود: کمبو یا درج Ability/Software. وابستگی: UI و `LookupBinder` فقط اگر امضای `GetAsync` بماند بی‌تغییر می‌مانند. `SqlServerFixture` می‌تواند پایگاه `Personnel` را drop کند و در این کار اجرا نشد. `HR_TEST_SQL` ست نبود.

## کار بعدی، اجرا نشده

پیاده‌سازی `LookupCache` فقط بعد از بستن موردهای `PENDING ARCHITECT APPROVAL` در `docs/di-004-1/TASK-DI-004.1-DESIGN.md`. تا آن موقع کد عوض نشود.
