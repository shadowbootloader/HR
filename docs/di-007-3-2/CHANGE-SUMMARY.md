# TASK-DI-007.3.2 — خلاصه تغییر

| فایل | تغییر |
| --- | --- |
| `HR/Pages/AddEmployeePage.xaml` | نام `PersonalBasicInfo` روی همان کنترل |
| `HR/Pages/AddEmployeePage.xaml.cs` | بعد از `InitializeComponent`، factory به کنترل داده می‌شود |
| `HR/Controls/AddEmployees/BasicInfo.xaml.cs` | ویژگی داخلی factory. بار معافیت از `CreateDbContext`. نبود factory بیرون از `catch` خطا می‌دهد |
| `docs/di-007-3-2/` | همین سه گزارش |

`PENDING ARCHITECT APPROVAL` نیست. ذخیره کارمند، `LookupBinder`، و صفحه‌های بالاتر عوض نشده‌اند.
