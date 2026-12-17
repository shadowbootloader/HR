# TASK-UI-006-FINAL-REVIEW

- Target: branch `ui-006/department-staff-refresh-review-fixes`, commit `b2707627914976a6d03e4bb2c4f4f67612058ea0`, parent `a2e8015d79de7ba62886c282655422eca81835ff` (chain: b1f83b3 → 2fcfed7 → a2e8015 → b270762; این شاخه‌های کد روی GitHub Push نشده‌اند).
- فقط `HR/Pages/DepartmentDetailPage.xaml.cs` تغییر کرده؛ XAML، EmployeeRowControl، HR.Core، DI و ناوبری دست‌نخورده‌اند.
- روش: بازرسی ایستا. **Build و Windows smoke انجام نشده.**

## نتیجه: READY FOR ARCHITECT APPROVAL
Blocker: ندارد. Important: ندارد.

## بررسی‌ها
1. **Snapshot:** `_staff.ToList()` (خط ۸۵) پیش از `_staffLoaded=false` و پیش از `Clear` در `LoadStaffAsync` گرفته می‌شود. `ApplyRosterMetricsAsync` فقط مدل‌های تازه را تغییر می‌دهد، پس مدل‌های snapshot دست‌نخورده‌اند. بازیابی (خطوط ۹۴-۹۶) لیست و ردیف‌های رندرشده را هم‌خوان نگه می‌دارد. شکست پیش از `RenderStaff` به `StaffList` دست نمی‌زند.
2. **هم‌زمانی:** تنها دو ورودی به `LoadStaffAsync` وجود دارد: `DeptTabs_SelectionChanged` (خط ۳۳۳) و `ReloadStaffAsync` (خط ۸۹). با `_staffReloading` در خط ۳۳۲ فقط `RenderStaff()` اجرا می‌شود. بین دورهای حلقه `await` نیست. `finally` همیشه `_staffReloading` را پاک می‌کند و `catch` همیشه `_staffLoaded=true` می‌گذارد. تنها حالت نادیده‌گرفتن درخواست (خط ۶۳) وقتی است که تب پرسنل هنوز بارگذاری نشده و ردیفی برای عملیات وجود ندارد.
3. **عدم Regression:** صفحه و جست‌وجو توسط `RenderStaff` حفظ می‌شوند. هر `+=` جفت `-=` دارد (خطوط ۴۷-۵۶). reload هرگز `NavigationRequested` را فرا نمی‌خواند. سایر بخش‌ها (`BindDepartmentAsync`، چارت، ShowTab) تغییر نکرده‌اند.
4. **Scope:** فقط فایل مجاز، ۱۲+/۲− نسبت به parent.

## Deferred (غیرمسدودکننده)
- D-1: `_staffLoaded` موقتاً هنگام reload false می‌شود (کنترل‌شده در تعویض تب و جست‌وجو).
- D-2: خطا در خود `RenderStaff` ممکن است `StaffList` را نیمه‌رندر بگذارد (احتمال عملاً صفر).
- D-3: بارگذاری اولیه با دوبار کلیک سریع روی تب هنوز دو پرس‌وجوی موازی می‌دهد (پیش‌تر هم بود).
- D-4: `Warning` از `ex.Message` فنی می‌آید (همسبک ردیف‌ها).
- D-5: هر refresh سه خواندن کامل دارد.
- D-6: KPI سربرگ و تازه‌سازی پس از بازگشت از ویرایش طبق دستور در scope نبود.

## محدودیت‌ها / بررسی‌های معوق روی Windows
Build با صفر خطا و هشدار؛ تست‌های امن بدون `HR_TEST_SQL`؛ smoke ۱ تا ۱۱ گزارش UI-006؛ دو حذف سریع؛ تعویض تب هنگام reload؛ شبیه‌سازی شکست خواندن معیارها.

## فایل‌ها
- `UI-006-parent-to-target.diff` — diff دقیق a2e8015 → b270762
- `DepartmentDetailPage.xaml.cs.txt` — نسخهٔ کامل فایل در b270762
