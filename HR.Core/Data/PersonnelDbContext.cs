using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HR.Data
{
    public class PersonnelDbContext : DbContext
    {
        public PersonnelDbContext()
        {
        }

        public PersonnelDbContext(DbContextOptions<PersonnelDbContext> options) : base(options)
        {
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            if (!optionsBuilder.IsConfigured)
            {
                optionsBuilder.UseSqlServer(PersonnelConnection.Resolve(), sqlOptions =>
                {
                    sqlOptions.UseHierarchyId(); // پشتیبانی hierarchyid
                });
            }
        }

        public override void Dispose()
        {
            DbContextLifetime.NotifyDisposed(this);
            base.Dispose();
        }

        public override async ValueTask DisposeAsync()
        {
            DbContextLifetime.NotifyDisposed(this);
            await base.DisposeAsync();
        }

        // ==================== DbSets ====================

        // Core
        public DbSet<Employee> Employees => Set<Employee>();
        public DbSet<EmployeeSupplement> EmployeeSupplements => Set<EmployeeSupplement>();
        public DbSet<Department> Departments => Set<Department>();
        public DbSet<DepartmentOffice> DepartmentOffices => Set<DepartmentOffice>();
        public DbSet<OrgPosition> OrgPositions => Set<OrgPosition>();
        public DbSet<OrgChartVersion> OrgChartVersions => Set<OrgChartVersion>();
        public DbSet<OrgChartVersionSeat> OrgChartVersionSeats => Set<OrgChartVersionSeat>();
        public DbSet<Geo> Geos => Set<Geo>();

        // Child tables
        public DbSet<Education> Educations => Set<Education>();
        public DbSet<Course> Courses => Set<Course>();
        public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
        public DbSet<PhoneNumber> PhoneNumbers => Set<PhoneNumber>();
        public DbSet<RelatedPerson> RelatedPersons => Set<RelatedPerson>();
        public DbSet<EmployeeLanguage> EmployeeLanguages => Set<EmployeeLanguage>();
        public DbSet<EmployeeSoftware> EmployeeSoftwares => Set<EmployeeSoftware>();
        public DbSet<EmploymentHistory> EmploymentHistories => Set<EmploymentHistory>();
        public DbSet<Citizenship> Citizenships => Set<Citizenship>();
        public DbSet<ForeignTravel> ForeignTravels => Set<ForeignTravel>();
        public DbSet<ForeignRelative> ForeignRelatives => Set<ForeignRelative>();
        public DbSet<ForeignCooperation> ForeignCooperations => Set<ForeignCooperation>();
        public DbSet<OrganizationCooperation> OrganizationCooperations => Set<OrganizationCooperation>();
        public DbSet<OtherActivity> OtherActivities => Set<OtherActivity>();
        public DbSet<SacrificeRecord> SacrificeRecords => Set<SacrificeRecord>();
        public DbSet<HiringRecord> HiringRecords => Set<HiringRecord>();
        public DbSet<PersonFile> PersonFiles => Set<PersonFile>();
        public DbSet<Address> Addresses => Set<Address>();
        public DbSet<BackgroundRecord> BackgroundRecords => Set<BackgroundRecord>();
        public DbSet<Ability> AbilitiesLookup => Set<Ability>();
        public DbSet<InterestLevel> InterestLevels => Set<InterestLevel>();
        public DbSet<EmployeeAbility> EmployeeAbilities => Set<EmployeeAbility>();
        public DbSet<EmployeeWorkInterest> EmployeeWorkInterests => Set<EmployeeWorkInterest>();
        public DbSet<EmployeeSelfAssessment> EmployeeSelfAssessments => Set<EmployeeSelfAssessment>();

        // Lookups
        public DbSet<Gender> Genders => Set<Gender>();
        public DbSet<MaritalStatus> MaritalStatuses => Set<MaritalStatus>();
        public DbSet<MilitaryStatus> MilitaryStatuses => Set<MilitaryStatus>();
        public DbSet<Religion> Religions => Set<Religion>();
        public DbSet<Denomination> Denominations => Set<Denomination>();
        public DbSet<EducationDegree> EducationDegrees => Set<EducationDegree>();
        public DbSet<EducationStatus> EducationStatuses => Set<EducationStatus>();
        public DbSet<AccountTypeBank> AccountTypeBanks => Set<AccountTypeBank>();
        public DbSet<Bank> Banks => Set<Bank>();
        public DbSet<InsuranceType> InsuranceTypes => Set<InsuranceType>();
        public DbSet<CooperationType> CooperationTypes => Set<CooperationType>();
        public DbSet<SkillLevel> SkillLevels => Set<SkillLevel>();
        public DbSet<Language> Languages => Set<Language>();
        public DbSet<Software> Softwares => Set<Software>();
        public DbSet<PhoneType> PhoneTypes => Set<PhoneType>();
        public DbSet<PhoneStatus> PhoneStatuses => Set<PhoneStatus>();
        public DbSet<FileType> FileTypes => Set<FileType>();
        public DbSet<EmploymentEndReason> EmploymentEndReasons => Set<EmploymentEndReason>();
        public DbSet<ExemptionType> ExemptionTypes => Set<ExemptionType>();
        public DbSet<ExemptionReason> ExemptionReasons => Set<ExemptionReason>();
        public DbSet<CitizenshipReason> CitizenshipReasons => Set<CitizenshipReason>();
        public DbSet<TransportType> TransportTypes => Set<TransportType>();
        public DbSet<TravelReason> TravelReasons => Set<TravelReason>();
        public DbSet<AbroadReason> AbroadReasons => Set<AbroadReason>();
        public DbSet<CenterType> CenterTypes => Set<CenterType>();
        public DbSet<SectorType> SectorTypes => Set<SectorType>();
        public DbSet<HiringResult> HiringResults => Set<HiringResult>();
        public DbSet<RecordType> RecordTypes => Set<RecordType>();
        public DbSet<SacrificeType> SacrificeTypes => Set<SacrificeType>();
        public DbSet<SacrificeRelationship> SacrificeRelationships => Set<SacrificeRelationship>();
        public DbSet<AmountUnit> AmountUnits => Set<AmountUnit>();
        public DbSet<GeoType> GeoTypes => Set<GeoType>();
        public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
        public DbSet<Document> Documents => Set<Document>();
        public DbSet<DocumentStorageControl> DocumentStorageControls => Set<DocumentStorageControl>();
        public DbSet<DocumentOperationGroup> DocumentOperationGroups => Set<DocumentOperationGroup>();
        public DbSet<DocumentOperationItem> DocumentOperationItems => Set<DocumentOperationItem>();
        public DbSet<DocumentOperationAlert> DocumentOperationAlerts => Set<DocumentOperationAlert>();
        public DbSet<DocumentOperationAudit> DocumentOperationAudits => Set<DocumentOperationAudit>();
        public DbSet<Assessment> Assessments => Set<Assessment>();
        public DbSet<AssessmentDimension> AssessmentDimensions => Set<AssessmentDimension>();
        public DbSet<AssessmentLevel> AssessmentLevels => Set<AssessmentLevel>();
        public DbSet<AssessmentQuestion> AssessmentQuestions => Set<AssessmentQuestion>();
        public DbSet<AssessmentOption> AssessmentOptions => Set<AssessmentOption>();
        public DbSet<AssessmentAttempt> AssessmentAttempts => Set<AssessmentAttempt>();
        public DbSet<AssessmentAnswer> AssessmentAnswers => Set<AssessmentAnswer>();
        public DbSet<LeaveRecord> LeaveRecords => Set<LeaveRecord>();
        public DbSet<AppUser> AppUsers => Set<AppUser>();
        public DbSet<Role> Roles => Set<Role>();
        public DbSet<UserRole> UserRoles => Set<UserRole>();
        public DbSet<InterviewRecord> InterviewRecords => Set<InterviewRecord>();
        public DbSet<AssessmentAssignment> AssessmentAssignments => Set<AssessmentAssignment>();
        public DbSet<Competency> Competencies => Set<Competency>();
        public DbSet<Project> Projects => Set<Project>();
        public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
        public DbSet<ProjectRoleRequirement> ProjectRoleRequirements => Set<ProjectRoleRequirement>();
        public DbSet<EvaluationCycle> EvaluationCycles => Set<EvaluationCycle>();
        public DbSet<AttemptDimensionScore> AttemptDimensionScores => Set<AttemptDimensionScore>();
        public DbSet<EmployeeCriticalityAssessment> EmployeeCriticalityAssessments => Set<EmployeeCriticalityAssessment>();
        public DbSet<AssessmentEvidence> AssessmentEvidences => Set<AssessmentEvidence>();
        public DbSet<PerformanceBarrierFactor> PerformanceBarrierFactors => Set<PerformanceBarrierFactor>();
        public DbSet<JobProfile> JobProfiles => Set<JobProfile>();
        public DbSet<JobProfileKpi> JobProfileKpis => Set<JobProfileKpi>();
        public DbSet<JobProfileCompetency> JobProfileCompetencies => Set<JobProfileCompetency>();
        public DbSet<EmployeeJobAssignment> EmployeeJobAssignments => Set<EmployeeJobAssignment>();

        public DbSet<AssessmentAppeal> AssessmentAppeals => Set<AssessmentAppeal>();
        public DbSet<ScoreAdjustmentAudit> ScoreAdjustmentAudits => Set<ScoreAdjustmentAudit>();
        public DbSet<IndividualDevelopmentPlan> IndividualDevelopmentPlans => Set<IndividualDevelopmentPlan>();
        public DbSet<IdpActionItem> IdpActionItems => Set<IdpActionItem>();

        public DbSet<CompensationPolicyRule> CompensationPolicyRules => Set<CompensationPolicyRule>();
        public DbSet<EmployeeCompensationSnapshot> EmployeeCompensationSnapshots => Set<EmployeeCompensationSnapshot>();
        public DbSet<CompensationAdjustmentLog> CompensationAdjustmentLogs => Set<CompensationAdjustmentLog>();
        public DbSet<RolePermissionRule> RolePermissionRules => Set<RolePermissionRule>();
        public DbSet<UserPermissionOverride> UserPermissionOverrides => Set<UserPermissionOverride>();
        public DbSet<PermissionAuditLog> PermissionAuditLogs => Set<PermissionAuditLog>();

        public DbSet<AggregationPolicy> AggregationPolicies => Set<AggregationPolicy>();
        public DbSet<AggregationPolicyVersion> AggregationPolicyVersions => Set<AggregationPolicyVersion>();
        public DbSet<AggregationPolicySourceWeight> AggregationPolicySourceWeights => Set<AggregationPolicySourceWeight>();
        public DbSet<EvaluationSourceResult> EvaluationSourceResults => Set<EvaluationSourceResult>();
        public DbSet<EvaluationAggregate> EvaluationAggregates => Set<EvaluationAggregate>();
        public DbSet<EvaluationAggregateComponent> EvaluationAggregateComponents => Set<EvaluationAggregateComponent>();
        public DbSet<JobProfileVersion> JobProfileVersions => Set<JobProfileVersion>();
        public DbSet<JobProfileVersionKpi> JobProfileVersionKpis => Set<JobProfileVersionKpi>();
        public DbSet<JobProfileVersionCompetency> JobProfileVersionCompetencies => Set<JobProfileVersionCompetency>();
        public DbSet<EvaluationCycleSnapshot> EvaluationCycleSnapshots => Set<EvaluationCycleSnapshot>();
        public DbSet<EvaluationCycleEmployeeSnapshot> EvaluationCycleEmployeeSnapshots => Set<EvaluationCycleEmployeeSnapshot>();
        public DbSet<EvidenceRequirement> EvidenceRequirements => Set<EvidenceRequirement>();
        public DbSet<EvidenceRequirementWaiver> EvidenceRequirementWaivers => Set<EvidenceRequirementWaiver>();
        public DbSet<CycleGateWaiverEvent> CycleGateWaiverEvents => Set<CycleGateWaiverEvent>();
        public DbSet<AssessmentEvidenceCriterionLink> AssessmentEvidenceCriterionLinks => Set<AssessmentEvidenceCriterionLink>();
        public DbSet<AssessmentEvidenceVerificationEvent> AssessmentEvidenceVerificationEvents => Set<AssessmentEvidenceVerificationEvent>();
        public DbSet<KpiObservation> KpiObservations => Set<KpiObservation>();
        public DbSet<KpiObservationCorrection> KpiObservationCorrections => Set<KpiObservationCorrection>();
        public DbSet<DecisionCommittee> DecisionCommittees => Set<DecisionCommittee>();
        public DbSet<DecisionCommitteeMember> DecisionCommitteeMembers => Set<DecisionCommitteeMember>();
        public DbSet<DecisionCase> DecisionCases => Set<DecisionCase>();
        public DbSet<DecisionCaseConflict> DecisionCaseConflicts => Set<DecisionCaseConflict>();
        public DbSet<DecisionCaseVote> DecisionCaseVotes => Set<DecisionCaseVote>();
        public DbSet<DecisionCaseMinutes> DecisionCaseMinutes => Set<DecisionCaseMinutes>();
        public DbSet<EvaluationCycleEvent> EvaluationCycleEvents => Set<EvaluationCycleEvent>();
        public DbSet<ShadowPayScenario> ShadowPayScenarios => Set<ShadowPayScenario>();
        public DbSet<ShadowPayScenarioEmployee> ShadowPayScenarioEmployees => Set<ShadowPayScenarioEmployee>();
        public DbSet<AssessmentQualityFlag> AssessmentQualityFlags => Set<AssessmentQualityFlag>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {

            // ==================== Ability / WorkInterest / SelfAssessment ====================
            modelBuilder.Entity<Ability>(entity =>
            {
                entity.ToTable("Ability");
                entity.HasKey(e => e.AbilityId);
                entity.Property(e => e.Title).HasMaxLength(100).IsRequired();
                entity.HasIndex(e => e.Title).IsUnique();
            });

            modelBuilder.Entity<InterestLevel>(entity =>
            {
                entity.ToTable("InterestLevel");
                entity.HasKey(e => e.InterestLevelId);
                entity.Property(e => e.Title).HasMaxLength(50).IsRequired();
                entity.HasIndex(e => e.Title).IsUnique();
            });

            modelBuilder.Entity<EmployeeAbility>(entity =>
            {
                entity.ToTable("EmployeeAbility");
                entity.HasKey(e => e.EmployeeAbilityId);
                entity.Property(e => e.Description).HasMaxLength(500);

                entity.HasOne(e => e.Employee)
                      .WithMany(emp => emp.Abilities)
                      .HasForeignKey(e => e.EmployeeId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.Ability)
                      .WithMany()
                      .HasForeignKey(e => e.AbilityId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(e => e.SkillLevel)
                      .WithMany()
                      .HasForeignKey(e => e.SkillLevelId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<EmployeeWorkInterest>(entity =>
            {
                entity.ToTable("EmployeeWorkInterest");
                entity.HasKey(e => e.EmployeeWorkInterestId);
                entity.Property(e => e.Title).HasMaxLength(150).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(500);

                entity.HasOne(e => e.Employee)
                      .WithMany(emp => emp.WorkInterests)
                      .HasForeignKey(e => e.EmployeeId)
                      .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(e => e.InterestLevel)
                      .WithMany()
                      .HasForeignKey(e => e.InterestLevelId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<EmployeeSelfAssessment>(entity =>
            {
                entity.ToTable("EmployeeSelfAssessment");
                entity.HasKey(e => e.EmployeeSelfAssessmentId);
                entity.Property(e => e.Description).HasMaxLength(500);
                entity.HasIndex(e => e.EmployeeId).IsUnique();
            });

            modelBuilder.Entity<RelatedPerson>(entity =>
            {
                entity.Property(e => e.PersonRole).HasDefaultValue((byte)0);
            });

            base.OnModelCreating(modelBuilder);

            // ==================== Employee ====================
            modelBuilder.Entity<Employee>(entity =>
            {
                entity.ToTable("Employee");
                entity.HasKey(e => e.EmployeeId);

                entity.Property(e => e.FirstName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.LastName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.FatherName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.NationalCode).HasMaxLength(10).IsRequired();
                entity.Property(e => e.BirthCertificateNumber).HasMaxLength(10).IsRequired();
                entity.Property(e => e.Email).HasMaxLength(254).IsRequired();
                entity.Property(e => e.InsuranceNumber).HasMaxLength(10).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250);
                entity.Property(e => e.IsDeleted).HasDefaultValue(false);

                entity.HasOne(e => e.Gender).WithMany().HasForeignKey(e => e.GenderId);
                entity.HasOne(e => e.MaritalStatus).WithMany().HasForeignKey(e => e.MaritalStatusId);
                entity.HasOne(e => e.MilitaryStatus).WithMany().HasForeignKey(e => e.MilitaryStatusId);
                entity.HasOne(e => e.Religion).WithMany().HasForeignKey(e => e.ReligionId);
                entity.HasOne(e => e.Denomination).WithMany().HasForeignKey(e => e.DenominationId).OnDelete(DeleteBehavior.NoAction);
                entity.HasIndex(e => e.NationalCode).IsUnique();

                entity.HasOne(e => e.Supplement)
                      .WithOne(s => s.Employee)
                      .HasForeignKey<EmployeeSupplement>(s => s.EmployeeId);

                entity.HasOne(e => e.ExemptionType)
                      .WithMany()
                      .HasForeignKey(e => e.ExemptionTypeId)
                      .OnDelete(DeleteBehavior.NoAction);

                entity.HasOne(e => e.ExemptionReason)
                      .WithMany()
                      .HasForeignKey(e => e.ExemptionReasonId)
                      .OnDelete(DeleteBehavior.NoAction);

                entity.HasOne(e => e.SelfAssessment)
                      .WithOne(s => s.Employee)
                      .HasForeignKey<EmployeeSelfAssessment>(s => s.EmployeeId)
                      .OnDelete(DeleteBehavior.Cascade);

            });

            // ==================== EmployeeSupplement ====================
            modelBuilder.Entity<EmployeeSupplement>(entity =>
            {
                entity.ToTable("EmployeeSupplement");
                entity.HasKey(e => e.EmployeeSupplementId);

                entity.Property(e => e.PositionTitle).HasMaxLength(100).IsRequired();
                entity.Property(e => e.PersonnelCode).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Salary).HasColumnType("decimal(18,0)");

                entity.HasIndex(e => e.EmployeeId).IsUnique();
                entity.HasIndex(e => e.PersonnelCode).IsUnique();

                entity.HasOne(e => e.Department).WithMany(d => d.Employees).HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.DirectManager).WithMany().HasForeignKey(e => e.DirectManagerEmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.MatrixManager).WithMany().HasForeignKey(e => e.MatrixManagerEmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasIndex(e => e.MatrixManagerEmployeeId).HasDatabaseName("IX_EmployeeSupplement_MatrixManagerEmployeeId");
                entity.HasOne(e => e.InsuranceType).WithMany().HasForeignKey(e => e.InsuranceTypeId);
                entity.HasOne(e => e.CooperationType).WithMany().HasForeignKey(e => e.CooperationTypeId);
            });

            // ==================== Department ====================
            modelBuilder.Entity<Department>(entity =>
            {
                entity.ToTable("Department");
                entity.HasKey(e => e.DepartmentId);

                entity.Property(e => e.Title).HasMaxLength(100).IsRequired();
                entity.Property(e => e.SecurityLevel).HasMaxLength(50);
                entity.Property(e => e.LogoPath).HasMaxLength(500);
                entity.Property(e => e.CostCenterCode).HasMaxLength(50);
                entity.Property(e => e.Description).HasMaxLength(500);
                entity.Property(e => e.AnnualBudget).HasColumnType("decimal(18,0)");
                entity.Property(e => e.PettyCashLimit).HasColumnType("decimal(18,0)");
                entity.Property(e => e.IsActive).HasDefaultValue(true);

                entity.HasIndex(e => new { e.Title, e.ParentDepartmentId }).IsUnique();

                entity.HasOne(e => e.Parent)
                      .WithMany(d => d.Children)
                      .HasForeignKey(e => e.ParentDepartmentId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(e => e.Manager)
                      .WithMany()
                      .HasForeignKey(e => e.ManagerEmployeeId)
                      .OnDelete(DeleteBehavior.NoAction);

                entity.HasOne(e => e.Deputy)
                      .WithMany()
                      .HasForeignKey(e => e.DeputyEmployeeId)
                      .OnDelete(DeleteBehavior.NoAction);

                entity.HasOne(e => e.CashCustodian)
                      .WithMany()
                      .HasForeignKey(e => e.CashCustodianEmployeeId)
                      .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<DepartmentOffice>(entity =>
            {
                entity.ToTable("DepartmentOffice");
                entity.HasKey(e => e.OfficeId);
                entity.Property(e => e.Name).HasMaxLength(100).IsRequired();
                entity.Property(e => e.City).HasMaxLength(100);
                entity.Property(e => e.Address).HasMaxLength(500);

                entity.HasOne(e => e.Department)
                      .WithMany(d => d.Offices)
                      .HasForeignKey(e => e.DepartmentId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            ConfigureOrgPositions(modelBuilder);
            ConfigureApprovedOrgChart(modelBuilder);
            ConfigureCompensationPolicies(modelBuilder);

            // ==================== Geo ====================
            modelBuilder.Entity<Geo>(entity =>
            {
                entity.ToTable("Geo");
                entity.HasKey(e => e.GeoId);
                entity.Property(e => e.Node).IsRequired();
                entity.HasIndex(e => e.Node).IsUnique();
                entity.Property(e => e.Level)
                    .HasColumnType("smallint")
                    .HasComputedColumnSql("[Node].[GetLevel]()", stored: true);
            });

            // ==================== Education ====================
            modelBuilder.Entity<Education>(entity =>
            {
                entity.ToTable("Education");
                entity.HasKey(e => e.EducationId);
                entity.Property(e => e.FieldOfStudy).HasMaxLength(150).IsRequired();
                entity.Property(e => e.InstitutionName).HasMaxLength(150).IsRequired();
                entity.Property(e => e.GPA).HasColumnType("decimal(20,0)");
                entity.Property(e => e.ThesisTitle).HasMaxLength(500);
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.Educations).HasForeignKey(e => e.EmployeeId);
                entity.HasOne(e => e.Status).WithMany().HasForeignKey(e => e.StatusId);
                entity.HasOne(e => e.Degree).WithMany().HasForeignKey(e => e.DegreeId);
            });

            // ==================== Course ====================
            modelBuilder.Entity<Course>(entity =>
            {
                entity.ToTable("Course");
                entity.HasKey(e => e.CourseId);
                entity.Property(e => e.Title).HasMaxLength(150).IsRequired();
                entity.Property(e => e.InstitutionName).HasMaxLength(150).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.Courses).HasForeignKey(e => e.EmployeeId);
            });

            // ==================== BankAccount ====================
            modelBuilder.Entity<BankAccount>(entity =>
            {
                entity.ToTable("BankAccount");
                entity.HasKey(e => e.BankAccountId);
                entity.Property(e => e.AccountNumber).HasMaxLength(10).IsRequired();
                entity.Property(e => e.Sheba).HasMaxLength(26).IsRequired().IsFixedLength();
                entity.Property(e => e.CardNumber).HasMaxLength(16).IsRequired().IsFixedLength();
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasIndex(e => new { e.AccountNumber, e.BankId }).IsUnique();
                entity.HasIndex(e => e.Sheba).IsUnique();

                entity.HasOne(e => e.Employee).WithMany(emp => emp.BankAccounts).HasForeignKey(e => e.EmployeeId);
                entity.HasOne(e => e.Bank).WithMany().HasForeignKey(e => e.BankId);
                entity.HasOne(e => e.AccountType).WithMany().HasForeignKey(e => e.AccountTypeId);
            });

            // ==================== PhoneNumber ====================
            modelBuilder.Entity<PhoneNumber>(entity =>
            {
                entity.ToTable("PhoneNumber");
                entity.HasKey(e => e.PhoneNumberId);
                entity.Property(e => e.Number).HasMaxLength(11).IsRequired();
                entity.Property(e => e.OwnerFirstName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.OwnerLastName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.PhoneNumbers).HasForeignKey(e => e.EmployeeId);
                entity.HasOne(e => e.Status).WithMany().HasForeignKey(e => e.PhoneNumberStatus);
                entity.HasOne(e => e.Type).WithMany().HasForeignKey(e => e.PhoneNumberType);
            });

            // ==================== RelatedPerson ====================
            modelBuilder.Entity<RelatedPerson>(entity =>
            {
                entity.ToTable("RelatedPerson");
                entity.HasKey(e => e.RelatedPersonId);
                entity.Property(e => e.FirstName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.LastName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.FatherName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.NationalCode).HasMaxLength(10).IsRequired();
                entity.Property(e => e.BirthCertificateNumber).HasMaxLength(10).IsRequired();
                entity.Property(e => e.JobTitle).HasMaxLength(50).IsRequired();
                entity.Property(e => e.Relationship).HasMaxLength(50).IsRequired();

                entity.HasOne(e => e.Employee).WithMany(emp => emp.RelatedPersons).HasForeignKey(e => e.EmployeeId);
            });

            // ==================== EmployeeLanguage ====================
            modelBuilder.Entity<EmployeeLanguage>(entity =>
            {
                entity.ToTable("EmployeeLanguage");
                entity.HasKey(e => e.EmployeeLanguageId);
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasIndex(e => new { e.EmployeeId, e.LanguageId }).IsUnique();

                entity.HasOne(e => e.Employee).WithMany(emp => emp.Languages).HasForeignKey(e => e.EmployeeId);
                entity.HasOne(e => e.Language).WithMany().HasForeignKey(e => e.LanguageId);
                entity.HasOne(e => e.ReadingLevel).WithMany().HasForeignKey(e => e.ReadingLevelId);
                entity.HasOne(e => e.WritingLevel).WithMany().HasForeignKey(e => e.WritingLevelId);
                entity.HasOne(e => e.ComprehensionLevel).WithMany().HasForeignKey(e => e.ComprehensionLevelId);
                entity.HasOne(e => e.SpeakingLevel).WithMany().HasForeignKey(e => e.SpeakingLevelId);
            });

            // ==================== EmployeeSoftware ====================
            modelBuilder.Entity<EmployeeSoftware>(entity =>
            {
                entity.ToTable("EmployeeSoftware");
                entity.HasKey(e => e.EmployeeSoftwareId);
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasIndex(e => new { e.EmployeeId, e.SoftwareId }).IsUnique();

                entity.HasOne(e => e.Employee).WithMany(emp => emp.Softwares).HasForeignKey(e => e.EmployeeId);
                entity.HasOne(e => e.Software).WithMany().HasForeignKey(e => e.SoftwareId);
                entity.HasOne(e => e.SkillLevel).WithMany().HasForeignKey(e => e.SkillLevelId);
            });

            // ==================== EmploymentHistory ====================
            modelBuilder.Entity<EmploymentHistory>(entity =>
            {
                entity.ToTable("EmploymentHistory");
                entity.HasKey(e => e.EmploymentHistoryId);
                entity.Property(e => e.WorkplaceName).HasMaxLength(200).IsRequired();
                entity.Property(e => e.JobTitle).HasMaxLength(150).IsRequired();
                entity.Property(e => e.PhoneNumber).HasMaxLength(11).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250).IsRequired();

                entity.HasOne(e => e.Employee).WithMany(emp => emp.EmploymentHistories).HasForeignKey(e => e.EmployeeId);
                entity.HasOne(e => e.EndReason).WithMany().HasForeignKey(e => e.EndReasonId);
            });

            // ==================== Lookups - simple tables ====================
            modelBuilder.Entity<Gender>().ToTable("Gender").HasKey(e => e.GenderId);
            modelBuilder.Entity<MaritalStatus>().ToTable("MaritalStatus").HasKey(e => e.MaritalStatusId);
            modelBuilder.Entity<MilitaryStatus>().ToTable("MilitaryStatus").HasKey(e => e.MilitaryStatusId);
            modelBuilder.Entity<Religion>().ToTable("Religion").HasKey(e => e.ReligionId);
            modelBuilder.Entity<Denomination>().ToTable("Denomination").HasKey(e => e.DenominationId);
            modelBuilder.Entity<EducationDegree>().ToTable("EducationDegree").HasKey(e => e.DegreeId);
            modelBuilder.Entity<EducationStatus>().ToTable("EducationStatus").HasKey(e => e.StatusId);
            modelBuilder.Entity<AccountTypeBank>().ToTable("AccountTypeBank").HasKey(e => e.AccountTypeId);
            modelBuilder.Entity<Bank>().ToTable("Bank").HasKey(e => e.BankId);
            modelBuilder.Entity<InsuranceType>().ToTable("InsuranceType").HasKey(e => e.InsuranceTypeId);
            modelBuilder.Entity<CooperationType>().ToTable("CooperationType").HasKey(e => e.CooperationTypeId);
            modelBuilder.Entity<SkillLevel>().ToTable("SkillLevel").HasKey(e => e.SkillLevelId);
            modelBuilder.Entity<Language>().ToTable("Language").HasKey(e => e.LanguageId);
            modelBuilder.Entity<Software>().ToTable("Software").HasKey(e => e.SoftwareId);
            modelBuilder.Entity<PhoneType>().ToTable("PhoneType").HasKey(e => e.PhoneTypeId);
            modelBuilder.Entity<PhoneStatus>().ToTable("PhoneStatus").HasKey(e => e.PhoneStatusId);
            modelBuilder.Entity<FileType>().ToTable("FileType").HasKey(e => e.FileTypeId);
            modelBuilder.Entity<EmploymentEndReason>().ToTable("EmploymentEndReason").HasKey(e => e.EndReasonId);
            modelBuilder.Entity<ExemptionType>().ToTable("ExemptionType").HasKey(e => e.ExemptionTypeId);
            modelBuilder.Entity<ExemptionReason>().ToTable("ExemptionReason").HasKey(e => e.ExemptionReasonId);
            modelBuilder.Entity<CitizenshipReason>().ToTable("CitizenshipReason").HasKey(e => e.CitizenshipReasonId);
            modelBuilder.Entity<TransportType>().ToTable("TransportType").HasKey(e => e.TransportTypeId);
            modelBuilder.Entity<TravelReason>().ToTable("TravelReason").HasKey(e => e.TravelReasonId);
            modelBuilder.Entity<AbroadReason>().ToTable("AbroadReason").HasKey(e => e.AbroadReasonId);
            modelBuilder.Entity<CenterType>().ToTable("CenterType").HasKey(e => e.CenterTypeId);
            modelBuilder.Entity<SectorType>().ToTable("SectorType").HasKey(e => e.SectorTypeId);
            modelBuilder.Entity<HiringResult>().ToTable("HiringResult").HasKey(e => e.HiringResultId);
            modelBuilder.Entity<RecordType>().ToTable("RecordType").HasKey(e => e.RecordTypeId);
            modelBuilder.Entity<SacrificeType>().ToTable("SacrificeType").HasKey(e => e.SacrificeTypeId);
            modelBuilder.Entity<SacrificeRelationship>().ToTable("SacrificeRelationship").HasKey(e => e.SacrificeRelationshipId);
            modelBuilder.Entity<AmountUnit>().ToTable("AmountUnit").HasKey(e => e.AmountUnitId);
            modelBuilder.Entity<GeoType>().ToTable("GeoType").HasKey(e => e.GeoTypeId);

            // جداولی که نام مفرد SQL دارند؛ بدون ToTable، EF نام جمع DbSet را می‌خواهد.
            modelBuilder.Entity<Citizenship>(entity =>
            {
                entity.ToTable("Citizenship");
                entity.HasKey(e => e.CitizenshipId);
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.Citizenships).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.RelatedPerson).WithMany().HasForeignKey(e => e.RelatedPersonId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Reason).WithMany().HasForeignKey(e => e.CitizenshipReasonId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<ForeignTravel>(entity =>
            {
                entity.ToTable("ForeignTravel");
                entity.HasKey(e => e.ForeignTravelId);
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.ForeignTravels).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.TravelReason).WithMany().HasForeignKey(e => e.TravelReasonId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.TransportType).WithMany().HasForeignKey(e => e.TransportTypeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<ForeignRelative>(entity =>
            {
                entity.ToTable("ForeignRelative");
                entity.HasKey(e => e.ForeignRelativeId);
                entity.Property(e => e.FirstName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.LastName).HasMaxLength(50).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.ForeignRelatives).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.AbroadReason).WithMany().HasForeignKey(e => e.AbroadReasonId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<ForeignCooperation>(entity =>
            {
                entity.ToTable("ForeignCooperation");
                entity.HasKey(e => e.ForeignCooperationId);
                entity.Property(e => e.CenterName).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.ForeignCooperations).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.RelatedPerson).WithMany(p => p.ForeignCooperations).HasForeignKey(e => e.RelatedPersonId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.CenterType).WithMany().HasForeignKey(e => e.CenterTypeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<OrganizationCooperation>(entity =>
            {
                entity.ToTable("OrganizationCooperation");
                entity.HasKey(e => e.OrganizationCooperationId);
                entity.Property(e => e.OrganizationName).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.OrganizationCooperations).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.SectorType).WithMany().HasForeignKey(e => e.SectorTypeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<OtherActivity>(entity =>
            {
                entity.ToTable("OtherActivity");
                entity.HasKey(e => e.OtherActivityId);
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.ExecutionPlace).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.OtherActivities).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<SacrificeRecord>(entity =>
            {
                entity.ToTable("SacrificeRecord");
                entity.HasKey(e => e.SacrificeRecordId);
                entity.Property(e => e.Amount).HasColumnType("decimal(6,2)");
                entity.Property(e => e.Description).HasMaxLength(250);
                entity.Property(e => e.RelatedPersonId).HasColumnName("RelatedPersonID");

                entity.HasOne(e => e.Employee).WithMany(emp => emp.SacrificeRecords).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Relationship).WithMany().HasForeignKey(e => e.SacrificeRelationshipId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Type).WithMany().HasForeignKey(e => e.SacrificeTypeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.AmountUnit).WithMany().HasForeignKey(e => e.AmountUnitId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<HiringRecord>(entity =>
            {
                entity.ToTable("HiringRecord");
                entity.HasKey(e => e.HiringRecordId);
                entity.Property(e => e.OrganizationName).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(500);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.HiringRecords).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.SectorType).WithMany().HasForeignKey(e => e.SectorTypeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Result).WithMany().HasForeignKey(e => e.HiringResultId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<BackgroundRecord>(entity =>
            {
                entity.ToTable("BackgroundRecord");
                entity.HasKey(e => e.BackgroundRecordId);
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(250);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.BackgroundRecords).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.RelatedPerson).WithMany().HasForeignKey(e => e.RelatedPersonId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.RecordType).WithMany().HasForeignKey(e => e.RecordTypeId).OnDelete(DeleteBehavior.NoAction);
            });

            // Address mapping (column name difference)
            modelBuilder.Entity<Address>(entity =>
            {
                entity.ToTable("Address");
                entity.HasKey(e => e.AddressId);
                entity.Property(e => e.AddressText).HasColumnName("Address").HasMaxLength(500).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(50).IsRequired();
                entity.Property(e => e.PostalCode).HasMaxLength(10);

                entity.HasOne(e => e.Employee).WithMany(emp => emp.Addresses).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.RelatedPerson).WithMany().HasForeignKey(e => e.RelatedPersonId).OnDelete(DeleteBehavior.NoAction);
            });

            // PersonFile
            modelBuilder.Entity<PersonFile>(entity =>
            {
                entity.ToTable("PersonFile");
                entity.HasKey(e => e.PersonFileId);
                entity.Property(e => e.FileAddress).HasMaxLength(500).IsRequired();
            });

            modelBuilder.Entity<DocumentType>(entity =>
            {
                entity.ToTable("DocumentType");
                entity.HasKey(e => e.DocumentTypeId);
                entity.Property(e => e.Title).HasMaxLength(50).IsRequired();
                entity.HasIndex(e => e.Title).IsUnique();
            });

            modelBuilder.Entity<Document>(entity =>
            {
                entity.ToTable("Document");
                entity.HasKey(e => e.DocumentId);
                entity.Property(e => e.OriginalFileName).HasMaxLength(260).IsRequired();
                entity.Property(e => e.StoredRelativePath).HasMaxLength(500).IsRequired();
                entity.Property(e => e.ContentType).HasMaxLength(127).IsRequired();
                entity.Property(e => e.Sha256).HasMaxLength(64).IsFixedLength().IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.IsDeleted).HasDefaultValue(false);

                entity.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Department).WithMany().HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Type).WithMany().HasForeignKey(e => e.DocumentTypeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<Assessment>(entity =>
            {
                entity.ToTable("Assessment", table =>
                {
                    table.HasCheckConstraint(
                        "CK_Assessment_ValidityDays",
                        "[ValidityDays] IS NULL OR [ValidityDays] >= 0");
                    table.HasCheckConstraint(
                        "CK_Assessment_MaxAttempts",
                        "[MaxAttempts] IS NULL OR [MaxAttempts] >= 1");
                    table.HasCheckConstraint(
                        "CK_Assessment_RetakeCooldownDays",
                        "[RetakeCooldownDays] IS NULL OR [RetakeCooldownDays] >= 0");
                    table.HasCheckConstraint(
                        "CK_Assessment_EvaluationAxis",
                        "[EvaluationAxis] IN (N'General', N'Performance', N'Potential', N'Criticality')");
                });
                entity.HasKey(e => e.AssessmentId);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(1000);
                entity.Property(e => e.Category).HasMaxLength(50).IsRequired();
                entity.Property(e => e.ScoringMode).HasMaxLength(32).IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.LevelComparisonBasis)
                    .HasMaxLength(32)
                    .IsRequired()
                    .HasConversion<string>()
                    .HasDefaultValue(LevelComparisonBasis.RoundedScore);
                entity.Property(e => e.Version).HasDefaultValue(1);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasDefaultValue(AssessmentStatuses.Published);
                entity.Property(e => e.EvaluationAxis).HasMaxLength(20).IsRequired().HasDefaultValue(EvaluationAxes.General);
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.HasIndex(e => new { e.Code, e.Version }).IsUnique();
                entity.HasIndex(e => e.Code);
                entity.HasOne(e => e.ParentAssessment)
                    .WithMany()
                    .HasForeignKey(e => e.ParentAssessmentId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Competency>(entity =>
            {
                entity.ToTable("Competency");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Category).HasMaxLength(50).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(1000);
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.Property(e => e.IsActive).HasDefaultValue(true);
                entity.HasIndex(e => e.Code).IsUnique();
            });

            modelBuilder.Entity<AssessmentDimension>(entity =>
            {
                entity.ToTable("AssessmentDimension");
                entity.HasKey(e => e.DimensionId);
                entity.Property(e => e.Key).HasMaxLength(50).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(100).IsRequired();
                entity.HasOne(e => e.Assessment).WithMany(a => a.Dimensions).HasForeignKey(e => e.AssessmentId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Competency).WithMany(c => c.Dimensions).HasForeignKey(e => e.CompetencyId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<AssessmentLevel>(entity =>
            {
                entity.ToTable("AssessmentLevel");
                entity.HasKey(e => e.LevelId);
                entity.Property(e => e.Label).HasMaxLength(50).IsRequired();
                entity.Property(e => e.ColorHex).HasMaxLength(16).IsRequired();
                entity.Property(e => e.MinInclusive).HasDefaultValue(true);
                entity.Property(e => e.MaxInclusive).HasDefaultValue(true);
                entity.HasOne(e => e.Assessment).WithMany(a => a.Levels).HasForeignKey(e => e.AssessmentId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AssessmentQuestion>(entity =>
            {
                entity.ToTable("AssessmentQuestion");
                entity.HasKey(e => e.QuestionId);
                entity.Property(e => e.Code).HasMaxLength(32).IsRequired();
                entity.Property(e => e.QuestionType).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Text).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.HelpText).HasMaxLength(500);
                entity.Property(e => e.DimensionKey).HasMaxLength(50);
                entity.Property(e => e.MinLabel).HasMaxLength(50);
                entity.Property(e => e.MaxLabel).HasMaxLength(50);
                entity.HasOne(e => e.Assessment).WithMany(a => a.Questions).HasForeignKey(e => e.AssessmentId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AssessmentOption>(entity =>
            {
                entity.ToTable("AssessmentOption");
                entity.HasKey(e => e.OptionId);
                entity.Property(e => e.Code).HasMaxLength(16).IsRequired();
                entity.Property(e => e.Text).HasMaxLength(400).IsRequired();
                entity.HasOne(e => e.Question).WithMany(q => q.Options).HasForeignKey(e => e.QuestionId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AssessmentAttempt>(entity =>
            {
                entity.ToTable("AssessmentAttempt", table =>
                {
                    table.HasCheckConstraint(
                        "CK_AssessmentAttempt_EvaluationType",
                        "[EvaluationType] IN (N'Self', N'Manager', N'Peer', N'ThreeSixty', N'TechnicalExam')");
                    table.HasCheckConstraint(
                        "CK_AssessmentAttempt_AttemptNumber",
                        "[AttemptNumber] >= 1");
                });
                entity.HasKey(e => e.AttemptId);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired();
                entity.Property(e => e.LevelLabel).HasMaxLength(50);
                entity.Property(e => e.Summary).HasMaxLength(500);
                entity.Property(e => e.AssessmentTitleSnapshot).HasMaxLength(200);
                entity.Property(e => e.AssessmentCategorySnapshot).HasMaxLength(50);
                entity.Property(e => e.EvaluationType).HasMaxLength(20).IsRequired().HasDefaultValue(EvaluationTypes.Self);
                entity.Property(e => e.AttemptNumber).HasDefaultValue(1);
                entity.Property(e => e.ValidUntil).HasColumnType("datetime2");
                entity.Property(e => e.ResponseDisposition).HasMaxLength(20);
                entity.HasIndex(e => e.ProjectId).HasDatabaseName("IX_AssessmentAttempt_ProjectId");
                entity.HasIndex(e => e.EvaluationCycleId).HasDatabaseName("IX_AssessmentAttempt_EvaluationCycleId");
                entity.HasIndex(e => e.EvaluatorEmployeeId).HasDatabaseName("IX_AssessmentAttempt_EvaluatorEmployeeId");
                entity.HasIndex(e => e.RecordedByUserId).HasDatabaseName("IX_AssessmentAttempt_RecordedByUserId");
                entity.HasOne(e => e.Assessment).WithMany(a => a.Attempts).HasForeignKey(e => e.AssessmentId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Project).WithMany().HasForeignKey(e => e.ProjectId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.EvaluatorEmployee).WithMany().HasForeignKey(e => e.EvaluatorEmployeeId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.EvaluationCycle).WithMany(c => c.Attempts).HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne<AppUser>().WithMany().HasForeignKey(e => e.RecordedByUserId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<AssessmentAnswer>(entity =>
            {
                entity.ToTable("AssessmentAnswer");
                entity.HasKey(e => e.AnswerId);
                entity.Property(e => e.TextValue).HasMaxLength(2000);
                entity.HasOne(e => e.Attempt).WithMany(a => a.Answers).HasForeignKey(e => e.AttemptId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Question).WithMany().HasForeignKey(e => e.QuestionId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Option).WithMany().HasForeignKey(e => e.OptionId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<LeaveRecord>(entity =>
            {
                entity.ToTable("LeaveRecord");
                entity.HasKey(e => e.LeaveId);
                entity.Property(e => e.LeaveType).HasMaxLength(30).IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.HasOne(e => e.Employee).WithMany(employee => employee.Leaves).HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Role>(entity =>
            {
                entity.ToTable("Role");
                entity.HasKey(e => e.RoleId);
                entity.Property(e => e.RoleId).ValueGeneratedNever();
                entity.Property(e => e.Name).HasMaxLength(32).IsRequired();
                entity.HasIndex(e => e.Name).IsUnique();
            });

            modelBuilder.Entity<AppUser>(entity =>
            {
                entity.ToTable("AppUser");
                entity.HasKey(e => e.AppUserId);
                entity.Property(e => e.Username).HasMaxLength(64).IsRequired();
                entity.Property(e => e.DisplayName).HasMaxLength(100);
                entity.Property(e => e.PasswordEncoded).HasMaxLength(128);
                entity.Property(e => e.PasswordHash).HasMaxLength(64);
                entity.Property(e => e.PasswordSalt).HasMaxLength(32);
                entity.HasIndex(e => e.Username).IsUnique();
                entity.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<UserRole>(entity =>
            {
                entity.ToTable("UserRole");
                entity.HasKey(e => new { e.AppUserId, e.RoleId });
                entity.HasOne(e => e.User).WithMany(u => u.Roles).HasForeignKey(e => e.AppUserId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Role).WithMany(r => r.Users).HasForeignKey(e => e.RoleId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<RolePermissionRule>(entity =>
            {
                entity.ToTable("RolePermissionRule");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RoleName).HasMaxLength(32).IsRequired();
                entity.Property(e => e.PermissionKey).HasMaxLength(80).IsRequired();
                entity.Property(e => e.UpdatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.HasIndex(e => new { e.RoleName, e.PermissionKey }).IsUnique()
                    .HasDatabaseName("UX_RolePermissionRule_RoleKey");
            });

            modelBuilder.Entity<UserPermissionOverride>(entity =>
            {
                entity.ToTable("UserPermissionOverride", table =>
                {
                    table.HasCheckConstraint(
                        "CK_UserPermissionOverride_Effect",
                        "[Effect] IN (N'Inherit', N'Allow', N'Deny')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.PermissionKey).HasMaxLength(80).IsRequired();
                entity.Property(e => e.Effect).HasMaxLength(16).IsRequired();
                entity.Property(e => e.UpdatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.HasIndex(e => new { e.AppUserId, e.PermissionKey }).IsUnique()
                    .HasDatabaseName("UX_UserPermissionOverride_UserKey");
                entity.HasOne(e => e.User).WithMany().HasForeignKey(e => e.AppUserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<PermissionAuditLog>(entity =>
            {
                entity.ToTable("PermissionAuditLog", table =>
                {
                    table.HasCheckConstraint(
                        "CK_PermissionAuditLog_TargetKind",
                        "[TargetKind] IN (N'Role', N'User')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ActorName).HasMaxLength(100).IsRequired();
                entity.Property(e => e.TargetKind).HasMaxLength(16).IsRequired();
                entity.Property(e => e.TargetKey).HasMaxLength(80).IsRequired();
                entity.Property(e => e.PermissionKey).HasMaxLength(80).IsRequired();
                entity.Property(e => e.OldValue).HasMaxLength(32).IsRequired();
                entity.Property(e => e.NewValue).HasMaxLength(32).IsRequired();
                entity.Property(e => e.OccurredAt).HasColumnType("datetime2").IsRequired();
                entity.HasIndex(e => e.OccurredAt).HasDatabaseName("IX_PermissionAuditLog_OccurredAt");
            });

            modelBuilder.Entity<InterviewRecord>(entity =>
            {
                entity.ToTable("InterviewRecord");
                entity.HasKey(e => e.InterviewId);
                entity.Property(e => e.Interviewer).HasMaxLength(100).IsRequired();
                entity.Property(e => e.Notes).HasMaxLength(500);
                entity.Property(e => e.TranscriptPath).HasMaxLength(500);
                entity.Property(e => e.AudioPath).HasMaxLength(500);
                entity.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AssessmentAssignment>(entity =>
            {
                entity.ToTable("AssessmentAssignment", table =>
                {
                    table.HasCheckConstraint(
                        "CK_AssessmentAssignment_EvaluationType",
                        "[EvaluationType] IN (N'Self', N'Manager', N'Peer', N'ThreeSixty', N'TechnicalExam')");
                    table.HasCheckConstraint(
                        "CK_AssessmentAssignment_Status",
                        "[Status] IN (N'Assigned', N'InProgress', N'Submitted', N'Expired', N'Cancelled')");
                });
                entity.HasKey(e => e.AssignmentId);
                entity.Property(e => e.AssignedBy).HasMaxLength(100);
                entity.Property(e => e.EvaluationType).HasMaxLength(20).IsRequired().HasDefaultValue(EvaluationTypes.Self);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasDefaultValue(AssignmentStatuses.Assigned);
                entity.Property(e => e.ExpiresAt).HasColumnType("datetime2");
                entity.HasIndex(e => new
                {
                    e.EmployeeId,
                    e.AssessmentId,
                    e.EvaluationCycleId,
                    e.EvaluationType,
                    e.EvaluatorEmployeeId,
                    e.ProjectId
                })
                .IsUnique()
                .HasDatabaseName("UX_AssessmentAssignment_Context")
                .HasFilter(null);
                entity.HasIndex(e => e.ProjectId).HasDatabaseName("IX_AssessmentAssignment_ProjectId");
                entity.HasIndex(e => e.EvaluationCycleId).HasDatabaseName("IX_AssessmentAssignment_EvaluationCycleId");
                entity.HasIndex(e => e.EvaluatorEmployeeId).HasDatabaseName("IX_AssessmentAssignment_EvaluatorEmployeeId");
                entity.HasIndex(e => e.CompletedAttemptId).HasDatabaseName("IX_AssessmentAssignment_CompletedAttemptId");
                entity.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Assessment).WithMany().HasForeignKey(e => e.AssessmentId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Project).WithMany().HasForeignKey(e => e.ProjectId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.EvaluatorEmployee).WithMany().HasForeignKey(e => e.EvaluatorEmployeeId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.EvaluationCycle).WithMany(c => c.Assignments).HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.CompletedAttempt).WithMany().HasForeignKey(e => e.CompletedAttemptId).OnDelete(DeleteBehavior.Restrict);
            });

            ConfigureProjects(modelBuilder);
            ConfigureEvaluationExecution(modelBuilder);
            ConfigureTalentCriticality(modelBuilder);
            ConfigureEvidenceAndBarriers(modelBuilder);
            ConfigureJobProfiles(modelBuilder);
            ConfigureGovernanceAndIdp(modelBuilder);
            ConfigureRecoveryJournal(modelBuilder);
            ConfigureAssessmentSchema(modelBuilder);
        }

        private static void ConfigureProjects(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Project>(entity =>
            {
                entity.ToTable("Project", table =>
                {
                    table.HasCheckConstraint(
                        "CK_Project_Status",
                        "[Status] IN (N'Planned', N'Active', N'OnHold', N'Completed', N'Cancelled')");
                    table.HasCheckConstraint(
                        "CK_Project_ProgressPercent",
                        "[ProgressPercent] >= 0 AND [ProgressPercent] <= 100");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(1000);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasDefaultValue(ProjectStatuses.Planned);
                entity.Property(e => e.ProgressPercent).HasDefaultValue(0);
                entity.Property(e => e.StartDate).HasColumnType("datetime2");
                entity.Property(e => e.PlannedEndDate).HasColumnType("datetime2");
                entity.Property(e => e.ActualEndDate).HasColumnType("datetime2");
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.UpdatedAt).HasColumnType("datetime2");
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("UX_Project_Code");
                entity.HasIndex(e => e.DepartmentId).HasDatabaseName("IX_Project_DepartmentId");
                entity.HasIndex(e => e.ManagerEmployeeId).HasDatabaseName("IX_Project_ManagerEmployeeId");
                entity.HasIndex(e => e.Status).HasDatabaseName("IX_Project_Status");
                entity.HasOne(e => e.Department)
                    .WithMany()
                    .HasForeignKey(e => e.DepartmentId)
                    .OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(e => e.ManagerEmployee)
                    .WithMany()
                    .HasForeignKey(e => e.ManagerEmployeeId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<ProjectMember>(entity =>
            {
                entity.ToTable("ProjectMember", table =>
                {
                    table.HasCheckConstraint(
                        "CK_ProjectMember_AllocationPercent",
                        "[AllocationPercent] >= 1 AND [AllocationPercent] <= 100");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RoleTitle).HasMaxLength(100).IsRequired();
                entity.Property(e => e.JoinedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.LeftAt).HasColumnType("datetime2");
                entity.Property(e => e.IsActive).HasDefaultValue(true).IsRequired();
                entity.Property(e => e.Notes).HasMaxLength(500);
                entity.HasIndex(e => new { e.ProjectId, e.EmployeeId, e.RoleTitle })
                    .IsUnique()
                    .HasFilter("[IsActive] = 1")
                    .HasDatabaseName("UX_ProjectMember_Active");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_ProjectMember_EmployeeId");
                entity.HasOne(e => e.Project)
                    .WithMany(project => project.Members)
                    .HasForeignKey(e => e.ProjectId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ProjectRoleRequirement>(entity =>
            {
                entity.ToTable("ProjectRoleRequirement", table =>
                {
                    table.HasCheckConstraint(
                        "CK_ProjectRoleRequirement_MinimumScore",
                        "[MinimumScore] >= 0 AND [MinimumScore] <= 100");
                    table.HasCheckConstraint(
                        "CK_ProjectRoleRequirement_Weight",
                        "[Weight] > 0");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.RoleTitle).HasMaxLength(100).IsRequired();
                entity.Property(e => e.CompetencyCode).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Weight).HasColumnType("decimal(9,2)");
                entity.Property(e => e.IsMandatory).HasDefaultValue(false).IsRequired();
                entity.HasIndex(e => new { e.ProjectId, e.RoleTitle, e.CompetencyCode })
                    .IsUnique()
                    .HasDatabaseName("UX_ProjectRoleRequirement_RoleCompetency");
                entity.HasOne(e => e.Project)
                    .WithMany(project => project.RoleRequirements)
                    .HasForeignKey(e => e.ProjectId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
        }

        private static void ConfigureEvidenceAndBarriers(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AssessmentEvidence>(entity =>
            {
                entity.ToTable("AssessmentEvidence", table =>
                {
                    table.HasCheckConstraint(
                        "CK_AssessmentEvidence_EvidenceType",
                        "[EvidenceType] IN (N'WorkSample', N'ProjectDeliverable', N'MeetingMinutes', N'Document', N'Approval', N'BehavioralExample')");
                    table.HasCheckConstraint(
                        "CK_AssessmentEvidence_VerificationStatus",
                        "[VerificationStatus] IN (N'Pending', N'Verified', N'Rejected')");
                    table.HasCheckConstraint(
                        "CK_AssessmentEvidence_ContentVersion",
                        "[ContentVersion] IS NULL OR [ContentVersion] >= 1");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.EvidenceType).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(2000);
                entity.Property(e => e.ReferencePathOrUrl).HasMaxLength(500);
                entity.Property(e => e.RecordedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.RecordedBy).HasMaxLength(100);
                entity.Property(e => e.VerificationStatus).HasMaxLength(20).IsRequired()
                    .HasDefaultValue(EvidenceVerificationStatuses.Pending);
                entity.Property(e => e.VerifiedBy).HasMaxLength(100);
                entity.Property(e => e.VerifiedAt).HasColumnType("datetime2");
                entity.Property(e => e.ValidUntil).HasColumnType("datetime2");
                entity.Property(e => e.CriterionCode).HasMaxLength(64);
                entity.Property(e => e.ContentVersion).HasDefaultValue(1);
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_AssessmentEvidence_EmployeeId");
                entity.HasIndex(e => e.AttemptId).HasDatabaseName("IX_AssessmentEvidence_AttemptId");
                entity.HasIndex(e => e.ProjectId).HasDatabaseName("IX_AssessmentEvidence_ProjectId");
                entity.HasIndex(e => e.CompetencyId).HasDatabaseName("IX_AssessmentEvidence_CompetencyId");
                entity.HasIndex(e => e.VerificationStatus).HasDatabaseName("IX_AssessmentEvidence_VerificationStatus");
                entity.HasIndex(e => e.EvaluationCycleId).HasDatabaseName("IX_AssessmentEvidence_EvaluationCycleId");
                entity.HasIndex(e => e.JobProfileVersionId).HasDatabaseName("IX_AssessmentEvidence_JobProfileVersionId");
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationCycle>()
                    .WithMany()
                    .HasForeignKey(e => e.EvaluationCycleId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<JobProfileVersion>()
                    .WithMany()
                    .HasForeignKey(e => e.JobProfileVersionId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Attempt)
                    .WithMany()
                    .HasForeignKey(e => e.AttemptId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Project)
                    .WithMany()
                    .HasForeignKey(e => e.ProjectId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Competency)
                    .WithMany()
                    .HasForeignKey(e => e.CompetencyId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<PerformanceBarrierFactor>(entity =>
            {
                entity.ToTable("PerformanceBarrierFactor", table =>
                {
                    table.HasCheckConstraint(
                        "CK_PerformanceBarrierFactor_Category",
                        "[Category] IN (N'Individual', N'Managerial', N'Process', N'Resource', N'External')");
                    table.HasCheckConstraint(
                        "CK_PerformanceBarrierFactor_Severity",
                        "[Severity] >= 1 AND [Severity] <= 5");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Category).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(2000).IsRequired();
                entity.Property(e => e.ImpactNote).HasMaxLength(1000);
                entity.Property(e => e.RecordedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.RecordedBy).HasMaxLength(100);
                entity.Property(e => e.ResolvedAt).HasColumnType("datetime2");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_PerformanceBarrierFactor_EmployeeId");
                entity.HasIndex(e => e.EvaluationCycleId).HasDatabaseName("IX_PerformanceBarrierFactor_EvaluationCycleId");
                entity.HasIndex(e => e.AttemptId).HasDatabaseName("IX_PerformanceBarrierFactor_AttemptId");
                entity.HasIndex(e => e.Category).HasDatabaseName("IX_PerformanceBarrierFactor_Category");
                entity.HasIndex(e => e.ResolvedAt).HasDatabaseName("IX_PerformanceBarrierFactor_ResolvedAt");
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.EvaluationCycle)
                    .WithMany()
                    .HasForeignKey(e => e.EvaluationCycleId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Attempt)
                    .WithMany()
                    .HasForeignKey(e => e.AttemptId)
                    .OnDelete(DeleteBehavior.NoAction);
            });
        }

        private static void ConfigureEvaluationExecution(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<EvaluationCycle>(entity =>
            {
                entity.ToTable("EvaluationCycle", table =>
                {
                    table.HasCheckConstraint(
                        "CK_EvaluationCycle_Status",
                        "[Status] IN (N'Planned', N'Active', N'Closed')");
                    table.HasCheckConstraint(
                        "CK_EvaluationCycle_Dates",
                        "[StartDate] <= [EndDate]");
                    table.HasCheckConstraint(
                        "CK_EvaluationCycle_LifecycleStatus",
                        "[LifecycleStatus] IS NULL OR [LifecycleStatus] IN (N'Draft', N'Open', N'Submitted', N'UnderReview', N'Calibrating', N'Appealed', N'Finalized', N'Superseded', N'Cancelled')");
                    table.HasCheckConstraint(
                        "CK_EvaluationCycle_AppealDeadlineDays",
                        "[AppealDeadlineDays] IS NULL OR [AppealDeadlineDays] >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.StartDate).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.EndDate).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasDefaultValue(EvaluationCycleStatuses.Planned);
                entity.Property(e => e.IsActive).HasDefaultValue(true).IsRequired();
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.LifecycleStatus).HasMaxLength(20);
                entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("UX_EvaluationCycle_Code");
                entity.HasIndex(e => e.Status).HasDatabaseName("IX_EvaluationCycle_Status");
                entity.HasIndex(e => e.AggregationPolicyVersionId).HasDatabaseName("IX_EvaluationCycle_AggregationPolicyVersionId");
                entity.HasIndex(e => e.SnapshotId).HasDatabaseName("IX_EvaluationCycle_SnapshotId");
                entity.HasOne<AggregationPolicyVersion>()
                    .WithMany()
                    .HasForeignKey(e => e.AggregationPolicyVersionId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationCycleSnapshot>()
                    .WithMany()
                    .HasForeignKey(e => e.SnapshotId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<AttemptDimensionScore>(entity =>
            {
                entity.ToTable("AttemptDimensionScore", table =>
                {
                    table.HasCheckConstraint(
                        "CK_AttemptDimensionScore_NormalizedScore",
                        "[NormalizedScore] >= 0 AND [NormalizedScore] <= 100");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.DimensionKey).HasMaxLength(50).IsRequired();
                entity.HasIndex(e => new { e.AttemptId, e.DimensionKey })
                    .IsUnique()
                    .HasDatabaseName("UX_AttemptDimensionScore_AttemptDimension");
                entity.HasIndex(e => e.CompetencyId).HasDatabaseName("IX_AttemptDimensionScore_CompetencyId");
                entity.HasOne(e => e.Attempt)
                    .WithMany(attempt => attempt.DimensionScores)
                    .HasForeignKey(e => e.AttemptId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Competency)
                    .WithMany()
                    .HasForeignKey(e => e.CompetencyId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
        }

        private static void ConfigureTalentCriticality(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<EmployeeCriticalityAssessment>(entity =>
            {
                entity.ToTable("EmployeeCriticalityAssessment", table =>
                {
                    table.HasCheckConstraint(
                        "CK_EmployeeCriticalityAssessment_RoleCriticalityLevel",
                        "[RoleCriticalityLevel] >= 1 AND [RoleCriticalityLevel] <= 5");
                    table.HasCheckConstraint(
                        "CK_EmployeeCriticalityAssessment_KnowledgeScarcityLevel",
                        "[KnowledgeScarcityLevel] >= 1 AND [KnowledgeScarcityLevel] <= 5");
                    table.HasCheckConstraint(
                        "CK_EmployeeCriticalityAssessment_ReplacementRiskLevel",
                        "[ReplacementRiskLevel] >= 1 AND [ReplacementRiskLevel] <= 5");
                    table.HasCheckConstraint(
                        "CK_EmployeeCriticalityAssessment_SummaryScore",
                        "[SummaryScore] >= 0 AND [SummaryScore] <= 100");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.SummaryScore).HasColumnType("decimal(5,2)");
                entity.Property(e => e.Notes).HasMaxLength(1000);
                entity.Property(e => e.AssessedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.AssessedBy).HasMaxLength(100);
                entity.Property(e => e.ValidUntil).HasColumnType("datetime2");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_EmployeeCriticalityAssessment_EmployeeId");
                entity.HasIndex(e => new { e.EmployeeId, e.AssessedAt })
                    .HasDatabaseName("IX_EmployeeCriticalityAssessment_EmployeeAssessedAt");
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
        }


        private static void ConfigureJobProfiles(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<JobProfile>(entity =>
            {
                entity.ToTable("JobProfile", table =>
                {
                    table.HasCheckConstraint(
                        "CK_JobProfile_JobFamily",
                        "[JobFamily] IN (N'Administrative', N'Technical', N'Operational', N'Service', N'Management')");
                    table.HasCheckConstraint(
                        "CK_JobProfile_CareerTrack",
                        "[CareerTrack] IN (N'Specialist', N'Management', N'Project')");
                    table.HasCheckConstraint(
                        "CK_JobProfile_Level",
                        "[Level] >= 1 AND [Level] <= 10");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.JobFamily).HasMaxLength(32).IsRequired();
                entity.Property(e => e.CareerTrack).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Purpose).HasMaxLength(2000);
                entity.Property(e => e.Responsibilities).HasMaxLength(4000);
                entity.Property(e => e.AuthorityLimits).HasMaxLength(2000);
                entity.Property(e => e.IsActive).HasDefaultValue(true).IsRequired();
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.UpdatedAt).HasColumnType("datetime2");
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("UX_JobProfile_Code");
                entity.HasIndex(e => e.DepartmentId).HasDatabaseName("IX_JobProfile_DepartmentId");
                entity.HasOne(e => e.Department)
                    .WithMany()
                    .HasForeignKey(e => e.DepartmentId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<JobProfileKpi>(entity =>
            {
                entity.ToTable("JobProfileKpi", table =>
                {
                    table.HasCheckConstraint(
                        "CK_JobProfileKpi_Dimension",
                        "[Dimension] IN (N'Quantity', N'Quality', N'Timeliness', N'OrganizationalImpact')");
                    table.HasCheckConstraint(
                        "CK_JobProfileKpi_WeightPercent",
                        "[WeightPercent] >= 0 AND [WeightPercent] <= 100");
                    table.HasCheckConstraint(
                        "CK_JobProfileKpi_MissingDataPolicy",
                        "[MissingDataPolicy] IN (N'Zero', N'Skip', N'Fail')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Dimension).HasMaxLength(32).IsRequired();
                entity.Property(e => e.WeightPercent).HasColumnType("decimal(9,4)");
                entity.Property(e => e.TargetValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.MinAcceptableValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.MaxScoreValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.DataSource).HasMaxLength(200);
                entity.Property(e => e.Unit).HasMaxLength(32);
                entity.Property(e => e.MissingDataPolicy).HasMaxLength(32).IsRequired()
                    .HasDefaultValue(JobProfileMissingDataPolicies.Zero);
                entity.Property(e => e.IsReverseScored).HasDefaultValue(false).IsRequired();
                entity.HasIndex(e => new { e.JobProfileId, e.Code })
                    .IsUnique()
                    .HasDatabaseName("UX_JobProfileKpi_ProfileCode");
                entity.HasOne(e => e.JobProfile)
                    .WithMany(profile => profile.Kpis)
                    .HasForeignKey(e => e.JobProfileId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<JobProfileCompetency>(entity =>
            {
                entity.ToTable("JobProfileCompetency", table =>
                {
                    table.HasCheckConstraint(
                        "CK_JobProfileCompetency_RequiredLevel",
                        "[RequiredLevel] >= 1 AND [RequiredLevel] <= 5");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.IsCritical).HasDefaultValue(false).IsRequired();
                entity.HasIndex(e => new { e.JobProfileId, e.CompetencyId })
                    .IsUnique()
                    .HasDatabaseName("UX_JobProfileCompetency_ProfileCompetency");
                entity.HasIndex(e => e.CompetencyId).HasDatabaseName("IX_JobProfileCompetency_CompetencyId");
                entity.HasOne(e => e.JobProfile)
                    .WithMany(profile => profile.CompetencyRequirements)
                    .HasForeignKey(e => e.JobProfileId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Competency)
                    .WithMany()
                    .HasForeignKey(e => e.CompetencyId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EmployeeJobAssignment>(entity =>
            {
                entity.ToTable("EmployeeJobAssignment", table =>
                {
                    table.HasCheckConstraint(
                        "CK_EmployeeJobAssignment_Dates",
                        "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.EffectiveFrom).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.EffectiveTo).HasColumnType("datetime2");
                entity.Property(e => e.IsPrimary).HasDefaultValue(false).IsRequired();
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_EmployeeJobAssignment_EmployeeId");
                entity.HasIndex(e => e.JobProfileId).HasDatabaseName("IX_EmployeeJobAssignment_JobProfileId");
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.JobProfile)
                    .WithMany(profile => profile.Assignments)
                    .HasForeignKey(e => e.JobProfileId)
                    .OnDelete(DeleteBehavior.NoAction);
            });
        }

        private static void ConfigureOrgPositions(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<OrgPosition>(entity =>
            {
                entity.ToTable("OrgPosition", table =>
                {
                    table.HasCheckConstraint(
                        "CK_OrgPosition_NotSelfReport",
                        "[ReportsToPositionId] IS NULL OR [ReportsToPositionId] <> [Id]");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Title).HasMaxLength(100).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(500);
                entity.Property(e => e.IsActive).HasDefaultValue(true).IsRequired();
                entity.Property(e => e.SortOrder).HasDefaultValue(0).IsRequired();
                entity.HasIndex(e => e.DepartmentId).HasDatabaseName("IX_OrgPosition_DepartmentId");
                entity.HasIndex(e => e.JobProfileId).HasDatabaseName("IX_OrgPosition_JobProfileId");
                entity.HasIndex(e => e.ReportsToPositionId).HasDatabaseName("IX_OrgPosition_ReportsToPositionId");
                entity.HasIndex(e => e.OccupantEmployeeId)
                    .IsUnique()
                    .HasFilter("[OccupantEmployeeId] IS NOT NULL")
                    .HasDatabaseName("UX_OrgPosition_OccupantEmployeeId");
                entity.HasOne(e => e.Department)
                    .WithMany(department => department.Positions)
                    .HasForeignKey(e => e.DepartmentId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.JobProfile)
                    .WithMany()
                    .HasForeignKey(e => e.JobProfileId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.ReportsTo)
                    .WithMany(position => position.DirectReports)
                    .HasForeignKey(e => e.ReportsToPositionId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Occupant)
                    .WithMany()
                    .HasForeignKey(e => e.OccupantEmployeeId)
                    .OnDelete(DeleteBehavior.NoAction);
            });
        }

        private static void ConfigureApprovedOrgChart(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<OrgChartVersion>(entity =>
            {
                entity.ToTable("OrgChartVersion", table =>
                {
                    table.HasCheckConstraint(
                        "CK_OrgChartVersion_Status",
                        "[Status] IN (0, 1, 2)");
                });
                entity.HasKey(e => e.VersionId);
                entity.Property(e => e.Status).IsRequired();
                entity.Property(e => e.CreatedAtUtc).IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.ApprovedBy).HasMaxLength(100);
                entity.Property(e => e.ApprovalNote).HasMaxLength(500);
                entity.Property(e => e.ConcurrencyToken).IsRequired().IsConcurrencyToken();
                entity.HasIndex(e => e.DepartmentId, "IX_OrgChartVersion_DepartmentId");
                entity.HasIndex(e => new { e.DepartmentId, e.VersionNumber }, "UX_OrgChartVersion_Department_VersionNumber")
                    .IsUnique();
                entity.HasIndex(e => e.DepartmentId, "UX_OrgChartVersion_DepartmentDraft")
                    .IsUnique()
                    .HasFilter("[Status] = 0");
                entity.HasIndex(e => e.DepartmentId, "UX_OrgChartVersion_DepartmentApproved")
                    .IsUnique()
                    .HasFilter("[Status] = 1");
                entity.HasOne(e => e.Department)
                    .WithMany()
                    .HasForeignKey(e => e.DepartmentId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasMany(e => e.Seats)
                    .WithOne(seat => seat.Version)
                    .HasForeignKey(seat => seat.VersionId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<OrgChartVersionSeat>(entity =>
            {
                entity.ToTable("OrgChartVersionSeat", table =>
                {
                    table.HasCheckConstraint(
                        "CK_OrgChartVersionSeat_NotSelfReport",
                        "[ReportsToSeatId] IS NULL OR [ReportsToSeatId] <> [SeatId]");
                });
                entity.HasKey(e => new { e.VersionId, e.SeatId });
                entity.Property(e => e.Title).HasMaxLength(100).IsRequired();
                entity.Property(e => e.Description).HasMaxLength(500);
                entity.Property(e => e.SortOrder).HasDefaultValue(0).IsRequired();
                entity.HasIndex(e => e.SeatId).HasDatabaseName("IX_OrgChartVersionSeat_SeatId");
                entity.HasIndex(e => e.ReportsToSeatId).HasDatabaseName("IX_OrgChartVersionSeat_ReportsToSeatId");
                entity.HasIndex(e => e.JobProfileId).HasDatabaseName("IX_OrgChartVersionSeat_JobProfileId");
            });
        }

        private static void ConfigureCompensationPolicies(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<CompensationPolicyRule>(entity =>
            {
                entity.ToTable("CompensationPolicyRule", table =>
                {
                    table.HasCheckConstraint(
                        "CK_CompensationPolicyRule_RuleType",
                        "[RuleType] IN (N'BaseSalaryByPosition', N'ResponsibilityAllowance', N'TenureBonus', N'PerformanceMultiplier', N'EducationAllowance', N'HousingOrTransportAllowance', N'CustomFormula')");
                    table.HasCheckConstraint(
                        "CK_CompensationPolicyRule_CalculationMode",
                        "[CalculationMode] IN (N'FixedAmount', N'PercentageOfBase', N'Multiplier', N'Tiered')");
                    table.HasCheckConstraint(
                        "CK_CompensationPolicyRule_Priority",
                        "[Priority] >= 0");
                    table.HasCheckConstraint(
                        "CK_CompensationPolicyRule_Dates",
                        "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]");
                    table.HasCheckConstraint(
                        "CK_CompensationPolicyRule_Grade",
                        "([FilterMinGrade] IS NULL OR [FilterMinGrade] >= 1) AND ([FilterMaxGrade] IS NULL OR [FilterMaxGrade] <= 10) AND ([FilterMinGrade] IS NULL OR [FilterMaxGrade] IS NULL OR [FilterMinGrade] <= [FilterMaxGrade])");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).HasMaxLength(200).IsRequired();
                entity.Property(e => e.RuleType).HasMaxLength(40).IsRequired();
                entity.Property(e => e.CalculationMode).HasMaxLength(32).IsRequired();
                entity.Property(e => e.ElementCode).HasMaxLength(40).IsRequired();
                entity.Property(e => e.ElementTitle).HasMaxLength(100).IsRequired();
                entity.Property(e => e.Amount).HasColumnType("decimal(18,0)");
                entity.Property(e => e.Percentage).HasColumnType("decimal(9,4)");
                entity.Property(e => e.Multiplier).HasColumnType("decimal(9,4)").HasDefaultValue(1m);
                entity.Property(e => e.TiersJson).HasMaxLength(4000);
                entity.Property(e => e.Formula).HasMaxLength(500);
                entity.Property(e => e.FilterEmploymentStatus).HasMaxLength(20);
                entity.Property(e => e.FilterJobFamily).HasMaxLength(32);
                entity.Property(e => e.FilterPositionTitleContains).HasMaxLength(100);
                entity.Property(e => e.IsActive).HasDefaultValue(true).IsRequired();
                entity.Property(e => e.EffectiveFrom).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.EffectiveTo).HasColumnType("datetime2");
                entity.Property(e => e.Description).HasMaxLength(1000);
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.UpdatedAt).HasColumnType("datetime2");
                entity.Property(e => e.UpdatedBy).HasMaxLength(100);
                entity.HasIndex(e => e.Priority).HasDatabaseName("IX_CompensationPolicyRule_Priority");
                entity.HasIndex(e => e.IsActive).HasDatabaseName("IX_CompensationPolicyRule_IsActive");
                entity.HasIndex(e => e.RuleType).HasDatabaseName("IX_CompensationPolicyRule_RuleType");
                entity.HasOne(e => e.FilterJobProfile)
                    .WithMany()
                    .HasForeignKey(e => e.FilterJobProfileId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.FilterDepartment)
                    .WithMany()
                    .HasForeignKey(e => e.FilterDepartmentId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EmployeeCompensationSnapshot>(entity =>
            {
                entity.ToTable("EmployeeCompensationSnapshot");
                entity.HasKey(e => e.EmployeeId);
                entity.Property(e => e.BaseSalary).HasColumnType("decimal(18,0)");
                entity.Property(e => e.TotalPackage).HasColumnType("decimal(18,0)");
                entity.Property(e => e.PreviousTotal).HasColumnType("decimal(18,0)");
                entity.Property(e => e.BreakdownJson).IsRequired();
                entity.Property(e => e.StateFingerprint).HasMaxLength(64).IsRequired();
                entity.Property(e => e.LastTriggerReason).HasMaxLength(80).IsRequired();
                entity.Property(e => e.CalculatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CalculatedBy).HasMaxLength(100);
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<CompensationAdjustmentLog>(entity =>
            {
                entity.ToTable("CompensationAdjustmentLog");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.TriggerReason).HasMaxLength(80).IsRequired();
                entity.Property(e => e.PreviousTotal).HasColumnType("decimal(18,0)");
                entity.Property(e => e.NewTotal).HasColumnType("decimal(18,0)");
                entity.Property(e => e.Delta).HasColumnType("decimal(18,0)");
                entity.Property(e => e.PreviousSalary).HasColumnType("decimal(18,0)");
                entity.Property(e => e.NewSalary).HasColumnType("decimal(18,0)");
                entity.Property(e => e.PreviousBreakdownJson).IsRequired();
                entity.Property(e => e.NewBreakdownJson).IsRequired();
                entity.Property(e => e.Explanation).HasMaxLength(4000);
                entity.Property(e => e.OccurredAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.Actor).HasMaxLength(100).IsRequired();
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_CompensationAdjustmentLog_EmployeeId");
                entity.HasIndex(e => e.OccurredAt).HasDatabaseName("IX_CompensationAdjustmentLog_OccurredAt");
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
        }

        /// <summary>
        /// Phase 1 journal tables. No foreign key to Employee, Department, InterviewRecord, or Document.
        /// The filtered unique index locks one open group per owner. It is not a global open-group lock.
        /// The filtered unique index on Document.StoredRelativePath is phase 4 and is not created here.
        /// </summary>
        private static void ConfigureGovernanceAndIdp(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AssessmentAppeal>(entity =>
            {
                entity.ToTable("AssessmentAppeal", table =>
                {
                    table.HasCheckConstraint(
                        "CK_AssessmentAppeal_Status",
                        "[Status] IN (N'Submitted', N'UnderReview', N'Upheld', N'Adjusted', N'Rejected')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Reason).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.EvidenceSummary).HasMaxLength(1000);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasDefaultValue(AppealStatuses.Submitted);
                entity.Property(e => e.SubmittedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.ReviewNotes).HasMaxLength(1000);
                entity.Property(e => e.ResolvedAt).HasColumnType("datetime2");
                entity.Property(e => e.ResolutionDecision).HasMaxLength(500);
                entity.Property(e => e.DeadlineAt).HasColumnType("datetime2");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_AssessmentAppeal_EmployeeId");
                entity.HasIndex(e => e.AttemptId).HasDatabaseName("IX_AssessmentAppeal_AttemptId");
                entity.HasIndex(e => e.ReviewerEmployeeId).HasDatabaseName("IX_AssessmentAppeal_ReviewerEmployeeId");
                entity.HasIndex(e => e.Status).HasDatabaseName("IX_AssessmentAppeal_Status");
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Attempt)
                    .WithMany()
                    .HasForeignKey(e => e.AttemptId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.ReviewerEmployee)
                    .WithMany()
                    .HasForeignKey(e => e.ReviewerEmployeeId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<ScoreAdjustmentAudit>(entity =>
            {
                entity.ToTable("ScoreAdjustmentAudit");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.OldScore).HasColumnType("decimal(12,2)").IsRequired();
                entity.Property(e => e.NewScore).HasColumnType("decimal(12,2)").IsRequired();
                entity.Property(e => e.Reason).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.ChangedBy).HasMaxLength(100).IsRequired();
                entity.Property(e => e.ChangedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.ApprovedBy).HasMaxLength(100);
                entity.Property(e => e.IsCalibrationAdjustment).HasDefaultValue(false).IsRequired();
                entity.HasIndex(e => e.AttemptId).HasDatabaseName("IX_ScoreAdjustmentAudit_AttemptId");
                entity.HasIndex(e => e.AppealId).HasDatabaseName("IX_ScoreAdjustmentAudit_AppealId");
                entity.HasIndex(e => e.ChangedAt).HasDatabaseName("IX_ScoreAdjustmentAudit_ChangedAt");
                entity.HasOne(e => e.Attempt)
                    .WithMany()
                    .HasForeignKey(e => e.AttemptId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Appeal)
                    .WithMany(appeal => appeal.ScoreAdjustments)
                    .HasForeignKey(e => e.AppealId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<IndividualDevelopmentPlan>(entity =>
            {
                entity.ToTable("IndividualDevelopmentPlan", table =>
                {
                    table.HasCheckConstraint(
                        "CK_IndividualDevelopmentPlan_TargetCareerTrack",
                        "[TargetCareerTrack] IN (N'Specialist', N'Management', N'Project')");
                    table.HasCheckConstraint(
                        "CK_IndividualDevelopmentPlan_ReadinessLevel",
                        "[ReadinessLevel] IN (N'ReadyNow', N'ReadySoon', N'Developing', N'NotYetAssessed')");
                    table.HasCheckConstraint(
                        "CK_IndividualDevelopmentPlan_Status",
                        "[Status] IN (N'Draft', N'Active', N'Completed', N'Reviewed')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.TargetRoleTitle).HasMaxLength(150).IsRequired();
                entity.Property(e => e.TargetCareerTrack).HasMaxLength(20).IsRequired().HasDefaultValue(CareerTracks.Specialist);
                entity.Property(e => e.ReadinessLevel).HasMaxLength(20).IsRequired().HasDefaultValue(ReadinessLevels.NotYetAssessed);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasDefaultValue(IdpStatuses.Draft);
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100).IsRequired();
                entity.Property(e => e.NextReviewDate).HasColumnType("datetime2");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_IndividualDevelopmentPlan_EmployeeId");
                entity.HasIndex(e => e.EvaluationCycleId).HasDatabaseName("IX_IndividualDevelopmentPlan_EvaluationCycleId");
                entity.HasIndex(e => e.ReadinessLevel).HasDatabaseName("IX_IndividualDevelopmentPlan_ReadinessLevel");
                entity.HasOne(e => e.Employee)
                    .WithMany()
                    .HasForeignKey(e => e.EmployeeId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.EvaluationCycle)
                    .WithMany()
                    .HasForeignKey(e => e.EvaluationCycleId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<IdpActionItem>(entity =>
            {
                entity.ToTable("IdpActionItem", table =>
                {
                    table.HasCheckConstraint(
                        "CK_IdpActionItem_CurrentLevel",
                        "[CurrentLevel] >= 1 AND [CurrentLevel] <= 5");
                    table.HasCheckConstraint(
                        "CK_IdpActionItem_TargetLevel",
                        "[TargetLevel] >= 1 AND [TargetLevel] <= 5");
                    table.HasCheckConstraint(
                        "CK_IdpActionItem_ActionType",
                        "[ActionType] IN (N'Training', N'Project', N'Coaching', N'Mentoring', N'JobRotation')");
                    table.HasCheckConstraint(
                        "CK_IdpActionItem_Status",
                        "[Status] IN (N'Planned', N'InProgress', N'Completed', N'Cancelled')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.CurrentLevel).IsRequired();
                entity.Property(e => e.TargetLevel).IsRequired();
                entity.Property(e => e.ActionType).HasMaxLength(20).IsRequired().HasDefaultValue(IdpActionTypes.Training);
                entity.Property(e => e.Description).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.OwnerName).HasMaxLength(100);
                entity.Property(e => e.DueDate).HasColumnType("datetime2");
                entity.Property(e => e.SuccessCriteria).HasMaxLength(500);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasDefaultValue(IdpActionStatuses.Planned);
                entity.Property(e => e.EffectivenessNote).HasMaxLength(1000);
                entity.HasIndex(e => e.PlanId).HasDatabaseName("IX_IdpActionItem_PlanId");
                entity.HasIndex(e => e.CompetencyId).HasDatabaseName("IX_IdpActionItem_CompetencyId");
                entity.HasOne(e => e.Plan)
                    .WithMany(plan => plan.ActionItems)
                    .HasForeignKey(e => e.PlanId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Competency)
                    .WithMany()
                    .HasForeignKey(e => e.CompetencyId)
                    .OnDelete(DeleteBehavior.NoAction);
            });
        }

        private static void ConfigureRecoveryJournal(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<DocumentStorageControl>(entity =>
            {
                entity.ToTable("DocumentStorageControl", table =>
                {
                    table.HasCheckConstraint(
                        "CK_DocumentStorageControl_Singleton",
                        "[Id] = 1");
                    table.HasCheckConstraint(
                        DocumentStorageSchema.SchemaVersionCheckName,
                        DocumentStorageSchema.SchemaVersionCheckSql);
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.SchemaVersion)
                    .HasDefaultValue(DocumentStorageSchema.SupportedVersion)
                    .IsRequired();
                entity.Property(e => e.FeatureEnabled).HasDefaultValue(false).IsRequired();
                entity.HasData(new DocumentStorageControl
                {
                    Id = 1,
                    SchemaVersion = DocumentStorageSchema.SupportedVersion,
                    FeatureEnabled = false
                });
            });

            modelBuilder.Entity<DocumentOperationGroup>(entity =>
            {
                entity.ToTable("DocumentOperationGroup", table =>
                {
                    table.HasCheckConstraint(
                        "CK_DocumentOperationGroup_OwnerKind",
                        "[OwnerKind] IN (N'Employee', N'Department')");
                });
                entity.HasKey(e => e.GroupId);
                entity.Property(e => e.IdempotencyKey).HasMaxLength(128).IsRequired();
                entity.Property(e => e.OwnerKind).HasMaxLength(16).IsRequired();
                entity.Property(e => e.OwnerId).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Open).HasDefaultValue(true).IsRequired();
                entity.Property(e => e.LeaseOwner).HasMaxLength(64);
                entity.Property(e => e.LeaseUntil).HasColumnType("datetime2");
                entity.Property(e => e.LeaseVersion).HasDefaultValue(0L).IsRequired();
                entity.Property(e => e.RowVersion).IsRowVersion().IsRequired();
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.HasIndex(e => e.IdempotencyKey).IsUnique();
                entity.HasIndex(e => new { e.OwnerKind, e.OwnerId })
                    .IsUnique()
                    .HasFilter("[Open] = 1")
                    .HasDatabaseName("UX_DocumentOperationGroup_Owner_Open");
                entity.HasIndex(e => new { e.Open, e.LeaseUntil, e.CreatedAt })
                    .HasDatabaseName("IX_DocumentOperationGroup_Claim");
            });

            modelBuilder.Entity<DocumentOperationItem>(entity =>
            {
                entity.ToTable("DocumentOperationItem", table =>
                {
                    table.HasCheckConstraint(
                        "CK_DocumentOperationItem_Kind",
                        "[Kind] IN (N'Promote', N'PhysicalDelete')");
                    table.HasCheckConstraint(
                        "CK_DocumentOperationItem_State",
                        "[State] IN (N'AwaitingPromotion', N'Promoted', N'ReferenceSwitched', N'DeletionCommitted', N'Completed', N'NeedsManualAttention')");
                });
                entity.HasKey(e => e.ItemId);
                entity.Property(e => e.Kind).HasMaxLength(20).IsRequired();
                entity.Property(e => e.State).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Slot).HasMaxLength(80).IsRequired();
                entity.Property(e => e.StagedRelativePath).HasMaxLength(500);
                entity.Property(e => e.FinalRelativePath).HasMaxLength(500);
                entity.Property(e => e.PendingDeletePath).HasMaxLength(500);
                entity.Property(e => e.ContentHash).HasMaxLength(64);
                entity.Property(e => e.OriginalFileName).HasMaxLength(260);
                entity.Property(e => e.LastError).HasMaxLength(1000);
                entity.Property(e => e.AttemptCount).HasDefaultValue(0).IsRequired();
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.HasIndex(e => new { e.GroupId, e.Slot }).IsUnique();
                entity.HasIndex(e => new { e.GroupId, e.State });
                entity.HasOne(e => e.Group)
                    .WithMany(g => g.Items)
                    .HasForeignKey(e => e.GroupId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<DocumentOperationAlert>(entity =>
            {
                entity.ToTable("DocumentOperationAlert");
                entity.HasKey(e => e.AlertId);
                entity.Property(e => e.Summary).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.ResolvedAt).HasColumnType("datetime2");
                entity.HasIndex(e => e.ResolvedAt);
                entity.HasOne(e => e.Group)
                    .WithMany()
                    .HasForeignKey(e => e.GroupId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Item)
                    .WithMany()
                    .HasForeignKey(e => e.ItemId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<DocumentOperationAudit>(entity =>
            {
                entity.ToTable("DocumentOperationAudit", table =>
                {
                    table.HasCheckConstraint(
                        "CK_DocumentOperationAudit_Action",
                        "[Action] IN (N'EnteredNeedsManualAttention', N'RetryPromotion', N'ConfirmPromoted', N'RetryPhysicalDelete')");
                });
                entity.HasKey(e => e.AuditId);
                entity.Property(e => e.Action).HasMaxLength(40).IsRequired();
                entity.Property(e => e.Actor).HasMaxLength(100).IsRequired();
                entity.Property(e => e.Reason).HasMaxLength(1000);
                entity.Property(e => e.PriorState).HasMaxLength(40).IsRequired();
                entity.Property(e => e.NewState).HasMaxLength(40).IsRequired();
                entity.Property(e => e.At).HasColumnType("datetime2").IsRequired();
                entity.HasOne(e => e.Group)
                    .WithMany()
                    .HasForeignKey(e => e.GroupId)
                    .OnDelete(DeleteBehavior.NoAction);
                entity.HasOne(e => e.Item)
                    .WithMany()
                    .HasForeignKey(e => e.ItemId)
                    .OnDelete(DeleteBehavior.NoAction);
            });
        }

        /// <summary>
        /// Additive v1.1 assessment schema. New foreign keys use NO ACTION so existing
        /// employee, user, cycle, evidence, attempt, and job-profile deletes keep today's behavior
        /// while the new tables are unused.
        /// </summary>
        private static void ConfigureAssessmentSchema(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AggregationPolicy>(entity =>
            {
                entity.ToTable("AggregationPolicy");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.IsActive).HasDefaultValue(true).IsRequired();
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("UX_AggregationPolicy_Code");
            });

            modelBuilder.Entity<AggregationPolicyVersion>(entity =>
            {
                entity.ToTable("AggregationPolicyVersion", table =>
                {
                    table.HasCheckConstraint("CK_AggregationPolicyVersion_VersionNumber", "[VersionNumber] >= 1");
                    table.HasCheckConstraint(
                        "CK_AggregationPolicyVersion_EvaluationTypeScope",
                        "[EvaluationTypeScope] IN (N'All', N'Self', N'Manager', N'Peer', N'ThreeSixty', N'TechnicalExam')");
                    table.HasCheckConstraint("CK_AggregationPolicyVersion_MinPeerCount", "[MinPeerCount] >= 0");
                    table.HasCheckConstraint(
                        "CK_AggregationPolicyVersion_MinCoveragePercent",
                        "[MinCoveragePercent] >= 0 AND [MinCoveragePercent] <= 100");
                    table.HasCheckConstraint(
                        "CK_AggregationPolicyVersion_MissingSourcePolicy",
                        "[MissingSourcePolicy] IN (N'Fail', N'Skip', N'Redistribute')");
                    table.HasCheckConstraint(
                        "CK_AggregationPolicyVersion_LateResponsePolicy",
                        "[LateResponsePolicy] IN (N'Reject', N'AcceptUntilClose')");
                    table.HasCheckConstraint(
                        "CK_AggregationPolicyVersion_DisagreementThreshold",
                        "[DisagreementThreshold] IS NULL OR [DisagreementThreshold] >= 0");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.EvaluationTypeScope).HasMaxLength(20).IsRequired();
                entity.Property(e => e.MinCoveragePercent).HasColumnType("decimal(9,4)");
                entity.Property(e => e.MissingSourcePolicy).HasMaxLength(20).IsRequired();
                entity.Property(e => e.LateResponsePolicy).HasMaxLength(20).IsRequired();
                entity.Property(e => e.DisagreementThreshold).HasColumnType("decimal(9,4)");
                entity.Property(e => e.PublishedAt).HasColumnType("datetime2");
                entity.Property(e => e.PublishedBy).HasMaxLength(100);
                entity.Property(e => e.IsImmutable).HasDefaultValue(false).IsRequired();
                entity.HasIndex(e => new { e.PolicyId, e.VersionNumber })
                    .IsUnique()
                    .HasDatabaseName("UX_AggregationPolicyVersion_PolicyVersion");
                entity.HasOne<AggregationPolicy>()
                    .WithMany()
                    .HasForeignKey(e => e.PolicyId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<AggregationPolicySourceWeight>(entity =>
            {
                entity.ToTable("AggregationPolicySourceWeight", table =>
                {
                    table.HasCheckConstraint(
                        "CK_AggregationPolicySourceWeight_EvaluationType",
                        "[EvaluationType] IN (N'Self', N'Manager', N'Peer', N'ThreeSixty', N'TechnicalExam')");
                    table.HasCheckConstraint(
                        "CK_AggregationPolicySourceWeight_WeightPercent",
                        "[WeightPercent] >= 0 AND [WeightPercent] <= 100");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.EvaluationType).HasMaxLength(20).IsRequired();
                entity.Property(e => e.WeightPercent).HasColumnType("decimal(9,4)");
                entity.HasIndex(e => new { e.PolicyVersionId, e.EvaluationType })
                    .IsUnique()
                    .HasDatabaseName("UX_AggregationPolicySourceWeight_VersionType");
                entity.HasOne<AggregationPolicyVersion>()
                    .WithMany()
                    .HasForeignKey(e => e.PolicyVersionId)
                    .OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EvaluationSourceResult>(entity =>
            {
                entity.ToTable("EvaluationSourceResult", table =>
                {
                    table.HasCheckConstraint(
                        "CK_EvaluationSourceResult_EvaluationType",
                        "[EvaluationType] IN (N'Self', N'Manager', N'Peer', N'ThreeSixty', N'TechnicalExam')");
                    table.HasCheckConstraint("CK_EvaluationSourceResult_ValidResponseCount", "[ValidResponseCount] >= 0");
                    table.HasCheckConstraint("CK_EvaluationSourceResult_ExpectedResponseCount", "[ExpectedResponseCount] >= 0");
                    table.HasCheckConstraint(
                        "CK_EvaluationSourceResult_CoveragePercent",
                        "[CoveragePercent] IS NULL OR ([CoveragePercent] >= 0 AND [CoveragePercent] <= 100)");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.EvaluationType).HasMaxLength(20).IsRequired();
                entity.Property(e => e.CoveragePercent).HasColumnType("decimal(9,4)");
                entity.Property(e => e.ComputedAt).HasColumnType("datetime2").IsRequired();
                entity.HasIndex(e => new { e.EmployeeId, e.EvaluationCycleId })
                    .HasDatabaseName("IX_EvaluationSourceResult_EmployeeCycle");
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<AggregationPolicyVersion>().WithMany().HasForeignKey(e => e.PolicyVersionId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EvaluationAggregate>(entity =>
            {
                entity.ToTable("EvaluationAggregate", table =>
                {
                    table.HasCheckConstraint(
                        "CK_EvaluationAggregate_Status",
                        "[Status] IN (N'Draft', N'Published', N'Superseded')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired();
                entity.Property(e => e.ComputedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.ComputedBy).HasMaxLength(100);
                entity.HasIndex(e => new { e.EmployeeId, e.EvaluationCycleId })
                    .HasDatabaseName("IX_EvaluationAggregate_EmployeeCycle");
                entity.HasIndex(e => e.Status).HasDatabaseName("IX_EvaluationAggregate_Status");
                entity.Property(e => e.ResultDecision).HasMaxLength(20);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<AggregationPolicyVersion>().WithMany().HasForeignKey(e => e.PolicyVersionId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<JobProfileVersion>().WithMany().HasForeignKey(e => e.JobProfileVersionId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationAggregate>().WithMany().HasForeignKey(e => e.PreviousAggregateId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EvaluationAggregateComponent>(entity =>
            {
                entity.ToTable("EvaluationAggregateComponent", table =>
                {
                    table.HasCheckConstraint(
                        "CK_EvaluationAggregateComponent_EvaluationType",
                        "[EvaluationType] IN (N'Self', N'Manager', N'Peer', N'ThreeSixty', N'TechnicalExam')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.EvaluationType).HasMaxLength(20).IsRequired();
                entity.Property(e => e.WeightApplied).HasColumnType("decimal(9,4)");
                entity.Property(e => e.Included).HasDefaultValue(true).IsRequired();
                entity.Property(e => e.ExcludeReason).HasMaxLength(200);
                entity.HasIndex(e => e.AggregateId).HasDatabaseName("IX_EvaluationAggregateComponent_AggregateId");
                entity.HasIndex(e => e.AttemptId).HasDatabaseName("IX_EvaluationAggregateComponent_AttemptId");
                entity.HasOne<EvaluationAggregate>().WithMany().HasForeignKey(e => e.AggregateId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<AssessmentAttempt>().WithMany().HasForeignKey(e => e.AttemptId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<JobProfileVersion>(entity =>
            {
                entity.ToTable("JobProfileVersion", table =>
                {
                    table.HasCheckConstraint(
                        "CK_JobProfileVersion_JobFamily",
                        "[JobFamily] IN (N'Administrative', N'Technical', N'Operational', N'Service', N'Management')");
                    table.HasCheckConstraint(
                        "CK_JobProfileVersion_CareerTrack",
                        "[CareerTrack] IN (N'Specialist', N'Management', N'Project')");
                    table.HasCheckConstraint("CK_JobProfileVersion_Level", "[Level] >= 1 AND [Level] <= 10");
                    table.HasCheckConstraint("CK_JobProfileVersion_VersionNumber", "[VersionNumber] >= 1");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.JobFamily).HasMaxLength(32).IsRequired();
                entity.Property(e => e.CareerTrack).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Purpose).HasMaxLength(2000);
                entity.Property(e => e.Responsibilities).HasMaxLength(4000);
                entity.Property(e => e.AuthorityLimits).HasMaxLength(2000);
                entity.Property(e => e.PublishedAt).HasColumnType("datetime2");
                entity.Property(e => e.PublishedBy).HasMaxLength(100);
                entity.Property(e => e.ContentHash).HasMaxLength(64);
                entity.HasIndex(e => new { e.JobProfileId, e.VersionNumber })
                    .IsUnique()
                    .HasDatabaseName("UX_JobProfileVersion_ProfileVersion");
                entity.HasIndex(e => e.DepartmentId).HasDatabaseName("IX_JobProfileVersion_DepartmentId");
                entity.HasOne<JobProfile>().WithMany().HasForeignKey(e => e.JobProfileId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Department>().WithMany().HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<JobProfileVersionKpi>(entity =>
            {
                entity.ToTable("JobProfileVersionKpi", table =>
                {
                    table.HasCheckConstraint(
                        "CK_JobProfileVersionKpi_Dimension",
                        "[Dimension] IN (N'Quantity', N'Quality', N'Timeliness', N'OrganizationalImpact')");
                    table.HasCheckConstraint(
                        "CK_JobProfileVersionKpi_WeightPercent",
                        "[WeightPercent] >= 0 AND [WeightPercent] <= 100");
                    table.HasCheckConstraint(
                        "CK_JobProfileVersionKpi_MissingDataPolicy",
                        "[MissingDataPolicy] IN (N'Zero', N'Skip', N'Fail')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.Dimension).HasMaxLength(32).IsRequired();
                entity.Property(e => e.WeightPercent).HasColumnType("decimal(9,4)");
                entity.Property(e => e.TargetValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.MinAcceptableValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.MaxScoreValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.DataSource).HasMaxLength(200);
                entity.Property(e => e.Unit).HasMaxLength(32);
                entity.Property(e => e.MissingDataPolicy).HasMaxLength(32).IsRequired();
                entity.HasIndex(e => new { e.JobProfileVersionId, e.Code })
                    .IsUnique()
                    .HasDatabaseName("UX_JobProfileVersionKpi_VersionCode");
                entity.HasOne<JobProfileVersion>().WithMany().HasForeignKey(e => e.JobProfileVersionId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<JobProfileVersionCompetency>(entity =>
            {
                entity.ToTable("JobProfileVersionCompetency", table =>
                {
                    table.HasCheckConstraint(
                        "CK_JobProfileVersionCompetency_RequiredLevel",
                        "[RequiredLevel] >= 1 AND [RequiredLevel] <= 5");
                });
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.JobProfileVersionId, e.CompetencyId })
                    .IsUnique()
                    .HasDatabaseName("UX_JobProfileVersionCompetency_VersionCompetency");
                entity.HasIndex(e => e.CompetencyId).HasDatabaseName("IX_JobProfileVersionCompetency_CompetencyId");
                entity.HasOne<JobProfileVersion>().WithMany().HasForeignKey(e => e.JobProfileVersionId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Competency>().WithMany().HasForeignKey(e => e.CompetencyId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EvaluationCycleSnapshot>(entity =>
            {
                entity.ToTable("EvaluationCycleSnapshot");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.TakenAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.TakenBy).HasMaxLength(100);
                entity.HasIndex(e => e.EvaluationCycleId).IsUnique().HasDatabaseName("UX_EvaluationCycleSnapshot_EvaluationCycleId");
                entity.HasIndex(e => e.AggregationPolicyVersionId).HasDatabaseName("IX_EvaluationCycleSnapshot_AggregationPolicyVersionId");
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<AggregationPolicyVersion>().WithMany().HasForeignKey(e => e.AggregationPolicyVersionId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EvaluationCycleEmployeeSnapshot>(entity =>
            {
                entity.ToTable("EvaluationCycleEmployeeSnapshot");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.EffectiveFrom).HasColumnType("datetime2");
                entity.HasIndex(e => new { e.CycleSnapshotId, e.EmployeeId })
                    .IsUnique()
                    .HasDatabaseName("UX_EvaluationCycleEmployeeSnapshot_SnapshotEmployee");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_EvaluationCycleEmployeeSnapshot_EmployeeId");
                entity.HasOne<EvaluationCycleSnapshot>().WithMany().HasForeignKey(e => e.CycleSnapshotId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EmployeeJobAssignment>().WithMany().HasForeignKey(e => e.EmployeeJobAssignmentId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<JobProfileVersion>().WithMany().HasForeignKey(e => e.JobProfileVersionId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.DirectManagerEmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Department>().WithMany().HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EvidenceRequirement>(entity =>
            {
                entity.ToTable("EvidenceRequirement", table =>
                {
                    table.HasCheckConstraint("CK_EvidenceRequirement_MinimumCount", "[MinimumCount] >= 0");
                    table.HasCheckConstraint(
                        "CK_EvidenceRequirement_MaxAgeDays",
                        "[MaxAgeDays] IS NULL OR [MaxAgeDays] >= 0");
                    table.HasCheckConstraint(
                        "CK_EvidenceRequirement_EvidenceType",
                        "[EvidenceType] IS NULL OR [EvidenceType] IN (N'WorkSample', N'ProjectDeliverable', N'MeetingMinutes', N'Document', N'Approval', N'BehavioralExample')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.KpiCode).HasMaxLength(64);
                entity.Property(e => e.CriterionCode).HasMaxLength(64).IsRequired();
                entity.Property(e => e.EvidenceType).HasMaxLength(32);
                entity.Property(e => e.Sensitivity).HasMaxLength(32);
                entity.HasIndex(e => e.JobProfileVersionId).HasDatabaseName("IX_EvidenceRequirement_JobProfileVersionId");
                entity.HasIndex(e => e.CompetencyId).HasDatabaseName("IX_EvidenceRequirement_CompetencyId");
                entity.HasOne<JobProfileVersion>().WithMany().HasForeignKey(e => e.JobProfileVersionId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Competency>().WithMany().HasForeignKey(e => e.CompetencyId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EvidenceRequirementWaiver>(entity =>
            {
                entity.ToTable("EvidenceRequirementWaiver");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.CriterionCode).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Reason).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.WaivedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.WaivedBy).HasMaxLength(100);
                entity.HasIndex(e => new { e.EvaluationCycleId, e.EmployeeId, e.CriterionCode })
                    .IsUnique()
                    .HasDatabaseName("UX_EvidenceRequirementWaiver_CycleEmployeeCriterion");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_EvidenceRequirementWaiver_EmployeeId");
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<CycleGateWaiverEvent>(entity =>
            {
                entity.ToTable("CycleGateWaiverEvent", table =>
                {
                    table.HasCheckConstraint(
                        "CK_CycleGateWaiverEvent_Kind",
                        "[Kind] IN (N'Evidence', N'Kpi', N'InsufficientData')");
                    table.HasCheckConstraint(
                        "CK_CycleGateWaiverEvent_Decision",
                        "[Decision] IN (N'Waived', N'Missing', N'InsufficientData')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Kind).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Decision).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Reason).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.RecordedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.RecordedBy).HasMaxLength(100);
                entity.HasIndex(e => new { e.EvaluationCycleId, e.EmployeeId, e.Kind, e.Code })
                    .HasDatabaseName("IX_CycleGateWaiverEvent_CycleEmployeeKindCode");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_CycleGateWaiverEvent_EmployeeId");
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<AssessmentEvidenceCriterionLink>(entity =>
            {
                entity.ToTable("AssessmentEvidenceCriterionLink");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.CriterionCode).HasMaxLength(64).IsRequired();
                entity.HasIndex(e => new { e.EvidenceId, e.CriterionCode, e.EvaluationCycleId })
                    .IsUnique()
                    .HasDatabaseName("UX_AssessmentEvidenceCriterionLink_EvidenceCriterionCycle");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_AssessmentEvidenceCriterionLink_EmployeeId");
                entity.HasOne<AssessmentEvidence>().WithMany().HasForeignKey(e => e.EvidenceId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<AssessmentEvidenceVerificationEvent>(entity =>
            {
                entity.ToTable("AssessmentEvidenceVerificationEvent", table =>
                {
                    table.HasCheckConstraint(
                        "CK_AssessmentEvidenceVerificationEvent_FromStatus",
                        "[FromStatus] IS NULL OR [FromStatus] IN (N'Pending', N'Verified', N'Rejected')");
                    table.HasCheckConstraint(
                        "CK_AssessmentEvidenceVerificationEvent_ToStatus",
                        "[ToStatus] IN (N'Pending', N'Verified', N'Rejected')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.FromStatus).HasMaxLength(20);
                entity.Property(e => e.ToStatus).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Actor).HasMaxLength(100);
                entity.Property(e => e.OccurredAt).HasColumnType("datetime2").IsRequired();
                entity.HasIndex(e => e.EvidenceId).HasDatabaseName("IX_AssessmentEvidenceVerificationEvent_EvidenceId");
                entity.HasOne<AssessmentEvidence>().WithMany().HasForeignKey(e => e.EvidenceId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<KpiObservation>(entity =>
            {
                entity.ToTable("KpiObservation", table =>
                {
                    table.HasCheckConstraint(
                        "CK_KpiObservation_SourceKind",
                        "[SourceKind] IN (N'Manual', N'Import', N'System')");
                    table.HasCheckConstraint(
                        "CK_KpiObservation_Status",
                        "[Status] IN (N'Missing', N'PendingValidation', N'Verified', N'Rejected', N'Disputed', N'Excluded')");
                    table.HasCheckConstraint("CK_KpiObservation_Period", "[PeriodStart] <= [PeriodEnd]");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.KpiCode).HasMaxLength(64).IsRequired();
                entity.Property(e => e.PeriodStart).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.PeriodEnd).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.RawValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.Unit).HasMaxLength(32);
                entity.Property(e => e.NormalizedValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.SourceKind).HasMaxLength(20).IsRequired();
                entity.Property(e => e.SourceRef).HasMaxLength(200);
                entity.Property(e => e.ObservedAt).HasColumnType("datetime2");
                entity.Property(e => e.RecordedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.RecordedBy).HasMaxLength(100);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired();
                entity.Property(e => e.VerifiedBy).HasMaxLength(100);
                entity.Property(e => e.VerifiedAt).HasColumnType("datetime2");
                entity.HasIndex(e => new { e.EmployeeId, e.EvaluationCycleId })
                    .HasDatabaseName("IX_KpiObservation_EmployeeCycle");
                entity.HasIndex(e => e.Status).HasDatabaseName("IX_KpiObservation_Status");
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<JobProfileVersion>().WithMany().HasForeignKey(e => e.JobProfileVersionId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<JobProfileVersionKpi>().WithMany().HasForeignKey(e => e.JobProfileVersionKpiId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<KpiObservationCorrection>(entity =>
            {
                entity.ToTable("KpiObservationCorrection");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.PreviousRawValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.NewRawValue).HasColumnType("decimal(18,4)");
                entity.Property(e => e.Reason).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.ApprovedBy).HasMaxLength(100);
                entity.Property(e => e.CorrectedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CorrectedBy).HasMaxLength(100);
                entity.HasIndex(e => e.ObservationId).HasDatabaseName("IX_KpiObservationCorrection_ObservationId");
                entity.HasOne<KpiObservation>().WithMany().HasForeignKey(e => e.ObservationId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<DecisionCommittee>(entity =>
            {
                entity.ToTable("DecisionCommittee", table =>
                {
                    table.HasCheckConstraint("CK_DecisionCommittee_Quorum", "[Quorum] >= 1");
                    table.HasCheckConstraint("CK_DecisionCommittee_MinApproveVotes", "[MinApproveVotes] >= 1");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.IsActive).HasDefaultValue(true).IsRequired();
                entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("UX_DecisionCommittee_Code");
            });

            modelBuilder.Entity<DecisionCommitteeMember>(entity =>
            {
                entity.ToTable("DecisionCommitteeMember");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Role).HasMaxLength(32).IsRequired();
                entity.Property(e => e.IsActive).HasDefaultValue(true).IsRequired();
                entity.HasIndex(e => new { e.CommitteeId, e.EmployeeId })
                    .IsUnique()
                    .HasDatabaseName("UX_DecisionCommitteeMember_CommitteeEmployee");
                entity.HasOne<DecisionCommittee>().WithMany().HasForeignKey(e => e.CommitteeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<DecisionCase>(entity =>
            {
                entity.ToTable("DecisionCase", table =>
                {
                    table.HasCheckConstraint(
                        "CK_DecisionCase_CaseType",
                        "[CaseType] IN (N'Promotion', N'Bonus', N'Succession', N'Other')");
                    table.HasCheckConstraint(
                        "CK_DecisionCase_Status",
                        "[Status] IN (N'Pending', N'Approved', N'Rejected', N'Returned')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.CaseType).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired();
                entity.Property(e => e.OpenedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.OpenedBy).HasMaxLength(100);
                entity.Property(e => e.ClosedAt).HasColumnType("datetime2");
                entity.HasIndex(e => e.Status).HasDatabaseName("IX_DecisionCase_Status");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_DecisionCase_EmployeeId");
                entity.HasOne<DecisionCommittee>().WithMany().HasForeignKey(e => e.CommitteeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationAggregate>().WithMany().HasForeignKey(e => e.AggregateId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<DecisionCaseConflict>(entity =>
            {
                entity.ToTable("DecisionCaseConflict");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Reason).HasMaxLength(1000).IsRequired();
                entity.Property(e => e.DeclaredAt).HasColumnType("datetime2").IsRequired();
                entity.HasIndex(e => e.CaseId).HasDatabaseName("IX_DecisionCaseConflict_CaseId");
                entity.HasOne<DecisionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.MemberEmployeeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<DecisionCaseVote>(entity =>
            {
                entity.ToTable("DecisionCaseVote", table =>
                {
                    table.HasCheckConstraint(
                        "CK_DecisionCaseVote_Vote",
                        "[Vote] IN (N'Approve', N'Reject', N'Abstain')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Vote).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Reason).HasMaxLength(1000);
                entity.Property(e => e.VotedAt).HasColumnType("datetime2").IsRequired();
                entity.HasIndex(e => new { e.CaseId, e.MemberEmployeeId })
                    .IsUnique()
                    .HasDatabaseName("UX_DecisionCaseVote_CaseMember");
                entity.HasOne<DecisionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.MemberEmployeeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<DecisionCaseMinutes>(entity =>
            {
                entity.ToTable("DecisionCaseMinutes");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Body).IsRequired();
                entity.Property(e => e.RecordedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.RecordedBy).HasMaxLength(100);
                entity.HasIndex(e => e.CaseId).HasDatabaseName("IX_DecisionCaseMinutes_CaseId");
                entity.HasOne<DecisionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<EvaluationCycleEvent>(entity =>
            {
                entity.ToTable("EvaluationCycleEvent");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.FromStatus).HasMaxLength(20);
                entity.Property(e => e.ToStatus).HasMaxLength(20).IsRequired();
                entity.Property(e => e.Reason).HasMaxLength(1000);
                entity.Property(e => e.Actor).HasMaxLength(100);
                entity.Property(e => e.OccurredAt).HasColumnType("datetime2").IsRequired();
                entity.HasIndex(e => e.EvaluationCycleId).HasDatabaseName("IX_EvaluationCycleEvent_EvaluationCycleId");
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<ShadowPayScenario>(entity =>
            {
                entity.ToTable("ShadowPayScenario");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Code).HasMaxLength(64).IsRequired();
                entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
                entity.Property(e => e.PolicyFingerprint).HasMaxLength(128);
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("UX_ShadowPayScenario_Code");
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Department>().WithMany().HasForeignKey(e => e.TargetDepartmentId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<ShadowPayScenarioEmployee>(entity =>
            {
                entity.ToTable("ShadowPayScenarioEmployee", table =>
                {
                    table.HasCheckConstraint(
                        "CK_ShadowPayScenarioEmployee_InputScoreSource",
                        "[InputScoreSource] IS NULL OR [InputScoreSource] IN (N'LatestAttempt', N'PublishedAggregate')");
                });
                entity.HasKey(e => e.Id);
                entity.Property(e => e.InputScoreSource).HasMaxLength(32);
                entity.Property(e => e.CurrentSalary).HasColumnType("decimal(18,0)");
                entity.Property(e => e.SimulatedTotal).HasColumnType("decimal(18,0)");
                entity.Property(e => e.Delta).HasColumnType("decimal(18,0)");
                entity.HasIndex(e => new { e.ScenarioId, e.EmployeeId })
                    .IsUnique()
                    .HasDatabaseName("UX_ShadowPayScenarioEmployee_ScenarioEmployee");
                entity.HasOne<ShadowPayScenario>().WithMany().HasForeignKey(e => e.ScenarioId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
            });

            modelBuilder.Entity<AssessmentQualityFlag>(entity =>
            {
                entity.ToTable("AssessmentQualityFlag");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.FlagType).HasMaxLength(32).IsRequired();
                entity.Property(e => e.Detail).HasMaxLength(2000);
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired();
                entity.Property(e => e.CreatedAt).HasColumnType("datetime2").IsRequired();
                entity.Property(e => e.ResolvedAt).HasColumnType("datetime2");
                entity.Property(e => e.ResolvedBy).HasMaxLength(100);
                entity.Property(e => e.ResolutionReason).HasMaxLength(1000);
                entity.HasIndex(e => e.Status).HasDatabaseName("IX_AssessmentQualityFlag_Status");
                entity.HasIndex(e => e.EmployeeId).HasDatabaseName("IX_AssessmentQualityFlag_EmployeeId");
                entity.HasOne<AssessmentAttempt>().WithMany().HasForeignKey(e => e.AttemptId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.NoAction);
                entity.HasOne<EvaluationCycle>().WithMany().HasForeignKey(e => e.EvaluationCycleId).OnDelete(DeleteBehavior.NoAction);
            });
        }
    }
}
