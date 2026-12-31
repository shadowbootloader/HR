using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HR.Tests;

/// <summary>
/// Offline regression coverage for SQL script limits, upgrade-tail completeness,
/// Geo.Level mapping, and employee/compensation transaction sharing.
/// </summary>
public class SqlUpgradeAndCompensationRegressionTests
{
    private static readonly Regex LengthPattern = new(
        @"\[?(?<kind>n?varchar)\]?\s*\(\s*(?<len>max|\d+)\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    [Fact]
    public void DbScript_HasNoNvarcharOrVarcharLengthAboveSqlServerLimit()
    {
        var script = ReadDbScript();
        var violations = new List<string>();
        var line = 1;
        foreach (var raw in script.Split('\n'))
        {
            var text = raw.TrimEnd('\r');
            foreach (Match match in LengthPattern.Matches(text))
            {
                var kind = match.Groups["kind"].Value;
                var lenText = match.Groups["len"].Value;
                if (lenText.Equals("max", StringComparison.OrdinalIgnoreCase))
                    continue;
                var length = int.Parse(lenText);
                var limit = kind.StartsWith("n", StringComparison.OrdinalIgnoreCase) ? 4000 : 8000;
                if (length > limit)
                    violations.Add($"line {line}: {kind}({length}) exceeds {limit}");
            }
            line++;
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
        Assert.DoesNotContain("[nvarchar](8000)", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[BreakdownJson] [nvarchar](max)", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[PreviousBreakdownJson] [nvarchar](max)", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[NewBreakdownJson] [nvarchar](max)", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FreshCreateAndUpgradeTail_CoverEveryEfTableAndColumn()
    {
        using var db = CreateModelContext();
        var ef = ReadEfSchema(db);
        var script = ReadDbScript();
        var tailStart = FindUpgradeTailStart(script);
        var createPart = script[..tailStart];
        var tail = script[tailStart..];

        var fresh = ParseCreateTables(script);
        foreach (var added in ParseAddedColumns(script))
        {
            if (!fresh.TryGetValue(added.Table, out var cols))
            {
                cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                fresh[added.Table] = cols;
            }
            cols.Add(added.Column);
        }
        AssertCoversEf(ef, fresh, "fresh create");

        var upgraded = CloneSchema(OriginalCreateColumns);
        MergeSchema(upgraded, ParseCreateTables(tail));
        foreach (var added in ParseAddedColumns(tail))
        {
            if (!upgraded.TryGetValue(added.Table, out var cols))
            {
                cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                upgraded[added.Table] = cols;
            }
            cols.Add(added.Column);
        }

        AssertCoversEf(ef, upgraded, "old schema plus upgrade tail");

        Assert.Contains("LevelComparisonBasis", upgraded["Assessment"]);
        Assert.Contains("MinInclusive", upgraded["AssessmentLevel"]);
        Assert.Contains("MaxInclusive", upgraded["AssessmentLevel"]);
        Assert.Contains("CK_Assessment_LevelComparisonBasis", tail, StringComparison.Ordinal);
        Assert.Contains("DF_Assessment_LevelComparisonBasis", tail, StringComparison.Ordinal);
        Assert.Contains("DF_AssessmentLevel_MinInclusive", tail, StringComparison.Ordinal);
        Assert.Contains("DF_AssessmentLevel_MaxInclusive", tail, StringComparison.Ordinal);

        // Current CREATE TABLE already includes the later assessment columns.
        var currentCreate = ParseCreateTables(createPart);
        Assert.Contains("LevelComparisonBasis", currentCreate["Assessment"]);
        Assert.Contains("MinInclusive", currentCreate["AssessmentLevel"]);
        Assert.Contains("MaxInclusive", currentCreate["AssessmentLevel"]);
    }

    [Fact]
    public void DbScript_GuardsAgainstSecondRun_AndStaysSafeForTestFixtures()
    {
        var script = ReadDbScript();
        var topGuardIndex = script.IndexOf("IF DB_ID(N'Personnel') IS NOT NULL", StringComparison.Ordinal);
        var createDbIndex = script.IndexOf("CREATE DATABASE [Personnel]", StringComparison.Ordinal);
        var sysDbGuardIndex = script.IndexOf("IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')", StringComparison.Ordinal);
        var schemaGuardIndex = script.IndexOf("SCHEMA_ID(N'world') IS NOT NULL", StringComparison.Ordinal);
        var createSchemaIndex = script.IndexOf("CREATE SCHEMA [world]", StringComparison.Ordinal);

        Assert.True(topGuardIndex > 0 && topGuardIndex < createDbIndex, "Top-level DB_ID guard must precede CREATE DATABASE.");
        Assert.True(sysDbGuardIndex > createDbIndex && sysDbGuardIndex < createSchemaIndex, "System-database guard must precede CREATE SCHEMA [world].");
        Assert.True(schemaGuardIndex > sysDbGuardIndex && schemaGuardIndex < createSchemaIndex, "Existing-schema guard must precede CREATE SCHEMA [world].");
        Assert.DoesNotContain("SET NOEXEC OFF;", script[topGuardIndex..createSchemaIndex], StringComparison.Ordinal);
        Assert.Contains("SET NOEXEC ON;", script[topGuardIndex..createDbIndex], StringComparison.Ordinal);
        Assert.Contains("SET NOEXEC ON;", script[sysDbGuardIndex..createSchemaIndex], StringComparison.Ordinal);
        Assert.Contains("SET NOEXEC OFF;", script[createSchemaIndex..], StringComparison.Ordinal);

        var batches = SqlFixtureSafety.PrepareExecutableSchemaBatches(script);
        Assert.NotEmpty(batches);
        Assert.DoesNotContain(batches, b => b.Contains("IF DB_ID(N'Personnel')", StringComparison.Ordinal));
        Assert.Contains(batches, b => b.Contains("IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')", StringComparison.Ordinal));
        foreach (var batch in batches)
            SqlFixtureSafety.AssertSchemaSqlIsSafe(batch);
    }

    [Fact]
    public void DbUpgradeScript_CoversEveryEfTableAndColumn_HasGuards_AndIsAtomic()
    {
        var root = FindRepoRoot();
        var dbDir = Path.Combine(root, "HR", "DB");
        var sqlFiles = Directory.GetFiles(dbDir, "*.sql").Select(Path.GetFileName).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(new[] { "DbScript.sql", "DbUpgrade.sql" }, sqlFiles);

        var upgradePath = Path.Combine(dbDir, "DbUpgrade.sql");
        var script = File.ReadAllText(upgradePath);

        var violations = new List<string>();
        var line = 1;
        foreach (var raw in script.Split('\n'))
        {
            var text = raw.TrimEnd('\r');
            foreach (Match match in LengthPattern.Matches(text))
            {
                var kind = match.Groups["kind"].Value;
                var lenText = match.Groups["len"].Value;
                if (lenText.Equals("max", StringComparison.OrdinalIgnoreCase))
                    continue;
                var length = int.Parse(lenText);
                var limit = kind.StartsWith("n", StringComparison.OrdinalIgnoreCase) ? 4000 : 8000;
                if (length > limit)
                    violations.Add($"line {line}: {kind}({length}) exceeds {limit}");
            }
            line++;
        }
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));

        Assert.Contains("TAKE A FULL DATABASE BACKUP", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("5a2935d3f88074a3aec1db6c53547ee6931620d3", script, StringComparison.Ordinal);
        Assert.Contains("N'master', N'model', N'msdb', N'tempdb'", script, StringComparison.Ordinal);
        Assert.Contains("CK_Department_NotSelfParent", script, StringComparison.Ordinal);
        Assert.Contains("SET XACT_ABORT ON;", script, StringComparison.Ordinal);
        Assert.Contains("BEGIN TRANSACTION;", script, StringComparison.Ordinal);
        Assert.Contains("COMMIT TRANSACTION;", script, StringComparison.Ordinal);
        Assert.Contains("ROLLBACK TRANSACTION;", script, StringComparison.Ordinal);
        Assert.Contains("THROW;", script, StringComparison.Ordinal);
        Assert.Contains("VALUES (1, 1, 0)", script, StringComparison.Ordinal);
        Assert.DoesNotContain("FeatureEnabled = 1", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FeatureEnabled] = 1", script, StringComparison.OrdinalIgnoreCase);

        var txStart = script.IndexOf("BEGIN TRANSACTION;", StringComparison.Ordinal);
        var txEnd = script.IndexOf("END CATCH;", txStart, StringComparison.Ordinal);
        Assert.True(txStart > 0 && txEnd > txStart);
        var txBody = script[txStart..txEnd];
        Assert.DoesNotMatch(@"^\s*GO\s*$", txBody);

        using var db = CreateModelContext();
        var ef = ReadEfSchema(db);
        var unescaped = script.Replace("''", "'");
        var upgraded = CloneSchema(OriginalCreateColumns);
        MergeSchema(upgraded, ParseCreateTables(unescaped));
        foreach (var added in ParseAddedColumns(unescaped))
        {
            if (!upgraded.TryGetValue(added.Table, out var cols))
            {
                cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                upgraded[added.Table] = cols;
            }
            cols.Add(added.Column);
        }
        AssertCoversEf(ef, upgraded, "old schema plus DbUpgrade.sql");
    }

    [SkippableFact]
    public async Task SqlUpgrade_AppliedTwice_KeepsSalaryAndScores_LeavesNewColumnsNull_AndFeatureDisabled()
    {
        Skip.If(
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SqlFixtureSafety.LegacyConnectionVariable)),
            "HR_TEST_SQL is unset; SQL upgrade regression is skipped.");

        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        Skip.IfNot(fixture.IsAvailable, fixture.SkipReason ?? "SQL fixture is not available.");
        SqlFixtureSafety.AssertTestConnectionString(fixture.TestConnection, SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.DoesNotContain("Personnel", fixture.TestConnection, StringComparison.OrdinalIgnoreCase);

        try
        {
            var salary = 123456789m;
            var score = 81.5d;
            var employeeId = Guid.NewGuid();
            var assessmentId = Guid.NewGuid();
            var attemptId = Guid.NewGuid();
            var profileId = Guid.NewGuid();
            var kpiId = Guid.NewGuid();
            var kpiWeight = 37.5000m;
            var kpiTarget = 12.2500m;
            var kpiMin = 4.0000m;
            var kpiMax = 20.0000m;
            await SeedSalaryAndScoreAsync(
                fixture.TestConnection,
                employeeId,
                assessmentId,
                attemptId,
                profileId,
                kpiId,
                salary,
                score,
                kpiWeight,
                kpiTarget,
                kpiMin,
                kpiMax);

            await DropWpDbObjectsAsync(fixture.TestConnection);
            await AssertWpDbObjectsAreGoneAsync(fixture.TestConnection);

            await ExecuteUpgradeAsync(fixture.TestConnection);
            await AssertUpgradeStateAsync(
                fixture.TestConnection, employeeId, attemptId, kpiId, salary, score, kpiWeight, kpiTarget, kpiMin, kpiMax);

            await ExecuteUpgradeAsync(fixture.TestConnection);
            await AssertUpgradeStateAsync(
                fixture.TestConnection, employeeId, attemptId, kpiId, salary, score, kpiWeight, kpiTarget, kpiMin, kpiMax);
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    private static async Task DropWpDbObjectsAsync(string connectionString)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync();
        var sql = """
            DECLARE @sql nvarchar(max) = N'';
            SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(fk.parent_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(fk.parent_object_id))
                + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';'
            FROM sys.foreign_keys fk
            WHERE OBJECT_NAME(fk.parent_object_id) IN (
                    N'AggregationPolicy', N'AggregationPolicyVersion', N'AggregationPolicySourceWeight',
                    N'EvaluationSourceResult', N'EvaluationAggregate', N'EvaluationAggregateComponent',
                    N'JobProfileVersion', N'JobProfileVersionKpi', N'JobProfileVersionCompetency',
                    N'EvaluationCycleSnapshot', N'EvaluationCycleEmployeeSnapshot', N'EvidenceRequirement',
                    N'EvidenceRequirementWaiver', N'CycleGateWaiverEvent',
                    N'AssessmentEvidenceCriterionLink', N'AssessmentEvidenceVerificationEvent',
                    N'KpiObservation', N'KpiObservationCorrection', N'DecisionCommittee',
                    N'DecisionCommitteeMember', N'DecisionCase', N'DecisionCaseConflict',
                    N'DecisionCaseVote', N'DecisionCaseMinutes', N'EvaluationCycleEvent',
                    N'ShadowPayScenario', N'ShadowPayScenarioEmployee', N'AssessmentQualityFlag')
               OR OBJECT_NAME(fk.referenced_object_id) IN (
                    N'AggregationPolicy', N'AggregationPolicyVersion', N'AggregationPolicySourceWeight',
                    N'EvaluationSourceResult', N'EvaluationAggregate', N'EvaluationAggregateComponent',
                    N'JobProfileVersion', N'JobProfileVersionKpi', N'JobProfileVersionCompetency',
                    N'EvaluationCycleSnapshot', N'EvaluationCycleEmployeeSnapshot', N'EvidenceRequirement',
                    N'EvidenceRequirementWaiver', N'CycleGateWaiverEvent',
                    N'AssessmentEvidenceCriterionLink', N'AssessmentEvidenceVerificationEvent',
                    N'KpiObservation', N'KpiObservationCorrection', N'DecisionCommittee',
                    N'DecisionCommitteeMember', N'DecisionCase', N'DecisionCaseConflict',
                    N'DecisionCaseVote', N'DecisionCaseMinutes', N'EvaluationCycleEvent',
                    N'ShadowPayScenario', N'ShadowPayScenarioEmployee', N'AssessmentQualityFlag')
               OR fk.name IN (
                    N'FK_EvaluationCycle_AggregationPolicyVersion_AggregationPolicyVersionId',
                    N'FK_EvaluationCycle_EvaluationCycleSnapshot_SnapshotId',
                    N'FK_AssessmentAttempt_AppUser_RecordedByUserId',
                    N'FK_AssessmentEvidence_EvaluationCycle_EvaluationCycleId',
                    N'FK_AssessmentEvidence_JobProfileVersion_JobProfileVersionId',
                    N'FK_EmployeeSupplement_Employee_MatrixManagerEmployeeId');
            IF LEN(@sql) > 0 EXEC sp_executesql @sql;

            DECLARE @tables TABLE (Name sysname);
            INSERT INTO @tables (Name) VALUES
                (N'AssessmentQualityFlag'), (N'ShadowPayScenarioEmployee'), (N'ShadowPayScenario'),
                (N'EvaluationCycleEvent'), (N'DecisionCaseMinutes'), (N'DecisionCaseVote'),
                (N'DecisionCaseConflict'), (N'DecisionCase'), (N'DecisionCommitteeMember'),
                (N'DecisionCommittee'), (N'KpiObservationCorrection'), (N'KpiObservation'),
                (N'AssessmentEvidenceVerificationEvent'), (N'AssessmentEvidenceCriterionLink'),
                (N'CycleGateWaiverEvent'), (N'EvidenceRequirementWaiver'), (N'EvidenceRequirement'), (N'EvaluationAggregateComponent'), (N'EvaluationAggregate'),
                (N'EvaluationSourceResult'), (N'EvaluationCycleEmployeeSnapshot'),
                (N'EvaluationCycleSnapshot'), (N'JobProfileVersionCompetency'),
                (N'JobProfileVersionKpi'), (N'JobProfileVersion'),
                (N'AggregationPolicySourceWeight'), (N'AggregationPolicyVersion'), (N'AggregationPolicy');
            DECLARE @name sysname;
            DECLARE c CURSOR FOR SELECT Name FROM @tables;
            OPEN c;
            FETCH NEXT FROM c INTO @name;
            WHILE @@FETCH_STATUS = 0
            BEGIN
                IF OBJECT_ID(N'dbo.' + @name, N'U') IS NOT NULL
                    EXEC(N'DROP TABLE [dbo].[' + @name + N']');
                FETCH NEXT FROM c INTO @name;
            END
            CLOSE c; DEALLOCATE c;

            DECLARE @drop nvarchar(max) = N'';
            SELECT @drop += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(parent_object_id))
                + N' DROP CONSTRAINT ' + QUOTENAME(name) + N';'
            FROM sys.check_constraints
            WHERE name IN (
                N'CK_EvaluationCycle_LifecycleStatus',
                N'CK_EvaluationCycle_AppealDeadlineDays',
                N'CK_AssessmentEvidence_ContentVersion');
            SELECT @drop += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(parent_object_id))
                + N' DROP CONSTRAINT ' + QUOTENAME(name) + N';'
            FROM sys.default_constraints
            WHERE name = N'DF_AssessmentEvidence_ContentVersion';
            SELECT @drop += N'DROP INDEX ' + QUOTENAME(i.name) + N' ON ' + QUOTENAME(OBJECT_SCHEMA_NAME(i.object_id)) + N'.' + QUOTENAME(OBJECT_NAME(i.object_id)) + N';'
            FROM sys.indexes i
            WHERE i.name IN (
                N'IX_EvaluationCycle_AggregationPolicyVersionId',
                N'IX_EvaluationCycle_SnapshotId',
                N'IX_AssessmentAttempt_RecordedByUserId',
                N'IX_AssessmentEvidence_EvaluationCycleId',
                N'IX_AssessmentEvidence_JobProfileVersionId',
                N'IX_EmployeeSupplement_MatrixManagerEmployeeId');
            IF LEN(@drop) > 0 EXEC sp_executesql @drop;

            IF COL_LENGTH(N'dbo.EvaluationCycle', N'SnapshotId') IS NOT NULL ALTER TABLE dbo.EvaluationCycle DROP COLUMN SnapshotId;
            IF COL_LENGTH(N'dbo.EvaluationCycle', N'LifecycleStatus') IS NOT NULL ALTER TABLE dbo.EvaluationCycle DROP COLUMN LifecycleStatus;
            IF COL_LENGTH(N'dbo.EvaluationCycle', N'AggregationPolicyVersionId') IS NOT NULL ALTER TABLE dbo.EvaluationCycle DROP COLUMN AggregationPolicyVersionId;
            IF COL_LENGTH(N'dbo.EvaluationCycle', N'AppealDeadlineDays') IS NOT NULL ALTER TABLE dbo.EvaluationCycle DROP COLUMN AppealDeadlineDays;
            IF COL_LENGTH(N'dbo.AssessmentAttempt', N'ResponseDisposition') IS NOT NULL ALTER TABLE dbo.AssessmentAttempt DROP COLUMN ResponseDisposition;
            IF COL_LENGTH(N'dbo.AssessmentAttempt', N'RecordedByUserId') IS NOT NULL ALTER TABLE dbo.AssessmentAttempt DROP COLUMN RecordedByUserId;
            IF COL_LENGTH(N'dbo.AssessmentEvidence', N'EvaluationCycleId') IS NOT NULL ALTER TABLE dbo.AssessmentEvidence DROP COLUMN EvaluationCycleId;
            IF COL_LENGTH(N'dbo.AssessmentEvidence', N'JobProfileVersionId') IS NOT NULL ALTER TABLE dbo.AssessmentEvidence DROP COLUMN JobProfileVersionId;
            IF COL_LENGTH(N'dbo.AssessmentEvidence', N'CriterionCode') IS NOT NULL ALTER TABLE dbo.AssessmentEvidence DROP COLUMN CriterionCode;
            IF COL_LENGTH(N'dbo.AssessmentEvidence', N'ContentVersion') IS NOT NULL ALTER TABLE dbo.AssessmentEvidence DROP COLUMN ContentVersion;
            IF COL_LENGTH(N'dbo.EmployeeSupplement', N'MatrixManagerEmployeeId') IS NOT NULL ALTER TABLE dbo.EmployeeSupplement DROP COLUMN MatrixManagerEmployeeId;
            IF COL_LENGTH(N'dbo.AssessmentAppeal', N'DeadlineAt') IS NOT NULL ALTER TABLE dbo.AssessmentAppeal DROP COLUMN DeadlineAt;
            """;
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task SeedSalaryAndScoreAsync(
        string connectionString,
        Guid employeeId,
        Guid assessmentId,
        Guid attemptId,
        Guid profileId,
        Guid kpiId,
        decimal salary,
        double score,
        decimal kpiWeight,
        decimal kpiTarget,
        decimal kpiMin,
        decimal kpiMax)
    {
        await using var db = new PersonnelDbContext(new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(connectionString, sql => sql.UseHierarchyId())
            .Options);

        // Fixture schema skips operational INSERT batches, but keeps lookup seeds.
        // Gender 2, MaritalStatus 1, InsuranceType 1, and CooperationType 1 are in DbScript.sql.
        Assert.True(await db.Genders.AnyAsync(item => item.GenderId == 2));
        Assert.True(await db.MaritalStatuses.AnyAsync(item => item.MaritalStatusId == 1));
        Assert.True(await db.InsuranceTypes.AnyAsync(item => item.InsuranceTypeId == 1));
        Assert.True(await db.CooperationTypes.AnyAsync(item => item.CooperationTypeId == 1));

        var digits = new string(employeeId.ToString("N").Where(char.IsDigit).ToArray());
        var nationalCode = ("0099" + digits + "000000").Substring(0, 10);

        db.Employees.Add(new Employee
        {
            EmployeeId = employeeId,
            FirstName = "ارتقا",
            LastName = "حقوق",
            FatherName = "آزمون",
            NationalCode = nationalCode,
            BirthCertificateNumber = "1",
            BirthDate = new DateTime(1990, 1, 1),
            IssueDate = new DateTime(1990, 1, 2),
            Email = nationalCode + "@example.com",
            InsuranceNumber = "1234567890",
            ChildrenCount = 0,
            IsDeleted = false,
            GenderId = 2,
            MaritalStatusId = 1,
            MilitaryStatusId = null,
            ExemptionTypeId = null,
            ExemptionReasonId = null
        });
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employeeId,
            PositionTitle = "کارشناس",
            PersonnelCode = "UPG-" + employeeId.ToString("N")[..6],
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2020, 1, 1),
            Salary = salary
        });
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "upg-" + assessmentId.ToString("N")[..8],
            Title = "ارتقا",
            Category = "عمومی",
            ScoringMode = "weightedSum",
            CreatedAt = DateTime.UtcNow
        });
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow,
            SubmittedAt = DateTime.UtcNow,
            TotalScore = score
        });
        db.JobProfiles.Add(new JobProfile
        {
            Id = profileId,
            Code = "upg-" + profileId.ToString("N")[..8],
            Title = "شناسنامه ارتقا",
            JobFamily = JobFamilies.Administrative,
            CareerTrack = CareerTracks.Specialist,
            Level = 1,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.JobProfileKpis.Add(new JobProfileKpi
        {
            Id = kpiId,
            JobProfileId = profileId,
            Code = "KPI1",
            Title = "شاخص ارتقا",
            Dimension = JobProfileKpiDimensions.Quantity,
            WeightPercent = kpiWeight,
            TargetValue = kpiTarget,
            MinAcceptableValue = kpiMin,
            MaxScoreValue = kpiMax,
            MissingDataPolicy = JobProfileMissingDataPolicies.Zero
        });
        await db.SaveChangesAsync();
    }

    private static async Task AssertWpDbObjectsAreGoneAsync(string connectionString)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                CASE WHEN OBJECT_ID(N'dbo.AggregationPolicy', N'U') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN OBJECT_ID(N'dbo.JobProfileVersion', N'U') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN OBJECT_ID(N'dbo.EvaluationCycleSnapshot', N'U') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN OBJECT_ID(N'dbo.KpiObservation', N'U') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN OBJECT_ID(N'dbo.AssessmentEvidenceVerificationEvent', N'U') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN COL_LENGTH(N'dbo.AssessmentAttempt', N'RecordedByUserId') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN COL_LENGTH(N'dbo.AssessmentAttempt', N'ResponseDisposition') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN COL_LENGTH(N'dbo.EmployeeSupplement', N'MatrixManagerEmployeeId') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN COL_LENGTH(N'dbo.EvaluationCycle', N'SnapshotId') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN COL_LENGTH(N'dbo.AssessmentEvidence', N'ContentVersion') IS NULL THEN 0 ELSE 1 END
              + CASE WHEN COL_LENGTH(N'dbo.AssessmentAppeal', N'DeadlineAt') IS NULL THEN 0 ELSE 1 END
            """;
        Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    private static async Task ExecuteUpgradeAsync(string connectionString)
    {
        var script = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "DB", "DbUpgrade.sql"));
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var batch in SplitUpgradeBatches(script))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = batch;
            command.CommandTimeout = 120;
            await command.ExecuteNonQueryAsync();
        }
    }

    private static IEnumerable<string> SplitUpgradeBatches(string script)
    {
        var parts = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        foreach (var part in parts)
        {
            if (!string.IsNullOrWhiteSpace(part))
                yield return part;
        }
    }

    private static async Task AssertUpgradeStateAsync(
        string connectionString,
        Guid employeeId,
        Guid attemptId,
        Guid kpiId,
        decimal salary,
        double score,
        decimal kpiWeight,
        decimal kpiTarget,
        decimal kpiMin,
        decimal kpiMax)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync();

        await using (var salaryCmd = connection.CreateCommand())
        {
            salaryCmd.CommandText = "SELECT Salary FROM dbo.EmployeeSupplement WHERE EmployeeId = @id";
            salaryCmd.Parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@id", employeeId));
            Assert.Equal(salary, Convert.ToDecimal(await salaryCmd.ExecuteScalarAsync()));
        }

        await using (var scoreCmd = connection.CreateCommand())
        {
            scoreCmd.CommandText = "SELECT TotalScore FROM dbo.AssessmentAttempt WHERE AttemptId = @id";
            scoreCmd.Parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@id", attemptId));
            Assert.Equal(score, Convert.ToDouble(await scoreCmd.ExecuteScalarAsync()));
        }

        await using (var kpiCmd = connection.CreateCommand())
        {
            kpiCmd.CommandText = """
                SELECT WeightPercent, TargetValue, MinAcceptableValue, MaxScoreValue
                FROM dbo.JobProfileKpi
                WHERE Id = @id
                """;
            kpiCmd.Parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@id", kpiId));
            await using var reader = await kpiCmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(kpiWeight, reader.GetDecimal(0));
            Assert.Equal(kpiTarget, reader.GetDecimal(1));
            Assert.Equal(kpiMin, reader.GetDecimal(2));
            Assert.Equal(kpiMax, reader.GetDecimal(3));
        }

        await using (var nullCmd = connection.CreateCommand())
        {
            nullCmd.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM dbo.AssessmentAttempt WHERE AttemptId = @attempt AND (ResponseDisposition IS NOT NULL OR RecordedByUserId IS NOT NULL))
                  + (SELECT COUNT(*) FROM dbo.EmployeeSupplement WHERE EmployeeId = @employee AND MatrixManagerEmployeeId IS NOT NULL)
                """;
            nullCmd.Parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@attempt", attemptId));
            nullCmd.Parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@employee", employeeId));
            Assert.Equal(0, Convert.ToInt32(await nullCmd.ExecuteScalarAsync()));
        }

        await using (var featureCmd = connection.CreateCommand())
        {
            featureCmd.CommandText = "SELECT FeatureEnabled FROM dbo.DocumentStorageControl WHERE Id = 1";
            Assert.False(Convert.ToBoolean(await featureCmd.ExecuteScalarAsync()));
        }
    }

    [Fact]
    public void GeoLevel_MapsIntClrToSqlSmallInt()
    {
        using var db = CreateModelContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Geo));
        Assert.NotNull(entity);
        var level = entity!.FindProperty(nameof(Geo.Level));
        Assert.NotNull(level);
        Assert.Equal(typeof(short), level!.ClrType);
        Assert.Equal("smallint", level.GetColumnType());
        Assert.Equal("[Node].[GetLevel]()", level.GetComputedColumnSql());
    }

    [Fact]
    public void CompensationJsonMappings_UseNvarcharMaxWithoutLegacyLength()
    {
        using var db = CreateModelContext();
        var model = db.GetService<IDesignTimeModel>().Model;
        AssertNvarcharMax(model, typeof(EmployeeCompensationSnapshot), nameof(EmployeeCompensationSnapshot.BreakdownJson));
        AssertNvarcharMax(model, typeof(CompensationAdjustmentLog), nameof(CompensationAdjustmentLog.PreviousBreakdownJson));
        AssertNvarcharMax(model, typeof(CompensationAdjustmentLog), nameof(CompensationAdjustmentLog.NewBreakdownJson));
    }

    [Fact]
    public void EmployeeWritePaths_CheckCompensationSchemaBeforeStartingTheTransaction()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Data", "EmployeeService.cs"));
        AssertSchemaCheckBeforeBegin(source, "private async Task CommitCreateAsync");
        AssertSchemaCheckBeforeBegin(source, "private async Task CommitUpdateAsync");

        var create = Slice(source, "public async Task<Employee> CreateAsync(Employee employee)", "private async Task CommitCreateAsync");
        Assert.True(create.IndexOf("IsSchemaReadyAsync", StringComparison.Ordinal) < create.IndexOf("BeginTransactionAsync", StringComparison.Ordinal));
        Assert.True(create.IndexOf("AfterEmployeeChangeAsync", StringComparison.Ordinal) < create.LastIndexOf("CommitAsync", StringComparison.Ordinal));
        Assert.DoesNotContain("AfterEmployeeChangeAsync", Slice(source, "EncryptedAudit.Info(\"Data.Employee\", \"Create\"", "private async Task CommitCreateAsync"));

        var update = Slice(source, "private async Task<Employee> UpdateCoreAsync(Employee employee)", "private async Task CommitUpdateAsync");
        Assert.True(update.IndexOf("IsSchemaReadyAsync", StringComparison.Ordinal) < update.IndexOf("BeginTransactionAsync", StringComparison.Ordinal));
        Assert.True(update.LastIndexOf("AfterEmployeeChangeAsync", StringComparison.Ordinal) < update.LastIndexOf("CommitAsync", StringComparison.Ordinal));
    }

    private static void AssertSchemaCheckBeforeBegin(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var body = source[start..];
        var begin = body.IndexOf("BeginTransactionAsync", StringComparison.Ordinal);
        Assert.True(begin >= 0, signature + " must begin a transaction.");
        var caller = signature.Contains("Create", StringComparison.Ordinal) ? "CommitCreateAsync(employee, plan, compensationReady)" : "CommitUpdateAsync(existing, journalPlan, compensationReady)";
        Assert.Contains("IsSchemaReadyAsync", source);
        Assert.Contains(caller, source);
        Assert.True(source.IndexOf("IsSchemaReadyAsync", StringComparison.Ordinal) < source.IndexOf(caller, StringComparison.Ordinal));
    }

    private static void AssertNvarcharMax(IModel model, Type clr, string propertyName)
    {
        var property = model.FindEntityType(clr)!.FindProperty(propertyName)!;
        Assert.Equal("nvarchar(max)", property.GetColumnType());
        Assert.Null(property.GetMaxLength());
    }

    private static void AssertCoversEf(
        Dictionary<string, HashSet<string>> ef,
        Dictionary<string, HashSet<string>> sql,
        string path)
    {
        var missing = new List<string>();
        foreach (var (table, columns) in ef)
        {
            if (!sql.TryGetValue(table, out var have))
            {
                missing.Add(path + " missing table " + table);
                continue;
            }

            foreach (var column in columns)
            {
                if (!have.Contains(column))
                    missing.Add(path + " missing " + table + "." + column);
            }
        }

        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing));
    }

    private static Dictionary<string, HashSet<string>> ReadEfSchema(PersonnelDbContext db)
    {
        var model = db.GetService<IDesignTimeModel>().Model;
        var schema = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entity in model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (string.IsNullOrWhiteSpace(table) || entity.IsOwned())
                continue;
            if (!schema.TryGetValue(table, out var cols))
            {
                cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                schema[table] = cols;
            }

            foreach (var property in entity.GetProperties())
            {
                var column = property.GetColumnName();
                if (!string.IsNullOrWhiteSpace(column))
                    cols.Add(column);
            }
        }

        return schema;
    }

    private static Dictionary<string, HashSet<string>> ParseCreateTables(string sql)
    {
        var tables = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var pattern = new Regex(@"CREATE TABLE \[dbo\]\.\[(?<table>[^\]]+)\]\s*\(", RegexOptions.IgnoreCase);
        foreach (Match match in pattern.Matches(sql))
        {
            var table = match.Groups["table"].Value;
            var start = match.Index + match.Length;
            var depth = 1;
            var i = start;
            while (i < sql.Length && depth > 0)
            {
                if (sql[i] == '(') depth++;
                else if (sql[i] == ')') depth--;
                i++;
            }

            var body = sql[start..(i - 1)];
            if (!tables.TryGetValue(table, out var cols))
            {
                cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                tables[table] = cols;
            }

            foreach (var raw in body.Split('\n'))
            {
                var line = raw.Trim().TrimEnd(',');
                if (line.Length == 0 || line.StartsWith("CONSTRAINT", StringComparison.OrdinalIgnoreCase))
                    continue;
                var column = Regex.Match(line, @"^\[(?<column>[^\]]+)\]\s+(\[|AS\b)", RegexOptions.IgnoreCase);
                if (column.Success)
                    cols.Add(column.Groups["column"].Value);
            }
        }

        return tables;
    }

    private static List<(string Table, string Column)> ParseAddedColumns(string tail)
    {
        var added = new List<(string Table, string Column)>();
        foreach (Match match in Regex.Matches(tail, @"COL_LENGTH\(N'dbo\.(?<table>[^']+)', N'(?<column>[^']+)'\)", RegexOptions.IgnoreCase))
            added.Add((match.Groups["table"].Value, match.Groups["column"].Value));
        foreach (Match match in Regex.Matches(tail, @"ALTER TABLE \[dbo\]\.\[(?<table>[^\]]+)\]\s+ADD \[(?<column>[^\]]+)\]", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            added.Add((match.Groups["table"].Value, match.Groups["column"].Value));
        return added;
    }

    private static Dictionary<string, HashSet<string>> CloneSchema(Dictionary<string, string[]> source)
    {
        var clone = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (table, columns) in source)
            clone[table] = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);
        return clone;
    }

    private static void MergeSchema(Dictionary<string, HashSet<string>> target, Dictionary<string, HashSet<string>> extra)
    {
        foreach (var (table, columns) in extra)
        {
            if (!target.TryGetValue(table, out var have))
            {
                have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                target[table] = have;
            }
            have.UnionWith(columns);
        }
    }

    private static int FindUpgradeTailStart(string script)
    {
        var markers = new[]
        {
            "Assessment level comparison basis and inclusive score bounds",
            "Assessment definition version and frozen attempt snapshots"
        };
        foreach (var marker in markers)
        {
            var index = script.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0)
                return index;
        }

        throw new InvalidOperationException("Upgrade tail marker was not found in DbScript.sql.");
    }

    private static string ReadDbScript()
        => SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());

    private static PersonnelDbContext CreateModelContext()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(
                "Server=127.0.0.1,1;Database=HR_Schema_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1;Pooling=false",
                sql => sql.UseHierarchyId())
            .Options;
        return new PersonnelDbContext(options);
    }

    private static string Slice(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, startMarker);
        var end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        Assert.True(end > start, endMarker);
        return source[start..end];
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    // Original CREATE TABLE columns from the first DbScript.sql baseline (cb2b8c8).
    internal static readonly Dictionary<string, string[]> OriginalCreateColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ability"] = ["AbilityId", "Title"],
        ["AbroadReason"] = ["AbroadReasonId", "Title"],
        ["AccountTypeBank"] = ["AccountTypeId", "Title"],
        ["Address"] = ["AddressId", "EmployeeId", "PostalCode", "Title", "Address", "RelatedPersonId"],
        ["AmountUnit"] = ["AmountUnitId", "Title"],
        ["AppUser"] = ["AppUserId", "Username", "DisplayName", "PasswordHash", "PasswordSalt", "Iterations", "EmployeeId", "IsActive", "FailedAttemptCount", "LockoutEndUtc", "LastLoginAt", "CreatedAt"],
        ["Assessment"] = ["AssessmentId", "Code", "Title", "Description", "Category", "ScoringMode", "NormalizeTo100", "EstimatedMinutes", "QuestionsPerPage", "IsActive", "CreatedAt", "CreatedBy"],
        ["AssessmentAnswer"] = ["AnswerId", "AttemptId", "QuestionId", "OptionId", "NumericValue", "TextValue", "Score"],
        ["AssessmentAssignment"] = ["AssignmentId", "EmployeeId", "AssessmentId", "DueDate", "AssignedAt", "AssignedBy"],
        ["AssessmentAttempt"] = ["AttemptId", "AssessmentId", "EmployeeId", "Status", "StartedAt", "SubmittedAt", "TotalScore", "LevelLabel", "Summary"],
        ["AssessmentDimension"] = ["DimensionId", "AssessmentId", "Key", "Title", "Weight"],
        ["AssessmentLevel"] = ["LevelId", "AssessmentId", "MinScore", "MaxScore", "Label", "ColorHex"],
        ["AssessmentOption"] = ["OptionId", "QuestionId", "Code", "Text", "Score", "SortOrder"],
        ["AssessmentQuestion"] = ["QuestionId", "AssessmentId", "Code", "SortOrder", "QuestionType", "Text", "HelpText", "IsRequired", "CountsTowardTotal", "Weight", "DimensionKey", "MinValue", "MaxValue", "MinLabel", "MaxLabel"],
        ["BackgroundRecord"] = ["BackgroundRecordId", "EmployeeId", "RelatedPersonId", "RecordTypeId", "Title", "Description"],
        ["Bank"] = ["BankId", "Title"],
        ["BankAccount"] = ["BankAccountId", "EmployeeId", "BankId", "AccountNumber", "Sheba", "CardNumber", "AccountTypeId", "Description"],
        ["CenterType"] = ["CenterTypeId", "Title"],
        ["cities"] = ["id", "name", "state_id", "state_code", "country_id", "country_code", "type", "level", "parent_id", "latitude", "longitude", "native", "population", "timezone", "translations", "created_at", "updated_at", "flag", "wikiDataId"],
        ["Citizenship"] = ["CitizenshipId", "EmployeeId", "CountryId", "CitizenshipReasonId", "StartDate", "Description", "RelatedPersonId"],
        ["CitizenshipReason"] = ["CitizenshipReasonId", "Title"],
        ["CooperationType"] = ["CooperationTypeId", "Title"],
        ["countries"] = ["id", "name", "iso3", "numeric_code", "iso2", "phonecode", "capital", "currency", "currency_name", "currency_symbol", "tld", "native", "region", "region_id", "subregion", "subregion_id", "nationality", "area_sq_km", "postal_code_format", "postal_code_regex", "timezones", "translations", "latitude", "longitude", "emoji", "emojiU", "population", "gdp", "created_at", "updated_at", "flag", "wikiDataId"],
        ["Course"] = ["CourseId", "EmployeeId", "Title", "InstitutionName", "DurationHours", "Description", "Certificate", "CertificateFileId"],
        ["Denomination"] = ["DenominationId", "ReligionId", "Title"],
        ["Department"] = ["DepartmentId", "Title", "ParentDepartmentId", "IsActive", "SecurityLevel", "EstablishedDate", "ApprovedCapacity", "LogoPath", "ManagerEmployeeId", "DeputyEmployeeId", "CashCustodianEmployeeId", "CostCenterCode", "AnnualBudget", "PettyCashLimit", "Description"],
        ["DepartmentOffice"] = ["OfficeId", "DepartmentId", "Name", "City", "Address"],
        ["Document"] = ["DocumentId", "EmployeeId", "DepartmentId", "DocumentTypeId", "OriginalFileName", "StoredRelativePath", "ContentType", "SizeBytes", "Sha256", "CreatedAt", "CreatedBy", "IsDeleted"],
        ["DocumentType"] = ["DocumentTypeId", "Title"],
        ["Education"] = ["EducationId", "EmployeeId", "StatusId", "DegreeId", "FieldOfStudy", "InstitutionName", "GPA", "StartDate", "EndDate", "ThesisTitle", "Description", "EducationLocationNode", "CertificateFileId"],
        ["EducationDegree"] = ["DegreeId", "Title"],
        ["EducationStatus"] = ["StatusId", "Title"],
        ["Employee"] = ["EmployeeId", "FirstName", "LastName", "FatherName", "NationalCode", "BirthCertificateNumber", "BirthDate", "IssueDate", "Email", "ChildrenCount", "InsuranceNumber", "Description", "IsDeleted", "GenderId", "MaritalStatusId", "MilitaryStatusId", "ExemptionTypeId", "ExemptionReasonId", "IssueNode", "BirthNode", "ResidenceNode", "ReligionId", "DenominationId"],
        ["EmployeeAbility"] = ["EmployeeAbilityId", "EmployeeId", "AbilityId", "SkillLevelId", "Description"],
        ["EmployeeLanguage"] = ["EmployeeLanguageId", "EmployeeId", "LanguageId", "ReadingLevelId", "WritingLevelId", "ComprehensionLevelId", "SpeakingLevelId", "Description", "CertificateFileId"],
        ["EmployeeSelfAssessment"] = ["EmployeeSelfAssessmentId", "EmployeeId", "Discipline", "Speed", "Effort", "Negotiation", "Patience", "Creativity", "Punctuality", "Teamwork", "Accuracy", "Planning", "Description"],
        ["EmployeeSoftware"] = ["EmployeeSoftwareId", "EmployeeId", "SoftwareId", "SkillLevelId", "Description", "CertificateFileId"],
        ["EmployeeSupplement"] = ["EmployeeSupplementId", "EmployeeId", "PositionTitle", "InsuranceTypeId", "CooperationTypeId", "StartDate", "EndDate", "Salary", "BankAccountId", "ResumeFileId", "PersonnelCode", "DepartmentId", "DirectManagerEmployeeId"],
        ["EmployeeWorkInterest"] = ["EmployeeWorkInterestId", "EmployeeId", "InterestLevelId", "Title", "Description"],
        ["EmploymentEndReason"] = ["EndReasonId", "Title"],
        ["EmploymentHistory"] = ["EmploymentHistoryId", "EmployeeId", "WorkplaceName", "JobTitle", "PhoneNumber", "StartDate", "EndDate", "EndReasonId", "Description"],
        ["ExemptionReason"] = ["ExemptionReasonId", "ExemptionTypeId", "Title"],
        ["ExemptionType"] = ["ExemptionTypeId", "Title"],
        ["FileType"] = ["FileTypeId", "Title"],
        ["ForeignCooperation"] = ["ForeignCooperationId", "EmployeeId", "RelatedPersonId", "StartDate", "EndDate", "CenterName", "CenterTypeId", "Description"],
        ["ForeignRelative"] = ["ForeignRelativeId", "EmployeeId", "FirstName", "LastName", "AbroadReasonId", "StartDate", "Description", "GeoLocation"],
        ["ForeignTravel"] = ["ForeignTravelId", "EmployeeId", "TravelReasonId", "DepartureDate", "ReturnDate", "TransportTypeId", "Description", "GeoOrigin", "GeoDestination"],
        ["Gender"] = ["GenderId", "Title"],
        ["Geo"] = ["GeoId", "Node", "GeoTypeId", "SourceId", "Name", "NativeName", "CountryCode", "Level"],
        ["GeoType"] = ["GeoTypeId", "Title"],
        ["HiringRecord"] = ["HiringRecordId", "EmployeeId", "SectorTypeId", "OrganizationName", "HiringResultId", "Description"],
        ["HiringResult"] = ["HiringResultId", "Title"],
        ["InsuranceType"] = ["InsuranceTypeId", "Title"],
        ["InterestLevel"] = ["InterestLevelId", "Title"],
        ["InterviewRecord"] = ["InterviewId", "EmployeeId", "HeldOn", "Interviewer", "Notes", "TranscriptPath", "AudioPath"],
        ["Language"] = ["LanguageId", "Title"],
        ["LeaveRecord"] = ["LeaveId", "EmployeeId", "LeaveType", "StartDate", "EndDate", "IsCancelled", "CreatedAt", "CreatedBy"],
        ["MaritalStatus"] = ["MaritalStatusId", "Title"],
        ["MilitaryStatus"] = ["MilitaryStatusId", "Title"],
        ["OrganizationCooperation"] = ["OrganizationCooperationId", "EmployeeId", "OrganizationName", "SectorTypeId", "Description"],
        ["OtherActivity"] = ["OtherActivityId", "EmployeeId", "Title", "ExecutionPlace", "Description"],
        ["PersonFile"] = ["PersonFileId", "EmployeeId", "RelatedPersonId", "FileTypeId", "FileAddress", "FileSize"],
        ["PhoneNumber"] = ["PhoneNumberId", "EmployeeId", "RelatedPersonId", "Number", "OwnerFirstName", "OwnerLastName", "PhoneNumberStatus", "PhoneNumberType", "StartDate", "EndDate", "Description"],
        ["PhoneStatus"] = ["PhoneStatusId", "Title"],
        ["PhoneType"] = ["PhoneTypeId", "Title"],
        ["RecordType"] = ["RecordTypeId", "Title"],
        ["regions"] = ["id", "name", "translations", "created_at", "updated_at", "flag", "wikiDataId"],
        ["RelatedPerson"] = ["RelatedPersonId", "EmployeeId", "FirstName", "LastName", "FatherName", "NationalCode", "BirthCertificateNumber", "BirthDate", "IssueDate", "JobTitle", "Relationship", "PersonRole", "PhoneNumber", "Address", "Description", "IssueCity", "BirthCity"],
        ["Religion"] = ["ReligionId", "Title"],
        ["Role"] = ["RoleId", "Name"],
        ["SacrificeRecord"] = ["SacrificeRecordId", "EmployeeId", "SacrificeRelationshipId", "SacrificeTypeId", "Amount", "AmountUnitId", "Description", "RelatedPersonID"],
        ["SacrificeRelationship"] = ["SacrificeRelationshipId", "Title"],
        ["SacrificeType"] = ["SacrificeTypeId", "Title"],
        ["SectorType"] = ["SectorTypeId", "Title"],
        ["SkillLevel"] = ["SkillLevelId", "Title"],
        ["Software"] = ["SoftwareId", "Title"],
        ["states"] = ["id", "name", "country_id", "country_code", "fips_code", "iso2", "iso3166_2", "type", "level", "parent_id", "native", "latitude", "longitude", "timezone", "translations", "created_at", "updated_at", "flag", "wikiDataId", "population"],
        ["subregions"] = ["id", "name", "translations", "region_id", "created_at", "updated_at", "flag", "wikiDataId"],
        ["TransportType"] = ["TransportTypeId", "Title"],
        ["TravelReason"] = ["TravelReasonId", "Title"],
        ["UserRole"] = ["AppUserId", "RoleId"],
    };

}

[Collection("AuthSession")]
public class EmployeeCompensationTransactionTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private string _storageRoot = null!;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _storageRoot = Path.Combine(Path.GetTempPath(), "hr-comp-tx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_storageRoot);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, _storageRoot);
        await SeedLookupsAsync();
        DiLifetimeSupport.SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
        await _store.DisposeAsync();
        if (Directory.Exists(_storageRoot))
            Directory.Delete(_storageRoot, recursive: true);
    }

    [Fact]
    public async Task CreateAsync_SharesOneTransactionWithCompensation_AndRollsBackTogether()
    {
        var recorder = new RecordingInterceptor();
        var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "TX-CR", "comp-create");
        await using (var db = _store.Open(recorder))
            await new EmployeeService(db, ownsContext: false).CreateAsync(employee);

        Assert.Equal(1, recorder.TransactionStarts);
        Assert.Equal(1, recorder.TransactionCommits);
        Assert.Contains(recorder.CommandTexts, text => text.Contains("EmployeeCompensationSnapshot", StringComparison.OrdinalIgnoreCase)
            || text.Contains("CompensationAdjustmentLog", StringComparison.OrdinalIgnoreCase));
        await using (var check = _store.Open())
        {
            Assert.True(await check.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
            Assert.True(await check.EmployeeCompensationSnapshots.AnyAsync(item => item.EmployeeId == employee.EmployeeId));
        }

        var failing = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "TX-CF", "comp-create-fail");
        var fail = new FailOnCompensationWriteInterceptor();
        await using (var db = _store.Open(fail))
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                new EmployeeService(db, ownsContext: false).CreateAsync(failing));
        }

        await using var after = _store.Open();
        Assert.False(await after.Employees.AnyAsync(item => item.EmployeeId == failing.EmployeeId));
        Assert.False(await after.EmployeeCompensationSnapshots.AnyAsync(item => item.EmployeeId == failing.EmployeeId));
        Assert.False(await after.CompensationAdjustmentLogs.AnyAsync(item => item.EmployeeId == failing.EmployeeId));
    }

    [Fact]
    public async Task UpdateAsync_SharesOneTransactionWithCompensation_AndRollsBackTogether()
    {
        var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "TX-UP", "comp-update");
        await using (var db = _store.Open())
            await new EmployeeService(db, ownsContext: false).CreateAsync(Clone(employee));

        employee.LastName = "ویرایش";
        var recorder = new RecordingInterceptor();
        await using (var db = _store.Open(recorder))
            await new EmployeeService(db, ownsContext: false).UpdateAsync(Clone(employee));

        Assert.Equal(1, recorder.TransactionStarts);
        Assert.Equal(1, recorder.TransactionCommits);

        employee.LastName = "نباید بماند";
        employee.Supplement!.StartDate = new DateTime(2018, 1, 1);
        var fail = new FailOnCompensationWriteInterceptor();
        await using (var db = _store.Open(fail))
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                new EmployeeService(db, ownsContext: false).UpdateAsync(Clone(employee)));
        }

        await using var check = _store.Open();
        Assert.Equal("ویرایش", await check.Employees.Where(item => item.EmployeeId == employee.EmployeeId).Select(item => item.LastName).SingleAsync());
    }

    [Fact]
    public async Task CreateAsync_SucceedsWhenCompensationTablesAreAbsent()
    {
        await using (var db = _store.Open())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS CompensationAdjustmentLog");
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS EmployeeCompensationSnapshot");
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS CompensationPolicyRule");
            Assert.False(await CompensationAutoRecalc.IsSchemaReadyAsync(db));
        }

        var employee = DiLifetimeSupport.ValidEmployee(DiLifetimeSupport.NextNationalCode(), "TX-NS", "comp-missing");
        await using (var db = _store.Open())
            await new EmployeeService(db, ownsContext: false).CreateAsync(employee);

        await using var check = _store.Open();
        Assert.True(await check.Employees.AnyAsync(item => item.EmployeeId == employee.EmployeeId && !item.IsDeleted));
    }

    private async Task SeedLookupsAsync()
    {
        await using var db = _store.Open();
        db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
        db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
        db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
        db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        await db.SaveChangesAsync();
    }

    private static Employee Clone(Employee source) => new()
    {
        EmployeeId = source.EmployeeId,
        FirstName = source.FirstName,
        LastName = source.LastName,
        FatherName = source.FatherName,
        NationalCode = source.NationalCode,
        BirthCertificateNumber = source.BirthCertificateNumber,
        BirthDate = source.BirthDate,
        IssueDate = source.IssueDate,
        Email = source.Email,
        InsuranceNumber = source.InsuranceNumber,
        GenderId = source.GenderId,
        MaritalStatusId = source.MaritalStatusId,
        Supplement = source.Supplement == null ? null : new EmployeeSupplement
        {
            EmployeeSupplementId = source.Supplement.EmployeeSupplementId,
            EmployeeId = source.EmployeeId,
            PositionTitle = source.Supplement.PositionTitle,
            PersonnelCode = source.Supplement.PersonnelCode,
            InsuranceTypeId = source.Supplement.InsuranceTypeId,
            CooperationTypeId = source.Supplement.CooperationTypeId,
            StartDate = source.Supplement.StartDate,
            Salary = source.Supplement.Salary
        }
    };

    private sealed class FailOnCompensationWriteInterceptor : DbCommandInterceptor
    {
        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            ThrowIfCompensationWrite(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            ThrowIfCompensationWrite(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            ThrowIfCompensationWrite(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            ThrowIfCompensationWrite(command);
            return ValueTask.FromResult(result);
        }

        private static void ThrowIfCompensationWrite(DbCommand command)
        {
            var text = command.CommandText ?? string.Empty;
            if (text.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
                && (text.Contains("CompensationAdjustmentLog", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("EmployeeCompensationSnapshot", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("forced compensation write failure");
            }
        }
    }
}
