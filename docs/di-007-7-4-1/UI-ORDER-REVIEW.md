# بازبینی ترتیب UI

نقصی در ترتیب دیده نشد. آرایه `LazySections` در `AddEmployeePage.xaml.cs` خط ۲۰–۲۷ همان ترتیب قبلی است: سفر، همکاری خارجی، تابعیت، بستگان در میان بقیه بخش‌ها.

`LoadRemainingSectionsAsync` خط ۱۲۳–۱۳۶ برای هر کلید اول `GetOrCreate` خط ۱۳۰ و بعد، اگر والد نداشته باشد، `DataContainerST.Children.Add` خط ۱۳۳. سازنده‌های چهار کنترل factory را در همان `new` می‌گیرند و سپس برمی‌گردند. پس factory قبل از پیوستن به درخت حاضر است. `Loaded` هر کنترل داخل سازنده ثبت می‌شود (`TripAbroad` خط ۲۵، `Citizenship` خط ۲۵، `ForeignCooperation` خط ۲۵، `ForeignRelatives` خط ۲۵) و بدنه `Loaded` بعد از `Loaded -=` همان متد اجرا می‌شود.

`EducationInfo` در XAML است، نه در `GetOrCreate`. سازنده‌اش خط ۴۶ `Loaded` را ثبت می‌کند. این سازنده هنگام `InitializeComponent` صفحه خط ۴۲ اجرا می‌شود. مقدار factory خط ۴۳ بلافاصله بعد از آن است و قبل از ثبت `Loaded` صفحه خط ۴۵.

## ترتیب داده هر کنترل

`EducationInfo_Loaded` خط ۵۳–۵۶ اول وضعیت تحصیل، بعد مقطع، بعد `FillProvincesAsync`. شهرها هنوز از `SelectionChanged` خط ۵۹–۶۱ می‌آیند، بعد از پر شدن استان.

`TripAbroad_Loaded` خط ۳۴–۴۴ کشورها را می‌خواند، مبدأ و مقصد را می‌گذارد، و بعد خط ۴۴ `LookupBinder.FillTitlesAsync` نوع حمل را صدا می‌زند. هر دو داخل همان `try` خط ۳۲ هستند.

`ForeignCooperation_Loaded` دو `try` جدا دارد: کشورها خط ۳۲–۴۶، و نوع مرکز از `LookupCache` خط ۴۸–۶۰. شکست اول دومی را حذف نمی‌کند.

`Citizenship_Loaded` خط ۳۲–۴۰ یک خواندن کشور است و اگر خالی باشد خط ۳۶ برمی‌گردد. `ForeignRelatives_Loaded` خط ۳۲–۴۰ همان شکل است و خط ۳۶ برمی‌گردد. رفتار انتخاب و پر کردن کمبو عوض نشده است.
