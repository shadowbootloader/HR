# فهرست زمینه AddEmployeePage

خوانده شده روی `381fdcb95fa9446a7d5fb351427812ae6c86e484`. کد عوض نشده است. خط‌های ۸۴ و ۲۰۱ ممیزی قبلی، بعد از تزریق BasicInfo، ۸۵ و ۲۰۲ شده‌اند.

| فایل | کلاس | متد | خط | ساخت | مالک | عمر |
| --- | --- | --- | --- | --- | --- | --- |
| `AddEmployeePage.xaml.cs` | `AddEmployeePage` | سازنده | ۳۴، ۳۹–۴۳ | factory تزریق‌شده | صفحه | تا عمر صفحه. زمینه نیست |
| همان | همان | سازنده ویرایش | ۴۸ | همان factory | صفحه | همان |
| همان | همان | `LoadEmployeeForEditAsync` | ۷۵ | `new EmployeeService()` | سرویس، `ownsContext: true` | `using` تا پایان متد یا `return` خط ۸۲ |
| همان | همان | `LoadEmployeeForEditAsync` | ۸۵ | `new PersonnelDbContext()` به `LookupResolver.LoadAsync` | `LookupResolver.Dispose` خط ۹۶–۱۰۱ | `using` تا پایان متد |
| همان | همان | `SaveBtn_Click` | ۲۰۲ | `new PersonnelDbContext()` به `LookupResolver.LoadAsync` | همان resolver | `using` تا پایان `try` یا خطا |
| همان | همان | `SaveBtn_Click` | ۲۰۸ | `new EmployeeService()` | سرویس | `using` جدا از resolver |
| `EmployeeService.cs` | `EmployeeService` | سازنده بی‌آرگومان | ۳۲ | `new PersonnelDbContext()` | سرویس | تا `Dispose` خط ۸۸۱ |
| `LookupResolver.cs` | `LookupResolver` | `LoadAsync` | ۲۷–۳۰ | زمینه را می‌گیرد، نمی‌سازد | مصرف‌کننده و در `Dispose` مالک بستن | تا `Dispose` فراخوان |

جای دیگر در این فایل `new PersonnelDbContext` نیست. `CancelBtn_Click` خط ۲۷۲ فقط factory را به `EmployeeListPage` می‌دهد.

سازنده صفحه از `EmployeeListPage.xaml.cs` خط ۳۴۶ و `EmployeeRowControl.xaml.cs` خط ۱۲۶ صدا زده می‌شود. هر دو factory را می‌دهند. `Loaded` خط ۵۴ اشتراک را برمی‌دارد و در ویرایش `LoadEmployeeForEditAsync` را صدا می‌زند. ذخیره خط ۱۵۶ اگر `_isSaving` باشد برمی‌گردد. خط ۱۵۸–۱۹۹ اعتبار فرم است و زمینه نمی‌سازد. خط ۱۹۹ پرچم را روشن می‌کند. `finally` خط ۲۵۶–۲۵۸ آن را خاموش می‌کند.
