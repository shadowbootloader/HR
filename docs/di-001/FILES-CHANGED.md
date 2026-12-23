# فایل‌های عوض‌شده

منبع، فقط این سه تا:

- `HR/Composition/AppComposition.cs` تازه
- `HR/App.xaml.cs` نگهداری provider، ساخت قبل از ورود، بستن در خروج
- `HR/HR.csproj` بسته `Microsoft.Extensions.DependencyInjection` 10.0.15

گزارش‌ها در `docs/di-001/` هستند و کد اجرایی نیستند.

`HR.Core`، `HR/Pages`، `HR/Controls`، XAML، موجودیت، و اسکریپت SQL فرق ندارند.

اثبات در برابر `6bbe264e6b18cec9a444f2f8a88ad814fd032bb6`: `git diff --name-only` بعد از commit فقط همین سه فایل منبع به‌علاوه `docs/di-001/` را نشان می‌دهد.
