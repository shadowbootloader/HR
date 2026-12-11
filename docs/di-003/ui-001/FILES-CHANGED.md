# FILES-CHANGED (3af0766 → 91a87d0)

| فایل | تغییر |
|---|---|
| `HR/App.xaml.cs` | افزودن `using HR.Data; Microsoft.EntityFrameworkCore; Microsoft.Extensions.DependencyInjection`؛ متد خصوصی `ResolveDbContextFactory()` (خطای همان پیام قبلی «کارخانه زمینه پایگاه در دسترس نیست.» اگر `Services` تهی باشد؛ در غیر این‌صورت `GetRequiredService<IDbContextFactory<PersonnelDbContext>>()`)؛ `ShowLogin()` یک بار Factory را می‌گیرد و به `new LoginWindow(f)` و `new MainWindow(f)` می‌دهد |
| `HR/Pages/LoginWindow.xaml.cs` | ctor با Factory؛ `RequireFactory()` و `using App = HR.App`/`…DependencyInjection` حذف؛ `_auth = new AuthService(dbContextFactory)` |
| `HR/Pages/MainWindow.xaml.cs` | ctor با Factory (+ `ArgumentNullException`)؛ فیلد `_dbContextFactory`؛ `new UsersPage(_dbContextFactory)` |
| `HR/Pages/UsersPage.xaml.cs` | ctor با Factory (+ `ArgumentNullException`)؛ فیلد `_dbContextFactory`؛ ۶ مورد `new AuthService(_dbContextFactory)` (Reload، Delete، Create، SaveChanges، Reset، ToggleActive) |

**دست‌نخورده:** `HR.Core/**`، `AuthService`، `AppComposition`، همهٔ XAML، `HR.Tests/**` (پروژهٔ تست فقط به HR.Core ارجاع دارد و هیچ تستی ctor این سه کلاس را صدا نمی‌زند)، csproj، Package، DB.
