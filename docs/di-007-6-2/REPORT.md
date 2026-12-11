# TASK-DI-007.6.2

والد: `41f4dbe5244dd7d86e447da2e7238007f734ec9c`. این شاخه push نمی‌شود. کد تولید عوض نشده است.

## چه عوض شد

نام collection از `sqlserver` به `AuthSession` عوض شد. تعریف همان است: `CollectionDefinition` به‌اضافه `ICollectionFixture<SqlServerFixture>` در `EmployeeDepartmentFlowTests.cs`. بدنه `SqlServerFixture` دست نخورده است.

`AuthServiceFactoryLifetimeTests` و `LeaveServiceFactoryLifetimeTests` به همین collection اضافه شدند. کلاس‌هایی که از قبل در `sqlserver` بودند همان‌جا ماندند، از جمله `LookupSeedTests` که `SignIn` ندارد ولی عضو قبلی همین collection است. کلاس‌هایی که جلسه را عوض نمی‌کنند و بیرون collection بودند جابه‌جا نشدند. از جمله `DashboardTests`، `LeaveTests`، `EmployeeFormFieldRules`، و `DashboardServiceFactoryLifetimeTests`.

## fixture قبل از اجرا

`SqlServerFixture.InitializeAsync` خط ۱۴ متغیر `HR_TEST_SQL` را می‌خواند. اگر تهی باشد خط ۱۵–۱۹ `IsAvailable` را false می‌کند و `return` می‌زند. تا آن خط `SqlConnection` ساخته نمی‌شود و `DROP DATABASE` خط ۳۱–۳۵ اجرا نمی‌شود. عضو شدن دو کلاس factory این fixture را می‌سازد، ولی با متغیر تنظیم‌نشده همان بازگشت زودرس است. این متن قبل از حلقه آزمون خوانده شد. `HR_TEST_SQL` در هیچ اجرایی تنظیم نشد.

## آزمون

فهرست نام آزمون نسبت به والد یکی است: ۱۴۷ نام. چیزی حذف یا skip تازه نشده است.

`dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`: ۰ هشدار، ۰ خطا.

مجموعه کامل، هر ۸ بار: Failed 0، Passed 131، Skipped 16، Total 147. همان شمار پایه قبلی.
