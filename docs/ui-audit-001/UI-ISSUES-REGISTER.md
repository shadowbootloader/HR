# UI-ISSUES-REGISTER — رجیستر مشکلات UI

Baseline `a246f36`. هر مورد: شناسه، شدت (H/M/L)، مرجع، شرح، پیشنهاد **غیرحذفی** (DEC-12)، وضعیت تأیید.
«S»=ایستا از کد تأیید شد؛ «M»=نیاز به تأیید دستی روی ویندوز. هیچ پیشنهادی حذف/مخفی/غیرفعال نیست.

## الف) نمایش گمراه‌کننده (Display honesty)
| ID | شدت | مرجع | شرح | پیشنهاد | تأیید |
|---|---|---|---|---|---|
| UI-001 | H | `Department.Performance=0` در DepartmentsPage.xaml.cs:67 و کارت دپارتمان | عدد ۰ به‌عنوان بهره‌وری واقعی نمایش داده می‌شود | نمایش «—» + «هنوز محاسبه نمی‌شود» (قبلاً به‌عنوان R-01c تأیید و در UI-H پیاده‌شده، Merge نشده) | S |
| UI-002 | M | ستون «بهره‌وری» در EmployeeListPage.xaml، EmployeeAssessmentCenterPage.xaml؛ **DepartmentDetailPage.xaml:371** | مقدار در واقع میانگین آزمون است | تغییر عنوان به «میانگین آزمون» (جزء UI-H؛ خط DepartmentDetail هنوز پوشش داده نشده) | S |
| UI-003 | M | AssessmentFooterStatsControl؛ EmployeeAssessmentCenterPage.xaml.cs:339-340 | `OutlierCount/LockedCount` ثابت ۰ | نمایش «—» یا «در دست توسعه» به‌جای ۰ | S |
| UI-004 | M | AssessmentSidePanelControl `RecTitle/RecDesc` | هرگز مقداردهی نمی‌شود؛ توصیه خالی/پیش‌فرض | متن «در دست توسعه» + ثبت Backlog | S |
| UI-005 | M | ContractsCard/EvaluationsCard در DepartmentDetailPage.xaml (~472) | شمارنده‌ها هرگز ست نمی‌شوند؛ Contract entity وجود ندارد | نشان «—/در دست توسعه»؛ حفظ کارت | S |
| UI-006 | M | DepartmentLeaderSidePanel (شاخص‌های رهبری)، DepartmentFinanceCard (donut/هزینه/باقی‌مانده) | مقادیر بدون منبع داده | برچسب «در دست توسعه»/«—» | S |
| UI-007 | L | ۱۰ لینک «مشاهده …» | بدون handler/مقصد | ToolTip «در دست توسعه»، حفظ ظاهر | S |
| UI-008 | M | ComboBoxهای `SourceComboBox`, `TimeRangeCombo` | بدون handler؛ انتخاب اثری ندارد | ToolTip «در دست توسعه»؛ بدون غیرفعال‌سازی مگر با تصمیم معمار | S |
| UI-009 | L | OverviewPerformance/OveralPerformance برچسب | عنوان مبهم | «میانگین نمرات آزمون‌ها» (UI-H) | S |
| UI-010 | L | `Hero.Role` در EmployeeAssessmentCenterPage.xaml.cs:229 | نقش کاربر جاری به‌جای نقش فرد در Hero نمایش داده می‌شود | روشن‌سازی برچسب یا ست درست (نیاز به تصمیم) | S |

## ب) ناقص/غیرفعال (طبق DEC-12 نگه‌داری و Backlog)
| ID | شدت | مرجع | شرح | پیشنهاد |
|---|---|---|---|---|
| UI-011 | M | MainWindow.xaml:158-185؛ `SideMenu_Click` | ۳ آیتم + تنظیمات فقط Toast «به‌زودی» | حفظ؛ افزودن نشانگر «به‌زودی» کنار آیتم (Badge) |
| UI-012 | L | MainWindow.xaml:87,93 | جستجوی سراسری Collapsed؛ زنگ اعلان کامنت | Backlog؛ بدون حذف کد |
| UI-013 | M | `ProfileMenu_Click` | فقط Toast | Backlog «صفحهٔ پروفایل» |
| UI-014 | M | InterviewInfo.xaml.cs:19,21 | `LoadFrom/SaveTo` خالی؛ دادهٔ مصاحبه در فرم ذخیره نمی‌شود | Backlog؛ برچسب «در دست توسعه» در بخش |
| UI-015 | L | EmployeeListPage:336، AssessmentCenter:592، SizeChanged ×۳ | هندلرهای خالی | بدون تغییر؛ ثبت (NextMedal مربوط مدال/XP) |
| UI-016 | M | Themes/DarkTheme.xaml | در App.xaml Merge نشده | Backlog توکن‌های رنگ |
| UI-017 | M | UsersPage:135 | کاربر بدون اتصال به کارمند؛ تک‌نقشی | Backlog (تصمیم معماری) |

## ج) پیام خطا و بازخورد
| ID | شدت | مرجع | شرح | پیشنهاد |
|---|---|---|---|---|
| UI-020 | H | `ex.Message` در ۱۸ نقطهٔ Pages (UsersPage ۶، AddEmployee ۳، AssessmentCenter ۳، …) | متن فنی انگلیسی/EF به کاربر نمایش داده می‌شود | لایهٔ `UserMessage` مشترک؛ لاگ کامل جدا |
| UI-021 | M | ۳۸ `MessageBox.Show` (AssessmentCenter ۹، ۱۷ بخش فرم هرکدام ۱) | ترکیب با Toast؛ RTL/فونت یکدست نیست | مهاجرت تدریجی به `NotificationService`/دیالوگ مشترک |
| UI-022 | M | همهٔ ۱۱ صفحهٔ async | نبود Loading indicator | `ProgressBar` indeterminate یا overlay مشترک |
| UI-023 | M | EmployeeListPage، UsersPage، AssessmentCenter | نبود Empty «نتیجه‌ای یافت نشد» | استایل `Empty` Dashboard را الگو کنید |
| UI-024 | L | Success feedback | ناهمگون (Toast در برخی، سکوت در برخی) | استاندارد پیام موفقیت |

## د) ناوبری (مرجع: UI-NAVIGATION-MAP)
| ID | شدت | شرح | پیشنهاد |
|---|---|---|---|
| UI-030 | M | دو نقطهٔ ویرایش ناوبری (`WireNavigation`+`OnChildNavigation`) | رجیستری یا تعریف واحد مسیر |
| UI-031 | M | عنوان هدر: Dashboard همیشه «جزئیات»؛ GoBack عنوان را ست نمی‌کند | به‌روزرسانی عنوان در `Navigated` Frame |
| UI-032 | M | منوی فعال با ناوبری فرزند/Back همگام نمی‌شود (M) | همگام‌سازی |
| UI-033 | M | `new Page()` پس از ذخیره/حذف و cache صفحات → داده کهنه/رشد back-stack (M) | بازگشت به نمونهٔ موجود + `RefreshAsync` |
| UI-034 | L | رویداد static `EmployeeRowControl.NavigationRequested` | بازبینی اشتراک/لغو |

## ه) سازگاری و بصری
| ID | شدت | مرجع | شرح | پیشنهاد |
|---|---|---|---|---|
| UI-040 | M | ~۱۲۵۰ hex مستقیم | بدون توکن | معرفی ResourceDictionary رنگ‌ها بدون تغییر ظاهر |
| UI-041 | M | ۱۵ اندازهٔ FontSize (۱۰…۳۵) | مقیاس تایپ ندارد؛ ۱۰/۱۰٫۵/۱۱ کم‌خوان | مقیاس ۵ سطحی (نیاز به تأیید معمار) |
| UI-042 | L | MainWindow.xaml:243 | متن انگلیسی در UI فارسی | ترجمه (کوچک، تأییدی) |
| UI-043 | L | دکمه‌های code-behind در Dashboard/DepartmentDetail | استایل دستی متفاوت | استفاده از استایل مشترک |
| UI-044 | L | emoji icons | وابسته به فونت سیستم | آیکون MaterialDesign (تأیید معمار) |

## و) فرم‌ها و جداول
| ID | شدت | مرجع | شرح | پیشنهاد |
|---|---|---|---|---|
| UI-050 | M | AddEmployeePage (۲۳ بخش در یک ستون) | طولانی، بدون ناوبری بخش‌ها/نشانگر پیشرفت | فهرست بخش‌ها (anchor) |
| UI-051 | M | EmployeeListPage (PageSize=10، دکمه‌های ثابت) | صفحه‌بندی کلاینتی؛ با تعداد صفحات زیاد ناکافی (S) | شماره‌گذاری پویا |
| UI-052 | L | StatusFilter با متن فارسی `Content` | شکنندگی با تغییر متن | استفاده از Tag |
| UI-053 | M | پروفایل/پرونده: ستون‌های با ارتفاع ثابت (M) | احتمال برش محتوا | بررسی دستی/Scroll |
| UI-054 | L | EmployeOverview:40-43 | پخش‌کنندهٔ مصاحبه بدون نوار پیشرفت/حجم | بهبود کنترل |
| UI-055 | M | DashboardPage شش ستون ثابت | ریسپانسیو ضعیف در پنجرهٔ کوچک (M) | ستون‌های تطبیقی |

## ز) دسترس‌پذیری و نقش‌ها
| ID | شدت | مرجع | شرح | پیشنهاد |
|---|---|---|---|---|
| UI-060 | M | ۹ مورد Automation/KeyBinding/TabIndex در کل XAML | کیبورد/صفحه‌خوان ضعیف | AutomationProperties.Name و TabIndex تدریجی |
| UI-061 | M | EmployeOverview/Dashboard/OrgChart | بدون بررسی نقش در UI (خارج از دامنه؛ تصمیم معماری) | ثبت و ارجاع به معمار |
| UI-062 | L | Enter/Esc در Login/فرم‌ها (M) | تعریف نشده | DefaultButton/IsCancel |

## ح) ریسک‌های معماری UI (فقط ثبت)
UI-070: Page→Service مستقیم (۱۴ فایل)؛ UI-071: `OrgChartPage` با `new PersonnelDbContext()`؛ UI-072: نبود ViewModel (تست‌پذیری پایین). تغییر مستلزم تأیید معمار و ارتباط با مسیر DI است.

## خلاصه
۴۱ مورد جدولی: H=۲ (UI-001، UI-020)، M=۲۶، L=۱۳؛ به‌علاوهٔ ۳ ریسک معماری ثبت‌شده (UI-070..072). شدت بر اساس اثر روی صحت اطلاعات/تجربه است و نیازمند تأیید معمار.
