# DI-004 — جمع‌بندی

کد تحلیل‌شده: `4d205ae0a9734343a61dcb4d5f9d3fcd1901f99f` روی `di-003/ui-auth-user-factory`. اسناد این پوشه روی شاخه `di-004/audit-docs` در `78c092f1c63f5b51a913e2fd9f5e8b6c1a35a2eb` است. آن commit فقط سند اضافه کرد. جمله قبلی `HEAD` را با baseline یکی می‌گرفت و پوشه را untracked می‌گفت؛ در DI-004.1 اصلاح شد. جهت `LookupCache` در DI-004.1 تأیید شد و پیاده‌سازی هنوز مجاز نیست.

سرویس‌های بررسی‌شده: ۱۴ نوع در `HR.Core` به‌علاوه `LookupService`، `NotificationService`، و `LookupBinder` در `HR`. مؤلفه‌های UI که سرویس یا زمینه می‌سازند: ۴ پنجره و صفحه‌ها و کنترل‌های جدول نقشه UI. ViewModel جدا: صفر.

`new PersonnelDbContext()` در کد تولید: ۱۶. `new Service()` در code-behind تولید: ۴۴ نقطه، شامل ۶ تای factory در `UsersPage` و یکی در `LoginWindow` و فیلد `LeaveWindow`. ساخت سرویس داخل سرویس: ۱۴ نقطه در `EmployeeService`، `DepartmentService`، `DashboardService`، `LookupResolver`، و `FileStorageService.Load`. استفاده factory در تولید: ثبت در `AppComposition`، خواندن در `App.ShowLogin`، نگهداری در `MainWindow`، شش بار در `UsersPage`، و یک سرویس factory در `LoginWindow`.

بالاترین ریسک: زمینه ایستای `LookupCache`. بعد: زمینه گفتگوی مرخصی. بعد: شریک شدن زمینه در ذخیره کارمند، که باید حفظ شود نه شکسته.

سه گزینه DI-004: کش فهرست، مرخصی، ذخیره کارمند. پیشنهاد: کش فهرست.

آنچه اجرا نشد: آزمون، چون `SqlServerFixture` می‌تواند پایگاه `Personnel` را drop کند و دستور کار اجرای آن را ممنوع کرد. رفتار EF برای `Include` روی موجودیت از قبل ردیابی‌شده در دو ذخیره کاربران نیز اجرا نشد. فقط ترتیب دو `SaveChanges` از کد `UsersPage` خطوط ۱۶۰–۱۶۲ و `AuthService` خوانده شد.
