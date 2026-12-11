# TASK-DI-007.3.2 — گزارش آزمون

`HR_TEST_SQL` ست نبود. `SqlServerFixture` اجرا نشد. WPF در زمان اجرا باز نشد. روی لینوکس بدون تغییر پیکربندی پایگاه، اجرای پنجره ممکن نیست. SQL اجرا نشد.

ساخت: `dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`. موفق. ۰ هشدار. ۰ خطا.

آزمون: `dotnet test HR.slnx -p:EnableWindowsTargeting=true` بدون `HR_TEST_SQL`. Failed 0، Passed 128، Skipped 16، Total 144.

آزمون factory جعلی برای این کنترل نوشته نشد. `HR.Tests` پروژه WPF را ارجاع نمی‌دهد و `BasicInfo` آنجا ساخته نمی‌شود. ادعای چنین آزمونی نیست.
