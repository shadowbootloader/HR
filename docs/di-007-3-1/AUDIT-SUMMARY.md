# جمع ممیزی BasicInfo

والد `ccf466f0206b2f5ca4d909a51921824d095de12a`. فقط سند. کد عوض نشده است.

یک تغییر محدود به بدنه `LoadExemptionMapAsync` کافی نیست. factory در آن متد نیست و کنترل سازنده بی‌آرگومان دارد (`BasicInfo.xaml.cs` ۲۶). کارخانه روی `AddEmployeePage` هست (`AddEmployeePage.xaml.cs` ۳۴) ولی به این کنترل نرسیده است. رساندن آن به سازنده بالادست یا به ویژگی کنترل لازم است. `PENDING ARCHITECT APPROVAL`.

عمر درست برای این کار، همان محدوده متد است، نه فیلد صفحه و نه زمینه مشترک با ذخیره کارمند. ذخیره در `SaveBtn_Click` سرویس جدا دارد (`AddEmployeePage.xaml.cs` ۲۰۷).

اگر گزینه ۱ تأیید شود، فایل‌های محتمل: `BasicInfo.xaml.cs` و نقطه ست کردن روی `AddEmployeePage` (XAML خط ۲۹ یا کد صفحه). صفحه‌های بالاتر از `AddEmployeePage` همین حالا factory را می‌دهند و برای این مورد لازم نیست دوباره عوض شوند.

آزمون واحد این متد در `HR.Tests` واقع‌بینانه نیست، چون آن پروژه WPF را ندارد. `OrgChartLayoutTests` این فرم را نمی‌پوشاند. آزمون UI و SQL اجرا نشده‌اند.
