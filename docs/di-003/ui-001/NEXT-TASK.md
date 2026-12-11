# NEXT-TASK — پیشنهادها (اجرا نشده؛ مجوز جدا لازم)

1. **قبل از Merge (Windows):** Build صفر Warning/Error؛ تست‌های ایمن (بدون `HR_TEST_SQL`)؛ سناریوهای دستی TEST-RESULTS §۴ روی پایگاه آزمون.
2. **تست ctor injection:** اگر معمار بخواهد، یک تست ساختاری (Reflection) برای ctor سه کلاس نیاز به ارجاع پروژهٔ تست به HR (`net10.0-windows`) دارد — تغییر سطح پروژه؛ جدا تصمیم‌گیری شود.
3. **کوچک‌سازی `App.Services`:** پس از اینکه صفحه‌های دیگر هم از Service Locator جدا شدند، `Services` را `private`/`internal` کنید.
4. **صفحه‌های دیگر** (`DashboardPage`، `EmployeeListPage`، `EmployeeAssessmentCenterPage`، `DepartmentsPage`، `OrgChartPage` …) هنوز سرویس و Context را مستقیم می‌سازند؛ مهاجرت ترتیبی در Taskهای مستقل (به‌ترتیب ریسک).
5. **`UpdateDisplayNameAsync` + `AssignRolesAsync`** دو Context/دو Save جدا هستند (همان رفتار قبلی در سطح تراکنش). اگر اتمی‌بودن لازم شد، به متد سرویسی واحد نیاز دارد (تغییر Backend؛ نیازمند تصمیم معمار).
6. **علامت:** `docs/di-002/` در مخزن مبدأ untracked بود و در Bundle نیست؛ اگر مرجع تحلیل است جدا ارسال شود.
