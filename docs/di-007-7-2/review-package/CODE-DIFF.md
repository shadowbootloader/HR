# تفاوت کد

فقط `HR.Core/Services/Data/GeoService.cs` و آزمون جدید `HR.Tests/GeoServiceFactoryLifetimeTests.cs`. کنترل‌ها، `LookupResolver`، `LookupCache`، اسکیما، و سرویس‌های دیگر در diff نیستند.

`GeoService` سه حالت دارد:

- `GeoService()` مثل قبل `new PersonnelDbContext()` با `ownsContext: true`.
- `GeoService(PersonnelDbContext, bool ownsContext = false)` مثل قبل.
- `GeoService(IDbContextFactory<PersonnelDbContext>)` فقط factory را ذخیره می‌کند. `CreateDbContext` در سازنده صدا زده نمی‌شود.

`UseAsync` اگر factory باشد یک زمینه می‌سازد، کار را روی آن اجرا می‌کند، و با `await using` می‌بندد. وگرنه همان فیلد را می‌دهد.

بدنه کوئری‌ها به متد خصوصی با آرگومان `PersonnelDbContext` رفت. `GetChildrenAsync` همان آرگومان را در `try` و `catch` استفاده می‌کند. `FindCountryNodeAsync` متد عمومی `FindCountryAsync` را صدا نمی‌زند تا زمینه دوم ساخته نشود. `ResolveLocationNodeAsync` هم `GetProvincesAsync` و `GetCitiesAsync` خصوصی را با همان زمینه صدا می‌زند.

ورودی خالی قبل از `UseAsync` برمی‌گردد تا زمینه بی‌کوئری ساخته نشود. نتیجه همان `null` قبلی است.
