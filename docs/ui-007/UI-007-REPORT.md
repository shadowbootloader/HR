# TASK-UI-007 — Department KPI Refresh Synchronization

- Branch (محلی، Push نشده): `ui-007/department-kpi-refresh`
- Commit: `44f48dd7fbce96a3ca49103231f1f0858f84767b`
- Parent: `b2707627914976a6d03e4bb2c4f4f67612058ea0` (UI-006 final)
- فایل تغییرکرده: فقط `HR/Pages/DepartmentDetailPage.xaml.cs` (+۵۳ / −۲)
- روش: بازرسی ایستا. **Build، تست و Windows smoke انجام نشده** (در محیط `dotnet` نیست).

## یافته‌های بازرسی
1. **بارگذاری KPI:** همهٔ KPIهای سربرگ، `LeaderPanel` (آخرین استخدام‌ها)، پیش‌نمایش `PeopleList/PeopleMore` و `FillSummary` در `BindDepartmentAsync` (فقط هنگام `Loaded`) پر می‌شوند. اعداد وابسته به پرسنل از `DepartmentService.ListMembersAsync` می‌آیند که `!IsDeleted` را فیلتر می‌کند: «تعداد کارکنان»، «استخدام اخیر ۳۰ روز»، فعالیت‌های اخیر.
2. **متد قابل‌استفاده:** همان `BindDepartmentAsync`؛ ولی بدنهٔ آن در انتها `ShowTab(0)` را صدا می‌زد و زبانه را به «خلاصه» برمی‌گرداند. استفادهٔ مستقیم برای تازه‌سازی، کاربر را از تب پرسنل بیرون می‌انداخت.
3. **ListRefreshRequested:** در UI-006 فقط لیست پرسنل را تازه می‌کرد.
4. **هماهنگی با صف UI-006:** KPI و لیست پرسنل داده و کنترل‌های جدا دارند؛ می‌توانند صف تک‌پرواز مستقل داشته باشند، بدون نیاز به تغییر `ReloadStaffAsync`.

## پیاده‌سازی
- `BindDepartmentAsync(bool preserveTab = false)` اکنون پوشش صف تک‌پرواز است: `_departmentBinding` (حداکثر یک اجرای فعال)، `_departmentBindPending` (حداکثر یک اجرای در صف)، `_departmentBindResetTab` (اگر در حین اجرا فراخوانی Loaded رسیده باشد، بازگشت به زبانهٔ خلاصه حفظ می‌شود). بدنهٔ قبلی بدون تغییر به `BindDepartmentCoreAsync(bool resetTab)` منتقل شد و فقط `ShowTab(0)` شرطی شد (`if (resetTab)`).
- Loaded همچنان `BindDepartmentAsync()` را بدون پارامتر صدا می‌زند، یعنی رفتار قبلی (از جمله `ShowTab(0)`) حفظ شده و حالا با تازه‌سازی هم‌زمان هم overlap نمی‌شود.
- `OnStaffListRefreshRequested`: شرط ورود UI-006 (`!_staffLoaded && !_staffReloading`) بدون تغییر؛ سپس `RefreshDepartmentKpisAsync()` (preserveTab) و `ReloadStaffAsync()` به‌صورت مستقل اجرا و هر دو await می‌شوند.
- **استثنا:** `BindDepartmentCoreAsync` مثل قبل خطاهای داده را داخل `try/catch` با `NotificationService.Warning("دپارتمان", …)` می‌گیرد؛ `RefreshDepartmentKpisAsync` خطاهای احتمالی قبل از `try` را هم با `Warning("تازه‌سازی دپارتمان", …)` می‌گیرد. `finally` پرچم `_departmentBinding` را همیشه پاک می‌کند. خطای KPI روی صف لیست پرسنل اثر ندارد.
- جست‌وجو، صفحهٔ جاری، اشتراک‌ها (`NavigationRequested`/`ListRefreshRequested`) و تعویض تب (guard `_staffReloading`) دست‌نخورده‌اند.

## محدودیت‌ها
Build/تست‌های امن/smoke انجام نشده؛ هیچ ادعای اجرایی ندارم.

## ریسک‌ها
- **Blocker:** ندارد.
- **Important:** ندارد. (فقط تأیید اجرایی روی Windows لازم است: حذف/بازیابی/مرخصی، تغییرات سریع پیاپی، تعویض تب هنگام تازه‌سازی، عدم برگشت ناخواستهٔ زبانه به «خلاصه» هنگام تازه‌سازی.)
- **Deferred:**
  - رویداد نوع عملیات را نمی‌دهد؛ مرخصی KPI را تغییر نمی‌دهد ولی تازه‌سازی KPI هم برای آن اجرا می‌شود (پرس‌وجوی اضافه، بی‌ضرر).
  - تازه‌سازی کل bind (`GetByIdAsync` + `ListMembersAsync`) پرس‌وجوی بیشتری از حداقل لازم دارد؛ از `new DepartmentService()` legacy استفاده می‌کند (UI-084، دست‌نخورده).
  - پیش‌نمایش `PeopleList` و `ProjectsCard` هم با bind دوباره ساخته می‌شوند (idempotent).
  - کهنگی پس از بازگشت از ویرایش کارمند در scope نبود.
  - رفتار قدیمی `ShowTab(0)` هنگام Loaded (ناهماهنگی TabControl و پنل) دست‌نخورده است.

Final status: READY FOR ARCHITECT REVIEW
