# TASK-DI-007.4.2.1

والد: `783640252546d2e38bd62628eae07c1262758e49`. این شاخه push نمی‌شود.

هر دو سایت `LookupResolver.LoadAsync` در `LoadEmployeeForEditAsync` و `SaveBtn_Click` همین شکل را دارند: اگر `DisposeAsync` موفق باشد، `throw;` همان استثنای بار را پرتاب می‌کند. اگر بستن هم خطا بدهد، `AggregateException` با متن داده‌شده ساخته می‌شود و `loadException` اولین `InnerException` است.

مسیر موفق عوض نشده است. فقط resolver بسته می‌شود. `EmployeeService`، تراکنش، و UI دست نخورده‌اند.

ساخت با `-warnaserror` موفق بود، ۰ هشدار. آزمون بدون `HR_TEST_SQL`: Failed 0، Passed 128، Skipped 16. WPF و SQL اجرا نشدند. `HR.Tests` پروژه WPF را ندارد، پس آزمون واحد این مسیر نوشته نشد.
