namespace HR.Services.Auth
{
    /// <summary>
    /// کلیدهای صریح مجوز سامانه. هر ماژول مشاهده و ویرایش جدا دارد.
    /// </summary>
    public static class PermissionKeys
    {
        public const string DashboardExecutive = "Dashboard.Executive";
        public const string DashboardSelf = "Dashboard.Self";

        public const string EmployeesRead = "Employees.Read";
        public const string EmployeesWrite = "Employees.Write";
        public const string EmployeesSensitiveData = "Employees.SensitiveData";

        public const string DepartmentsRead = "Departments.Read";
        public const string DepartmentsWrite = "Departments.Write";
        public const string DepartmentsApproveChart = "Departments.ApproveChart";

        public const string ProjectsRead = "Projects.Read";
        public const string ProjectsWrite = "Projects.Write";

        public const string AssessmentsRead = "Assessments.Read";
        public const string AssessmentsWrite = "Assessments.Write";
        public const string AssessmentsVerifyEvidence = "Assessments.VerifyEvidence";

        public const string EvaluationCyclesRead = "EvaluationCycles.Read";
        public const string EvaluationCyclesWrite = "EvaluationCycles.Write";
        public const string EvaluationCyclesFinalize = "EvaluationCycles.Finalize";
        public const string EvaluationCyclesWaive = "EvaluationCycles.Waive";

        public const string CompetenciesRead = "Competencies.Read";
        public const string CompetenciesWrite = "Competencies.Write";

        public const string JobProfilesRead = "JobProfiles.Read";
        public const string JobProfilesWrite = "JobProfiles.Write";

        public const string KpiRecord = "Kpi.Record";
        public const string KpiVerify = "Kpi.Verify";
        public const string KpiReadSelf = "Kpi.ReadSelf";
        public const string KpiReadUnit = "Kpi.ReadUnit";

        public const string CommitteeDecide = "Committee.Decide";
        public const string CommitteeVote = "Committee.Vote";

        public const string CareerDevelopmentRead = "CareerDevelopment.Read";
        public const string CareerDevelopmentWrite = "CareerDevelopment.Write";

        public const string ReportsRead = "Reports.Read";
        public const string ReportsExport = "Reports.Export";

        public const string RecommendationsRead = "Recommendations.Read";
        public const string RecommendationsWrite = "Recommendations.Write";

        public const string CompensationRead = "Compensation.Read";
        public const string CompensationWrite = "Compensation.Write";

        public const string AiWorkspaceUse = "AiWorkspace.Use";
        public const string AiWorkspaceConfigure = "AiWorkspace.Configure";

        public const string UsersAndAccessManage = "UsersAndAccess.Manage";

        public static readonly string[] All =
        {
            DashboardExecutive, DashboardSelf,
            EmployeesRead, EmployeesWrite, EmployeesSensitiveData,
            DepartmentsRead, DepartmentsWrite, DepartmentsApproveChart,
            ProjectsRead, ProjectsWrite,
            AssessmentsRead, AssessmentsWrite, AssessmentsVerifyEvidence,
            EvaluationCyclesRead, EvaluationCyclesWrite, EvaluationCyclesFinalize, EvaluationCyclesWaive,
            CompetenciesRead, CompetenciesWrite,
            JobProfilesRead, JobProfilesWrite,
            KpiRecord, KpiVerify, KpiReadSelf, KpiReadUnit,
            CommitteeDecide, CommitteeVote,
            CareerDevelopmentRead, CareerDevelopmentWrite,
            ReportsRead, ReportsExport,
            RecommendationsRead, RecommendationsWrite,
            CompensationRead, CompensationWrite,
            AiWorkspaceUse, AiWorkspaceConfigure,
            UsersAndAccessManage
        };

        public static bool IsKnown(string? key)
            => !string.IsNullOrWhiteSpace(key) && All.Contains(key, StringComparer.Ordinal);

        public static string PersianTitle(string key) => key switch
        {
            DashboardExecutive => "داشبورد مدیریتی",
            DashboardSelf => "داشبورد فردی",
            EmployeesRead => "مشاهده کارکنان",
            EmployeesWrite => "ویرایش / مدیریت کارکنان",
            EmployeesSensitiveData => "داده حساس کارکنان",
            DepartmentsRead => "مشاهده دپارتمان و چارت",
            DepartmentsWrite => "ویرایش / مدیریت دپارتمان و جایگاه",
            DepartmentsApproveChart => "تصویب چارت مصوب",
            ProjectsRead => "مشاهده پروژه‌ها",
            ProjectsWrite => "ویرایش / مدیریت پروژه‌ها",
            AssessmentsRead => "مشاهده آزمون و ارزیابی",
            AssessmentsWrite => "ویرایش / مدیریت آزمون و شواهد",
            AssessmentsVerifyEvidence => "تأیید یا رد شواهد ارزیابی",
            EvaluationCyclesRead => "مشاهده چرخه‌های ارزیابی",
            EvaluationCyclesWrite => "ویرایش / مدیریت چرخه‌های ارزیابی",
            EvaluationCyclesFinalize => "نهایی‌سازی چرخه ارزیابی",
            EvaluationCyclesWaive => "چشم‌پوشی دروازه نهایی‌سازی چرخه",
            CompetenciesRead => "مشاهده شایستگی‌ها",
            CompetenciesWrite => "ویرایش / مدیریت شایستگی‌ها",
            JobProfilesRead => "مشاهده شناسنامه شغل",
            JobProfilesWrite => "ویرایش / مدیریت شناسنامه شغل",
            KpiRecord => "ثبت مشاهده شاخص",
            KpiVerify => "تأیید مشاهده شاخص",
            KpiReadSelf => "مشاهده ردپای شاخص خود",
            KpiReadUnit => "مشاهده ردپای شاخص واحد",
            CommitteeDecide => "گشودن و بستن پرونده کمیته تصمیم",
            CommitteeVote => "رأی کمیته تصمیم",
            CareerDevelopmentRead => "مشاهده توسعه شغلی",
            CareerDevelopmentWrite => "ویرایش / مدیریت توسعه شغلی",
            ReportsRead => "مشاهده گزارش‌ها",
            ReportsExport => "خروجی گزارش‌ها",
            RecommendationsRead => "مشاهده پیشنهادها",
            RecommendationsWrite => "ویرایش / مدیریت پیشنهادها",
            CompensationRead => "مشاهده حقوق و مزایا",
            CompensationWrite => "ویرایش / مدیریت حقوق و مزایا",
            AiWorkspaceUse => "استفاده از فضای هوش مصنوعی",
            AiWorkspaceConfigure => "پیکربندی هوش مصنوعی",
            UsersAndAccessManage => "مدیریت کاربران و دسترسی‌ها",
            _ => key
        };

        public static string ModuleTitle(string key)
        {
            var dot = key.IndexOf('.');
            var module = dot < 0 ? key : key[..dot];
            return module switch
            {
                "Dashboard" => "داشبورد",
                "Employees" => "کارکنان",
                "Departments" => "دپارتمان و چارت",
                "Projects" => "پروژه‌ها",
                "Assessments" => "آزمون و ارزیابی",
                "EvaluationCycles" => "چرخه‌های ارزیابی",
                "Competencies" => "شایستگی‌ها",
                "JobProfiles" => "شناسنامه شغل",
                "Kpi" => "شاخص عملکرد",
                "Committee" => "کمیته تصمیم",
                "CareerDevelopment" => "توسعه شغلی",
                "Reports" => "گزارش‌ها",
                "Recommendations" => "پیشنهادها",
                "Compensation" => "حقوق و مزایا",
                "AiWorkspace" => "هوش مصنوعی",
                "UsersAndAccess" => "کاربران و دسترسی‌ها",
                _ => module
            };
        }
    }
}
