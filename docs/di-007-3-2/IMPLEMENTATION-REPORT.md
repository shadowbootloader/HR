# TASK-DI-007.3.2 — پیاده‌سازی

والد: `ccf466f0206b2f5ca4d909a51921824d095de12a`. این شاخه از همان ساخته شد و push نمی‌شود.

`AddEmployeePage.xaml` خط ۲۹ به کنترل نام `PersonalBasicInfo` داده شد. ظاهر عوض نشده است.

`BasicInfo` خط ۲۳–۲۹ یک ویژگی داخلی معمولی است، نه DependencyProperty. فیلد پشتیبان فقط factory است. `PersonnelDbContext` فیلد نیست.

سازنده `AddEmployeePage` خط ۴۲ `InitializeComponent` را صدا می‌زند و خط ۴۳ factory را به کنترل می‌دهد. سازنده ویرایش خط ۴۸ همان سازنده را صدا می‌زند، پس هر دو مسیر ست می‌کنند.

ترتیب WPF: `InitializeComponent` کنترل را می‌سازد و `FillCombos` رویداد `Loaded` را ثبت می‌کند. صفحه در آن لحظه هنوز داخل درختی که بار شده باشد نیست. `Loaded` وقتی بالا می‌آید که صفحه بعد از بازگشت سازنده به فریم برود. پس خط ۴۳ قبل از `BasicInfo_Loaded` اجرا می‌شود.

`LoadExemptionMapAsync` خط ۷۴–۷۶ اگر factory نباشد، بیرون از `try`، `InvalidOperationException` می‌دهد. خط ۷۹ یک زمینه از factory می‌سازد. نوع معافیت و دلیل، به همان ترتیب و با `AsNoTracking`، روی همان زمینه خوانده می‌شوند. `catch` خالی فقط خطای داخل `try` را می‌گیرد. زمینه فیلد نیست.
