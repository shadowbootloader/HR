namespace HR.Tests;

/// <summary>
/// Offline behavioral and adversarial coverage for the shared lexical SQL scanner.
/// These tests never open a SQL connection.
/// </summary>
public class SqlSafetyScannerTests
{
    [Fact]
    public void Tokenizer_RecognizesCommentsStringsIdentifiersNumbersAndPunctuation()
    {
        var tokens = SqlSafetyScanner.Tokenize(
            "SELECT [Per]]sonnel], \"a\"\"b\", N'it''s', 12.5, dbo.Employee -- tail\n/* outer /* inner */ done */");

        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.Identifier && token.Value == "SELECT");
        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.BracketedIdentifier && token.Value == "Per]sonnel");
        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.QuotedIdentifier && token.Value == "a\"b");
        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.StringLiteral && token.Value == "it's");
        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.Number && token.Value == "12.5");
        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.Punctuation && token.Value == ".");
        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.LineComment);
        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.BlockComment);
        Assert.Contains(tokens, token => token.Kind == SqlTokenKind.Newline);
    }

    [Theory]
    [InlineData("SELECT 'unclosed")]
    [InlineData("SELECT N'unclosed")]
    [InlineData("SELECT 1 /* unclosed")]
    [InlineData("SELECT 1 /* outer /* inner */")]
    [InlineData("SELECT [unclosed")]
    [InlineData("SELECT \"unclosed")]
    public void MalformedLexicalForms_FailClosed(string sql)
    {
        var error = Assert.Throws<InvalidOperationException>(() => SqlSafetyScanner.Tokenize(sql));
        Assert.Contains("fails closed", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<InvalidOperationException>(() => SqlSafetyScanner.SplitSqlBatches(sql + "\nGO\nSELECT 1"));
        Assert.Throws<InvalidOperationException>(() => SqlFixtureSafety.AssertSqlLexicalFormIsClosed(sql));
    }

    [Fact]
    public void NullInput_FailsClosed()
    {
        Assert.Throws<InvalidOperationException>(() => SqlSafetyScanner.Tokenize(null));
        Assert.Throws<InvalidOperationException>(() => SqlSafetyScanner.SplitSqlBatches(null));
        Assert.Throws<InvalidOperationException>(() => SqlSafetyScanner.ShouldSkipSchemaBatch(null));
        Assert.Throws<InvalidOperationException>(() => SqlSafetyScanner.AssertSchemaBatchIsSafe(null));
    }

    [Fact]
    public void EmptyAndCommentOnlyScripts_ProduceNoExecutableBatches()
    {
        Assert.Empty(SqlSafetyScanner.SplitSqlBatches(string.Empty));
        var commentOnly = SqlSafetyScanner.SplitSqlBatches("   \n-- only comment\n/* block */\nGO\n");
        Assert.All(commentOnly, batch => Assert.True(SqlSafetyScanner.ShouldSkipSchemaBatch(batch)));
        Assert.True(SqlSafetyScanner.ShouldSkipSchemaBatch("/* only comment */"));
    }

    [Fact]
    public void GoInsideMultilineStringsAndComments_IsNotASeparator()
    {
        var script = """
            SELECT 'line
            GO
            DROP DATABASE Personnel
            still string'
            GO
            SELECT "GO"
            GO
            SELECT [GO]
            GO
            /* 
            GO
            USE Personnel
            */
            SELECT 2
            GO -- trailing comment
            SELECT 3
            GO /* block comment */
            SELECT 4
            """;

        var batches = SqlSafetyScanner.SplitSqlBatches(script);
        Assert.Equal(6, batches.Count);
        Assert.Contains("DROP DATABASE Personnel", batches[0], StringComparison.Ordinal);
        Assert.Contains("still string", batches[0], StringComparison.Ordinal);
        Assert.Contains("SELECT \"GO\"", batches[1], StringComparison.Ordinal);
        Assert.Contains("SELECT [GO]", batches[2], StringComparison.Ordinal);
        Assert.Contains("USE Personnel", batches[3], StringComparison.Ordinal);
        Assert.Contains("SELECT 2", batches[3], StringComparison.Ordinal);
        Assert.Contains("SELECT 3", batches[4], StringComparison.Ordinal);
        Assert.Contains("SELECT 4", batches[5], StringComparison.Ordinal);

        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(batches[0], owned, SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(batches[1], owned, SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(batches[2], owned, SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(batches[3], owned, SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(batches[3] + "\nUSE Personnel", owned, SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Theory]
    [InlineData("SELECT 1\nGO\nSELECT 2", 2)]
    [InlineData("SELECT 1\nGO 1\nSELECT 2", 2)]
    [InlineData("SELECT 1\nGO 3\nSELECT 2", 4)]
    [InlineData("SELECT 1\ngo 2 -- repeat\nSELECT 2", 3)]
    [InlineData("SELECT 1\nGO 2 /* repeat */\nSELECT 2", 3)]
    [InlineData("/*c*/ GO\nSELECT 2", 1)]
    public void GoAndGoN_SplitAndExpandBatches(string script, int expectedCount)
    {
        var batches = SqlSafetyScanner.SplitSqlBatches(script);
        Assert.Equal(expectedCount, batches.Count);
        Assert.All(batches, batch => Assert.False(string.IsNullOrWhiteSpace(batch)));
    }

    [Fact]
    public void Go3_RepeatsThePrecedingBatchThreeTimes()
    {
        var batches = SqlSafetyScanner.SplitSqlBatches("SELECT 1\nGO 3\nSELECT 2");
        Assert.Equal(4, batches.Count);
        Assert.Equal("SELECT 1", batches[0]);
        Assert.Equal("SELECT 1", batches[1]);
        Assert.Equal("SELECT 1", batches[2]);
        Assert.Equal("SELECT 2", batches[3]);
    }

    [Theory]
    [InlineData("SELECT 1\nGO 0\nSELECT 2")]
    [InlineData("SELECT 1\nGO -1\nSELECT 2")]
    [InlineData("SELECT 1\nGO abc\nSELECT 2")]
    [InlineData("SELECT 1\nGO 999999999\nSELECT 2")]
    [InlineData("SELECT 1\nGO 1000000\nSELECT 2")]
    [InlineData("SELECT 1\nGO 2 extra\nSELECT 2")]
    [InlineData("SELECT 1\nGO 2 SELECT 1\nSELECT 2")]
    public void MalformedGoLines_FailClosed(string script)
    {
        var error = Assert.Throws<InvalidOperationException>(() => SqlSafetyScanner.SplitSqlBatches(script));
        Assert.Contains("fails closed", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("DROP DATABASE Personnel")]
    [InlineData("ALTER DATABASE [Personnel] SET SINGLE_USER")]
    [InlineData("CREATE DATABASE [Personnel]")]
    [InlineData("DROP /*x*/ DATABASE Personnel")]
    [InlineData("RESTORE DATABASE Personnel FROM DISK = N'x'")]
    [InlineData("BACKUP DATABASE Personnel TO DISK = N'x'")]
    [InlineData("USE Personnel")]
    [InlineData("USE [Personnel]")]
    [InlineData("USE master")]
    [InlineData("EXEC sp_detach_db N'Personnel'")]
    [InlineData("EXEC [sys].[sp_detach_db] N'Personnel'")]
    [InlineData("EXECUTE sys.sp_attach_db @dbname = N'Personnel'")]
    [InlineData("EXEC [master].[dbo].[sp_attach_single_file_db] @dbname = N'Personnel'")]
    [InlineData("SELECT * FROM OPENROWSET('SQLNCLI', 'Server=prod;', 'SELECT 1')")]
    [InlineData("SELECT * FROM OPENDATASOURCE('SQLNCLI', 'Data Source=prod;').master.dbo.sysdatabases")]
    [InlineData("SELECT * FROM OPENQUERY(Linked, 'SELECT 1')")]
    [InlineData("EXEC('SELECT 1')")]
    [InlineData("EXECUTE ('SELECT 1')")]
    [InlineData("EXEC @sql")]
    [InlineData("EXEC sp_executesql N'SELECT 1'")]
    [InlineData("EXEC sp_sqlexec 'SELECT 1'")]
    [InlineData("EXEC [master]..xp_cmdshell 'dir'")]
    [InlineData("SELECT * FROM Personnel.dbo.Employee")]
    [InlineData("SELECT * FROM Personnel..Employee")]
    [InlineData("SELECT * FROM Server.Personnel.dbo.Employee")]
    [InlineData("SELECT * FROM [Personnel].[dbo].[Employee]")]
    [InlineData("SELECT * FROM \"Personnel\".dbo.Employee")]
    [InlineData("SELECT * FROM personnel.dbo.Employee")]
    [InlineData("SELECT * FROM Personnel /*c*/ . dbo . Users")]
    [InlineData("SELECT * FROM Personnel . dbo . Employee")]
    public void ForbiddenConstructs_AreRejectedAtTokenLevel(string sql)
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
        Assert.Throws<InvalidOperationException>(() =>
            DiLifetimeSqlSafety.AssertSchemaBatchIsSafe(sql, DiLifetimeSqlSafety.CreateUniqueDatabaseName()));
    }

    [Fact]
    public void MultilineString_DoesNotHideFollowingUnsafeStatement()
    {
        var sql = """
            SELECT 'safe
            DROP DATABASE Personnel
            USE Personnel
            RESTORE DATABASE Personnel
            GO'
            DROP DATABASE Personnel
            """;
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, owned, SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Fact]
    public void EscapedQuotes_DoNotConfusePersonnelDetection()
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(
            "SELECT [Per]]sonnel], \"Per\"\"sonnel\", 'it''s GO\nDROP DATABASE'",
            owned,
            SqlFixtureSafety.LegacyDatabasePrefix);
        Assert.Throws<InvalidOperationException>(() =>
            SqlFixtureSafety.AssertSchemaBatchIsSafe(
                "SELECT * FROM [Personnel].dbo.Employee",
                owned,
                SqlFixtureSafety.LegacyDatabasePrefix));
    }

    [Fact]
    public void CommentOnlyKeywords_AndPersonnelCode_RemainSafe()
    {
        var owned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(
            "CREATE TABLE dbo.Employee (EmployeeId uniqueidentifier NOT NULL); -- RESTORE is documented here",
            owned,
            SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(
            "CREATE TABLE dbo.EmployeeSupplement (PersonnelCode nvarchar(20) NOT NULL);",
            owned,
            SqlFixtureSafety.LegacyDatabasePrefix);
        SqlFixtureSafety.AssertSchemaBatchIsSafe(
            "EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'جنسیت'",
            owned,
            SqlFixtureSafety.LegacyDatabasePrefix);
        DiLifetimeSqlSafety.AssertSchemaBatchIsSafe(
            "EXEC [sys].[sp_addextendedproperty] @name=N'MS_Description', @value=N'x'",
            DiLifetimeSqlSafety.CreateUniqueDatabaseName());
    }

    [Fact]
    public void CurrentDbScript_SplitsAndFiltersSafelyForBothFixtures()
    {
        var script = SqlFixtureSafety.ReadDbScript(SqlFixtureSafety.FindDbScript());
        SqlSafetyScanner.AssertClosed(script);

        var batches = SqlFixtureSafety.SplitSqlBatches(script);
        Assert.True(batches.Count > 100);
        Assert.Equal(batches.Count, DiLifetimeSqlSafety.SplitSqlBatches(script).Count);

        var legacyOwned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var lifetimeOwned = DiLifetimeSqlSafety.CreateUniqueDatabaseName();
        var legacyExecuted = 0;
        var lifetimeExecuted = 0;
        var skippedSetup = 0;
        var skippedOperational = 0;
        var sawCreateTable = false;
        var sawLookupSeed = false;
        var sawExtendedProperty = false;

        foreach (var batch in batches)
        {
            var skip = SqlFixtureSafety.ShouldSkipSchemaBatch(batch);
            Assert.Equal(skip, DiLifetimeSqlSafety.ShouldSkipSchemaBatch(batch));
            if (skip)
            {
                if (batch.Contains("CREATE DATABASE", StringComparison.OrdinalIgnoreCase) ||
                    batch.Contains("USE [", StringComparison.OrdinalIgnoreCase) ||
                    batch.Contains("ALTER DATABASE", StringComparison.OrdinalIgnoreCase))
                {
                    skippedSetup++;
                }

                if (batch.Contains("INSERT [dbo].[AppUser]", StringComparison.OrdinalIgnoreCase) ||
                    batch.Contains("INSERT [dbo].[Employee]", StringComparison.OrdinalIgnoreCase) ||
                    batch.Contains("INSERT [dbo].[Department]", StringComparison.OrdinalIgnoreCase))
                {
                    skippedOperational++;
                }

                continue;
            }

            SqlFixtureSafety.AssertSchemaBatchIsSafe(batch, legacyOwned, SqlFixtureSafety.LegacyDatabasePrefix);
            DiLifetimeSqlSafety.AssertSchemaBatchIsSafe(batch, lifetimeOwned);
            legacyExecuted++;
            lifetimeExecuted++;

            if (batch.Contains("CREATE TABLE", StringComparison.OrdinalIgnoreCase))
                sawCreateTable = true;
            if (batch.Contains("INSERT [dbo].[Geo]", StringComparison.OrdinalIgnoreCase))
                sawLookupSeed = true;
            if (batch.Contains("sp_addextendedproperty", StringComparison.OrdinalIgnoreCase))
                sawExtendedProperty = true;

            Assert.DoesNotContain("INSERT [dbo].[AppUser]", batch, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(legacyExecuted, lifetimeExecuted);
        Assert.True(legacyExecuted > 100);
        Assert.True(skippedSetup > 0);
        Assert.True(skippedOperational > 0);
        Assert.True(sawCreateTable);
        Assert.True(sawLookupSeed);
        Assert.True(sawExtendedProperty);
        Assert.DoesNotContain("LastPersonnel.sql", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BothFixtureSafetyFacades_ShareTheSameScannerResults()
    {
        const string sql = "CREATE TABLE dbo.Lookup (LookupId int NOT NULL);";
        var legacyOwned = SqlFixtureSafety.CreateUniqueDatabaseName(SqlFixtureSafety.LegacyDatabasePrefix);
        var lifetimeOwned = DiLifetimeSqlSafety.CreateUniqueDatabaseName();

        Assert.Equal(
            SqlFixtureSafety.SplitSqlBatches("SELECT 1\nGO\nSELECT 2").Count,
            DiLifetimeSqlSafety.SplitSqlBatches("SELECT 1\nGO\nSELECT 2").Count);
        Assert.Equal(
            SqlFixtureSafety.ShouldSkipSchemaBatch("USE [Personnel]"),
            DiLifetimeSqlSafety.ShouldSkipSchemaBatch("USE [Personnel]"));

        SqlFixtureSafety.AssertSchemaBatchIsSafe(sql, legacyOwned, SqlFixtureSafety.LegacyDatabasePrefix);
        DiLifetimeSqlSafety.AssertSchemaBatchIsSafe(sql, lifetimeOwned);
    }
}
