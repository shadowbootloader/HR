# DI-004 — عمر PersonnelDbContext

طبقه‌بندی از کد. اتصال واقعی زده نشد.

## Factory، کوتاه و بسته‌شونده

| محل | خط | عمر |
| --- | --- | --- |
| `AppComposition.Build` | `HR/Composition/AppComposition.cs` ۱۵ | factory به‌صورت Singleton. ثبت scoped خود زمینه حذف می‌شود، خطوط ۱۷–۱۹ |
| `AuthService.RunAsync` | `HR.Core/Services/Auth/AuthService.cs` ۲۵۹–۲۶۳ و ۲۷۱–۲۷۴ | هر متد عمومی factory یک `CreateDbContext` و `await using` |
| `LoginWindow` | `HR/Pages/LoginWindow.xaml.cs` ۱۷، ۲۳–۲۷ | سرویس تا `Closed` خط ۲۰ می‌ماند. زمینه داخل متد است، نه فیلد پنجره |
| `UsersPage` | `HR/Pages/UsersPage.xaml.cs` ۳۴، ۱۱۵، ۱۳۸، ۱۶۰، ۱۸۲، ۲۰۳ | هر `using` یک `AuthService(factory)`. زمینه داخل `RunAsync` بسته می‌شود |
| `App.ShowLogin` | `HR/App.xaml.cs` ۶۱–۶۳ | فقط factory را به `MainWindow` می‌دهد |
| `MainWindow` | `HR/Pages/MainWindow.xaml.cs` ۱۹، ۲۵–۲۷، ۲۰۶ | factory را نگه می‌دارد، زمینه نمی‌سازد |

## کوتاه و مناسب، با `new` و Dispose معلوم

سازنده‌های بی‌آرگومان وقتی UI با `using` سرویس می‌سازد، زمینه را برای همان بلوک می‌سازند و در `Dispose` سرویس می‌بندند، اگر `_ownsContext` درست باشد. این الگو در صفحات داشبورد، فهرست، دپارتمان، و کنترل‌های `using var` هست. نقص عمر نیست. فقط هنوز factory نیست.

`OrgChartPage.xaml.cs` خط ۲۴ `await using var db` و خط ۲۵ `new DepartmentService(db)` که مالک زمینه نیست. بستن با `await using` صفحه است.

`DepartmentDetailPage.xaml.cs` خط ۳۴۰ `await using var db` برای چارت. پرس‌وجو در code-behind است.

`AddEmployeePage.xaml.cs` خطوط ۸۱ و ۱۹۸: `LookupResolver.LoadAsync(new PersonnelDbContext())`. `LookupResolver.Dispose` خط ۱۰۰ زمینه را می‌بندد. صفحه خودش `using` روی resolver دارد.

`BasicInfo.xaml.cs` خط ۶۹ `await using var db` برای معافیت.

## طولانی‌تر از یک عملیات

| محل | خط | چرا |
| --- | --- | --- |
| `LeaveWindow` | `HR/Pages/LeaveWindow.xaml.cs` ۹ و ۲۲ | `LeaveService` فیلد است تا `Closed`. سازنده بی‌آرگومان زمینه را خط ۱۹ `LeaveService` می‌سازد. تا وقتی گفتگو باز است زمینه زنده است |
| `LoginWindow` | فیلد `AuthService` خط ۱۲ تا خط ۲۰ | سرویس زنده است، ولی در حالت factory زمینه را نگه نمی‌دارد |
| `LookupCache.LoadAsync` | `LookupCache.cs` ۱۱۳–۱۱۴ و ۷۹–۸۹ | یک زمینه در نمونه ایستا تا `ReloadAsync` خط ۹۸–۱۰۳ |

## مشترک بین چند عملیات

`EmployeeService.CreateAsync` / `UpdateAsync` همان `_db` را به `AssessmentService` و `DocumentLinkService` می‌دهد (خطوط ۲۲۰، ۲۲۸، ۳۶۶، ۳۷۳). این یک ذخیره است، نه چند صفحه. دو `SaveChanges` جدا نیست؛ خودارزیابی داخل همان زمینه است. شکستن آن بدون اثبات، ریسک رفتار است.

`UsersPage.SaveChanges_Click` خطوط ۱۶۰–۱۶۲ دو متد روی یک `AuthService(factory)`. هر متد زمینه خودش را می‌بندد. دو commit. زمینه مشترک نیست.

`DashboardService.GetAsync` خط ۸۲ `ProfileCompletenessReader(_db)` همان زمینه را قرض می‌دهد و reader آن را نمی‌بندد.

## مالکیت ناروشن یا Dispose غیرقطعی

`LookupCache.ResolveAsync` خطوط ۲۰۲–۲۲۷ روی `_db` ایستا می‌نویسد و زیر قفل `GetAsync` نیست. Dispose فقط وقتی `ReloadAsync` نمونه را عوض کند. اگر فرآیند بماند و reload نشود، زمینه تا خروج فرآیند باز می‌ماند. این از کد است. همزمانی واقعی اجرا نشد.

`DocumentLinkService` زمینه را نمی‌بندد. فراخوان باید ببندد. در `EmployeeService` و `DepartmentService` این درست است اگر آن‌ها مالک باشند.

تعداد `new PersonnelDbContext()` در کد تولید: ۱۶. در آزمون‌ها جدا و پشت `SqlServerFixture` است. آن آزمون‌ها در این کار اجرا نشدند.
