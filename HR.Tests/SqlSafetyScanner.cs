using System.Globalization;
using System.Text;

namespace HR.Tests;

internal enum SqlTokenKind
{
    Identifier,
    BracketedIdentifier,
    QuotedIdentifier,
    StringLiteral,
    Number,
    Punctuation,
    Operator,
    Newline,
    Whitespace,
    LineComment,
    BlockComment
}

internal readonly struct SqlToken
{
    public SqlToken(SqlTokenKind kind, string text, string value, int start, int end, int line)
    {
        Kind = kind;
        Text = text;
        Value = value;
        Start = start;
        End = end;
        Line = line;
    }

    public SqlTokenKind Kind { get; }
    public string Text { get; }
    public string Value { get; }
    public int Start { get; }
    public int End { get; }
    public int Line { get; }

    public bool IsIdentifier
        => Kind is SqlTokenKind.Identifier or SqlTokenKind.BracketedIdentifier or SqlTokenKind.QuotedIdentifier;

    public bool IsTrivia
        => Kind is SqlTokenKind.Whitespace or SqlTokenKind.Newline or SqlTokenKind.LineComment or SqlTokenKind.BlockComment;
}

/// <summary>
/// Deterministic lexical T-SQL safety scanner used by both SQL fixtures.
/// This is not a complete T-SQL parser and does not model the full SQL Server grammar.
/// </summary>
internal static class SqlSafetyScanner
{
    public const int MaxGoRepeatCount = 100;

    private static readonly HashSet<string> OperationalSeedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppUser",
        "UserRole",
        "Employee",
        "EmployeeSupplement",
        "EmployeeSelfAssessment",
        "Department",
        "Document",
        "PersonFile",
        "AssessmentAttempt",
        "AssessmentAnswer",
        "AssessmentAssignment"
    };

    private static readonly HashSet<string> ForbiddenIdentifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "RESTORE",
        "BACKUP",
        "OPENROWSET",
        "OPENDATASOURCE",
        "OPENQUERY",
        "sp_detach_db",
        "sp_attach_db",
        "sp_attach_single_file_db",
        "sp_executesql",
        "sp_sqlexec",
        "xp_cmdshell",
        "SINGLE_USER"
    };

    public static IReadOnlyList<SqlToken> Tokenize(string? sql)
    {
        if (sql is null)
        {
            throw new InvalidOperationException("SQL input is null; scanner fails closed.");
        }

        var tokens = new List<SqlToken>();
        var i = 0;
        var line = 1;
        if (sql.Length > 0 && sql[0] == '\uFEFF')
            i++;

        while (i < sql.Length)
        {
            var start = i;
            var startLine = line;
            var c = sql[i];

            if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < sql.Length && sql[i + 1] == '\n')
                    i += 2;
                else
                    i++;
                tokens.Add(new SqlToken(SqlTokenKind.Newline, sql[start..i], "\n", start, i, startLine));
                line++;
                continue;
            }

            if (IsHorizontalWhitespace(c))
            {
                i++;
                while (i < sql.Length && IsHorizontalWhitespace(sql[i]))
                    i++;
                tokens.Add(new SqlToken(SqlTokenKind.Whitespace, sql[start..i], sql[start..i], start, i, startLine));
                continue;
            }

            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                i += 2;
                while (i < sql.Length && sql[i] != '\r' && sql[i] != '\n')
                    i++;
                tokens.Add(new SqlToken(SqlTokenKind.LineComment, sql[start..i], sql[start..i], start, i, startLine));
                continue;
            }

            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                i = ReadBlockComment(sql, i, ref line);
                tokens.Add(new SqlToken(SqlTokenKind.BlockComment, sql[start..i], sql[start..i], start, i, startLine));
                continue;
            }

            if (c == '\'' || IsNationalStringPrefix(sql, i))
            {
                i = ReadSingleQuotedString(sql, i, ref line);
                tokens.Add(new SqlToken(SqlTokenKind.StringLiteral, sql[start..i], UnescapeSingleQuoted(sql[start..i]), start, i, startLine));
                continue;
            }

            if (c == '[')
            {
                i = ReadBracketedIdentifier(sql, i, ref line);
                tokens.Add(new SqlToken(SqlTokenKind.BracketedIdentifier, sql[start..i], UnescapeBracketed(sql[start..i]), start, i, startLine));
                continue;
            }

            if (c == '"')
            {
                i = ReadQuotedIdentifier(sql, i, ref line);
                tokens.Add(new SqlToken(SqlTokenKind.QuotedIdentifier, sql[start..i], UnescapeQuoted(sql[start..i]), start, i, startLine));
                continue;
            }

            if (IsIdentifierStart(c))
            {
                i++;
                while (i < sql.Length && IsIdentifierPart(sql[i]))
                    i++;
                var text = sql[start..i];
                tokens.Add(new SqlToken(SqlTokenKind.Identifier, text, text, start, i, startLine));
                continue;
            }

            if (char.IsDigit(c) || (c == '.' && i + 1 < sql.Length && char.IsDigit(sql[i + 1]) && !IsDotDot(sql, i)))
            {
                i = ReadNumber(sql, i);
                tokens.Add(new SqlToken(SqlTokenKind.Number, sql[start..i], sql[start..i], start, i, startLine));
                continue;
            }

            if (c is '.' or ';' or '(' or ')' or ',')
            {
                i++;
                tokens.Add(new SqlToken(SqlTokenKind.Punctuation, sql[start..i], sql[start..i], start, i, startLine));
                continue;
            }

            if (IsOperatorChar(c))
            {
                i++;
                while (i < sql.Length && IsOperatorChar(sql[i]) && !IsCommentStart(sql, i))
                    i++;
                tokens.Add(new SqlToken(SqlTokenKind.Operator, sql[start..i], sql[start..i], start, i, startLine));
                continue;
            }

            throw new InvalidOperationException(
                "SQL batch contains an unrecognized character; scanner fails closed.");
        }

        return tokens;
    }

    public static void AssertClosed(string? sql) => Tokenize(sql);

    public static IReadOnlyList<string> SplitSqlBatches(string? script)
    {
        if (script is null)
        {
            throw new InvalidOperationException("SQL script is null; scanner fails closed.");
        }

        var tokens = Tokenize(script);
        var batches = new List<string>();
        var batchStart = 0;
        var index = 0;
        while (index < tokens.Count)
        {
            if (TryReadGoSeparator(tokens, index, out var separatorEnd, out var repeatCount, out var goLineStart))
            {
                AddRepeatedBatch(batches, script, batchStart, goLineStart, repeatCount);
                batchStart = separatorEnd < tokens.Count ? tokens[separatorEnd].Start : script.Length;
                index = separatorEnd;
                continue;
            }

            index++;
        }

        AddRepeatedBatch(batches, script, batchStart, script.Length, 1);
        return batches;
    }

    public static bool ShouldSkipSchemaBatch(string? sql)
    {
        var tokens = SignificantTokens(sql);
        if (tokens.Count == 0)
            return true;

        if (IsStandaloneUseBatch(tokens) ||
            IsStandaloneDatabaseSetupBatch(tokens) ||
            IsOperationalSeedBatch(tokens))
        {
            return true;
        }

        return false;
    }

    public static void AssertSchemaBatchIsSafe(string? sql)
    {
        var tokens = SignificantTokens(sql);
        if (ContainsDatabaseLevelMutation(tokens) ||
            ContainsUseStatement(tokens) ||
            ContainsUnsafeDynamicSql(tokens) ||
            ContainsProductionCatalogReference(tokens) ||
            ContainsBareProductionObjectName(tokens) ||
            ContainsLinkedServerObjectReference(tokens) ||
            ContainsForbiddenIdentifier(tokens))
        {
            throw new InvalidOperationException(
                "Schema batch still targets Personnel, switches catalog, mutates a database, uses unsafe dynamic SQL, contains a four-part linked-server object reference, or contains backup/restore/attach/rowset constructs.");
        }
    }

    public static string StripComments(string? sql)
    {
        if (sql is null)
            throw new InvalidOperationException("SQL input is null; scanner fails closed.");

        var builder = new StringBuilder(sql.Length);
        foreach (var token in Tokenize(sql))
        {
            if (token.Kind == SqlTokenKind.LineComment)
            {
                continue;
            }

            if (token.Kind == SqlTokenKind.BlockComment)
            {
                builder.Append(' ');
                continue;
            }

            builder.Append(token.Text);
        }

        return builder.ToString();
    }

    public static string StripCommentsAndStrings(string? sql)
    {
        if (sql is null)
            throw new InvalidOperationException("SQL input is null; scanner fails closed.");

        var builder = new StringBuilder(sql.Length);
        foreach (var token in Tokenize(sql))
        {
            if (token.Kind is SqlTokenKind.LineComment or SqlTokenKind.BlockComment)
            {
                builder.Append(' ');
                continue;
            }

            if (token.Kind == SqlTokenKind.StringLiteral)
            {
                builder.Append("''");
                continue;
            }

            builder.Append(token.Text);
        }

        return builder.ToString();
    }

    private static List<SqlToken> SignificantTokens(string? sql)
    {
        var tokens = new List<SqlToken>();
        foreach (var token in Tokenize(sql))
        {
            if (!token.IsTrivia)
                tokens.Add(token);
        }

        return tokens;
    }

    private static bool TryReadGoSeparator(
        IReadOnlyList<SqlToken> tokens,
        int index,
        out int separatorEnd,
        out int repeatCount,
        out int goLineStart)
    {
        separatorEnd = index;
        repeatCount = 1;
        goLineStart = 0;

        if (!IsLineStart(tokens, index))
            return false;

        var cursor = index;
        while (cursor < tokens.Count &&
               tokens[cursor].Kind is SqlTokenKind.Whitespace or SqlTokenKind.BlockComment)
        {
            cursor++;
        }

        if (cursor >= tokens.Count || !IsUnquotedGo(tokens[cursor]))
            return false;

        goLineStart = tokens[index].Start;
        cursor++;

        while (cursor < tokens.Count && tokens[cursor].Kind == SqlTokenKind.Whitespace)
            cursor++;

        if (cursor < tokens.Count && tokens[cursor].Kind == SqlTokenKind.Number)
        {
            repeatCount = ParseGoRepeatCount(tokens[cursor].Value);
            cursor++;
            while (cursor < tokens.Count && tokens[cursor].Kind == SqlTokenKind.Whitespace)
                cursor++;
        }

        while (cursor < tokens.Count &&
               tokens[cursor].Kind is SqlTokenKind.Whitespace or SqlTokenKind.LineComment or SqlTokenKind.BlockComment)
        {
            if (tokens[cursor].Kind == SqlTokenKind.LineComment)
            {
                cursor++;
                break;
            }

            cursor++;
        }

        if (cursor < tokens.Count && tokens[cursor].Kind != SqlTokenKind.Newline)
        {
            throw new InvalidOperationException(
                "SQL batch contains a malformed GO separator; scanner fails closed.");
        }

        if (cursor < tokens.Count && tokens[cursor].Kind == SqlTokenKind.Newline)
            cursor++;

        separatorEnd = cursor;
        return true;
    }

    private static int ParseGoRepeatCount(string value)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ||
            parsed < 1 ||
            parsed > MaxGoRepeatCount)
        {
            throw new InvalidOperationException(
                "SQL batch contains an invalid GO repeat count; scanner fails closed.");
        }

        return (int)parsed;
    }

    private static void AddRepeatedBatch(List<string> batches, string script, int start, int end, int repeatCount)
    {
        if (start < 0)
            start = 0;
        if (end > script.Length)
            end = script.Length;
        if (end < start)
            return;

        var batch = script[start..end].Trim();
        if (batch.Length == 0)
            return;

        for (var i = 0; i < repeatCount; i++)
            batches.Add(batch);
    }

    private static bool IsLineStart(IReadOnlyList<SqlToken> tokens, int index)
    {
        if (index == 0)
            return true;

        for (var i = index - 1; i >= 0; i--)
        {
            if (tokens[i].Kind == SqlTokenKind.Newline)
                return true;
            if (tokens[i].Kind is SqlTokenKind.Whitespace or SqlTokenKind.BlockComment)
                continue;
            return false;
        }

        return true;
    }

    private static bool IsUnquotedGo(SqlToken token)
        => token.Kind == SqlTokenKind.Identifier &&
           string.Equals(token.Value, "GO", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsDatabaseLevelMutation(List<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!tokens[i].IsIdentifier)
                continue;

            if ((IdentifierEquals(tokens[i], "DROP") ||
                 IdentifierEquals(tokens[i], "ALTER") ||
                 IdentifierEquals(tokens[i], "CREATE")) &&
                i + 1 < tokens.Count &&
                IdentifierEquals(tokens[i + 1], "DATABASE"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsUseStatement(List<SqlToken> tokens)
        => tokens.Exists(token => IdentifierEquals(token, "USE"));

    private static bool ContainsForbiddenIdentifier(List<SqlToken> tokens)
        => tokens.Exists(token => token.IsIdentifier && ForbiddenIdentifiers.Contains(token.Value));

    private static bool ContainsUnsafeDynamicSql(List<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!IdentifierEquals(tokens[i], "EXEC") && !IdentifierEquals(tokens[i], "EXECUTE"))
                continue;

            if (i + 1 >= tokens.Count)
                return true;

            var next = tokens[i + 1];
            if (next.Kind is SqlTokenKind.StringLiteral ||
                (next.Kind == SqlTokenKind.Punctuation && next.Value == "(") ||
                (next.Kind == SqlTokenKind.Identifier && next.Value.StartsWith('@')))
            {
                return true;
            }

            if (IsAllowlistedExtendedPropertyExec(tokens, i + 1))
                continue;

            return true;
        }

        return false;
    }

    private static bool IsAllowlistedExtendedPropertyExec(List<SqlToken> tokens, int index)
    {
        if (index + 2 >= tokens.Count)
            return false;

        return IdentifierEquals(tokens[index], "sys") &&
               tokens[index + 1].Kind == SqlTokenKind.Punctuation &&
               tokens[index + 1].Value == "." &&
               IdentifierEquals(tokens[index + 2], "sp_addextendedproperty");
    }

    private static bool ContainsProductionCatalogReference(List<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!tokens[i].IsIdentifier ||
                !string.Equals(tokens[i].Value, SqlFixtureSafety.ProductionDatabaseName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (i + 1 < tokens.Count && IsDot(tokens[i + 1]))
                return true;
            if (i > 0 &&
                IsDot(tokens[i - 1]) &&
                i + 1 < tokens.Count &&
                IsDot(tokens[i + 1]))
            {
                return true;
            }

            if (i > 0 && IdentifierEquals(tokens[i - 1], "USE"))
                return true;
            if (i > 1 &&
                IdentifierEquals(tokens[i - 1], "DATABASE") &&
                (IdentifierEquals(tokens[i - 2], "CREATE") ||
                 IdentifierEquals(tokens[i - 2], "ALTER") ||
                 IdentifierEquals(tokens[i - 2], "DROP")))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsStandaloneUseBatch(List<SqlToken> tokens)
    {
        if (tokens.Count is < 2 or > 3)
            return false;
        if (!IdentifierEquals(tokens[0], "USE"))
            return false;
        if (!tokens[1].IsIdentifier)
            return false;
        if (tokens.Count == 3 && !(tokens[2].Kind == SqlTokenKind.Punctuation && tokens[2].Value == ";"))
            return false;

        return IdentifierEquals(tokens[1], "master") ||
               IdentifierEquals(tokens[1], SqlFixtureSafety.ProductionDatabaseName);
    }

    private static bool IsStandaloneDatabaseSetupBatch(List<SqlToken> tokens)
    {
        if (ContainsNonDatabaseSetupStatement(tokens))
            return false;

        if (ContainsDatabaseLevelMutation(tokens))
            return true;

        return tokens.Exists(token =>
            IdentifierEquals(token, "sp_fulltext_database") ||
            IdentifierEquals(token, "sp_db_vardecimal_storage_format") ||
            IdentifierEquals(token, "QUERY_STORE") ||
            IdentifierEquals(token, "FULLTEXTSERVICEPROPERTY"));
    }

    private static bool ContainsNonDatabaseSetupStatement(List<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (IdentifierEquals(tokens[i], "INSERT"))
                return true;
            if (i + 1 >= tokens.Count)
                continue;
            if (IdentifierEquals(tokens[i], "CREATE") &&
                (IdentifierEquals(tokens[i + 1], "TABLE") ||
                 IdentifierEquals(tokens[i + 1], "SCHEMA") ||
                 IdentifierEquals(tokens[i + 1], "VIEW") ||
                 IdentifierEquals(tokens[i + 1], "PROC") ||
                 IdentifierEquals(tokens[i + 1], "PROCEDURE")))
            {
                return true;
            }

            if (IdentifierEquals(tokens[i], "ALTER") && IdentifierEquals(tokens[i + 1], "TABLE"))
                return true;
        }

        return false;
    }

    private static bool IsOperationalSeedBatch(List<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (IdentifierEquals(tokens[i], "INSERT") && TryReadTableName(tokens, i + 1, out var insertTable) &&
                OperationalSeedTables.Contains(insertTable))
            {
                return true;
            }

            if (IdentifierEquals(tokens[i], "SET") &&
                i + 1 < tokens.Count &&
                IdentifierEquals(tokens[i + 1], "IDENTITY_INSERT") &&
                TryReadTableName(tokens, i + 2, out var identityTable) &&
                OperationalSeedTables.Contains(identityTable))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryReadTableName(List<SqlToken> tokens, int index, out string table)
    {
        table = string.Empty;
        if (index < tokens.Count && IdentifierEquals(tokens[index], "INTO"))
            index++;

        if (index >= tokens.Count || !tokens[index].IsIdentifier)
            return false;

        if (index + 2 < tokens.Count && IsDot(tokens[index + 1]) && tokens[index + 2].IsIdentifier)
        {
            table = tokens[index + 2].Value;
            return true;
        }

        if (index + 3 < tokens.Count &&
            IsDot(tokens[index + 1]) &&
            IsDot(tokens[index + 2]) &&
            tokens[index + 3].IsIdentifier)
        {
            table = tokens[index + 3].Value;
            return true;
        }

        table = tokens[index].Value;
        return true;
    }

    private static bool ContainsBareProductionObjectName(List<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (IdentifierEquals(tokens[i], "FROM") && FromClauseContainsProductionObject(tokens, i))
                return true;

            if ((IdentifierEquals(tokens[i], "JOIN") || IdentifierEquals(tokens[i], "APPLY")) &&
                ObjectNameAtContainsProduction(tokens, i + 1))
            {
                return true;
            }

            if (IdentifierEquals(tokens[i], "INSERT") &&
                ObjectNameAtContainsProduction(tokens, SkipOptionalInto(tokens, SkipTopClause(tokens, i + 1))))
            {
                return true;
            }

            if (IdentifierEquals(tokens[i], "UPDATE") &&
                ObjectNameAtContainsProduction(tokens, SkipTopClause(tokens, i + 1)))
            {
                return true;
            }

            if (IdentifierEquals(tokens[i], "DELETE"))
            {
                var target = SkipTopClause(tokens, i + 1);
                if (target < tokens.Count && IdentifierEquals(tokens[target], "FROM"))
                    target++;
                if (ObjectNameAtContainsProduction(tokens, target))
                    return true;
            }

            if (IdentifierEquals(tokens[i], "MERGE") &&
                ObjectNameAtContainsProduction(tokens, SkipOptionalInto(tokens, SkipTopClause(tokens, i + 1))))
            {
                return true;
            }

            if (IdentifierEquals(tokens[i], "INTO") &&
                ObjectNameAtContainsProduction(tokens, i + 1))
            {
                return true;
            }

            if (IdentifierEquals(tokens[i], "REFERENCES") &&
                ObjectNameAtContainsProduction(tokens, i + 1))
            {
                return true;
            }

            if (IdentifierEquals(tokens[i], "TRUNCATE") &&
                i + 1 < tokens.Count &&
                IdentifierEquals(tokens[i + 1], "TABLE") &&
                ObjectNameAtContainsProduction(tokens, i + 2))
            {
                return true;
            }

            if ((IdentifierEquals(tokens[i], "CREATE") ||
                 IdentifierEquals(tokens[i], "ALTER") ||
                 IdentifierEquals(tokens[i], "DROP")) &&
                TryGetTableKeywordIndex(tokens, i, out var tableIndex) &&
                ObjectNameAtContainsProduction(tokens, SkipIfExists(tokens, tableIndex + 1)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool FromClauseContainsProductionObject(List<SqlToken> tokens, int fromIndex)
    {
        var i = fromIndex + 1;
        while (i < tokens.Count)
        {
            if (IsFromClauseTerminator(tokens, i) || IsJoinOrApplyKeyword(tokens[i]))
                return false;

            if (IsPunctuation(tokens[i], "("))
            {
                i = SkipBalancedParentheses(tokens, i);
                i = SkipTableHints(tokens, i);
                i = SkipOptionalAlias(tokens, i);
                if (i < tokens.Count && IsPunctuation(tokens[i], ","))
                {
                    i++;
                    continue;
                }

                continue;
            }

            if (!TryReadMultipartName(tokens, i, out var parts, out var nextIndex, out var malformed))
            {
                if (tokens[i].IsIdentifier && IsProductionName(tokens[i].Value))
                    return true;
                return malformed;
            }

            if (malformed)
            {
                throw new InvalidOperationException(
                    "SQL batch contains a malformed object-name chain; scanner fails closed.");
            }

            if (ObjectNameContainsProduction(parts))
                return true;

            i = SkipTableHints(tokens, nextIndex);
            i = SkipOptionalAlias(tokens, i);
            if (i < tokens.Count && IsPunctuation(tokens[i], ","))
            {
                i++;
                continue;
            }

            if (i < tokens.Count &&
                !IsFromClauseTerminator(tokens, i) &&
                !IsJoinOrApplyKeyword(tokens[i]) &&
                tokens[i].IsIdentifier &&
                IsProductionName(tokens[i].Value))
            {
                return true;
            }

            return false;
        }

        return false;
    }

    private static bool ObjectNameAtContainsProduction(List<SqlToken> tokens, int index)
    {
        if (index >= tokens.Count)
            return false;

        if (IsPunctuation(tokens[index], "("))
            return false;

        if (!TryReadMultipartName(tokens, index, out var parts, out _, out var malformed))
        {
            if (tokens[index].IsIdentifier && IsProductionName(tokens[index].Value))
                return true;
            if (malformed)
            {
                throw new InvalidOperationException(
                    "SQL batch contains a malformed object-name chain; scanner fails closed.");
            }

            return false;
        }

        if (malformed)
        {
            throw new InvalidOperationException(
                "SQL batch contains a malformed object-name chain; scanner fails closed.");
        }

        return ObjectNameContainsProduction(parts);
    }

    private static bool ContainsLinkedServerObjectReference(List<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].IsIdentifier && (i == 0 || !IsDot(tokens[i - 1])))
            {
                if (!TryReadMultipartName(tokens, i, out var parts, out _, out var malformed))
                    continue;

                if (malformed && parts.Count >= 3)
                {
                    throw new InvalidOperationException(
                        "SQL batch contains a malformed object-name chain; scanner fails closed.");
                }

                if (parts.Count >= 4)
                    return true;
            }

            if (IsDot(tokens[i]) && (i == 0 || (!tokens[i - 1].IsIdentifier && !IsDot(tokens[i - 1]))))
            {
                if (TryReadLeadingDotChain(tokens, i, out var leadingParts, out var leadingMalformed) &&
                    (leadingMalformed || leadingParts >= 4))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryReadMultipartName(
        List<SqlToken> tokens,
        int index,
        out List<string> parts,
        out int nextIndex,
        out bool malformed)
    {
        parts = new List<string>();
        nextIndex = index;
        malformed = false;

        if (index >= tokens.Count || !tokens[index].IsIdentifier)
            return false;

        parts.Add(tokens[index].Value);
        var i = index + 1;
        while (i < tokens.Count && IsDot(tokens[i]))
        {
            i++;
            if (i < tokens.Count && tokens[i].IsIdentifier)
            {
                parts.Add(tokens[i].Value);
                i++;
                continue;
            }

            if (i < tokens.Count && IsDot(tokens[i]))
            {
                parts.Add(string.Empty);
                continue;
            }

            malformed = true;
            break;
        }

        nextIndex = i;
        return true;
    }

    private static bool TryReadLeadingDotChain(
        List<SqlToken> tokens,
        int index,
        out int partCount,
        out bool malformed)
    {
        partCount = 0;
        malformed = false;
        if (index >= tokens.Count || !IsDot(tokens[index]))
            return false;

        var i = index;
        while (i < tokens.Count && IsDot(tokens[i]))
        {
            partCount++;
            i++;
            if (i < tokens.Count && tokens[i].IsIdentifier)
            {
                partCount++;
                i++;
                while (i < tokens.Count && IsDot(tokens[i]))
                {
                    i++;
                    if (i < tokens.Count && tokens[i].IsIdentifier)
                    {
                        partCount++;
                        i++;
                        continue;
                    }

                    if (i < tokens.Count && IsDot(tokens[i]))
                    {
                        partCount++;
                        continue;
                    }

                    malformed = true;
                    return true;
                }

                return true;
            }

            if (i < tokens.Count && IsDot(tokens[i]))
                continue;

            malformed = true;
            return true;
        }

        return partCount > 0;
    }

    private static bool ObjectNameContainsProduction(List<string> parts)
    {
        foreach (var part in parts)
        {
            if (IsProductionName(part))
                return true;
        }

        return false;
    }

    private static bool IsProductionName(string value)
        => string.Equals(value, SqlFixtureSafety.ProductionDatabaseName, StringComparison.OrdinalIgnoreCase);

    private static int SkipTopClause(List<SqlToken> tokens, int index)
    {
        if (index >= tokens.Count || !IdentifierEquals(tokens[index], "TOP"))
            return index;

        index++;
        if (index < tokens.Count && IsPunctuation(tokens[index], "("))
            index = SkipBalancedParentheses(tokens, index);
        else if (index < tokens.Count &&
                 (tokens[index].Kind == SqlTokenKind.Number || tokens[index].IsIdentifier))
        {
            index++;
        }

        if (index < tokens.Count && IdentifierEquals(tokens[index], "PERCENT"))
            index++;
        if (index + 1 < tokens.Count &&
            IdentifierEquals(tokens[index], "WITH") &&
            IdentifierEquals(tokens[index + 1], "TIES"))
        {
            index += 2;
        }

        return index;
    }

    private static int SkipOptionalInto(List<SqlToken> tokens, int index)
        => index < tokens.Count && IdentifierEquals(tokens[index], "INTO") ? index + 1 : index;

    private static int SkipIfExists(List<SqlToken> tokens, int index)
    {
        if (index + 1 < tokens.Count &&
            IdentifierEquals(tokens[index], "IF") &&
            IdentifierEquals(tokens[index + 1], "EXISTS"))
        {
            return index + 2;
        }

        return index;
    }

    private static bool TryGetTableKeywordIndex(List<SqlToken> tokens, int verbIndex, out int tableIndex)
    {
        tableIndex = -1;
        var i = verbIndex + 1;
        if (i < tokens.Count && IdentifierEquals(tokens[i], "TABLE"))
        {
            tableIndex = i;
            return true;
        }

        return false;
    }

    private static int SkipTableHints(List<SqlToken> tokens, int index)
    {
        if (index < tokens.Count && IdentifierEquals(tokens[index], "WITH") &&
            index + 1 < tokens.Count &&
            IsPunctuation(tokens[index + 1], "("))
        {
            return SkipBalancedParentheses(tokens, index + 1);
        }

        if (index < tokens.Count && IsPunctuation(tokens[index], "("))
            return SkipBalancedParentheses(tokens, index);

        return index;
    }

    private static int SkipOptionalAlias(List<SqlToken> tokens, int index)
    {
        if (index < tokens.Count && IdentifierEquals(tokens[index], "AS"))
        {
            index++;
            if (index < tokens.Count && tokens[index].IsIdentifier)
                return index + 1;
            return index;
        }

        if (index < tokens.Count &&
            tokens[index].IsIdentifier &&
            !IsAliasTerminator(tokens[index]))
        {
            return index + 1;
        }

        return index;
    }

    private static int SkipBalancedParentheses(List<SqlToken> tokens, int index)
    {
        if (index >= tokens.Count || !IsPunctuation(tokens[index], "("))
            return index;

        var depth = 0;
        for (var i = index; i < tokens.Count; i++)
        {
            if (IsPunctuation(tokens[i], "("))
                depth++;
            else if (IsPunctuation(tokens[i], ")"))
            {
                depth--;
                if (depth == 0)
                    return i + 1;
            }
        }

        throw new InvalidOperationException(
            "SQL batch contains an unclosed parenthesis; scanner fails closed.");
    }

    private static bool IsFromClauseTerminator(List<SqlToken> tokens, int index)
    {
        if (index >= tokens.Count)
            return true;

        var token = tokens[index];
        if (IsPunctuation(token, ";") || IsPunctuation(token, ")"))
            return true;

        if (!token.IsIdentifier)
            return false;

        return IdentifierEquals(token, "WHERE") ||
               IdentifierEquals(token, "GROUP") ||
               IdentifierEquals(token, "HAVING") ||
               IdentifierEquals(token, "ORDER") ||
               IdentifierEquals(token, "UNION") ||
               IdentifierEquals(token, "EXCEPT") ||
               IdentifierEquals(token, "INTERSECT") ||
               IdentifierEquals(token, "FOR") ||
               IdentifierEquals(token, "OPTION") ||
               IdentifierEquals(token, "ON") ||
               IdentifierEquals(token, "SET") ||
               IdentifierEquals(token, "INTO");
    }

    private static bool IsJoinOrApplyKeyword(SqlToken token)
        => IdentifierEquals(token, "JOIN") ||
           IdentifierEquals(token, "APPLY") ||
           IdentifierEquals(token, "INNER") ||
           IdentifierEquals(token, "LEFT") ||
           IdentifierEquals(token, "RIGHT") ||
           IdentifierEquals(token, "FULL") ||
           IdentifierEquals(token, "CROSS") ||
           IdentifierEquals(token, "OUTER");

    private static bool IsAliasTerminator(SqlToken token)
        => IsJoinOrApplyKeyword(token) ||
           IdentifierEquals(token, "WHERE") ||
           IdentifierEquals(token, "GROUP") ||
           IdentifierEquals(token, "HAVING") ||
           IdentifierEquals(token, "ORDER") ||
           IdentifierEquals(token, "UNION") ||
           IdentifierEquals(token, "EXCEPT") ||
           IdentifierEquals(token, "INTERSECT") ||
           IdentifierEquals(token, "FOR") ||
           IdentifierEquals(token, "OPTION") ||
           IdentifierEquals(token, "ON") ||
           IdentifierEquals(token, "SET") ||
           IdentifierEquals(token, "INTO") ||
           IdentifierEquals(token, "WITH") ||
           IdentifierEquals(token, "PIVOT") ||
           IdentifierEquals(token, "UNPIVOT") ||
           IdentifierEquals(token, "WHEN") ||
           IdentifierEquals(token, "USING");

    private static bool IdentifierEquals(SqlToken token, string value)
        => token.IsIdentifier && string.Equals(token.Value, value, StringComparison.OrdinalIgnoreCase);

    private static bool IsDot(SqlToken token)
        => token.Kind == SqlTokenKind.Punctuation && token.Value == ".";

    private static bool IsPunctuation(SqlToken token, string value)
        => token.Kind == SqlTokenKind.Punctuation && token.Value == value;

    private static int ReadBlockComment(string sql, int start, ref int line)
    {
        var i = start + 2;
        var depth = 1;
        while (i < sql.Length)
        {
            if (sql[i] == '\r' || sql[i] == '\n')
            {
                if (sql[i] == '\r' && i + 1 < sql.Length && sql[i + 1] == '\n')
                    i++;
                line++;
                i++;
                continue;
            }

            if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                depth++;
                i += 2;
                continue;
            }

            if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/')
            {
                depth--;
                i += 2;
                if (depth == 0)
                    return i;
                continue;
            }

            i++;
        }

        throw new InvalidOperationException(
            "SQL batch contains an unclosed block comment; scanner fails closed.");
    }

    private static int ReadSingleQuotedString(string sql, int start, ref int line)
    {
        var i = start;
        if (IsNationalStringPrefix(sql, i))
            i++;
        i++;
        while (i < sql.Length)
        {
            if (sql[i] == '\r' || sql[i] == '\n')
            {
                if (sql[i] == '\r' && i + 1 < sql.Length && sql[i + 1] == '\n')
                    i++;
                line++;
                i++;
                continue;
            }

            if (sql[i] == '\'')
            {
                if (i + 1 < sql.Length && sql[i + 1] == '\'')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        throw new InvalidOperationException(
            "SQL batch contains an unclosed string literal; scanner fails closed.");
    }

    private static int ReadBracketedIdentifier(string sql, int start, ref int line)
    {
        var i = start + 1;
        while (i < sql.Length)
        {
            if (sql[i] == '\r' || sql[i] == '\n')
            {
                if (sql[i] == '\r' && i + 1 < sql.Length && sql[i + 1] == '\n')
                    i++;
                line++;
                i++;
                continue;
            }

            if (sql[i] == ']')
            {
                if (i + 1 < sql.Length && sql[i + 1] == ']')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        throw new InvalidOperationException(
            "SQL batch contains an unclosed bracket identifier; scanner fails closed.");
    }

    private static int ReadQuotedIdentifier(string sql, int start, ref int line)
    {
        var i = start + 1;
        while (i < sql.Length)
        {
            if (sql[i] == '\r' || sql[i] == '\n')
            {
                if (sql[i] == '\r' && i + 1 < sql.Length && sql[i + 1] == '\n')
                    i++;
                line++;
                i++;
                continue;
            }

            if (sql[i] == '"')
            {
                if (i + 1 < sql.Length && sql[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        throw new InvalidOperationException(
            "SQL batch contains an unclosed quoted identifier; scanner fails closed.");
    }

    private static int ReadNumber(string sql, int start)
    {
        var i = start;
        if (sql[i] == '0' && i + 1 < sql.Length && (sql[i + 1] == 'x' || sql[i + 1] == 'X'))
        {
            i += 2;
            if (i >= sql.Length || !Uri.IsHexDigit(sql[i]))
            {
                throw new InvalidOperationException(
                    "SQL batch contains a malformed numeric literal; scanner fails closed.");
            }

            while (i < sql.Length && Uri.IsHexDigit(sql[i]))
                i++;
            return i;
        }

        while (i < sql.Length && char.IsDigit(sql[i]))
            i++;
        if (i < sql.Length && sql[i] == '.' && i + 1 < sql.Length && char.IsDigit(sql[i + 1]))
        {
            i++;
            while (i < sql.Length && char.IsDigit(sql[i]))
                i++;
        }

        if (i < sql.Length && (sql[i] == 'e' || sql[i] == 'E'))
        {
            var exp = i + 1;
            if (exp < sql.Length && (sql[exp] == '+' || sql[exp] == '-'))
                exp++;
            if (exp < sql.Length && char.IsDigit(sql[exp]))
            {
                i = exp + 1;
                while (i < sql.Length && char.IsDigit(sql[i]))
                    i++;
            }
        }

        return i;
    }

    private static string UnescapeSingleQuoted(string text)
    {
        var value = text;
        if (value.Length >= 2 && (value[0] == 'N' || value[0] == 'n') && value[1] == '\'')
            value = value[1..];
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            value = value[1..^1];
        return value.Replace("''", "'", StringComparison.Ordinal);
    }

    private static string UnescapeBracketed(string text)
    {
        if (text.Length >= 2 && text[0] == '[' && text[^1] == ']')
            return text[1..^1].Replace("]]", "]", StringComparison.Ordinal);
        return text;
    }

    private static string UnescapeQuoted(string text)
    {
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
            return text[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        return text;
    }

    private static bool IsNationalStringPrefix(string sql, int index)
        => (sql[index] == 'N' || sql[index] == 'n') &&
           index + 1 < sql.Length &&
           sql[index + 1] == '\'' &&
           (index == 0 || !IsIdentifierPart(sql[index - 1]));

    private static bool IsIdentifierStart(char c)
        => char.IsLetter(c) || c is '_' or '@' or '#';

    private static bool IsIdentifierPart(char c)
        => char.IsLetterOrDigit(c) || c is '_' or '@' or '#' or '$';

    private static bool IsHorizontalWhitespace(char c)
        => c is ' ' or '\t' or '\f' or '\v';

    private static bool IsOperatorChar(char c)
        => c is '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '~' or '^' or '&' or '|' or ':' or '\\';

    private static bool IsCommentStart(string sql, int index)
        => index + 1 < sql.Length &&
           ((sql[index] == '-' && sql[index + 1] == '-') ||
            (sql[index] == '/' && sql[index + 1] == '*'));

    private static bool IsDotDot(string sql, int index)
        => sql[index] == '.' && index + 1 < sql.Length && sql[index + 1] == '.';
}
