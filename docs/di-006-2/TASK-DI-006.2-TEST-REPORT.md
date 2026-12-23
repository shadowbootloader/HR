# TASK-DI-006.2 — گزارش آزمون

`HR_TEST_SQL` ست نبود. `SqlServerFixture` اجرا نشد. UI و WPF در زمان اجرا باز نشد. آزمون یکپارچه SQL اجرا نشد.

ساخت: `dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`. موفق. ۰ هشدار. ۰ خطا.

آزمون: `dotnet test HR.slnx -p:EnableWindowsTargeting=true` بدون `HR_TEST_SQL`. Failed 0، Passed 128، Skipped 16، Total 144. همان ۱۶ آزمون SQL رد شدند. `OrgChartLayoutTests` مانده و پاس است.

آزمون تازه برای factory یا نگهبان اضافه نشد. `HR.Tests` پروژه WPF را ارجاع نمی‌دهد و `ReloadAsync` خصوصی صفحه است. رساندن factory جعلی به این متد، یا ارجاع پروژه پنجره، یا نوع تازه برای آزمون، بیرون از ساختار موجود است. درگاه یا Store ساخته نشد. آزمونی نوشته نشد که ادعا کند کوئری واقعی زده یا زمینه بعد از کوئری بسته شده است.
