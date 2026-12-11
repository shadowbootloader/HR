# TASK-DI-007.6.1 — هم‌زمانی AuthSession در آزمون

خواندن و اجرای آزمون از `41f4dbe5244dd7d86e447da2e7238007f734ec9c`. کد آزمون و کد تولید عوض نشده است. `HR_TEST_SQL` تنظیم نبود. `SqlServerFixture` به پایگاه وصل نشد.

## حالت مشترک

`AuthSession` در `HR.Core/Services/Auth/AppRoles.cs` خط ۴۰–۴۶ یک فیلد ایستا است:

- `Current` خط ۴۲
- `SignIn` خط ۴۴ مقدار را عوض می‌کند
- `SignOut` خط ۴۶ آن را `null` می‌کند

قفل، `AsyncLocal`، یا بازنشانی مخصوص آزمون وجود ندارد. `ActorName` خط ۴۸–۵۵ فقط می‌خواند.

`SetActiveAsync` در `AuthService.cs` دو بار این فیلد را می‌خواند و بینشان قفل نیست:

- خط ۶۹ `AccessGuard.RequireAdmin`، که در `AppRoles.cs` خط ۶۸–۷۰ فقط نقش `Admin` را می‌پذیرد (`CanManageUsers` خط ۱۴–۱۵)
- خط ۷۲ اگر `Current.UserId` همان کاربر باشد و غیرفعال‌سازی برای خود کاربر باشد، استثنای «نمی‌توانید حساب خود را غیرفعال کنید.»

اگر خط ۷۲ برقرار نباشد، خط ۷۵ `RequireUserAsync` روی همان زمینه کوئری می‌زند.

## پیکربندی xUnit

در مخزن این‌ها نیست: `xunit.runner.json`، `CollectionBehavior`، `DisableParallelization`، `MaxParallelThreads`.

پیش‌فرض xUnit 2: کلاس‌های یک collection پشت سر هم؛ collectionهای مختلف موازی. `[Collection("sqlserver")]` در `EmployeeDepartmentFlowTests.cs` خط ۲۰۱–۲۰۲ تعریف شده و `SqlServerFixture` را به آن collection وصل می‌کند. کلاس بدون این صفت، collection جدا دارد و با بقیه موازی است.

`AuthServiceFactoryLifetimeTests` و `LeaveServiceFactoryLifetimeTests` این صفت را ندارند. آزمون‌های داخل هر کلاس نسبت به هم موازی نیستند. به همین دلیل اجرای تنها همان کلاس پایدار بود.

`SqlServerFixture.InitializeAsync` خط ۱۴–۱۹ اگر `HR_TEST_SQL` تهی باشد برمی‌گردد و پایگاه را حذف نمی‌کند. حذف `Personnel` فقط بعد از تنظیم آن متغیر است (خط ۳۱–۳۵). این ممیزی آن متغیر را نگذاشت.

## آزمون هدف

`AuthServiceFactoryLifetimeTests.SetActiveAsync_DisposesTheFactoryContext_WhenSelfDeactivationThrows`:

- خط ۱۳ `SignIn` با `UserId` همان فراخوان و نقش `Admin`
- خط ۲۴–۲۷ انتظار `InvalidOperationException` با متن خود-غیرفعال‌سازی
- خط ۳۴ در `finally` فقط `SignOut`

زمینه ساختگی خط ۹۲–۹۴ `UseSqlServer` است و `UseHierarchyId` ندارد. اگر خط ۷۲ پرتاب نشود، اولین کوئری مدل را می‌سازد و EF برای `Geo.Node` استثنای `InvalidOperationException` با پیشوند `The 'HierarchyId' property 'Geo.Node'` می‌دهد. این همان نوعی است که `ThrowsAsync` می‌گیرد، با متن دیگر.

## شاهد قبلی DI-007.6

یک اجرای موازی کل مجموعه در همان والد این متن را داد و فایل موقت بعداً با اجرای سبز جایگزین شد. متن همان اجرا:

```text
Failed HR.Tests.AuthServiceFactoryLifetimeTests.SetActiveAsync_DisposesTheFactoryContext_WhenSelfDeactivationThrows
Expected: "نمی‌توانید حساب خود را غیرفعال کنید."
Actual:   "The 'HierarchyId' property 'Geo.Node' cou"
at AuthServiceFactoryLifetimeTests.cs:line 27
Failed: 1, Passed: 130, Skipped: 16, Total: 147
```

این ممیزی همان شکست را دوباره دید. وضعیت نهایی در `ROOT-CAUSE.md` است.
