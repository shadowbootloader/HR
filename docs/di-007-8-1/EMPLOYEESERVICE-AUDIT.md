# ممیزی EmployeeService

درخت: `5794c0da9198a16f200088dccea559831ede4ac9`. کد عوض نشده است. SQL اجرا نشد.

## سازنده و فیلد

`EmployeeService` خط ۲۱. فیلد `_db` خط ۲۳ و `_ownsContext` خط ۲۴. سازنده خط ۲۶ زمینه را می‌گیرد و مالکیت پیش‌فرض false است. سازنده بی‌آرگومان خط ۳۲ `new PersonnelDbContext()` با `ownsContext: true` می‌سازد. `Dispose` خط ۸۷۹–۸۸۱ فقط اگر مالک باشد زمینه را می‌بندد.

## خواندن

این‌ها `SaveChanges` و `BeginTransaction` ندارند. یک کوئری روی `_db` می‌زنند. زمینه را خودشان نمی‌سازند و نمی‌بندند.

| متد | خط |
| --- | --- |
| `GetAllAsync` | ۳۸ |
| `GetByIdAsync` | ۶۱ |
| `GetByNationalCodeAsync` | ۱۴۸ |
| `GetByPersonnelCodeAsync` | ۱۵۶ |
| `SearchAsync` | ۱۶۶ |
| `ListDirectManagerOptionsAsync` | ۱۹۰ |
| `ExistsNationalCodeAsync` | ۵۸۶ |
| `ExistsPersonnelCodeAsync` | ۵۹۵ |

`ValidateAsync` خصوصی است و از ایجاد خط ۲۱۹ و ویرایش خط ۲۷۶ صدا زده می‌شود. کوئری است و ذخیره نمی‌کند.

## نوشتن

`CreateAsync` خط ۲۰۷. قبل از تراکنش: `DocumentLinkService.SyncEmployeeAsync(_db, employee)` خط ۲۲۰. تراکنش خط ۲۲۴. `SaveChangesAsync` خط ۲۲۶. اگر خودارزیابی باشد، `new AssessmentService(_db)` خط ۲۲۸. `CommitAsync` خط ۲۲۹. `catch` فقط `DbUpdateException` است، خط ۲۳۲–۲۳۵، و `RollbackAsync` ندارد.

`UpdateAsync` خط ۲۳۸. بار موجودیت خط ۲۴۷–۲۷۱ قبل از تراکنش است. `SyncEmployeeAsync` خط ۳۶۶ هم قبل از تراکنش است. تراکنش خط ۳۷۰. `SaveChangesAsync` خط ۳۷۱. خودارزیابی خط ۳۷۲–۳۷۳ روی همان `_db`. `CommitAsync` خط ۳۷۴. `catch` همان شکل خط ۳۷۶–۳۷۹ است.

`SoftDeleteAsync` خط ۴۷۳. یک `SaveChangesAsync` خط ۴۸۰. تراکنش صریح ندارد.

`HardDeleteAsync` خط ۴۸۴. `RemoveEmployeeAsync` خط ۵۳۵. یک `SaveChangesAsync` خط ۵۶۹. `BeginTransaction` ندارد.

`RestoreAsync` خط ۵۷۳. یک `SaveChangesAsync` خط ۵۸۰. تراکنش صریح ندارد.

استثنای دسترسی `AccessGuard.RequirePeopleManagement` در شروع ایجاد، ویرایش، حذف نرم، حذف سخت، و بازگردانی است و قبل از ذخیره پرتاب می‌شود.
