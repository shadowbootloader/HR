# TASK-DI-004.1 — نتیجه

طراحی و اصلاح سند. کد، پروژه، XAML، و SQL عوض نشد. `HR_TEST_SQL` ست نبود. `SqlServerFixture` اجرا نشد. PR و merge ساخته نشد.

## بخش ۱ — چه اصلاح شد

جمله وضعیت، baseline کد را با commit سند یکی می‌گرفت.

| فایل | اصلاح |
| --- | --- |
| `docs/di-004-audit/DI-004-FINAL-REPORT.md` | کد تحلیل‌شده `4d205ae` روی `di-003/ui-auth-user-factory` جدا از اسناد `di-004/audit-docs` در `78c092f` |
| `docs/di-004-audit/TASK-DI-004-ANALYSIS-COMBINED.md` | همان جمله در بخش ۷، هم‌متن با گزارش مستقل |
| `docs/di-004-audit/README.md` | همان تفکیک. اشاره که زیپ بازسازی نشده |
| `docs/di-004-review-package/DI-004-DELIVERY-REPORT.md` | همان تفکیک، به‌علاوه تصمیم DI-004.1: جهت تأیید، پیاده‌سازی هنوز مجاز نیست |

`DI-004-AUDIT-PACKAGE.zip` بازسازی نشد. `MANIFEST.txt` هم دست نخورد. زیپ snapshot همان `3dd244c3c8cf525e5232595d08340b1acf54f382` است و هنوز متن پیش از این اصلاح را دارد، از جمله برچسب `PENDING ARCHITECT APPROVAL` روی خود جهت `LookupCache`. جدول sha256 گزارش تحویل همچنان بایت‌های commit `78c092f` است.

بخش‌های ۱ تا ۶ گزارش یکپارچه که فقط «مبنای خواندن: `4d205ae`» می‌گویند عوض نشدند. آن جمله baseline کد است و با git نمی‌جنگد.

## git

| مرجع | commit | کار این وظیفه |
| --- | --- | --- |
| کد تحلیل‌شده | `4d205ae0a9734343a61dcb4d5f9d3fcd1901f99f` | دست نخورد |
| `di-004/audit-docs` | `78c092f1c63f5b51a913e2fd9f5e8b6c1a35a2eb` | push نشد |
| `di-004/review-package` | `3dd244c3c8cf525e5232595d08340b1acf54f382` | push نشد. والد این شاخه |
| `di-004-1/lookupcache-design` | نو از `3dd244c`. پیش از این commit محلی و روی origin نبود | فقط `docs/` |

`git log --oneline` روی والد: `3dd244c` سپس `78c092f` سپس `4d205ae`. `git merge-base --is-ancestor 4d205ae 78c092f` برقرار بود. هش خود این commit داخل فایل نیست، چون فایل جزو همان commit است.

## بخش ۲

`TASK-DI-004.1-DESIGN.md` و `TASK-DI-004.1-TEST-PLAN.md` از روی `LookupCache.cs` و فراخوان‌های همین درخت نوشته شدند. تصمیم تازه‌ای گرفته نشد.

## هنوز `PENDING ARCHITECT APPROVAL`

- قفل هر خواندن، یا کپی لیست، در برابر لیست زنده‌ای که ایندکسر امروز برمی‌گرداند.
- رفتار نمونه‌ای که `LookupResolver` نگه داشته، بعد از `ReloadAsync`.
- کافی بودن جلوگیری از درج تکراری فقط داخل یک فرآیند، در برابر ایندکس یکتا برای `Software.Title`.
- متد انتساب factory عمومی باشد یا `internal` با `InternalsVisibleTo`.
- اگر فیلد ایستا locator شمرده شود، عوض شدن فراخوان‌ها.
- factory غایب: خطا، یا برگشت به `new PersonnelDbContext()`.
- درز آزمون آفلاین: بسته provider در `HR.Tests`، یا درگاه داخلی بدون `DbContext`.
- تفاوت خطای درج: امروز ردیف ردیابی‌شده روی زمینه طولانی می‌ماند. قرارداد، زمینه را در `finally` می‌بندد.
- پیاده‌سازی خود `LookupCache` تا بستن بندهای بالا.
- یکدست کردن `LoginWindow`، factory برای `LeaveWindow`، و مراحل DI-005 تا DI-008. جهت این‌ها در DI-004.1 تأیید نشده است.
