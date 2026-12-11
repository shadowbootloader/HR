# نقشه پایگاه

`Document` در `Document.cs` خط ۱۴–۳۲. `EmployeeId` و `DepartmentId` هر دو تهی‌پذیرند. `IsDeleted` حذف نرم سند است، جدا از حذف نرم کارمند.

`PersonnelDbContext` خط ۶۰۴–۶۱۸ جدول `Document`. کلید `DocumentId`. مسیر تا ۵۰۰ نویسه، هش ۶۴ نویسه. ایندکس یکتا روی مسیر یا هش در این نگاشت نیست. حذف کارمند یا دپارتمان `DeleteBehavior.NoAction` است، خط ۶۱۵–۶۱۷. پس حذف سخت کارمند باید خودش ردیف سند را بردارد. این کار در `RemoveRows` خط ۱۷۵ است.

`PersonFile` در `ChildEntities.cs` خط ۲۷۲–۲۸۴ آدرس را در `FileAddress` نگه می‌دارد، نه بایت را. نگاشت خط ۵۸۹–۵۹۴، حداکثر ۵۰۰ نویسه. رابطه اعلام‌شده‌ای از `PersonFile` به `Document` در این فایل نیست. پیوند فقط از روی مسیر و هش در `LinkAsync` است.

`DocumentType` خط ۵۹۶–۶۰۱ عنوان یکتا دارد. `RequireTypeIdAsync` خط ۱۹۴–۲۰۴ اگر عنوان نوع سند نباشد خطا می‌دهد. این خطا بعد از `Promote` خط ۱۳۰ است: فایل جابه‌جا شده و ردیف هنوز `Add` نشده اگر نوع سند پیدا نشود.

حذف نرم کارمند ردیف `Document` را تغییر نمی‌دهد. `SoftDeleteAsync` خط ۴۹۸ فقط `Employee.IsDeleted` است.
