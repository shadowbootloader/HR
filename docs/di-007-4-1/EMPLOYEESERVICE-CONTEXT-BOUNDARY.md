# مرز زمینه EmployeeService

صفحه به `EmployeeService` زمینه نمی‌دهد. خط ۷۵ و ۲۰۸ `new EmployeeService()` است. سازنده بی‌آرگومان، خط ۳۲ سرویس، خودش `new PersonnelDbContext()` می‌سازد و `ownsContext: true` است. `Dispose` خط ۸۸۱ همان را می‌بندد. `using` صفحه این را در موفقیت، `return` زودهنگام (۸۲، ۲۱۳، ۲۲۰)، و خطا تضمین می‌کند.

این زمینه با زمینه `LookupResolver` یکی نیست و نباید یکی شود. دلیل در خود صفحه است، خط ۲۰۶–۲۰۸: ذخیره باید زمینه تازه باشد تا گراف ناموفق برای کلیک بعدی نماند. `ToEntityAsync` تمام می‌شود، بعد سرویس کارمند ساخته می‌شود.

داخل سرویس، ایجاد و ویرایش زمینه را با سرویس‌های دیگر شریک می‌کنند. این مرز را این ممیزی عوض نمی‌کند.

| متد | خط | ترتیب |
| --- | --- | --- |
| `CreateAsync` | ۲۲۰ | `DocumentLinkService.SyncEmployeeAsync(_db, employee)` |
| همان | ۲۲۴ | `BeginTransactionAsync` |
| همان | ۲۲۵–۲۲۶ | `Add` و یک `SaveChangesAsync` |
| همان | ۲۲۸ | `AssessmentService(_db).RecordSelfAssessmentAsync` اگر خودارزیابی باشد |
| همان | ۲۲۹ | `CommitAsync` |
| `UpdateAsync` | ۲۴۷–۲۷۱ | خواندن گراف با `Include` روی `_db` |
| همان | ۳۶۶ | `DocumentLinkService` روی `_db` |
| همان | ۳۷۰–۳۷۳ | تراکنش، یک `SaveChangesAsync`، سپس خودارزیابی روی `_db`، سپس commit |

`AssessmentService(_db)` مالک زمینه نیست، چون آرگومان تهی نیست و `_ownsContext` درست نمی‌شود (`AssessmentService.cs` ۱۴–۲۴). `DocumentLinkService` زمینه خودش را نمی‌سازد.

بعد از ذخیره، `InterviewInfo.PersistAsync` خط ۲۲۷ و ۲۳۶ سرویس مصاحبه جدا می‌سازد. آن زمینه داخل تراکنش کارمند نیست. این ممیزی آن را به ذخیره وصل نمی‌کند.

نتیجه: زمینه مشترک لازم است، ولی فقط داخل `CreateAsync` و `UpdateAsync`، نه بین resolver و `EmployeeService`.
