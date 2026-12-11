# کار باقی‌مانده DI

تصمیمی گرفته نشده است. هر موردی که راه را معمار باید ببندد با `PENDING ARCHITECT APPROVAL` است.

| شناسه | کار | اولویت | وابسته به | ترتیب پیشنهادی |
| --- | --- | --- | --- | --- |
| R1 | `DepartmentDetailPage.LoadChartAsync` خط ۳۴۱ از factory موجود صفحه، با همان `await using` | PARALLEL-SAFE | DI-006 تمام شده. متدهای ایستای چارت همان امضا را دارند | اول، چون کوچک است و ذخیره را لمس نمی‌کند |
| R2 | `BasicInfo.LoadExemptionMapAsync` خط ۶۹ | PARALLEL-SAFE | factory باید به کنترل فرم برسد | بعد از R1، یا هم‌زمان اگر معمار مسیر factory فرم را جدا ببندد |
| R3 | دو `new PersonnelDbContext` در `AddEmployeePage` خط ۸۴ و ۲۰۱ | PARALLEL-SAFE | `PENDING ARCHITECT APPROVAL`: زمینه `LookupResolver` با زمینه `EmployeeService` ذخیره یکی بماند یا جدا. امروز جدا هستند و باید همان بماند مگر معمار خلافش را بگوید | بعد از روشن شدن همین بند |
| R4 | جایگزینی `new Service()` در صفحه‌های خواندنی: داشبورد، فهرست دپارتمان، جزئیات به‌جز چارت، فهرست کارکنان، مرکز آزمون، ویرایش آزمون، نمای کارمند | PARALLEL-SAFE | factory اغلب از DI-005 روی صفحه هست ولی به سرویس داده نمی‌شود. سازنده factory برای `DashboardService` و `DepartmentService` و `AssessmentService` و `EmployeeService` هنوز نیست | صفحه‌به‌صفحه. ذخیره کارمند را با این موج قاطی نکنید |
| R5 | `EmployeeService` و تراکنش ایجاد و ویرایش خط ۲۲۴ و ۳۷۰ | DEFERRED | `PENDING ARCHITECT APPROVAL`: اگر سازنده factory بیاید، خودارزیابی و `DocumentLinkService` باید در همان زمینه همان متد بمانند. این ممیزی آن طرح را انتخاب نمی‌کند | بعد از R4 |
| R6 | `LoginWindow.RequireFactory` خط ۲۳–۲۷ | PARALLEL-SAFE | `PENDING ARCHITECT APPROVAL`: تزریق سازنده مثل `UsersPage`، یا ماندن خواندن `App.Services` | مستقل از R1 |
| R7 | `LookupService` بدون `Dispose` | DEFERRED | فراخوان تولید نیست | هر وقت سرویس دوباره به کار آمد |
| R8 | مسابقه چندفرآیند ستاد مرکزی و `Software` | DEFERRED | `PENDING ARCHITECT APPROVAL` اگر اسکیما خواسته شود. اینجا اسکیما ممنوع مانده و تصمیم جدید نیست | جدا از عمر زمینه |
| R9 | دکمه مرخصی که در XAML کامنت است | DEFERRED | محصول است، نه عمر زمینه | خارج از DI تا معمار بگوید |

هیچ موردی BLOCKING برای توقف بقیه کار، از نظر عمر زمینه فیلددار، در این خواندن دیده نشد. زمینه فیلد UI پیدا نشد.

R1 به R2 وابسته نیست. R5 نباید قبل از بسته شدن بند اشتراک ذخیره شروع شود. R4 می‌تواند با R1 هم‌زمان باشد اگر فایل‌هایشان جدا بمانند.
