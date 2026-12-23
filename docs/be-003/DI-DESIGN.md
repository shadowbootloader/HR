# طراحی DI

وضعیت: **Proposed — pending senior-architect approval**.

## وضع فعلی

`App` (`HR/App.xaml.cs`) ریشه ترکیب نیست. هر صفحه سرویس را با `new` می‌سازد. سازنده‌های `HR.Core` اگر context نگیرند خودشان `PersonnelDbContext` می‌سازند و در `Dispose` فقط وقتی `_ownsContext` درست باشد آن را می‌بندند. این مالکیت دستی امروز جلوی بستن context قرضی را می‌گیرد، به شرطی که فراخوان `Dispose` را صدا بزند. `LoginWindow` و `LeaveWindow` این کار را در `Closed` می‌کنند. بقیه صفحات بیشتر `using` دارند.

`MainWindow` صفحه را تا پایان پنجره اصلی زنده نگه می‌دارد (`GetPage`). اگر یک `DbContext` داخل آن صفحه فیلد شود، change tracker برای ده‌ها دقیقه روی نخ UI می‌ماند، موجودیت کهنه نشان می‌دهد، و دو رویداد `async void` هم‌زمان روی همان نمونه ایمن نیستند. امروز بیشتر صفحه‌های کش‌شده این اشتباه را نمی‌کنند، چون context را فیلد نمی‌کنند. طراحی جدید نباید این عادت را با یک scoped context سراسری بدتر کند.

`LookupCache` خلاف این عادت است: یک context برای کل فرآیند، و `ResolveAsync` بدون قفل روی همان نمونه درج می‌کند. `GetAsync` فقط ساخت اول را با `SemaphoreSlim` محافظت می‌کند.

## وضع هدف

یک ریشه ترکیب در فرآیند WPF. context هرگز singleton یا scoped کل پنجره نباشد. هر عملیات UI یک context کوتاه از factory بگیرد، کار را تمام کند، و همان را ببندد. سرویس‌های بی‌حالت یا خالص singleton باشند. سرویس EF یا factory context بگیرد یا خودش برای یک عملیات ساخته شود و مالک context نباشد، مگر اینکه factory را داخل همان متد باز و بسته کند.

## محل ریشه ترکیب

پیشنهاد: کلاس تازه `HR/Composition/AppComposition.cs` در پروژه WPF، و نگه‌داشتن `IServiceProvider` روی `App`. `OnStartup` قبل از `ShowLogin` آن را بسازد. `HR.Core` به بسته DI وابسته نشود تا دامنه و سرویس فعلی مجبور به ارجاع میزبان WPF نشوند. ثبت در لایه Presentation است، چون عمر پنجره و dispatcher آنجاست.

گزینه ردشده برای مرحله اول: پروژه جدا `HR.Infrastructure` فقط برای ثبت DI. انتقال زودهنگام فایل‌ها با قید «جابه‌جا نکن» نمی‌خواند و خطر اولین کار را بالا می‌برد.

## ثبت و طول عمر، مخصوص این برنامه

| ثبت | طول عمر پیشنهادی | چرا در این WPF |
| --- | --- | --- |
| `IDbContextFactory<PersonnelDbContext>` | singleton | factory نخ‌امن است. هر `CreateDbContext` نمونه تازه می‌دهد. با پنجره طولانی و کلیک موازی سازگار است. `OnConfiguring` امروز اگر options آمده باشد اتصال را دوباره نمی‌گذارد، پس factory باید همان `PersonnelConnection.Resolve()` و `UseHierarchyId` را در options بگذارد |
| `PersonnelDbContext` به‌صورت scoped یا singleton | پیشنهاد نمی‌شود | scoped در WPF بدون scope به‌ازای عملیات، یا به کل پنجره می‌چسبد یا اصلاً scope ندارد. singleton ردیابی را بین صفحات قاطی می‌کند |
| `EmployeeService` و بقیه سرویس‌های EF | transient، یا بهتر: اصلاً از container به‌صورت آماده ساخته نشوند | اگر transient یک context تزریق‌شده singleton را بگیرند، همان خطای عمر طولانی برمی‌گردد. الگوی امن: متد عملیات `factory.CreateDbContext()` را در `await using` باز کند |
| `FileStorageService` | singleton | مسیر دیسک و حد حجم است، context ندارد. `Load()` امروز هم همین نقش را دارد |
| `AssessmentAttemptScorer` و بقیه کلاس‌های ایستای خالص | ثبت نمی‌شوند | تابع خالص‌اند. پوشاندنشان در DI رفتار را عوض نمی‌کند و سود آزمون ندارد |
| `AuthSession` | فعلاً ایستا بماند | عوض کردنش قرارداد همه `CreatedBy`هاست و خارج از DI اولیه است |

`IServiceScopeFactory` برای وقتی مفید است که چند سرویس باید یک context را در یک عملیات شریک شوند، مثل امروز که `EmployeeService` context خودش را به `AssessmentService` و `DocumentLinkService` می‌دهد. آن اشتراک باید مرز یک ذخیره باشد، نه مرز یک صفحه. scope را در code-behind دور همان کلیک باز کنید و در `finally` ببندید، روی dispatcher همان کلیک. context را به کنترل فرزند کش‌شده ندهید.

## تزریق به Page

WPF صفحه را با `new` در `GetPage` می‌سازد و سازنده XAML معمولاً بی‌آرگومان است. سه گزینه:

1. صفحه بی‌آرگومان بماند و داخل هندلر از `App.Services` یک factory بگیرد. کمترین تغییر XAML. پیشنهاد مرحله دوم به بعد.
2. factory صفحه در `MainWindow.GetPage` سرویس را از container بگیرد و به سازنده صفحه بدهد. XAML دیگر آن صفحه را در markup نسازد. تغییر ناوبری است و باید صفحه‌به‌صفحه باشد.
3. ViewModel تازه و `DataContext`. امروز ViewModel وجود ندارد. ساخت همزمان ViewModel برای همه صفحات بازنویسی UI است و در نقشه اولیه نیست.

پیشنهاد: گزینه ۱ تا وقتی یک صفحه الگو ثابت شود. بعد، اگر همان صفحه پایدار ماند، گزینه ۲ فقط برای همان صفحه.

`async void` در کلیک و `Loaded` امروز هست. ادامه باید `await` را تمام کند و context را قبل از برگشت به dispatcher ببندد. context را داخل `Task.Run` نفرستید. EF و اتصال SQL این کد روی نخ UI بعد از `await` ادامه پیدا می‌کنند، به شرط اینکه context را بین دو کلیک نگه نداریم.

## Dispose

- factory را با بستن برنامه رها کنید (`App.OnExit` اگر provider خودش `IDisposable` است).
- context هر عملیات را همان عملیات ببندد، حتی اگر استثنا بیاید.
- سرویسی که context را قرض گرفته `Dispose` نزند. پرچم `_ownsContext` تا روزی که call siteها به factory منتقل شوند باید بماند، وگرنه context دوبار بسته می‌شود یا زود بسته می‌شود.
- `LookupResolver.Dispose` امروز context ورودی را می‌بندد. این قرارداد با `using` در `AddEmployeePage` جور است. تغییر بی‌خبر آن نشت یا dispose دوباره است.
- `LookupCache` را در DI اولیه به singleton contextدار تبدیل نکنید. جدا کردن context از کش یک کار بعدی است، چون درج Ability روی همان نمونه است.

## کار اجرایی پیشنهادی

`TASK-DI-001` در `NEXT-TASK.md`: ساخت `AppComposition` و factory، بدون عوض کردن هیچ `new` موجود. آزمون: دو `CreateDbContext` پشت سر هم دو نمونه متفاوت‌اند، هر دو بسته می‌شوند، و `OnConfiguring` اتصال را دوباره تنظیم نمی‌کند چون options از قبل هست. آزمون‌های آفلاین فعلی باید همان تعداد قبولی را نگه دارند.

کار بعدی، جدا و بعد از تأیید نتیجه DI-001: فقط `LoginWindow` از factory یک `AuthService` کوتاه‌عمر یا یک context مخصوص پنجره ورود بگیرد و در `Closed` ببندد. بقیه صفحات دست نخورند تا الگوی dispose در یک پنجره گفتگو ثابت شود.
