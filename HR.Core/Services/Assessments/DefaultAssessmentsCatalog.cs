using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// کاتالوگ استاندارد آزمون‌های پیش‌فرض چرخه استعداد.
    /// آزمون‌های کوتاه قبلی (<c>manager-eval</c>، فرم‌های شخصیتی کوتاه و <c>self-sliders</c>) دست‌نخورده می‌مانند
    /// و این تعریف‌ها با شناسه پایدار جداگانه اضافه می‌شوند.
    /// </summary>
    public static class DefaultAssessmentsCatalog
    {
        public const int LegacySeededCount = 7;

        public const string OceanGovernanceNotice =
            "ابزار تحلیل سبک کاری است و هرگز برای تشخیص صداقت/وفاداری یا به‌عنوان دروازه مستقل رد/قبول بدون توجیه شغلی استفاده نمی‌شود.";

        public const string EqGovernanceNotice =
            "تفسیر این ابزار نیازمند ارزیاب واجد صلاحیت است و به‌تنهایی دروازه رد یا قبول نیست.";

        public const string MeyerAllenGovernanceNotice =
            "صرفاً برای حفظ نیرو (Retention) و تشخیص ریسک خروج افراد کلیدی در کنار محور Criticality است و هرگز نباید برای تنبیه، رتبه‌بندی منفی یا قضاوت وفاداری فرد استفاده شود.";

        public const string StewardshipGovernanceNotice =
            "این ارزیابی فقط رفتار قابل مشاهده تعهد، امانت‌داری و مسئولیت‌پذیری سازمانی را با شواهد می‌سنجد و برای برچسب شخصیتی یا قضاوت وفاداری به کار نمی‌رود.";

        public static int ExpectedTotalSeededCount => LegacySeededCount + All().Count;

        public static IReadOnlyList<AssessmentRecord> All() =>
        [
            TechnicalWorkSample(),
            SituationalJudgment(),
            ProblemSolving(),
            OceanWorkStyle(),
            RoleEmotionalIntelligence(),
            AttentionAccuracy(),
            CommunicationRolePlay(),
            ManagerAssessmentCenter(),
            StarInterview(),
            CompetencyRubric(),
            PerformanceFourD(),
            PotentialGrowth(),
            ManagerThreeSixty(),
            PromotionSuccession(),
            RoleCriticality(),
            ProbationOnboarding(),
            EmployeeThreeSixty(),
            TrainingKirkpatrick(),
            CommitmentStewardship(),
            MeyerAllenRetention()
        ];

        public static void ResolveCompetencyLinks(
            AssessmentRecord record,
            IReadOnlyDictionary<string, Guid> competencyIds)
        {
            ArgumentNullException.ThrowIfNull(record);
            ArgumentNullException.ThrowIfNull(competencyIds);
            foreach (var dimension in record.Dimensions)
            {
                if (dimension.CompetencyId != null || string.IsNullOrWhiteSpace(dimension.CompetencyCode))
                    continue;
                if (!competencyIds.TryGetValue(dimension.CompetencyCode, out var id))
                    throw new InvalidOperationException($"شایستگی «{dimension.CompetencyCode}» برای آزمون «{record.Code}» پیدا نشد.");
                dimension.CompetencyId = id;
            }
        }

        private static AssessmentRecord TechnicalWorkSample()
        {
            var record = Shell(
                "technical-work-sample",
                "آزمون تخصصی و نمونه‌کار شغلی",
                "تخصصی",
                "سنجش دانش واقعی شغل، کیفیت نمونه‌کار، اجرای مسئله فنی و رعایت مستندسازی و استاندارد. محور عملکرد برای اتصال به شبکه نه‌خانه‌ای و ارزیابی جذب به‌کار می‌رود.",
                EvaluationAxes.Performance,
                45,
                Dim("domain-knowledge", "دانش تخصصی شغل", 0.3, "technical-execution"),
                Dim("work-sample", "کیفیت نمونه‌کار", 0.3, "technical-execution"),
                Dim("problem-execution", "اجرای مسئله فنی", 0.25, "problem-solving"),
                Dim("documentation", "مستندسازی و استاندارد", 0.15, "documentation"));
            AddLikert(record, "domain-knowledge",
                "مفاهیم و رویه‌های اصلی نقش را بدون اتکا به حدس به‌کار می‌گیرم.",
                "محدودیت‌ها و پیش‌نیازهای فنی کار محول را درست تشخیص می‌دهم.");
            AddLikert(record, "work-sample",
                "نمونه‌کار ارائه‌شده کامل، قابل بازبینی و منطبق با صورت مسئله است.",
                "خروجی نمونه‌کار از نظر صحت، خوانایی و قابلیت استفاده کیفیت قابل قبول دارد.");
            AddLikert(record, "problem-execution",
                "مسئله فنی را به گام‌های اجرایی مشخص می‌شکنم و تا نتیجه پیش می‌برم.",
                "در اجرای کار، خطا را پیدا می‌کنم و اصلاح را مستند می‌کنم.");
            AddLikert(record, "documentation",
                "فرض‌ها، تصمیم‌ها و محدودیت‌های کار را طوری ثبت می‌کنم که دیگری بتواند ادامه دهد.",
                "استانداردها و قراردادهای نام‌گذاری یا قالب سازمان را رعایت می‌کنم.");
            AddEvidence(record, "documentation", "یک نمونه‌کار یا خروجی واقعی اخیر را با شواهد قابل راستی‌آزمایی شرح دهید.");
            return record;
        }

        private static AssessmentRecord SituationalJudgment()
        {
            var record = Shell(
                "sjt-workplace",
                "آزمون قضاوت موقعیتی",
                "موقعیتی",
                "سناریوهای واقعی محیط کار فارسی برای اولویت‌بندی، تعارض ذی‌نفعان، اخلاق و انصاف، ابهام، و تصمیم مشتری یا تیم. محور استعداد برای سنجش قضاوت در موقعیت تازه است.",
                EvaluationAxes.Potential,
                25,
                Dim("prioritization", "اولویت‌بندی", 0.2, "planning"),
                Dim("stakeholder-conflict", "تعارض ذی‌نفعان", 0.2, "stakeholder-management"),
                Dim("ethics-fairness", "اخلاق و انصاف", 0.2, "ethics-fairness"),
                Dim("ambiguity", "تصمیم در ابهام", 0.2, "adaptability"),
                Dim("customer-team", "تصمیم مشتری و تیم", 0.2, "teamwork"));
            AddSjt(record, "prioritization",
                "دو کار فوری هم‌زمان دارید: گزارش هیئت‌مدیره تا دو ساعت دیگر و رفع اختلالی که کار سه همکار را خوابانده است. مدیر مستقیم در دسترس نیست. بهترین اقدام چیست؟",
                "فقط گزارش را تمام می‌کنم چون مخاطب ارشد دارد.",
                "اختلال را به همکار دیگر می‌سپارم و بدون اطلاع کسی گزارش را می‌نویسم.",
                "اثر هر دو کار را سریع می‌سنجم، رفع اختلال را با یک همکار هماهنگ می‌کنم و زمان تحویل گزارش را شفاف اعلام می‌کنم.",
                "هر دو را نیمه‌کاره پیش می‌برم تا هیچ‌کدام معطل نماند.");
            AddSjt(record, "stakeholder-conflict",
                "واحد فروش وعده تحویل زودتر داده و واحد عملیات می‌گوید کیفیت با آن زمان ممکن نیست. از شما خواسته شده طرف یکی را بگیرید. بهترین اقدام چیست؟",
                "از فروش حمایت می‌کنم چون تعهد بیرونی داده‌اند.",
                "موضوع را مسکوت می‌گذارم تا خودشان حل کنند.",
                "واقعیت ظرفیت و ریسک کیفیت را روی میز می‌گذارم و گزینه میانی قابل دفاع برای هر دو واحد پیشنهاد می‌کنم.",
                "به مشتری می‌گویم تقصیر واحد دیگر است.");
            AddSjt(record, "ethics-fairness",
                "همکار نزدیک از شما می‌خواهد در ارزیابی پروژه، ضعف مستندنشده او را نادیده بگیرید. بهترین اقدام چیست؟",
                "برای حفظ رابطه، ضعف را در گزارش نمی‌آورم.",
                "ضعف را فقط شفاهی به مدیر می‌گویم و در سند چیزی نمی‌نویسم.",
                "ارزیابی را بر اساس شواهد ثبت می‌کنم، موضوع را محترمانه با خود فرد در میان می‌گذارم و مسیر اصلاح را مشخص می‌کنم.",
                "موضوع را در جمع تیم مطرح می‌کنم تا درس عبرت شود.");
            AddSjt(record, "ambiguity",
                "دستور کار تازه‌ای رسیده که هدفش روشن نیست و داده کافی ندارید. موعد اولیه نزدیک است. بهترین اقدام چیست؟",
                "با حدس خودم کار را شروع می‌کنم تا دیر نشود.",
                "تا دستور کامل نرسد هیچ اقدامی نمی‌کنم.",
                "ابهام‌های اصلی را فهرست می‌کنم، فرض موقت را اعلام می‌کنم و هم‌زمان داده حداقلی برای تصمیم بعدی جمع می‌کنم.",
                "کار را به فرد دیگری واگذار می‌کنم چون صورت مسئله ناقص است.");
            AddSjt(record, "customer-team",
                "مشتری از تأخیر عصبانی است و تیم داخلی زیر فشار است. شما باید پاسخ بدهید. بهترین اقدام چیست؟",
                "برای آرام کردن مشتری، زمان تازه‌ای وعده می‌دهم حتی اگر تیم نتواند.",
                "تقصیر را به تیم نسبت می‌دهم تا رابطه با مشتری حفظ شود.",
                "وضعیت واقعی را بدون سرزنش توضیح می‌دهم، اقدام جبرانی مشخص می‌گویم و تیم را برای همان اقدام هم‌راستا می‌کنم.",
                "پاسخ را به تعویق می‌اندازم تا جو آرام شود.");
            return record;
        }

        private static AssessmentRecord ProblemSolving()
        {
            var record = Shell(
                "problem-solving-rca",
                "آزمون تحلیل و حل مسئله",
                "تحلیلی",
                "سنجش تفکر ساخت‌یافته، تشخیص علت ریشه‌ای، تحلیل داده‌محور، ارزیابی بده‌بستان و کیفیت راه‌حل عملی.",
                EvaluationAxes.Potential,
                30,
                Dim("structured-thinking", "تفکر ساخت‌یافته", 0.2, "problem-solving"),
                Dim("root-cause", "تشخیص علت ریشه‌ای", 0.25, "problem-solving"),
                Dim("data-analysis", "تحلیل داده‌محور", 0.2, "problem-solving"),
                Dim("tradeoff", "ارزیابی بده‌بستان", 0.15, "decision-making"),
                Dim("solution-quality", "کیفیت راه‌حل عملی", 0.2, "problem-solving"));
            AddLikert(record, "structured-thinking",
                "مسئله را از نشانه‌ها جدا می‌کنم و دامنه آن را مشخص می‌نویسم.",
                "پیش از اقدام، فرض‌ها و اطلاعات ناقص را فهرست می‌کنم.");
            AddLikert(record, "root-cause",
                "به‌جای رفع نشانه، زنجیره علت را تا عامل قابل کنترل دنبال می‌کنم.",
                "بین علت محتمل و علت تأییدشده با شاهد فرق می‌گذارم.");
            AddLikert(record, "data-analysis",
                "برای نتیجه‌گیری به داده و نمونه قابل اتکا تکیه می‌کنم، نه برداشت کلی.",
                "اگر داده متناقض باشد، منبع اختلاف را بررسی می‌کنم.");
            AddLikert(record, "tradeoff",
                "هزینه، زمان، ریسک و اثر جانبی گزینه‌ها را کنار هم مقایسه می‌کنم.",
                "راه‌حلی را انتخاب می‌کنم که محدودیت واقعی سازمان را در نظر بگیرد.");
            AddLikert(record, "solution-quality",
                "راه‌حل پیشنهادی قابل اجرا، دارای مالک و معیار موفقیت است.",
                "پس از اجرا، اثر راه‌حل را با شاهد پیگیری می‌کنم.");
            AddEvidence(record, "root-cause", "یک مسئله اخیر را با علت ریشه‌ای، شواهد و راه‌حل اجراشده شرح دهید.");
            return record;
        }

        private static AssessmentRecord OceanWorkStyle()
        {
            var record = Shell(
                "ocean-workstyle",
                "آزمون سبک شخصیتی و کاری Big Five (OCEAN)",
                "شخصیتی",
                "پنج عامل گشودگی به تجربه، وظیفه‌شناسی، برون‌گرایی، توافق‌پذیری و ثبات هیجانی با گویه‌های رفتاری سبک کار. " + OceanGovernanceNotice,
                EvaluationAxes.General,
                15,
                Dim("O", "گشودگی به تجربه", 1, "learning-agility"),
                Dim("C", "وظیفه‌شناسی", 1, "accountability"),
                Dim("E", "برون‌گرایی", 1, "communication"),
                Dim("A", "توافق‌پذیری", 1, "teamwork"),
                Dim("ES", "ثبات هیجانی", 1, "adaptability"));
            AddLikert(record, "O",
                "برای بهبود کار، روش ناآشنا را پس از بررسی ریسک امتحان می‌کنم.",
                "ایده‌های تازه همکاران را پیش از رد کردن، از نظر کاربرد شغلی می‌سنجم.");
            AddLikert(record, "C",
                "کار را با برنامه، پیگیری موعد و کنترل کیفیت به پایان می‌رسانم.",
                "تعهدهای زمانی را حتی در شلوغی حفظ می‌کنم.");
            AddLikert(record, "E",
                "در جمع کاری، دیدگاه خود را روشن و به‌موقع بیان می‌کنم.",
                "برای پیشبرد کار، گفتگو با افراد ناآشنا را آغاز می‌کنم.");
            AddLikert(record, "A",
                "در اختلاف کاری، منافع مشترک را بر برد شخصی مقدم می‌دانم.",
                "همکاری را حتی وقتی نظرم متفاوت است حفظ می‌کنم.");
            AddLikert(record, "ES",
                "در فشار کاری، واکنش هیجانی را کنترل می‌کنم و روی مسئله می‌مانم.",
                "پس از ناکامی، بدون انتقال تنش به تیم به کار برمی‌گردم.");
            return record;
        }

        private static AssessmentRecord RoleEmotionalIntelligence()
        {
            var record = Shell(
                "eq-role",
                "آزمون هوش هیجانی مرتبط با نقش",
                "شخصیتی",
                "خودآگاهی، تنظیم هیجان زیر فشار، همدلی و مدیریت رابطه در بافت کار. " + EqGovernanceNotice,
                EvaluationAxes.General,
                15,
                Dim("self-awareness", "خودآگاهی", 0.25, "accountability"),
                Dim("regulation", "تنظیم هیجان زیر فشار", 0.25, "adaptability"),
                Dim("empathy", "همدلی", 0.25, "empathy"),
                Dim("relationship", "مدیریت رابطه کاری", 0.25, "communication"));
            AddLikert(record, "self-awareness",
                "هیجان غالب خود را در موقعیت کاری درست نام می‌برم.",
                "اثر حال خود بر کیفیت تصمیم و ارتباط را تشخیص می‌دهم.");
            AddLikert(record, "regulation",
                "در فشار، واکنش را به تعویق می‌اندازم تا پاسخ حرفه‌ای بدهم.",
                "پس از تنش، بدون نشخوار طولانی به کار برمی‌گردم.");
            AddLikert(record, "empathy",
                "حال و دغدغه طرف مقابل را از کلام و رفتار کاری‌اش می‌فهمم.",
                "پیش از پاسخ، اثر حرفم بر دیگری را در نظر می‌گیرم.");
            AddLikert(record, "relationship",
                "در تعارض، رابطه کاری را بدون تحقیر یا کناره‌گیری حفظ می‌کنم.",
                "بازخورد دشوار را طوری می‌دهم که امکان همکاری باقی بماند.");
            return record;
        }

        private static AssessmentRecord AttentionAccuracy()
        {
            var record = Shell(
                "attention-accuracy",
                "آزمون توجه، تمرکز و دقت عملیاتی",
                "عملیاتی",
                "برای نقش‌های حساس به خطا مانند مالی، تضمین کیفیت، عملیات و انطباق: راستی‌آزمایی جزئیات، کشف خطا، پایبندی به قاعده و ثبات در شرایط استاندارد.",
                EvaluationAxes.Performance,
                20,
                Dim("detail-check", "راستی‌آزمایی جزئیات", 0.3, "attention-detail"),
                Dim("error-detection", "کشف خطا", 0.3, "attention-detail"),
                Dim("rule-adherence", "پایبندی به قاعده", 0.2, "accountability"),
                Dim("consistency", "ثبات در شرایط استاندارد", 0.2, "attention-detail"));
            AddLikert(record, "detail-check",
                "پیش از ارسال خروجی، اعداد، نام‌ها و ارجاع‌ها را با منبع تطبیق می‌دهم.",
                "اقلام به‌ظاهر جزئی را که می‌توانند کل نتیجه را عوض کنند بررسی می‌کنم.");
            AddChoice(record, "error-detection",
                "در یک جدول پرداخت، جمع جزء با جمع کل یک واحد اختلاف دارد و موعد ارسال نزدیک است. دقیق‌ترین اقدام چیست؟",
                ("a", "جدول را ارسال می‌کنم چون اختلاف ناچیز است.", 1),
                ("b", "اختلاف را گرد می‌کنم تا جدول تراز شود.", 2),
                ("c", "منبع اختلاف را پیدا می‌کنم، اصلاح را ثبت می‌کنم و سپس ارسال می‌کنم.", 4),
                ("d", "ارسال را بدون توضیح متوقف می‌کنم.", 2));
            AddLikert(record, "rule-adherence",
                "حتی وقتی میان‌بر وسوسه‌انگیز است، کنترل‌های الزامی نقش را دور نمی‌زنم.",
                "اگر قاعده با موقعیت جور نباشد، به‌جای نقض خاموش، استثنا را مستند و مجاز می‌کنم.");
            AddLikert(record, "consistency",
                "کیفیت بررسی من در ابتدا و انتهای کار یکسان می‌ماند.",
                "کار تکراری را با همان دقت نمونه اول انجام می‌دهم.");
            return record;
        }

        private static AssessmentRecord CommunicationRolePlay()
        {
            var record = Shell(
                "communication-roleplay",
                "آزمون مهارت ارتباطی و ایفای نقش",
                "مهارتی",
                "معیارنامه رفتاری برای نقش‌های تعاملی، خدماتی و همکاری: گوش‌دادن فعال، وضوح پیام نوشتاری و گفتاری، بازخورد سازنده و ایفای نقش گفتگوی دشوار.",
                EvaluationAxes.General,
                25,
                Dim("listening", "گوش‌دادن فعال", 0.25, "communication"),
                Dim("clarity", "وضوح پیام", 0.25, "communication"),
                Dim("feedback", "بازخورد سازنده", 0.25, "communication"),
                Dim("difficult-talk", "گفتگوی دشوار", 0.25, "conflict-management"));
            AddRubric(record, "listening", "در گفتگو، پیام طرف مقابل را بازگو و تأیید می‌کند و پیش از پاسخ، منظور را روشن می‌سازد.");
            AddRubric(record, "clarity", "پیام نوشتاری و گفتاری را با مخاطب، هدف و اقدام بعدیِ روشن منتقل می‌کند.");
            AddRubric(record, "feedback", "بازخورد را مشخص، رفتاری و بدون تحقیر بیان می‌کند و امکان اصلاح می‌دهد.");
            AddRubric(record, "difficult-talk", "در ایفای نقش گفتگوی دشوار، موضوع را باز می‌کند، هیجان را مدیریت می‌کند و به توافق قابل پیگیری می‌رسد.");
            AddEvidence(record, "difficult-talk", "شواهد ایفای نقش یا گفتگوی دشوار اخیر را با اقدام و نتیجه ثبت کنید.");
            return record;
        }

        private static AssessmentRecord ManagerAssessmentCenter()
        {
            var record = Shell(
                "manager-assessment-center",
                "کانون ارزیابی مدیران",
                "مدیریتی",
                "پنج تمرین کانون ارزیابی مدیران: شبیه‌سازی جلسه تیمی، سبد کار مدیریتی، ارائه مدیریتی، مدیریت تعارض و جلسه توسعه کارمند. محور استعداد برای آمادگی نقش مدیریتی است.",
                EvaluationAxes.Potential,
                90,
                Dim("team-meeting", "شبیه‌سازی جلسه تیمی", 0.2, "leadership"),
                Dim("in-basket", "سبد کار مدیریتی", 0.2, "planning"),
                Dim("management-brief", "ارائه مدیریتی", 0.2, "decision-making"),
                Dim("conflict", "مدیریت تعارض", 0.2, "conflict-management"),
                Dim("employee-development", "جلسه توسعه کارمند", 0.2, "talent-development"));
            AddRubric(record, "team-meeting", "در جلسه تیمی گوش می‌دهد، بحث را هدایت می‌کند، افراد را به مشارکت می‌کشد و جمع‌بندی قابل اقدام ارائه می‌دهد.");
            AddRubric(record, "in-basket", "در سبد کار، اولویت را درست می‌چیند، تصمیم می‌گیرد، کار را تفویض می‌کند و زمان را مدیریت می‌کند.");
            AddRubric(record, "management-brief", "مسئله را تحلیل می‌کند، استدلال روشن می‌آورد و برنامه اجرایی قابل پیگیری ارائه می‌دهد.");
            AddRubric(record, "conflict", "در تعارض بی‌طرف می‌ماند، مسئله را تشخیص می‌دهد، مذاکره می‌کند و به توافق می‌رسد.");
            AddRubric(record, "employee-development", "در جلسه توسعه، بازخورد مشخص می‌دهد، هدف می‌گذارد و از رشد کارمند حمایت می‌کند.");
            AddEvidence(record, "team-meeting", "شواهد رفتاری هر تمرین کانون را با مثال قابل مشاهده ثبت کنید.");
            return record;
        }

        private static AssessmentRecord StarInterview()
        {
            var record = Shell(
                "star-interview",
                "مصاحبه ساختاریافته رفتاری STAR",
                "مصاحبه",
                "ارزیابی موقعیت، وظیفه، نقش و اقدام واقعی شخص، و شواهد نتیجه قابل راستی‌آزمایی برای شایستگی‌های اصلی. نقش شخصی، کیفیت اقدام و شاهد نتیجه جداگانه نمره می‌گیرند.",
                EvaluationAxes.General,
                40,
                Dim("situation", "موقعیت", 0.15, "communication"),
                Dim("task", "وظیفه", 0.15, "accountability"),
                Dim("action-role", "نقش و اقدام واقعی شخص", 0.25, "accountability"),
                Dim("action-quality", "کیفیت اقدام", 0.2, "problem-solving"),
                Dim("result-evidence", "شواهد و نتیجه قابل راستی‌آزمایی", 0.25, "documentation"));
            AddRubric(record, "situation", "موقعیت را با زمان، زمینه و ذی‌نفعان به‌اندازه لازم و بدون حاشیه شرح می‌دهد.");
            AddRubric(record, "task", "وظیفه و انتظار مشخص نقش خود را از کار گروه جدا می‌کند.");
            AddRubric(record, "action-role", "اقدام را به نقش واقعی خود نسبت می‌دهد، نه به کار کلی تیم.");
            AddRubric(record, "action-quality", "اقدام انجام‌شده ساخت‌یافته، متناسب با مسئله و قابل دفاع است.");
            AddRubric(record, "result-evidence", "نتیجه را با شاهد قابل راستی‌آزمایی بیان می‌کند، نه با ادعای کلی.");
            AddEvidence(record, "result-evidence", "برای هر شایستگی اصلی، یک نمونه STAR با شاهد نتیجه ثبت کنید.");
            return record;
        }

        private static AssessmentRecord CompetencyRubric()
        {
            var record = Shell(
                "competency-rubric-5",
                "ارزیابی جامع شایستگی‌ها با معیارنامه رفتاری پنج‌سطحی",
                "شایستگی",
                "پوشش چهار لایه شایستگی عمومی، تخصصی، بین‌فردی و مدیریتی با مقیاس پنج‌سطحی: پایین‌تر از انتظار، در حال شکل‌گیری، مطابق انتظار، بالاتر از انتظار، الگوی حرفه‌ای. محور عمومی است تا نمره شایستگی به نمای استعداد شبکه نه‌خانه‌ای وصل شود.",
                EvaluationAxes.General,
                35,
                Dim("layer-general", "لایه عمومی", 0.25, "accountability"),
                Dim("layer-technical", "لایه تخصصی", 0.25, "technical-execution"),
                Dim("layer-interpersonal", "لایه بین‌فردی", 0.25, "communication"),
                Dim("layer-managerial", "لایه مدیریتی", 0.25, "leadership"));
            AddRubric(record, "layer-general", "پاسخ‌گویی، یادگیری و رعایت اخلاق حرفه‌ای در کار روزمره.");
            AddRubric(record, "layer-technical", "اجرای کار تخصصی با کیفیت، دقت و مستندسازی متناسب با نقش.");
            AddRubric(record, "layer-interpersonal", "ارتباط، همکاری و مدیریت اختلاف در تعامل با دیگران.");
            AddRubric(record, "layer-managerial", "هدایت، برنامه‌ریزی و تفویض متناسب با سطح نقش؛ برای نقش غیرمدیریتی دامنه اثر تیمی سنجیده می‌شود.");
            AddEvidence(record, "layer-general", "برای هر لایه، شاهد رفتاری سطح انتخاب‌شده را بنویسید.");
            return record;
        }

        private static AssessmentRecord PerformanceFourD()
        {
            var record = Shell(
                "performance-4d",
                "ارزیابی عملکرد و بهره‌وری چهاربعدی با Rubric",
                "عملکرد",
                "چهار بعد بهره‌وری کمی، کیفی، زمانی و اثر سازمانی به‌همراه مرور ساخت‌یافته موانع فردی، مدیریتی، فرآیندی، منابع و بیرونی تا عامل خارج از کنترل به حساب فرد نوشته نشود. محور عملکرد شبکه نه‌خانه‌ای را تغذیه می‌کند.",
                EvaluationAxes.Performance,
                30,
                Dim("quantitative", "بهره‌وری کمی", 0.25, "technical-execution"),
                Dim("qualitative", "بهره‌وری کیفی", 0.25, "attention-detail"),
                Dim("timeliness", "بهره‌وری زمانی", 0.25, "planning"),
                Dim("org-impact", "اثر سازمانی", 0.25, "accountability"),
                Dim("barrier-individual", "مانع فردی", 0, "accountability"),
                Dim("barrier-managerial", "مانع مدیریتی", 0, "leadership"),
                Dim("barrier-process", "مانع فرآیندی", 0, "planning"),
                Dim("barrier-resource", "مانع منابع", 0, "planning"),
                Dim("barrier-external", "مانع بیرونی", 0, "adaptability"));
            AddRubric(record, "quantitative", "حجم و تحقق خروجی نسبت به هدف توافق‌شده دوره.");
            AddRubric(record, "qualitative", "صحت، کامل بودن و قابل استفاده بودن خروجی برای ذی‌نفع.");
            AddRubric(record, "timeliness", "رعایت موعد و پیش‌بینی تأخیر به‌موقع.");
            AddRubric(record, "org-impact", "اثر کار بر واحد، مشتری داخلی یا نتیجه سازمان.");
            AddBarrier(record, "barrier-individual", "در این دوره مانع فردیِ قابل انتساب به خود فرد تا چه حد بر نتیجه اثر گذاشت؟");
            AddBarrier(record, "barrier-managerial", "مانع مدیریتی مانند اولویت مبهم یا پیگیری ناکافی تا چه حد بر نتیجه اثر گذاشت؟");
            AddBarrier(record, "barrier-process", "مانع فرآیندی مانند گلوگاه یا دوباره‌کاری رویه تا چه حد بر نتیجه اثر گذاشت؟");
            AddBarrier(record, "barrier-resource", "کمبود منابع، ابزار یا نیروی کمکی تا چه حد بر نتیجه اثر گذاشت؟");
            AddBarrier(record, "barrier-external", "عامل بیرونی خارج از کنترل فرد یا واحد تا چه حد بر نتیجه اثر گذاشت؟");
            AddEvidence(record, "org-impact", "شواهد عملکرد و موانع خارج از کنترل را جداگانه ثبت کنید.");
            return record;
        }

        private static AssessmentRecord PotentialGrowth()
        {
            var record = Shell(
                "potential-growth",
                "سنجش پتانسیل و ظرفیت رشد",
                "استعداد",
                "هفت بعد ظرفیت رشد: سرعت و عمق یادگیری، تحلیل مسائل جدید و پیچیده، انتقال یادگیری به موقعیت تازه، پذیرش مسئولیت و استقلال متناسب، تصمیم‌گیری و دید سیستمی، انتقال دانش و اثرگذاری مثبت، و تمایل فرد به مسیر شغلی تخصصی یا مدیریتی یا پروژه‌ای. محور استعداد شبکه نه‌خانه‌ای را تغذیه می‌کند.",
                EvaluationAxes.Potential,
                30,
                Dim("learn-speed", "سرعت و عمق یادگیری", 0.15, "learning-agility"),
                Dim("complex-analysis", "تحلیل مسائل جدید و پیچیده", 0.15, "problem-solving"),
                Dim("learn-transfer", "انتقال یادگیری به موقعیت تازه", 0.15, "learning-agility"),
                Dim("ownership", "پذیرش مسئولیت و استقلال متناسب", 0.15, "accountability"),
                Dim("systems-decision", "تصمیم‌گیری و دید سیستمی", 0.15, "decision-making"),
                Dim("knowledge-impact", "انتقال دانش و اثرگذاری مثبت", 0.15, "knowledge-sharing"),
                Dim("career-intent", "تمایل به مسیر شغلی موردنظر", 0.10, "adaptability"));
            AddLikert(record, "learn-speed", "مفهوم تازه نقش را سریع می‌گیرد و تا عمق قابل استفاده پیش می‌برد.");
            AddLikert(record, "complex-analysis", "مسئله جدید و چندعاملی را بدون الگوی آماده تحلیل می‌کند.");
            AddLikert(record, "learn-transfer", "آموخته قبلی را در موقعیت تازه به‌درستی به‌کار می‌گیرد.");
            AddLikert(record, "ownership", "مسئولیت متناسب را می‌پذیرد و بدون وابستگی دائمی پیش می‌برد.");
            AddLikert(record, "systems-decision", "اثر تصمیم را فراتر از وظیفه خود و بر کل سیستم می‌بیند.");
            AddLikert(record, "knowledge-impact", "دانش را منتقل می‌کند و اثر مثبت بر کار دیگران می‌گذارد.");
            AddLikert(record, "career-intent",
                "تمایل خود به مسیر شغلی تخصصی، مدیریتی یا پروژه‌ای را روشن و واقع‌بینانه بیان می‌کند.");
            AddChoice(record, "career-intent",
                "مسیر شغلی موردنظر فرد در افق پیش رو کدام است؟",
                ("tech", "مسیر تخصصی", 5),
                ("mgr", "مسیر مدیریتی", 4),
                ("prj", "مسیر پروژه‌ای", 3),
                ("open", "هنوز مسیر را انتخاب نکرده و برای گفتگوی توسعه آماده است", 2));
            record.Questions[^1].CountsTowardTotal = false;
            AddEvidence(record, "career-intent", "شواهد ظرفیت رشد و تمایل مسیر شغلی را با مثال ثبت کنید.");
            return record;
        }

        private static AssessmentRecord ManagerThreeSixty()
        {
            var record = Shell(
                "manager-360-justice",
                "ارزیابی ترکیبی و ۳۶۰ درجه مدیران و عدالت سازمانی",
                "مدیریتی",
                "مدل ترکیبی ارزیابی مدیر: نتایج و بهره‌وری واحد ۳۰٪، مدیر بالادستی ۱۵٪، کارکنان زیرمجموعه ۲۰٪، همکاران مدیریتی ۱۵٪، شایستگی مدیریتی و آزمون ۲۰٪. هشت معیار تحقق اهداف، کیفیت و کنترل خطا، برنامه‌ریزی منابع، تفویض و وضوح مسئولیت، توسعه کارکنان، تعارض و ارتباط، عدالت توزیع فرصت و بار کاری، و پاسخ‌گویی و حدود اختیار پوشش داده می‌شود.",
                EvaluationAxes.Performance,
                35,
                Dim("unit-results", "تحقق اهداف و بهره‌وری واحد", 0.15, "planning"),
                Dim("output-quality", "کیفیت خروجی و کنترل خطا", 0.12, "attention-detail"),
                Dim("resource-plan", "برنامه‌ریزی و مدیریت منابع", 0.12, "planning"),
                Dim("delegation", "تفویض اختیار و وضوح مسئولیت", 0.12, "delegation"),
                Dim("people-dev", "توسعه کارکنان و انتقال دانش", 0.13, "talent-development"),
                Dim("conflict-comm", "مدیریت تعارض و ارتباط حرفه‌ای", 0.12, "conflict-management"),
                Dim("justice", "عدالت در توزیع فرصت، امکانات و بار کاری", 0.12, "organizational-justice"),
                Dim("accountability", "پاسخ‌گویی، مستندسازی و رعایت حدود اختیار", 0.12, "accountability"));
            AddRubric(record, "unit-results", "اهداف واحد را محقق می‌کند و بهره‌وری را با شاهد نشان می‌دهد.");
            AddRubric(record, "output-quality", "کیفیت خروجی واحد را کنترل می‌کند و خطای تکرارشونده را کاهش می‌دهد.");
            AddRubric(record, "resource-plan", "منابع را متناسب با اولویت برنامه‌ریزی و مصرف می‌کند.");
            AddRubric(record, "delegation", "کار را با حدود اختیار و مسئولیت روشن تفویض می‌کند.");
            AddRubric(record, "people-dev", "کارکنان را توسعه می‌دهد و دانش را در واحد منتقل می‌کند.");
            AddRubric(record, "conflict-comm", "تعارض را حرفه‌ای مدیریت می‌کند و ارتباط کاری را حفظ می‌کند.");
            AddRubric(record, "justice", "فرصت، امکانات و بار کاری را منصفانه توزیع می‌کند.");
            AddRubric(record, "accountability", "پاسخ‌گو است، تصمیم را مستند می‌کند و از حدود اختیار خارج نمی‌شود.");
            AddEvidence(record, "justice", "شواهد منابع چندگانه ارزیابی مدیر و موارد عدالت سازمانی را ثبت کنید.");
            return record;
        }

        private static AssessmentRecord PromotionSuccession()
        {
            var record = Shell(
                "promotion-succession",
                "ارزیابی آمادگی ارتقا و جانشین‌پروری",
                "جانشینی",
                "معیارهای ارتقا: عملکرد و بهره‌وری پایدار ۳۰٪، شایستگی عمومی و بین‌فردی ۲۰٪، شایستگی تخصصی جایگاه جدید ۲۰٪، حل مسئله و آزمون موقعیتی ۱۵٪، مصاحبه و شواهد پتانسیل ۱۵٪. سطح آمادگی: آماده اکنون، آماده به‌زودی، در حال توسعه، هنوز ارزیابی نشده.",
                EvaluationAxes.Potential,
                30,
                Dim("sustained-perf", "عملکرد و بهره‌وری پایدار", 0.30, "technical-execution"),
                Dim("general-interpersonal", "شایستگی عمومی و بین‌فردی", 0.20, "communication"),
                Dim("target-technical", "شایستگی تخصصی جایگاه جدید", 0.20, "technical-execution"),
                Dim("problem-sjt", "حل مسئله و آزمون موقعیتی", 0.15, "problem-solving"),
                Dim("interview-potential", "مصاحبه و شواهد پتانسیل", 0.15, "learning-agility"));
            record.Levels.Clear();
            record.Levels.Add(Level(0, true, 25, false, "هنوز ارزیابی نشده", "#94A3B8"));
            record.Levels.Add(Level(25, true, 50, false, "در حال توسعه", "#FB7185"));
            record.Levels.Add(Level(50, true, 75, false, "آماده به‌زودی", "#FBBF24"));
            record.Levels.Add(Level(75, true, 100, true, "آماده اکنون", "#34D399"));
            AddRubric(record, "sustained-perf", "عملکرد و بهره‌وری پایدار در چند دوره، نه فقط یک مقطع.");
            AddRubric(record, "general-interpersonal", "شایستگی عمومی و بین‌فردی لازم برای جایگاه بالاتر.");
            AddRubric(record, "target-technical", "شایستگی تخصصی جایگاه جدید، نه فقط نقش فعلی.");
            AddRubric(record, "problem-sjt", "حل مسئله و قضاوت موقعیتی متناسب با سطح بالاتر.");
            AddRubric(record, "interview-potential", "شواهد مصاحبه و پتانسیل رشد برای نقش بعدی.");
            AddEvidence(record, "interview-potential", "سطح آمادگی پیشنهادی و شواهد جانشینی را ثبت کنید.");
            return record;
        }

        private static AssessmentRecord RoleCriticality()
        {
            var record = Shell(
                "role-criticality-risk",
                "ارزیابی بحرانیت نقش و ریسک وابستگی دانش",
                "بحرانیت",
                "سنجش بحرانیت راهبردی نقش، وابستگی دانش تک‌نفره، دشواری جایگزینی و اثر بر تداوم کسب‌وکار. این ابزار در کنار نمای سوم معماری سه‌نمایی استعداد خوانده می‌شود و جایگزین ثبت سطح بحرانیت فرد نیست.",
                EvaluationAxes.Criticality,
                20,
                Dim("role-criticality", "بحرانیت راهبردی نقش", 0.3, "decision-making"),
                Dim("knowledge-dependency", "وابستگی دانش تک‌نفره", 0.3, "knowledge-sharing"),
                Dim("replacement-difficulty", "دشواری جایگزینی", 0.2, "talent-development"),
                Dim("continuity-impact", "اثر بر تداوم کسب‌وکار", 0.2, "planning"));
            AddScale5(record, "role-criticality", "اگر این نقش برای یک دوره کوتاه خالی بماند، مأموریت واحد تا چه حد مختل می‌شود؟");
            AddScale5(record, "knowledge-dependency", "دانش حیاتی این نقش تا چه حد فقط نزد یک فرد است؟");
            AddScale5(record, "replacement-difficulty", "یافتن یا پرورش جایگزین واجد صلاحیت تا چه حد دشوار است؟");
            AddScale5(record, "continuity-impact", "اختلال این نقش تا چه حد به مشتری، انطباق یا درآمد سازمان سرایت می‌کند؟");
            AddEvidence(record, "knowledge-dependency", "دانش تک‌نفره و اقدام کاهش وابستگی را ثبت کنید.");
            return record;
        }

        private static AssessmentRecord ProbationOnboarding()
        {
            var record = Shell(
                "probation-onboarding",
                "ارزیابی دوره آزمایشی و استقرار اولیه",
                "استقرار",
                "مرور ساخت‌یافته ۳۰/۶۰/۹۰ روز دوره آزمایشی: وضوح نقش و شتاب استقرار، کیفیت خروجی اولیه، پایبندی به استاندارد و فرهنگ، و همکاری تیمی.",
                EvaluationAxes.Performance,
                20,
                Dim("role-ramp", "وضوح نقش و شتاب استقرار", 0.25, "learning-agility"),
                Dim("early-quality", "کیفیت خروجی اولیه", 0.25, "technical-execution"),
                Dim("standards-culture", "پایبندی به استاندارد و فرهنگ", 0.25, "accountability"),
                Dim("team-collab", "همکاری تیمی", 0.25, "teamwork"));
            AddRubric(record, "role-ramp", "نقش را فهمیده و در بازه ۳۰/۶۰/۹۰ به استقلال متناسب رسیده است.");
            AddRubric(record, "early-quality", "خروجی اولیه از نظر صحت و کامل بودن قابل قبول است.");
            AddRubric(record, "standards-culture", "استاندارد کار و هنجارهای همکاری سازمان را رعایت می‌کند.");
            AddRubric(record, "team-collab", "با تیم همکاری می‌کند و برای گرفتن کمک یا دادن اطلاع به‌موقع اقدام می‌کند.");
            AddEvidence(record, "role-ramp", "شواهد روز ۳۰، ۶۰ و ۹۰ را جداگانه ثبت کنید.");
            return record;
        }

        private static AssessmentRecord EmployeeThreeSixty()
        {
            var record = Shell(
                "employee-360",
                "خودارزیابی و بازخورد ۳۶۰ درجه کارکنان",
                "۳۶۰ درجه",
                "خودتأملی شواهدمحور و بازخورد چندمنبعی همکاران. این ابزار شواهد رفتاری است و محبوبیت‌سنجی نیست.",
                EvaluationAxes.General,
                20,
                Dim("self-evidence", "خودارزیابی شواهدمحور", 0.4, "accountability"),
                Dim("peer-behavior", "بازخورد رفتاری همکاران", 0.35, "teamwork"),
                Dim("manager-view", "دید مدیر مستقیم", 0.25, "communication"));
            AddRubric(record, "self-evidence", "فرد عملکرد و رفتار خود را با شاهد مشخص، نه با صفت کلی، توصیف می‌کند.");
            AddRubric(record, "peer-behavior", "بازخورد همکار بر رفتار قابل مشاهده و اثر کار متمرکز است، نه محبوبیت.");
            AddRubric(record, "manager-view", "دید مدیر با مثال دوره اخیر و انتظار نقش هم‌خوان است.");
            AddEvidence(record, "self-evidence", "شواهد خودارزیابی و بازخورد چندمنبعی را بدون قضاوت شخصیتی ثبت کنید.");
            return record;
        }

        private static AssessmentRecord TrainingKirkpatrick()
        {
            var record = Shell(
                "training-idp-kirkpatrick",
                "سنجش اثربخشی آموزش و برنامه توسعه فردی",
                "توسعه",
                "چهار سطح اثربخشی آموزش و برنامه توسعه فردی: یادگیری، انتقال به محیط کار، نتیجه و بهبود خروجی، و اثر پایدار و قابل انتساب.",
                EvaluationAxes.General,
                20,
                Dim("learning", "یادگیری", 0.25, "learning-agility"),
                Dim("transfer", "انتقال به محیط کار", 0.25, "learning-agility"),
                Dim("result", "نتیجه و بهبود خروجی", 0.25, "technical-execution"),
                Dim("impact", "اثر پایدار و قابل انتساب", 0.25, "accountability"));
            AddRubric(record, "learning", "دانش یا مهارت هدف آموزش پس از برنامه قابل مشاهده است.");
            AddRubric(record, "transfer", "آموخته در کار واقعی به‌کار گرفته می‌شود.");
            AddRubric(record, "result", "خروجی کار پس از آموزش بهبود قابل اندازه‌گیری دارد.");
            AddRubric(record, "impact", "اثر بهبود پایدار مانده و می‌توان آن را به برنامه نسبت داد.");
            AddEvidence(record, "impact", "شاهد هر سطح اثربخشی و فاصله زمانی ارزیابی را ثبت کنید.");
            return record;
        }

        private static AssessmentRecord CommitmentStewardship()
        {
            var record = Shell(
                "commitment-stewardship",
                "تعهد، امانت‌داری و مسئولیت‌پذیری سازمانی",
                "رفتاری",
                "معیارنامه رفتاری شواهدمحور برای رفتار قابل مشاهده سازمانی. " + StewardshipGovernanceNotice,
                EvaluationAxes.Performance,
                25,
                Dim("delivery-commit", "پایبندی به تعهدات در شرایط فشار و بحران پروژه", 0.25, "org-stewardship"),
                Dim("confidentiality", "رعایت محرمانگی، امنیت داده و نبود تعارض منافع", 0.25, "org-stewardship"),
                Dim("stewardship", "دلسوزی سازنده و مراقبت از منافع و منابع سازمان", 0.25, "org-stewardship"),
                Dim("risk-ocb", "اعلام صادقانه ریسک‌ها و انتقال دانش به تیم", 0.25, "org-stewardship"));
            AddRubric(record, "delivery-commit", "در فشار و بحران پروژه، تعهد تحویل را حفظ می‌کند، مانع را زود اعلام می‌کند و کار را رها نمی‌کند.");
            AddRubric(record, "confidentiality", "محرمانگی و امنیت داده را رعایت می‌کند و تعارض منافع را پیش از اقدام افشا می‌کند.");
            AddRubric(record, "stewardship", "از منابع، اعتبار و منافع سازمان مراقبت می‌کند و هزینه بی‌مورد ایجاد نمی‌کند.");
            AddRubric(record, "risk-ocb", "ریسک را صادقانه بالا می‌برد و دانش لازم را برای ادامه کار تیم منتقل می‌کند.");
            AddEvidence(record, "delivery-commit", "برای هر بعد، شاهد رفتاری قابل راستی‌آزمایی ثبت کنید؛ صفت کلی پذیرفته نیست.");
            AddEvidence(record, "confidentiality", "شاهد رعایت محرمانگی یا افشای تعارض منافع را ثبت کنید.");
            AddEvidence(record, "stewardship", "شاهد مراقبت از منابع یا منافع سازمان را ثبت کنید.");
            AddEvidence(record, "risk-ocb", "شاهد اعلام ریسک یا انتقال دانش به تیم را ثبت کنید.");
            return record;
        }

        private static AssessmentRecord MeyerAllenRetention()
        {
            var record = Shell(
                "meyer-allen-retention",
                "پرسشنامه تعهد سازمانی و ریسک ماندگاری (Meyer & Allen)",
                "ماندگاری",
                "سنجش تعهد عاطفی، تعهد هنجاری، تعهد مستمر و دلبستگی شغلی بر اساس مدل Meyer و Allen. " + MeyerAllenGovernanceNotice,
                EvaluationAxes.Criticality,
                12,
                Dim("affective", "تعهد عاطفی", 1, null),
                Dim("normative", "تعهد هنجاری", 1, null),
                Dim("continuance", "تعهد مستمر", 1, null),
                Dim("engagement", "دلبستگی شغلی", 1, null));
            AddLikert(record, "affective",
                "از بودن در این سازمان احساس تعلق معنادار دارم.",
                "مسائل این سازمان برایم مهم است و موفقیت آن را از آن خود می‌دانم.",
                "ترجیح می‌دهم در همین سازمان بمانم چون با ارزش‌های کاری آن هم‌خوانم.");
            AddLikert(record, "normative",
                "احساس می‌کنم از نظر حرفه‌ای درست است که به تعهدهای فعلی‌ام پایبند بمانم.",
                "اگر همین حالا سازمان را ترک کنم، از نظر مسئولیت حرفه‌ای احساس ناتمامی می‌کنم.",
                "ماندگاری را بخشی از تعهد متقابل با تیمی می‌دانم که روی من حساب کرده است.");
            AddLikert(record, "continuance",
                "ترک سازمان در حال حاضر هزینه عملی یا حرفه‌ای قابل توجهی برایم دارد.",
                "گزینه‌های جایگزین فعلی آن‌قدر روشن نیست که جابه‌جایی را آسان کند.",
                "بخشی از ماندنم به سرمایه‌گذاری زمانی و مهارتی است که اینجا گذاشته‌ام.");
            AddLikert(record, "engagement",
                "در کار روزمره جذب می‌شوم و انرژی ذهنی خود را صرف پیشبرد آن می‌کنم.",
                "کار فعلی برایم معنادار است و فقط انجام وظیفه حداقلی نیست.",
                "حتی در روزهای سخت، انگیزه دارم کیفیت کار را حفظ کنم.");
            return record;
        }

        private static AssessmentRecord Shell(
            string code,
            string title,
            string category,
            string description,
            string axis,
            int minutes,
            params DimensionRecord[] dimensions)
        {
            if (description.Length > 1000)
                throw new InvalidOperationException($"توضیح آزمون «{code}» از حد مجاز بلندتر است.");

            var record = new AssessmentRecord
            {
                Code = code,
                Title = title,
                Category = category,
                Description = description,
                ScoringMode = "dimensionWeighted",
                NormalizeTo100 = true,
                EstimatedMinutes = minutes,
                QuestionsPerPage = 2,
                EvaluationAxis = axis
            };
            foreach (var dimension in dimensions)
                record.Dimensions.Add(dimension);
            record.Levels.Add(Level(0, true, 20, false, "پایین‌تر از انتظار", "#EF4444"));
            record.Levels.Add(Level(20, true, 40, false, "در حال شکل‌گیری", "#FB7185"));
            record.Levels.Add(Level(40, true, 60, false, "مطابق انتظار", "#FBBF24"));
            record.Levels.Add(Level(60, true, 80, false, "بالاتر از انتظار", "#34D399"));
            record.Levels.Add(Level(80, true, 100, true, "الگوی حرفه‌ای", "#059669"));
            return record;
        }

        private static DimensionRecord Dim(string key, string title, double weight, string? competencyCode)
            => new()
            {
                Key = key,
                Title = title,
                Weight = weight,
                CompetencyCode = competencyCode
            };

        private static LevelRecord Level(double min, bool minInclusive, double max, bool maxInclusive, string label, string color)
            => new()
            {
                MinScore = min,
                MinInclusive = minInclusive,
                MaxScore = max,
                MaxInclusive = maxInclusive,
                Label = label,
                ColorHex = color
            };

        private static void AddLikert(AssessmentRecord record, string dimensionKey, params string[] texts)
        {
            foreach (var text in texts)
            {
                var order = record.Questions.Count + 1;
                record.Questions.Add(new QuestionRecord
                {
                    Code = "q" + order,
                    SortOrder = order,
                    QuestionType = "Likert",
                    Text = text,
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = 1,
                    MaxValue = 5,
                    MinLabel = "کاملاً مخالفم",
                    MaxLabel = "کاملاً موافقم",
                    DimensionKey = dimensionKey
                });
            }
        }

        private static void AddScale5(AssessmentRecord record, string dimensionKey, string text)
        {
            var order = record.Questions.Count + 1;
            record.Questions.Add(new QuestionRecord
            {
                Code = "q" + order,
                SortOrder = order,
                QuestionType = "Scale",
                Text = text,
                IsRequired = true,
                CountsTowardTotal = true,
                Weight = 1,
                MinValue = 1,
                MaxValue = 5,
                MinLabel = "بسیار کم",
                MaxLabel = "بسیار زیاد",
                DimensionKey = dimensionKey
            });
        }

        private static void AddRubric(AssessmentRecord record, string dimensionKey, string text)
        {
            var order = record.Questions.Count + 1;
            record.Questions.Add(new QuestionRecord
            {
                Code = "q" + order,
                SortOrder = order,
                QuestionType = "SingleChoice",
                Text = text,
                HelpText = "نزدیک‌ترین سطح رفتاری را بر اساس شاهد انتخاب کنید.",
                IsRequired = true,
                CountsTowardTotal = true,
                Weight = 1,
                DimensionKey = dimensionKey,
                Options =
                {
                    new OptionRecord { Code = "l1", Text = "۱ — پایین‌تر از انتظار", Score = 1, SortOrder = 1 },
                    new OptionRecord { Code = "l2", Text = "۲ — در حال شکل‌گیری", Score = 2, SortOrder = 2 },
                    new OptionRecord { Code = "l3", Text = "۳ — مطابق انتظار", Score = 3, SortOrder = 3 },
                    new OptionRecord { Code = "l4", Text = "۴ — بالاتر از انتظار", Score = 4, SortOrder = 4 },
                    new OptionRecord { Code = "l5", Text = "۵ — الگوی حرفه‌ای", Score = 5, SortOrder = 5 }
                }
            });
        }

        private static void AddBarrier(AssessmentRecord record, string dimensionKey, string text)
        {
            var order = record.Questions.Count + 1;
            record.Questions.Add(new QuestionRecord
            {
                Code = "q" + order,
                SortOrder = order,
                QuestionType = "Likert",
                Text = text,
                HelpText = "این مورد مانع خارج از کنترل را ثبت می‌کند و در نمره عملکرد فرد حساب نمی‌شود.",
                IsRequired = true,
                CountsTowardTotal = false,
                Weight = 1,
                MinValue = 1,
                MaxValue = 5,
                MinLabel = "بی‌اثر",
                MaxLabel = "اثر تعیین‌کننده",
                DimensionKey = dimensionKey
            });
        }

        private static void AddEvidence(AssessmentRecord record, string dimensionKey, string text)
        {
            var order = record.Questions.Count + 1;
            record.Questions.Add(new QuestionRecord
            {
                Code = "q" + order,
                SortOrder = order,
                QuestionType = "TextLong",
                Text = text,
                HelpText = "شاهد باید قابل راستی‌آزمایی باشد.",
                IsRequired = true,
                CountsTowardTotal = false,
                Weight = 1,
                DimensionKey = dimensionKey
            });
        }

        private static void AddSjt(AssessmentRecord record, string dimensionKey, string text, string weak, string poor, string best, string mixed)
        {
            var order = record.Questions.Count + 1;
            record.Questions.Add(new QuestionRecord
            {
                Code = "q" + order,
                SortOrder = order,
                QuestionType = "SingleChoice",
                Text = text,
                IsRequired = true,
                CountsTowardTotal = true,
                Weight = 1,
                DimensionKey = dimensionKey,
                Options =
                {
                    new OptionRecord { Code = "a", Text = weak, Score = 1, SortOrder = 1 },
                    new OptionRecord { Code = "b", Text = poor, Score = 2, SortOrder = 2 },
                    new OptionRecord { Code = "c", Text = best, Score = 4, SortOrder = 3 },
                    new OptionRecord { Code = "d", Text = mixed, Score = 2, SortOrder = 4 }
                }
            });
        }

        private static void AddChoice(
            AssessmentRecord record,
            string dimensionKey,
            string text,
            params (string Code, string Text, double Score)[] options)
        {
            var order = record.Questions.Count + 1;
            var question = new QuestionRecord
            {
                Code = "q" + order,
                SortOrder = order,
                QuestionType = "SingleChoice",
                Text = text,
                IsRequired = true,
                CountsTowardTotal = true,
                Weight = 1,
                DimensionKey = dimensionKey
            };
            var sort = 1;
            foreach (var option in options)
            {
                question.Options.Add(new OptionRecord
                {
                    Code = option.Code,
                    Text = option.Text,
                    Score = option.Score,
                    SortOrder = sort++
                });
            }

            record.Questions.Add(question);
        }
    }
}
