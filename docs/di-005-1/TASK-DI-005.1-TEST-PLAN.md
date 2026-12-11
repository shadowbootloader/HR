# TASK-DI-005.1 — برنامه آزمون

این وظیفه آزمونی اجرا نکرد. `HR_TEST_SQL` ست نشود. `SqlServerFixture` صدا زده نشود. `LeaveFlowTests` همان آزمون SQL بماند و رد شود.

آزمون تازه فقط وقتی پیاده‌سازی مجاز شد، در `HR.Tests`، با factory جعلی. اتصال باز نشود. `CreateDbContext` اگر در مسیر آزمون نباید کوئری بزند، یا اصلاً صدا زده نشود یا قبل از کوئری استثنا بدهد. `Thread.Sleep` نباشد. جایی که ترتیب ساخت و بستن مهم است، `TaskCompletionSource` با `RunContinuationsAsynchronously`.

مسیر کوئری واقعی آفلاین نیست: `AnyAsync` و `SaveChangesAsync` اتصال می‌خواهند. درگاه داخلی مثل `LookupStore` برای مرخصی اینجا تصویب نشده است. افزودن آن `PENDING ARCHITECT APPROVAL` است و جزو این برنامه نیست.

| شناسه | ترتیب | انتظار |
| --- | --- | --- |
| L1 | `new LeaveService(factory)` | `CreateDbContext` صفر بار. `Dispose` سرویس، factory را نبندد و زمینه نسازد |
| L2 | بدون نقش منابع انسانی، `RegisterAsync` و `EndAsync` | همان `UnauthorizedAccessException` دسترسی. `CreateDbContext` صفر |
| L3 | نوع بیرون از `Types`، سپس تاریخ پایان قبل از شروع | متن‌های خط ۴۴ و ۴۶. هر دو قبل از `CreateDbContext`. شمارش ساخت صفر |
| L4 | دو بار L3 پشت سر هم | بار دوم هم زمینه نمی‌سازد. زمینه بار اول زنده نمانده چون ساخته نشده |
| L5 | factory که `CreateDbContext` را با `TaskCompletionSource` علامت می‌زند و بعد استثنا می‌دهد. یک `RegisterAsync` با نوع و تاریخ معتبر و نقش مجاز | علامت ساخت می‌رسد، استثنا همان استثنای factory است، و تا تمام شدن این فراخوان فراخوان دوم شروع نمی‌شود |
| L6 | سازنده `LeaveService(db)` که db بیرونی است | `Dispose` سرویس آن db را نبندد. این مسیر `LeaveFlowTests` خط ۹۱ است |

پنجره و دکمه آزمون UI ندارند. تا بستن مورد رساندن factory، آزمونی برای `LeaveWindow` نوشته نمی‌شود.

`Close` و `Covers` در `LeaveTests` خط ۱۳–۲۷ همین حالا آفلاین‌اند و باید همان بمانند.
