# TASK-DI-007.7.2

والد: `add6d769238ff19bf2105d08d4b7cd0225b19bed`. این شاخه push نمی‌شود.

## عمر زمینه

قبل: هر سه سازنده یک فیلد `_db` داشتند. سازنده بی‌آرگومان زمینه را می‌ساخت و تا `Dispose` مالک بود. سازنده `PersonnelDbContext` فقط اگر `ownsContext` true باشد می‌بست. همه متدهای عمومی و `GetChildrenAsync` همان فیلد را می‌خواندند.

بعد، فقط حالت factory فرق دارد. سازنده `IDbContextFactory<PersonnelDbContext>` factory را نگه می‌دارد و زمینه فیلد نمی‌سازد. `Dispose` سرویس factory را نمی‌بندد. هر ورود عمومی که کوئری لازم دارد یک `CreateDbContext` می‌زند و با `await using` همان زمینه را در پایان موفق یا ناموفق می‌بندد. متد خصوصی همان زمینه را می‌گیرد و زمینه تازه نمی‌سازد.

سازنده بی‌آرگومان و سازنده قرضی همان قرارداد را دارند. قرضی هنوز زمینه را نمی‌بندد. بعد از `Dispose` مالک، `GetCountriesAsync` و `GetProvincesAsync` هنوز `ObjectDisposedException` می‌دهند.

## شمار زمینه در حالت factory

| متد عمومی | اگر کوئری لازم نباشد | اگر کوئری لازم باشد |
| --- | --- | --- |
| `GetCountriesAsync` | — | ۱ |
| `GetProvincesAsync` | — | ۱، و `GetChildrenAsync` روی همان زمینه |
| `GetCitiesAsync` | — | ۱، و `GetChildrenAsync` روی همان زمینه |
| `FindCountryAsync` | ۰ وقتی نام خالی است | ۱ |
| `FindCountryNodeAsync` | ۰ وقتی نام خالی است | ۱، نه دو. جستجوی کشور روی همان زمینه است |
| `ResolveLocationNodeAsync` | ۰ وقتی استان خالی است | ۱. استان و شهر از همان زمینه خوانده می‌شوند |
| `FindLocationNodeByNameAsync` | ۰ وقتی نام خالی است | ۱ |
| `FindLocationNameByNodeAsync` | ۰ وقتی گره تهی است | ۱ |
| `FindCountryNameByIdAsync` | — | ۱ |

پنج کنترل و `LookupResolver` هنوز `new GeoService()` یا `new GeoService(db)` می‌زنند و به حالت factory نرسیده‌اند.

## آنچه آفلاین دیده نشد

کوئری موفق جغرافیا بدون SQL اجرا نشد. بستن زمینه بعد از خواندن موفق همان `await using` است، ولی این مسیر با داده واقعی اجرا نشد. شاخه `GetChildrenAsync` فقط وقتی فهرست استان خالی است یا استان پیدا شده وارد می‌شود. آزمون آفلاین روی اولین کوئری، قبل از آن شاخه، با خطای مدل `HierarchyId` می‌ایستد. پس اشتراک زمینه در آن شاخه با شمار `CreateDbContext` روی خود متد عمومی ثابت شد، نه با دیدن کوئری دوم.
