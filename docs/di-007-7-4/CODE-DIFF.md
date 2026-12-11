# تفاوت

| فایل | کار |
| --- | --- |
| `HR/Pages/AddEmployeePage.xaml` | `x:Name="PersonalEducationInfo"` روی `EducationInfo` |
| `HR/Pages/AddEmployeePage.xaml.cs` | مقداردهی ویژگی بعد از `InitializeComponent`؛ چهار سازنده تنبل factory می‌گیرند |
| `HR/Controls/AddEmployees/EducationInfo.xaml.cs` | ویژگی factory و بررسی تهی بیرون از `catch` |
| `HR/Controls/AddEmployees/TripAbroad.xaml.cs` | سازنده اجباری و `new GeoService(factory)` |
| `HR/Controls/AddEmployees/Citizenship.xaml.cs` | همان |
| `HR/Controls/AddEmployees/ForeignCooperation.xaml.cs` | همان. دو `try` مانده‌اند |
| `HR/Controls/AddEmployees/ForeignRelatives.xaml.cs` | همان |

XAML خود چهار کنترل عوض نشده است. `LookupResolver.cs`، `GeoService.cs`، و `LookupCache.cs` نسبت به `65ade06` تفاوتی ندارند.
