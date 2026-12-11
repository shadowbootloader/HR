# قرارداد مالکیت که باید بماند

کلاس: `ProfileCompletenessReader` در `HR.Core/Services/Data/ProfileCompleteness.cs`.

## سازنده بی‌آرگومان

خط ۱۱۲–۱۱۸. `db == null` یعنی خط ۱۱۶ `new PersonnelDbContext()` و `_owns = true`. زمینه فیلد است تا `Dispose`.

`Dispose` خط ۱۵۵–۱۵۸ فقط اگر `_owns` باشد `_db.Dispose()` را صدا می‌زند.

`ApplyRosterMetricsAsync` خط ۱۴۳ این مسیر را با `using` می‌رود. استثنا هم همان `using` را می‌بندد.

آزمون `DashboardTests` خط ۲۱۰–۲۱۹: بعد از `Dispose`، `ReadAllAsync` دوم باید `ObjectDisposedException` بدهد. این بند B4 است و برای سازنده بی‌آرگومان الزامی می‌ماند.

## سازنده قرضی

همان امضا، وقتی `PersonnelDbContext` داده شود. خط ۱۲۰–۱۲۲ فیلد را همان نمونه می‌گذارد و `_owns` را true نمی‌کند. پیش‌فرض `bool` برابر false است.

`DashboardService.GetAsync` خط ۹۱: `new ProfileCompletenessReader(_db)` بدون `using`. چون مالک نیست، رها شدن شیء زمینه مشترک را نمی‌بندد. اگر `ReadAllAsync` پرتاب شود، بستن زمینه با `Dispose` خود داشبورد است، نه با خواننده.

B1: هر هفت اجرا، از جمله این خواندن، روی همان `_db` می‌مانند. خواننده زمینه تازه نمی‌سازد.

B2: در حالت قرضی خواننده مالک نیست و زمینه را نمی‌بندد.

سازنده‌های `DashboardService` خط ۱۱–۳۱ یا زمینه قرضی را نگه می‌دارند یا یک بار از factory زمینه می‌سازند و در `_db` می‌گذارند. factory خواننده جدا از این فیلد نیست. `DashboardPage` خط ۳۷ factory را به سرویس داشبورد می‌دهد، نه به خواننده.

آزمون خط ۲۲۵–۲۳۲: `Dispose` داشبورد قرضی زمینه مشترک را زنده می‌گذارد و `GetAsync` دوم موفق است. آن `GetAsync` دوباره خط ۹۱ را با همان زمینه اجرا می‌کند. اگر خواننده در فراخوانی اول مالک شده و زمینه را بسته بود، این انتظار می‌شکست.

## چه چیزی این مرحله عوض نمی‌شود

امضای `ApplyRosterMetricsAsync`. بدنه `GetAsync`. تراکنش `EmployeeService`. XAML و اسکیما. B3 درباره `GeoService` است و این طراحی به آن دست نمی‌زند.
