# مرز تراکنش

اشتراک `_db` به‌تنهایی تراکنش اتمی نیست. اتمی بودن فقط جایی است که `BeginTransactionAsync` و `CommitAsync` در کد هست.

## ایجاد

`BeginTransactionAsync` خط ۲۲۴ بعد از `SyncEmployeeAsync` خط ۲۲۰ است. پس جابه‌جایی فایل در `LinkAsync` خط ۱۳۰ و حذف فایل در `RetireMissing` خط ۱۶۳ بیرون تراکنش پایگاه‌اند. ردیف `Document` تا `SaveChangesAsync` خط ۲۲۶ ذخیره نمی‌شود و آن ذخیره داخل تراکنش است.

اگر خودارزیابی باشد، `RecordSelfAssessmentAsync` خط ۸۷ اول `EnsureSelfAssessmentAsync` خط ۶۸ را صدا می‌زند. آن متد می‌تواند `SaveChangesAsync` خط ۷۶ یا ۸۱ بزند. بعد `SaveAttemptAsync` خط ۱۰۰. خط ۲۶۵ اگر `CurrentTransaction` تهی نباشد تراکنش تازه نمی‌سازد و خط ۲۷۱ آن را commit نمی‌کند. `SaveChangesAsync` خط ۲۷۰ روی همان زمینه است، پس داخل تراکنش خط ۲۲۴ می‌ماند. commit واحد خط ۲۲۹ است.

این مخزن برای این تراکنش `RollbackAsync` ندارد. اگر `CommitAsync` نرسد، `await using` خط ۲۲۴ تراکنش را می‌بندد. برگشت، رفتار بستن تراکنش commit‌نشده در EF Core است و اینجا اجرا نشد.

`catch` خط ۲۳۲ فقط `DbUpdateException` را می‌گیرد. `InvalidOperationException` از `SaveAttemptAsync` خط ۲۲۴–۲۳۶ این catch را رد می‌کند، ولی همان `await using` هنوز بدون commit بسته می‌شود.

## ویرایش

همان شکل. همگام‌سازی سند خط ۳۶۶ بیرون تراکنش خط ۳۷۰ است. `SaveChangesAsync` خط ۳۷۱ و ذخیره خودارزیابی داخل همان تراکنش‌اند. commit خط ۳۷۴ است.

## حذف سخت و حذف نرم

حذف نرم یک `SaveChangesAsync` خط ۴۸۰ است و تراکنش صریح ندارد. حذف سخت `TryDelete` فایل را در `RemoveRows` خط ۱۷۷ قبل از `SaveChangesAsync` خط ۵۶۹ انجام می‌دهد و `BeginTransaction` ندارد. یک `SaveChanges` مجموعه تغییر همان فراخوانی را در تراکنش ضمنی EF Core می‌گذارد. حذف فایل دیسک در آن تراکنش نیست. اگر `SaveChangesAsync` شکست بخورد، فایل ممکن است قبلاً حذف شده باشد و ردیف پایگاه بماند.

## داده نیمه‌کاره

| شکست | پایگاه داخل تراکنش ایجاد/ویرایش | دیسک |
| --- | --- | --- |
| ذخیره کارمند بعد از سند | ردیف کارمند و سند هنوز commit نشده اگر هر دو `SaveChanges` داخل تراکنش باشند | فایل promote‌شده خط ۱۳۰ برنمی‌گردد |
| خودارزیابی بعد از ذخیره کارمند | هر دو `SaveChanges` تا خط ۲۲۹ یا ۳۷۴ commit نمی‌شوند | همان |
| حذف سخت | یک `SaveChanges` خط ۵۶۹ | `TryDelete` خط ۱۷۷ زودتر است |

اجرای SQL برای دیدن برگشت واقعی انجام نشد.
