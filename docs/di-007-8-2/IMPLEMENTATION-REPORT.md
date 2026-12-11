# TASK-DI-007.8.2

والد: `5794c0da9198a16f200088dccea559831ede4ac9`. گزینه ب. این شاخه push نمی‌شود.

سازنده `EmployeeService(PersonnelDbContext, bool)` و سازنده بی‌آرگومان مانده‌اند. سازنده factory در `EmployeeService.cs` خط ۴۱ زمینه فیلد نمی‌سازد و factory را نمی‌بندد. `Dispose` خط ۹۰۲–۹۰۵ فقط وقتی `_ownsContext` است زمینه مالک را می‌بندد.

هر متد عمومی با `Enter` خط ۹۰۷ یک زمینه می‌سازد و در پایان موفق یا ناموفق همان را می‌بندد. اگر متد عمومی دیگری داخل همان عملیات صدا زده شود، `Enter` خط ۹۰۹ زمینه دوم نمی‌سازد. `SearchAsync` خط ۱۸۴ در نام خالی `GetAllAsync` را صدا می‌زند و آزمون آفلاین نشان داد فقط یک زمینه ساخته می‌شود.

پنج مسیر که factory داشتند به سازنده factory وصل شدند. `EmployeOverview` خط ۴۵، `EmployeeAssessmentCenterPage` خط ۵۹، و `Supplementary` خط ۸۷ روی سازنده بی‌آرگومان ماندند.

ناسازگاری فایل و پایگاه که در DI-007.8.1 باز ماند، اینجا بسته نشده است. `PENDING ARCHITECT APPROVAL` برای آن هنوز برقرار است.
