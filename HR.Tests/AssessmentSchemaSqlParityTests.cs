using System.Text;
using System.Text.RegularExpressions;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HR.Tests;

/// <summary>
/// Offline comparison of the WP-DB additive schema across DbScript.sql, DbUpgrade.sql,
/// and the EF relational model. These tests do not connect to SQL Server.
/// </summary>
public class AssessmentSchemaSqlParityTests
{
    private static readonly string[] AddedTables =
    [
        "AggregationPolicy",
        "AggregationPolicyVersion",
        "AggregationPolicySourceWeight",
        "EvaluationSourceResult",
        "EvaluationAggregate",
        "EvaluationAggregateComponent",
        "JobProfileVersion",
        "JobProfileVersionKpi",
        "JobProfileVersionCompetency",
        "EvaluationCycleSnapshot",
        "EvaluationCycleEmployeeSnapshot",
        "EvidenceRequirement",
        "EvidenceRequirementWaiver",
        "CycleGateWaiverEvent",
        "AssessmentEvidenceCriterionLink",
        "AssessmentEvidenceVerificationEvent",
        "KpiObservation",
        "KpiObservationCorrection",
        "DecisionCommittee",
        "DecisionCommitteeMember",
        "DecisionCase",
        "DecisionCaseConflict",
        "DecisionCaseVote",
        "DecisionCaseMinutes",
        "EvaluationCycleEvent",
        "ShadowPayScenario",
        "ShadowPayScenarioEmployee",
        "AssessmentQualityFlag"
    ];

    private static readonly (string Table, string Column)[] AddedColumns =
    [
        ("EvaluationCycle", "LifecycleStatus"),
        ("EvaluationCycle", "AggregationPolicyVersionId"),
        ("EvaluationCycle", "AppealDeadlineDays"),
        ("EvaluationCycle", "SnapshotId"),
        ("AssessmentAttempt", "ResponseDisposition"),
        ("AssessmentAttempt", "RecordedByUserId"),
        ("AssessmentEvidence", "EvaluationCycleId"),
        ("AssessmentEvidence", "JobProfileVersionId"),
        ("AssessmentEvidence", "CriterionCode"),
        ("AssessmentEvidence", "ContentVersion"),
        ("EmployeeSupplement", "MatrixManagerEmployeeId"),
        ("AssessmentAppeal", "DeadlineAt"),
        ("JobProfileKpi", "Unit"),
        ("EvaluationAggregate", "ResultDecision")
    ];

    [Fact]
    public void Scripts_KeepRequiredEncodingsAndLineEndings()
    {
        var script = File.ReadAllBytes(DbScriptPath());
        Assert.True(script.Length >= 2 && script[0] == 0xFF && script[1] == 0xFE, "DbScript.sql must be UTF-16 LE with BOM.");
        var scriptText = Encoding.Unicode.GetString(script, 2, script.Length - 2);
        Assert.DoesNotContain('\n', scriptText.Replace("\r\n", "", StringComparison.Ordinal));
        Assert.Contains("\r\n", scriptText, StringComparison.Ordinal);

        var upgrade = File.ReadAllBytes(DbUpgradePath());
        Assert.True(upgrade.Length >= 3 && upgrade[0] == 0xEF && upgrade[1] == 0xBB && upgrade[2] == 0xBF, "DbUpgrade.sql must be UTF-8 with BOM.");
        var upgradeText = Encoding.UTF8.GetString(upgrade, 3, upgrade.Length - 3);
        Assert.DoesNotContain("\r\n", upgradeText, StringComparison.Ordinal);
        Assert.Contains('\n', upgradeText);
    }

    [Fact]
    public void AddedSchema_MatchesBetweenScripts_AndEfModel()
    {
        var script = ReadDbScript();
        var upgrade = ReadDbUpgrade().Replace("''", "'", StringComparison.Ordinal);
        var fromScript = ParseAddedSchema(script);
        var fromUpgrade = ParseAddedSchema(upgrade);
        AssertSchemaEqual(fromScript, fromUpgrade, "DbScript.sql", "DbUpgrade.sql");

        using var db = CreateModelContext();
        var fromEf = ReadEfAddedSchema(db);
        AssertEfCompatible(fromScript, fromEf);
    }

    [Fact]
    public void SchemaComparer_FailsWhenAnAddedColumnTypeChanges()
    {
        var script = ReadDbScript();
        var mutated = script.Replace(
            "[ResponseDisposition] [nvarchar](20) NULL",
            "[ResponseDisposition] [nvarchar](40) NULL",
            StringComparison.Ordinal);
        Assert.NotEqual(script, mutated);

        var original = ParseAddedSchema(script);
        var changed = ParseAddedSchema(mutated);
        var ex = Assert.ThrowsAny<Exception>(() => AssertSchemaEqual(original, changed, "original", "mutated"));
        Assert.Contains("ResponseDisposition", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DbUpgradeAdditions_DoNotDropUpdateOrDeleteExistingTables()
    {
        var upgrade = ReadDbUpgrade();
        var start = upgrade.IndexOf("WP-DB v1.1 additive assessment schema", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var addition = upgrade[start..];
        var stripped = StripCommentsAndStrings(addition);

        Assert.DoesNotContain("DROP TABLE", stripped, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP COLUMN", stripped, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP CONSTRAINT", stripped, StringComparison.OrdinalIgnoreCase);

        foreach (var table in new[]
                 {
                     "AssessmentAttempt", "EmployeeSupplement", "JobProfileKpi",
                     "AssessmentEvidence", "AssessmentAppeal", "DocumentStorageControl"
                 })
        {
            Assert.DoesNotMatch(
                new Regex(@"\bUPDATE\s+\[?dbo\]?\.?\[?" + table + @"\]?", RegexOptions.IgnoreCase),
                stripped);
            Assert.DoesNotMatch(
                new Regex(@"\bDELETE\s+FROM\s+\[?dbo\]?\.?\[?" + table + @"\]?", RegexOptions.IgnoreCase),
                stripped);
            Assert.DoesNotMatch(
                new Regex(@"\bMERGE\s+\[?dbo\]?\.?\[?" + table + @"\]?", RegexOptions.IgnoreCase),
                stripped);
        }

        Assert.DoesNotMatch(
            new Regex(@"\bDELETE\s+FROM\s+\[?dbo\]?\.?\[?EvaluationCycle\]?", RegexOptions.IgnoreCase),
            stripped);
        Assert.DoesNotMatch(
            new Regex(@"\bMERGE\s+\[?dbo\]?\.?\[?EvaluationCycle\]?", RegexOptions.IgnoreCase),
            stripped);

        Assert.DoesNotContain("FeatureEnabled] = 1", addition, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FeatureEnabled = 1", addition, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SelfReviewNote", addition, StringComparison.Ordinal);
        Assert.Contains("RecordedByUserId", addition, StringComparison.Ordinal);
        Assert.Contains("[Reason] [nvarchar](max) NULL", addition, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SqliteEnsureCreated_BuildsCircularCycleSnapshotForeignKeys()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await using var db = store.Open();
        var cycleId = Guid.NewGuid();
        db.EvaluationCycles.Add(new HR.Data.Entities.EvaluationCycle
        {
            Id = cycleId,
            Code = "wp-db-" + cycleId.ToString("N")[..8],
            Title = "schema",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var snapshotId = Guid.NewGuid();
        db.EvaluationCycleSnapshots.Add(new HR.Data.Entities.EvaluationCycleSnapshot
        {
            Id = snapshotId,
            EvaluationCycleId = cycleId,
            TakenAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var cycle = await db.EvaluationCycles.SingleAsync(item => item.Id == cycleId);
        cycle.SnapshotId = snapshotId;
        await db.SaveChangesAsync();

        Assert.Equal(snapshotId, (await db.EvaluationCycles.SingleAsync(item => item.Id == cycleId)).SnapshotId);
        Assert.Null((await db.EvaluationCycles.SingleAsync(item => item.Id == cycleId)).LifecycleStatus);
    }

    private static void AssertEfCompatible(AddedSchema sql, AddedSchema ef)
    {
        var diffs = new List<string>();
        foreach (var (key, sqlCol) in sql.Columns)
        {
            if (!ef.Columns.TryGetValue(key, out var efCol))
            {
                diffs.Add("EF model missing column " + key);
                continue;
            }

            var sqlParts = sqlCol.Split('|');
            var efParts = efCol.Split('|');
            if (!string.Equals(sqlParts[0], efParts[0], StringComparison.OrdinalIgnoreCase))
                diffs.Add($"{key} type: SQL='{sqlParts[0]}' EF='{efParts[0]}'");
            if (!string.Equals(sqlParts[1], efParts[1], StringComparison.OrdinalIgnoreCase))
                diffs.Add($"{key} nullability: SQL='{sqlParts[1]}' EF='{efParts[1]}'");
            if (sqlParts.Length > 3 && efParts.Length > 3
                && !string.Equals(sqlParts[3], efParts[3], StringComparison.OrdinalIgnoreCase))
                diffs.Add($"{key} identity: SQL='{sqlParts[3]}' EF='{efParts[3]}'");
        }

        foreach (var key in ef.Columns.Keys.Except(sql.Columns.Keys, StringComparer.OrdinalIgnoreCase))
            diffs.Add("SQL missing column " + key);

        foreach (var name in sql.ConstraintNames.Except(ef.ConstraintNames, StringComparer.OrdinalIgnoreCase))
            diffs.Add("EF model missing constraint " + name);
        foreach (var name in ef.ConstraintNames.Except(sql.ConstraintNames, StringComparer.OrdinalIgnoreCase))
            diffs.Add("SQL missing constraint " + name);
        foreach (var name in sql.IndexNames.Except(ef.IndexNames, StringComparer.OrdinalIgnoreCase))
            diffs.Add("EF model missing index " + name);
        foreach (var name in ef.IndexNames.Except(sql.IndexNames, StringComparer.OrdinalIgnoreCase))
            diffs.Add("SQL missing index " + name);
        foreach (var name in sql.ForeignKeyNames.Except(ef.ForeignKeyNames, StringComparer.OrdinalIgnoreCase))
            diffs.Add("EF model missing FK " + name);
        foreach (var name in ef.ForeignKeyNames.Except(sql.ForeignKeyNames, StringComparer.OrdinalIgnoreCase))
            diffs.Add("SQL missing FK " + name);

        Assert.True(diffs.Count == 0, string.Join(Environment.NewLine, diffs));
    }

    private static void AssertSchemaEqual(AddedSchema left, AddedSchema right, string leftName, string rightName)
    {
        var diffs = new List<string>();
        CompareMaps(left.Columns, right.Columns, leftName, rightName, diffs);
        CompareSets(left.Constraints, right.Constraints, leftName, rightName, diffs);
        CompareSets(left.Indexes, right.Indexes, leftName, rightName, diffs);
        CompareSets(left.ForeignKeys, right.ForeignKeys, leftName, rightName, diffs);
        Assert.True(diffs.Count == 0, string.Join(Environment.NewLine, diffs));
    }

    private static void CompareMaps(
        Dictionary<string, string> left,
        Dictionary<string, string> right,
        string leftName,
        string rightName,
        List<string> diffs)
    {
        foreach (var key in left.Keys.Union(right.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            left.TryGetValue(key, out var l);
            right.TryGetValue(key, out var r);
            if (!string.Equals(l, r, StringComparison.OrdinalIgnoreCase))
                diffs.Add($"{key}: {leftName}='{l}' {rightName}='{r}'");
        }
    }

    private static void CompareSets(
        HashSet<string> left,
        HashSet<string> right,
        string leftName,
        string rightName,
        List<string> diffs)
    {
        foreach (var item in left.Except(right, StringComparer.OrdinalIgnoreCase))
            diffs.Add(rightName + " missing " + item);
        foreach (var item in right.Except(left, StringComparer.OrdinalIgnoreCase))
            diffs.Add(leftName + " missing " + item);
    }

    private static string Canon(string value)
        => Regex.Replace(value, @"\s+", " ")
            .Replace("[", "", StringComparison.Ordinal)
            .Replace("]", "", StringComparison.Ordinal)
            .Replace("N'", "'", StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();

    private static string CanonType(string type)
    {
        var t = Canon(type).Replace(" ", "", StringComparison.Ordinal);
        return t;
    }

    private static AddedSchema ParseAddedSchema(string sql)
    {
        var schema = new AddedSchema();
        foreach (var table in AddedTables)
        {
            var match = Regex.Match(
                sql,
                @"CREATE TABLE \[dbo\]\.\[" + Regex.Escape(table) + @"\]\s*\((?<body>.*?)CONSTRAINT \[PK_",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            Assert.True(match.Success, "CREATE TABLE missing for " + table);
            foreach (var raw in match.Groups["body"].Value.Split('\n'))
            {
                var line = raw.Trim().TrimEnd(',');
                var column = Regex.Match(
                    line,
                    @"^\[(?<column>[^\]]+)\]\s+\[?(?<type>n?varchar|uniqueidentifier|int|bit|datetime2|decimal|float|smallint)\]?(?:\s*\(\s*(?<len>max|\d+(?:\s*,\s*\d+)?)\s*\))?\s+(?:IDENTITY\s*\(\s*\d+\s*,\s*\d+\s*\)\s+)?(?<null>NOT NULL|NULL)(?<rest>.*)$",
                    RegexOptions.IgnoreCase);
                if (!column.Success)
                    continue;
                schema.Columns[table + "." + column.Groups["column"].Value] = DescribeSqlColumn(column);
            }

            var full = Regex.Match(
                sql,
                @"CREATE TABLE \[dbo\]\.\[" + Regex.Escape(table) + @"\]\s*\((?<body>.*?)\)\s*;",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            CollectTableObjects(table, full.Groups["body"].Value, schema);
        }

        foreach (Match match in Regex.Matches(
                     sql,
                     @"ALTER TABLE \[dbo\]\.\[(?<table>[^\]]+)\]\s+ADD \[(?<column>[^\]]+)\] \[?(?<type>n?varchar|uniqueidentifier|int|bit|datetime2|decimal|float|smallint)\]?(?:\s*\(\s*(?<len>max|\d+(?:\s*,\s*\d+)?)\s*\))?\s+(?<null>NOT NULL|NULL)(?<rest>[^;]*);",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            var table = match.Groups["table"].Value;
            var column = match.Groups["column"].Value;
            if (AddedColumns.Any(item => item.Table.Equals(table, StringComparison.OrdinalIgnoreCase)
                                         && item.Column.Equals(column, StringComparison.OrdinalIgnoreCase)))
            {
                schema.Columns[table + "." + column] = DescribeSqlColumn(match);
            }
        }

        foreach (Match match in Regex.Matches(
                     sql,
                     @"ALTER TABLE \[dbo\]\.\[(?<table>[^\]]+)\] WITH CHECK\s+ADD CONSTRAINT \[(?<name>[^\]]+)\] (?<body>FOREIGN KEY .+?|CHECK .+?);",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            var table = match.Groups["table"].Value;
            if (!IsTrackedTable(table))
                continue;
            var name = match.Groups["name"].Value;
            var body = Canon(match.Groups["body"].Value);
            if (body.StartsWith("foreign key", StringComparison.Ordinal))
            {
                schema.ForeignKeys.Add(Canon(name + " " + body));
                schema.ForeignKeyNames.Add(name);
                Assert.Contains("on delete no action", body, StringComparison.Ordinal);
            }
            else
            {
                schema.Constraints.Add(Canon(name + " " + body));
                schema.ConstraintNames.Add(name);
            }
        }

        foreach (Match match in Regex.Matches(
                     sql,
                     @"ALTER TABLE \[dbo\]\.\[(?<table>[^\]]+)\] ADD CONSTRAINT \[(?<name>[^\]]+)\] UNIQUE NONCLUSTERED \((?<cols>[^)]+)\)",
                     RegexOptions.IgnoreCase))
        {
            if (!IsTrackedTable(match.Groups["table"].Value))
                continue;
                schema.Constraints.Add(Canon(match.Groups["name"].Value + " unique " + match.Groups["cols"].Value));
                schema.ConstraintNames.Add(match.Groups["name"].Value);
        }

        foreach (Match match in Regex.Matches(
                     sql,
                     @"CREATE NONCLUSTERED INDEX \[(?<name>[^\]]+)\] ON \[dbo\]\.\[(?<table>[^\]]+)\] \((?<cols>[^)]+)\)",
                     RegexOptions.IgnoreCase))
        {
            var table = match.Groups["table"].Value;
            var name = match.Groups["name"].Value;
            if (AddedTables.Contains(table, StringComparer.OrdinalIgnoreCase)
                || AddedColumns.Any(item => item.Table.Equals(table, StringComparison.OrdinalIgnoreCase)
                                            && name.Contains(item.Column, StringComparison.OrdinalIgnoreCase)))
            {
                schema.Indexes.Add(Canon(name + " " + table + " " + match.Groups["cols"].Value));
                schema.IndexNames.Add(name);
            }
        }

        return schema;
    }

    private static bool IsTrackedTable(string table)
        => AddedTables.Contains(table, StringComparer.OrdinalIgnoreCase)
           || AddedColumns.Any(item => item.Table.Equals(table, StringComparison.OrdinalIgnoreCase));

    private static void CollectTableObjects(string table, string body, AddedSchema schema)
    {
        foreach (Match match in Regex.Matches(body, @"CONSTRAINT \[([^\]]+)\] PRIMARY KEY CLUSTERED \(([^)]+)\)", RegexOptions.IgnoreCase))
        {
            schema.Constraints.Add(Canon(match.Groups[1].Value + " pk " + match.Groups[2].Value));
            schema.ConstraintNames.Add(match.Groups[1].Value);
        }
        foreach (Match match in Regex.Matches(body, @"CONSTRAINT \[([^\]]+)\] UNIQUE NONCLUSTERED \(([^)]+)\)", RegexOptions.IgnoreCase))
        {
            schema.Constraints.Add(Canon(match.Groups[1].Value + " unique " + match.Groups[2].Value));
            schema.ConstraintNames.Add(match.Groups[1].Value);
        }
        foreach (Match match in Regex.Matches(body, @"CONSTRAINT \[([^\]]+)\] CHECK \((.+)\)(?:,|\r?$)", RegexOptions.IgnoreCase | RegexOptions.Multiline))
        {
            schema.Constraints.Add(Canon(match.Groups[1].Value + " check " + match.Groups[2].Value.TrimEnd(',')));
            schema.ConstraintNames.Add(match.Groups[1].Value);
        }
        foreach (Match match in Regex.Matches(
                     body,
                     @"CONSTRAINT \[([^\]]+)\] FOREIGN KEY \(\[([^\]]+)\]\) REFERENCES \[dbo\]\.\[([^\]]+)\] \(\[([^\]]+)\]\) ON DELETE (NO ACTION|CASCADE|SET NULL)",
                     RegexOptions.IgnoreCase))
        {
            schema.ForeignKeys.Add(Canon(
                match.Groups[1].Value + " fk " + table + "." + match.Groups[2].Value + " -> " +
                match.Groups[3].Value + "." + match.Groups[4].Value + " " + match.Groups[5].Value));
            schema.ForeignKeyNames.Add(match.Groups[1].Value);
            Assert.Equal("NO ACTION", match.Groups[5].Value, ignoreCase: true);
        }
    }

    private static string DescribeSqlColumn(Match column)
    {
        var type = column.Groups["type"].Value;
        if (column.Groups["len"].Success)
            type += "(" + column.Groups["len"].Value.Replace(" ", "", StringComparison.Ordinal) + ")";
        var nullable = column.Groups["null"].Value.Equals("NULL", StringComparison.OrdinalIgnoreCase) ? "null" : "notnull";
        var rest = column.Groups["rest"].Value;
        var def = "";
        var defMatch = Regex.Match(rest, @"DEFAULT\s+\((.+)\)\s*$", RegexOptions.IgnoreCase);
        if (defMatch.Success)
            def = Canon(defMatch.Groups[1].Value);
        var identity = column.Value.Contains("IDENTITY", StringComparison.OrdinalIgnoreCase) ? "identity" : "";
        return CanonType(type) + "|" + nullable + "|" + def + "|" + identity;
    }

    private static AddedSchema ReadEfAddedSchema(PersonnelDbContext db)
    {
        var model = db.GetService<IDesignTimeModel>().Model;
        var schema = new AddedSchema();
        foreach (var table in AddedTables.Concat(AddedColumns.Select(c => c.Table)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var entity = model.GetEntityTypes().Single(item => item.GetTableName() == table);
            var trackedColumns = AddedTables.Contains(table, StringComparer.OrdinalIgnoreCase)
                ? entity.GetProperties()
                : entity.GetProperties().Where(p => AddedColumns.Any(c =>
                    c.Table.Equals(table, StringComparison.OrdinalIgnoreCase)
                    && c.Column.Equals(p.GetColumnName(), StringComparison.OrdinalIgnoreCase)));

            foreach (var property in trackedColumns)
            {
                schema.Columns[table + "." + property.GetColumnName()] = DescribeEfColumn(property);
            }

            if (!AddedTables.Contains(table, StringComparer.OrdinalIgnoreCase))
            {
                foreach (var fk in entity.GetForeignKeys().Where(fk =>
                             fk.Properties.Any(p => AddedColumns.Any(c =>
                                 c.Table.Equals(table, StringComparison.OrdinalIgnoreCase)
                                 && c.Column.Equals(p.GetColumnName(), StringComparison.OrdinalIgnoreCase)))))
                {
                    Assert.Equal(DeleteBehavior.NoAction, fk.DeleteBehavior);
                    schema.ForeignKeys.Add(Canon(
                        fk.GetConstraintName() + " fk " + table + "." + fk.Properties[0].GetColumnName() + " -> " +
                        fk.PrincipalEntityType.GetTableName() + "." + fk.PrincipalKey.Properties[0].GetColumnName() + " no action"));
                    schema.ForeignKeyNames.Add(fk.GetConstraintName() ?? "");
                }

                foreach (var check in entity.GetCheckConstraints())
                {
                    if (AddedColumns.Any(c => check.Sql.Contains(c.Column, StringComparison.OrdinalIgnoreCase)
                                              && c.Table.Equals(table, StringComparison.OrdinalIgnoreCase)))
                    {
                        schema.Constraints.Add(Canon(check.Name + " check " + check.Sql));
                        schema.ConstraintNames.Add(check.Name ?? "");
                    }
                }

                foreach (var index in entity.GetIndexes())
                {
                    if (index.Properties.Any(p => AddedColumns.Any(c =>
                            c.Table.Equals(table, StringComparison.OrdinalIgnoreCase)
                            && c.Column.Equals(p.GetColumnName(), StringComparison.OrdinalIgnoreCase))))
                    {
                        schema.Indexes.Add(Canon(
                            index.GetDatabaseName() + " " + table + " " +
                            string.Join(" asc, ", index.Properties.Select(p => p.GetColumnName())) + " asc"));
                        schema.IndexNames.Add(index.GetDatabaseName() ?? "");
                    }
                }

                continue;
            }

            var key = entity.FindPrimaryKey();
            if (key != null)
            {
                schema.Constraints.Add(Canon(key.GetName() + " pk " + string.Join(" asc, ", key.Properties.Select(p => p.GetColumnName())) + " asc"));
                schema.ConstraintNames.Add(key.GetName() ?? "");
            }

            foreach (var fk in entity.GetForeignKeys())
            {
                Assert.Equal(DeleteBehavior.NoAction, fk.DeleteBehavior);
                schema.ForeignKeys.Add(Canon(
                    fk.GetConstraintName() + " fk " + table + "." + fk.Properties[0].GetColumnName() + " -> " +
                    fk.PrincipalEntityType.GetTableName() + "." + fk.PrincipalKey.Properties[0].GetColumnName() + " no action"));
                schema.ForeignKeyNames.Add(fk.GetConstraintName() ?? "");
            }

            foreach (var check in entity.GetCheckConstraints())
            {
                schema.Constraints.Add(Canon(check.Name + " check " + check.Sql));
                schema.ConstraintNames.Add(check.Name ?? "");
            }

            foreach (var index in entity.GetIndexes())
            {
                var cols = string.Join(" asc, ", index.Properties.Select(p => p.GetColumnName())) + " asc";
                if (index.IsUnique)
                {
                    schema.Constraints.Add(Canon(index.GetDatabaseName() + " unique " + cols));
                    schema.ConstraintNames.Add(index.GetDatabaseName() ?? "");
                }
                else
                {
                    schema.Indexes.Add(Canon(index.GetDatabaseName() + " " + table + " " + cols));
                    schema.IndexNames.Add(index.GetDatabaseName() ?? "");
                }
            }
        }

        return schema;
    }

    private static string DescribeEfColumn(IProperty property)
    {
        var type = CanonType(property.GetColumnType() ?? "");
        var nullable = property.IsNullable ? "null" : "notnull";
        var def = "";
        if (property.GetDefaultValueSql() != null)
            def = Canon(property.GetDefaultValueSql()!);
        else if (property.GetDefaultValue() != null)
        {
            var value = property.GetDefaultValue();
            def = value is bool b ? (b ? "1" : "0") : Canon(Convert.ToString(value) ?? "");
            if (value is bool)
                def = "cast" + def + "asbit";
        }

        var identity = SqlServerPropertyExtensions.GetValueGenerationStrategy(property) == SqlServerValueGenerationStrategy.IdentityColumn ? "identity" : "";
        return type + "|" + nullable + "|" + def + "|" + identity;
    }

    private static PersonnelDbContext CreateModelContext()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(
                "Server=127.0.0.1,1;Database=HR_Schema_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1;Pooling=false",
                sql => sql.UseHierarchyId())
            .Options;
        return new PersonnelDbContext(options);
    }

    private static string ReadDbScript()
        => SqlFixtureSafety.ReadDbScript(DbScriptPath());

    private static string ReadDbUpgrade()
        => File.ReadAllText(DbUpgradePath());

    private static string DbScriptPath()
        => Path.Combine(FindRepoRoot(), "HR", "DB", "DbScript.sql");

    private static string DbUpgradePath()
        => Path.Combine(FindRepoRoot(), "HR", "DB", "DbUpgrade.sql");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx was not found.");
    }

    private static string StripCommentsAndStrings(string sql)
    {
        var withoutComments = Regex.Replace(sql, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        withoutComments = Regex.Replace(withoutComments, @"--.*?$", " ", RegexOptions.Multiline);
        return Regex.Replace(withoutComments, @"N?'(?:''|[^'])*'", "''", RegexOptions.Singleline);
    }

    private sealed class AddedSchema
    {
        public Dictionary<string, string> Columns { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Constraints { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Indexes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ForeignKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ConstraintNames { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> IndexNames { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ForeignKeyNames { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
