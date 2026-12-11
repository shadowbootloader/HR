# چرخه سند کارمند

درخت: `b1f83b36cd8ac456728066505955cfd3c11d612d`. SQL اجرا نشد. ترتیب از متن کد است، نه از یک سقوط واقعی.

## ورود فایل

`ImagePicker.Choose` خط ۵۰–۵۹ فایل را با `FileStorageService.Stage` کپی می‌کند و فقط مسیر نسبی را برمی‌گرداند. `InterviewInfo` خط ۵۱ و ۵۸ همین کار را برای متن و صدا می‌کند. بایت در پایگاه نیست. توضیح `Document` خط ۱۱–۱۳.

## ایجاد و ویرایش کارمند

`CreateAsync` خط ۲۳۷ `SyncEmployeeAsync` را قبل از `BeginTransactionAsync` خط ۲۴۱ صدا می‌زند. `SaveChangesAsync` خط ۲۴۳ و `CommitAsync` خط ۲۴۶ داخل تراکنش‌اند. `UpdateAsync` همان ترتیب است: همگام‌سازی خط ۳۸۴، تراکنش خط ۳۸۸، ذخیره خط ۳۸۹، commit خط ۳۹۲.

`SyncEmployeeAsync` خط ۲۷ سندهای همان کارمند را می‌خواند. اگر فایل روی دیسک نباشد، خط ۳۹–۴۲ مسیر را زنده نگه می‌دارد و خطا نمی‌دهد. اگر باشد، `LinkAsync` خط ۴۵ آن را به `employees/{employeeId:N}` می‌برد. خط ۵۵ آدرس `PersonFile` را همان‌جا عوض می‌کند، قبل از commit.

`LinkAsync` خط ۱۱۵ اگر فایل نباشد `null` برمی‌گرداند. خط ۱۲۲–۱۲۷ اگر هش تکراری باشد فایل تازه‌وارد را `TryDelete` می‌کند و سند موجود را برمی‌گرداند. وگرنه `Promote` خط ۱۳۰، سپس `db.Documents.Add` خط ۱۴۷. `SaveChanges` اینجا نیست.

`RetireMissing` خط ۱۵۲ سند غایب را `IsDeleted = true` می‌کند و اگر مسیر مشترک نباشد خط ۱۶۳ `TryDelete` می‌زند. این هم قبل از commit است.

## حذف نرم و بازگردانی

`SoftDeleteAsync` خط ۴۹۱–۴۹۹ و `RestoreAsync` خط ۵۹۳–۶۰۰ فقط `Employee.IsDeleted` را عوض می‌کنند. `DocumentLinkService` را صدا نمی‌زنند. فایل و ردیف سند می‌مانند.

## حذف سخت

`HardDeleteAsync` خط ۵۵۵ `RemoveEmployeeAsync` را قبل از `SaveChangesAsync` خط ۵۸۹ صدا می‌زند. `BeginTransaction` ندارد. `RemoveRows` خط ۱۶۷–۱۷۷ اول ردیف‌ها را از زمینه برمی‌دارد و همان حلقه فایل را `TryDelete` می‌کند. اگر `File.Delete` پرتاب شود، ذخیره پایگاه هنوز نرسیده است.

## دپارتمان، کنار کارمند

`DepartmentService.CreateAsync` خط ۱۳۰ اول دپارتمان را ذخیره می‌کند، بعد خط ۱۳۱ لوگو را همگام می‌کند، بعد خط ۱۳۲ دوباره ذخیره می‌کند. `UpdateAsync` خط ۲۳۱–۲۳۲ همگام‌سازی و سپس یک ذخیره است. `DeleteAsync` خط ۲۹۲ حذف سند را قبل از ذخیره خط ۲۹۴ می‌زند. تراکنش صریح ندارند.

## چه چیزی نیست

`DeleteUnreferenced` در `FileStorageService` خط ۱۶۱ فقط از `FileStorageTests` خط ۴۹ صدا زده می‌شود. فراخوان تولید، ژورنال، صندوق خروجی، یا job آشتی در مخزن نیست.
