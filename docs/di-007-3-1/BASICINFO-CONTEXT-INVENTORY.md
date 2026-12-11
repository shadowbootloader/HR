# فهرست زمینه BasicInfo

خوانده شده روی `ccf466f0206b2f5ca4d909a51921824d095de12a`. کد عوض نشده است.

| محل | خط | چیست |
| --- | --- | --- |
| `HR/Controls/AddEmployees/BasicInfo.xaml.cs` | ۱۵ | `class BasicInfo` |
| همان | ۲۶–۳۰ | `BasicInfo()`. فقط همین سازنده. آرگومان ندارد |
| همان | ۴۲ و ۴۵–۴۷ | `Loaded` یک بار: اول قطع اشتراک، بعد پر کردن کمبو |
| همان | ۵۲ | تنها صدای `LoadExemptionMapAsync` |
| همان | ۶۵–۷۵ | تعریف متد |

زمینه در خط ۶۹ ساخته می‌شود: `await using var db = new PersonnelDbContext()`. مالک همان متد است. فیلد کلاس نیست. فیلدهای ۲۱ و ۲۲ بعد از بستن زمینه می‌مانند: `List<ExemptionReason> _reasons` و `Dictionary<string, byte> _typeIdByTitle`. هر دو `AsNoTracking` هستند (۷۰–۷۱).

`new PersonnelDbContext` دیگری در این کلاس نیست. `GeoService` و `EmployeeService` اینجا ساخته نمی‌شوند. کمبوهای ازدواج، نظام‌وظیفه، نوع معافیت، دلیل، دین و مذهب از `LookupBinder` و `LookupCache` می‌آیند (۴۹–۶۰)، نه از این زمینه.

تنها جای ساخت کنترل، `HR/Pages/AddEmployeePage.xaml` خط ۲۹ است: `<addemployees:BasicInfo>` داخل `DataContainerST`. `new BasicInfo(...)` در کد نیست. `AddEmployeePage` از DI-005 فیلد `_dbContextFactory` دارد (`AddEmployeePage.xaml.cs` ۳۴ و ۳۹) ولی آن فیلد خصوصی است و به این کنترل داده نمی‌شود.
