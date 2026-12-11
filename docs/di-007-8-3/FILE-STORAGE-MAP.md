# نقشه فایل

ریشه از `FileStorageService.Load` خط ۶۴–۷۸: متغیر `HR_FILE_STORAGE`، وگرنه `FileStorage:RootPath` در `appsettings.json` خط ۳۴۵–۳۴۸، وگرنه `CommonApplicationData/HRSuite/files` خط ۷۴–۷۸. سازنده خط ۵۷ پوشه را می‌سازد.

| عمل | متد | خط | مسیر |
| --- | --- | --- | --- |
| مرحله | `Stage` / `CopyInto` | ۸۱–۸۴ و ۲۲۰ | `_staging/{guid:N}{ext}` با `File.Copy` و `overwrite: false` |
| ارتقا | `Promote` | ۸۸–۱۱۷ | اگر از قبل زیر `owner/` باشد همان می‌ماند. وگرنه `{owner}/{guid:N}{ext}`. زیر ریشه `File.Move`، بیرون ریشه `File.Copy` |
| مالک کارمند | `SyncEmployeeAsync` | ۴۹ | `employees/{employeeId:N}` |
| مصاحبه | `InterviewService.Promote` | ۷۳ | `employees/{employeeId:N}/interviews` |
| لوگوی دپارتمان | `SyncDepartmentLogoAsync` | ۷۶ | `departments/{departmentId}` |
| جانبی | `WriteMeta` | ۳۰۱–۳۱۱ | همان مسیر به‌اضافه `.meta.json` |
| قدیمی | `FullPath` | ۱۳۰–۱۳۴ | `ApplicationData/HRSuite/Media/{fileName}` اگر فایل زیر ریشه نباشد |

پسوند مجاز خط ۳۳–۴۶. تصویر تا ۱۰ مگابایت و سند تا ۲۰ مگابایت، خط ۳۰–۳۱ و ۲۱۶–۲۱۸. هش SHA-256 خط ۱۸۸–۱۹۲.

`TryDelete` خط ۱۳۸–۱۵۸ فایل و متا را حذف می‌کند و استثنا را نمی‌گیرد. `File.Delete` می‌تواند پرتاب شود. اگر مسیر زیر ریشه نباشد false برمی‌گرداند و چیزی حذف نمی‌کند.

قفل، نسخه پشتیبان، و سطل بازیافت در این کلاس نیست. نام مقصد GUID است، پس برخورد نام مقصد در عمل از شمارنده فایل نمی‌آید. برخورد منطقی از هش تکراری است، خط ۱۲۲–۱۲۷، نه از نام یکسان.
