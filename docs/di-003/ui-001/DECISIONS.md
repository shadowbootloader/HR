# DECISIONS

1. **Factory یک بار در `ShowLogin()` گرفته می‌شود** (نه در هر Window). Factory Singleton است؛ نتیجه با قبل یکی است. پیام خطای قدیمی در `ResolveDbContextFactory()` حفظ شد.
2. **`App.Services` عمومی ماند.** حذف آن خارج از محدودهٔ Task است و هیچ مصرف‌کنندهٔ UI دیگری ندارد؛ در NEXT-TASK پیشنهاد کوچک‌سازی شد.
3. **`MainWindow` Factory را فقط نگه می‌دارد و به `UsersPage` می‌دهد** (طبق Task). سایر صفحه‌ها (`DashboardPage` …) همچنان سرویس‌هایشان را خودشان می‌سازند و تغییر نکردند.
4. **ctor با `?? throw ArgumentNullException`** در MainWindow/UsersPage؛ LoginWindow به `AuthService(factory)` که خودش `ArgumentNullException` می‌دهد واگذار شد.
5. **هیچ تست جدید و هیچ تغییر در `HR.Tests`**: ctorها پوشش تستی ندارند (تست‌ها به HR.Core محدودند) و بدون Build تأیید تست جدید ممکن نبود.
6. **XAML و AuthService دست نخورد.** هیچ قابلیتی حذف/مخفی/غیرفعال نشد.
7. **Build/تست اجرا نشد** و صادقانه ثبت شد.
