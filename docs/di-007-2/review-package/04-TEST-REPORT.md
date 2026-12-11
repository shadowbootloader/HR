# TASK-DI-007.2 — گزارش آزمون

`HR_TEST_SQL` ست نبود. `SqlServerFixture` اجرا نشد. WPF در زمان اجرا باز نشد. SQL اجرا نشد.

ساخت: `dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`. موفق. ۰ هشدار. ۰ خطا.

آزمون: `dotnet test HR.slnx -p:EnableWindowsTargeting=true` بدون `HR_TEST_SQL`. Failed 0، Passed 128، Skipped 16، Total 144. همان ۱۶ آزمون SQL رد شدند.

آزمون تازه‌ای برای این صفحه نوشته نشد. `LoadChartAsync` خصوصی WPF است و `HR.Tests` آن پروژه را ارجاع نمی‌دهد. آزمونی نیست که ادعا کند کوئری واقعی زده یا زمینه بعد از کوئری بسته شده است.
