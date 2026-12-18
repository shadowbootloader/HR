# TASK-RECOVERY-R1-IMPLEMENTATION-001 — Recovery Journal Schema, Migration & SQL Safety

**وضعیت نهایی:** BLOCKED

پیاده‌سازی R1 شروع نشده است. نام دو جدول الزامی در متن این وظیفه با نام همان دو جدول در معماری مصوب و در شواهد تاریخی P1 مغایرت دارد. طبق بند ۳ وظیفه، چنین مغایرتی باید مستند شود و پیش از تغییر معماری باید کار متوقف شود.

## بررسی خط پایه

| بررسی | نتیجه |
| --- | --- |
| Commit خط پایه | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` روی GitHub وجود دارد |
| Tree SHA | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`، مطابق مقدار مورد انتظار |
| والدهای commit خط پایه | `44f48dd7fbce96a3ca49103231f1f0858f84767b` و `49283b34f4f8c7d60c43c768eddd8b33b303d89f` |
| شاخهٔ خط پایه | `recovery-baseline/ui-integrated-b1f83b3` در `b08211816bd6087fc4db17199d782100d6442bfe` است. این commit فقط گزارش یکپارچه‌سازی را به commit خط پایه اضافه کرده است |
| Parent پیاده‌سازی | پیاده‌سازی انجام نشد، پس commit پیاده‌سازی وجود ندارد. این گزارش روی شاخهٔ `recovery-r1/journal-schema-migration` و مستقیماً روی commit خط پایهٔ `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` ثبت می‌شود |

## مغایرت مسدودکننده: نام جدول‌های Alert و Audit

بند ۳ این وظیفه جدول‌های الزامی را چنین فهرست کرده است:

- `DocumentOperationGroup`
- `DocumentOperationItem`
- `DocumentStorageControl`
- `DocumentRecoveryAlert`
- `DocumentRecoveryAudit`

معماری مصوب در شاخهٔ `di-007-8-4-6/review-package` با commit `025d3e904967aeeb8038207f64762001f26727ad` نام‌های دیگری دارد:

| سند مصوب | نام ثبت‌شده |
| --- | --- |
| `docs/di-007-8-4/DOCUMENT-OPERATION-SCHEMA.md` | `DocumentOperationAlert` و `DocumentOperationAudit` |
| `docs/di-007-8-4/FINAL-RECOVERY-ARCHITECTURE.md` | `DocumentOperationAlert` و `DocumentOperationAudit` |
| `docs/di-007-8-4/RECOVERY-ARCHITECTURE-DECISIONS.md` | `DocumentOperationAlert` و `DocumentOperationAudit` |

نسخهٔ تاریخی P1 در `review-package/recovery-p1/` روی شاخهٔ `recovery-p1/review-package` نیز موجودیت‌ها و نگاشت‌های `DocumentOperationAlert` و `DocumentOperationAudit` را دارد. نام‌های `DocumentRecoveryAlert` و `DocumentRecoveryAudit` در شاخه‌های قابل دسترس مخزن پیدا نشد.

اگر جدول‌ها با نام‌های این وظیفه ساخته شوند، نام‌های مصوب معماری تغییر می‌کنند. اگر با نام‌های مصوب ساخته شوند، فهرست جدول‌های الزامی این وظیفه رعایت نمی‌شود. انتخاب یکی از این دو نام تصمیم معمار ارشد است و در این مرحله انجام نشد.

## محدودهٔ تغییرات

هیچ فایل کد منبع، موجودیت، mapping، migration، model snapshot، guard مربوط به SQL یا تستی تغییر نکرده یا اضافه نشده است. تنها فایل اضافه‌شده همین گزارش است.

## Build و تست

- Build: اجرا نشد، چون پیاده‌سازی متوقف شد. وضعیت: NOT TESTED.
- تست‌های آفلاین: اجرا نشد. تعداد passed، failed و skipped ثبت نشده است. وضعیت: NOT TESTED.
- اتصال به SQL Server: انجام نشد.
- اجرای migration: انجام نشد.
- اجرای SqlServerFixture: انجام نشد.
- اعتبارسنجی اجرای Windows/WPF: NOT TESTED.
- متغیرهای `HR_TEST_SQL_RECOVERY` و `HR_TEST_SQL` در محیط بررسی unset بودند.

## FeatureEnabled

هیچ تغییری در `FeatureEnabled` داده نشد و مقدار آن روی true تنظیم نشد. چون اسکیمای ژورنال ساخته نشد، ردیف کنترل با `FeatureEnabled = false` هم هنوز ایجاد نشده است.

## یافته‌ها

- **Blocker:** مغایرت نام جدول‌های `DocumentRecoveryAlert` و `DocumentRecoveryAudit` در متن وظیفه با `DocumentOperationAlert` و `DocumentOperationAudit` در معماری مصوب و شواهد تاریخی P1. تصمیم معمار ارشد دربارهٔ نام نهایی لازم است.
- **Important:** بستهٔ بازبینی جداگانه‌ای برای P1.1.2 در بررسی‌های قبلی پیدا نشده بود. وظیفه خواسته است رویکرد allowlist و بررسی هویت SQL از P1.1.2 دوباره استفاده شود. سازگاری آن رویکرد با این خط پایه به دلیل توقف پیاده‌سازی بررسی نشد.

## تصمیم مورد نیاز

معمار ارشد باید مشخص کند جدول‌های Alert و Audit با کدام نام ساخته شوند:

1. `DocumentOperationAlert` و `DocumentOperationAudit`، مطابق معماری مصوب و P1 تاریخی.
2. `DocumentRecoveryAlert` و `DocumentRecoveryAudit`، مطابق فهرست بند ۳ این وظیفه.

تا این تصمیم، R1 پیاده‌سازی نمی‌شود و R2 نباید شروع شود.

BLOCKED
