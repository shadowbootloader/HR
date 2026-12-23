# TASK-DI-007.4.2 — پیاده‌سازی

والد: `381fdcb95fa9446a7d5fb351427812ae6c86e484`. این شاخه push نمی‌شود.

فقط `HR/Pages/AddEmployeePage.xaml.cs` عوض شد.

بار ویرایش، خط ۸۵: `CreateDbContext`. خط ۸۷–۹۵ اگر `LoadAsync` قبل از برگرداندن resolver خطا بدهد، صفحه `DisposeAsync` می‌زند و `throw;` می‌کند. اگر resolver ساخته شود، `using` خط ۹۷ فقط همان را می‌بندد و resolver زمینه را می‌بندد. صفحه بار دوم زمینه را نمی‌بندد.

ذخیره، خط ۲۱۶ همان الگو است. `ToEntityAsync` داخل `using (lookups)` است. `new EmployeeService()` خط ۲۳۴ جدا مانده است. ترتیب `SaveChanges` و تراکنش داخل سرویس کارمند عوض نشده است.

دو `CreateDbContext` جدا هستند. هیچ‌کدام فیلد صفحه نیستند.
