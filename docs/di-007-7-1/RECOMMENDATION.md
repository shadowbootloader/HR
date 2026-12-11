# توصیه

حکم: **NO BENEFICIAL CHANGE**

سازنده factory برای `ProfileCompletenessReader` در این مرحله اضافه نشود. بدون عوض کردن `ApplyRosterMetricsAsync` هیچ فراخوانی آن را صدا نمی‌زند. `DashboardService.GetAsync` خط ۹۱ هم نباید آن را صدا بزند، چون B1 و B2 همان `_db` را قرض می‌دهند و خواننده نباید مالک شود.

مسیر بی‌آرگومان خط ۱۱۶ و مسیر قرضی خط ۱۲۰–۱۲۲ و `Dispose` خط ۱۵۵–۱۵۸ بمانند. `DashboardPage` خط ۳۷ factory را به `DashboardService` می‌دهد. آن مرز کافی است و خواننده را جدا نمی‌کند.

`EmployeeAssessmentCenterPage` خط ۳۸ factory ندارد و خط ۶۴ متد استاتیک را صدا می‌زند. تا وقتی آن متد ثابت است، این صفحه نه مانع گزینه الف است و نه از آن سود می‌برد.

تغییر بعدی مسیر استاتیک، اگر اصلاً خواسته شود، `PENDING ARCHITECT APPROVAL` است و جزء این حکم نیست. این سند آن را انتخاب نمی‌کند.
