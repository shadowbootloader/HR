# نتیجه آزمون

`HR_TEST_SQL` تنظیم نبود. `SqlServerFixture` اجرا نشد. اتصال SQL زده نشد.

`dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`: موفق، ۰ هشدار، ۰ خطا.

`dotnet test` با `--no-build`: Failed 0، Passed 138، Skipped 16، Total 154. همان پایه ۱۳۸ / ۱۶ / ۰. آزمون تازه‌ای اضافه نشد، چون `HR.Tests` پروژه WPF را ندارد و آن ارجاع اضافه نشد.
