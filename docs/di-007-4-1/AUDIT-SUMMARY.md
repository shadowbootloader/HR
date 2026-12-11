# جمع ممیزی AddEmployeePage

والد `381fdcb95fa9446a7d5fb351427812ae6c86e484`. فقط سند.

دو `new PersonnelDbContext()` صفحه، خط ۸۵ و ۲۰۲، هر دو ورودی `LookupResolver.LoadAsync` هستند. resolver آن‌ها را می‌بندد. هیچ‌کدام زمینه ذخیره کارمند نیستند.

`EmployeeService` در خط ۷۵ و ۲۰۸ زمینه خودش را می‌سازد. ایجاد و ویرایش داخل سرویس یک تراکنش با `DocumentLinkService` و `AssessmentService` دارند. آن اشتراک لازم است و دست نمی‌خورد.

factory صفحه از قبل از فهرست کارکنان و ردیف می‌رسد. تعویض دو ساخت مستقیم به `CreateDbContext` سازنده یا ناوبری جدید نمی‌خواهد.

پیشنهادی، در انتظار تأیید معمار ارشد: هر سایت resolver جدا، از factory، و همچنان جدا از `EmployeeService`.

`PENDING ARCHITECT APPROVAL`: بستن زمینه اگر `LoadAsync` خطا بدهد و resolver نسازد. و اینکه صفحه بعدها خودش زمینه سرویس کارمند را از factory بسازد یا نه.

آزمون این صفحه در `HR.Tests` واقع‌بینانه نیست. WPF ارجاع نشده است. SQL و UI اجرا نشده‌اند.
