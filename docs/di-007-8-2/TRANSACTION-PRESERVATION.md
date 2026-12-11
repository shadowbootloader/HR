# حفظ تراکنش

تأیید می‌شود. ترتیب و مرز عوض نشده است. فقط `_db` به `Db` همان عملیات تبدیل شده است.

ایجاد، `EmployeeService.cs`:

- همگام‌سازی سند خط ۲۳۷، هنوز قبل از تراکنش
- `BeginTransactionAsync` خط ۲۴۱
- `SaveChangesAsync` خط ۲۴۳
- `new AssessmentService(Db)` خط ۲۴۵، همان نمونه `Db`
- `CommitAsync` خط ۲۴۶

ویرایش:

- همگام‌سازی سند خط ۳۸۴، قبل از تراکنش
- `BeginTransactionAsync` خط ۳۸۸
- `SaveChangesAsync` خط ۳۸۹
- `AssessmentService(Db)` خط ۳۹۱
- `CommitAsync` خط ۳۹۲

`AssessmentService.cs` و `SaveAttemptAsync` در diff نیستند. خط ۲۶۵ همان جا اگر تراکنش جاری باشد تراکنش خودش را commit نمی‌کند. چون زمینه همان است، `CurrentTransaction` تراکنش خط ۲۴۱ یا ۳۸۸ است.

حذف فایل و `Promote` هنوز بیرون تراکنش‌اند. این ریسک بسته نشده است.
