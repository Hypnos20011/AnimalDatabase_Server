using System.Text;

namespace AnimalDatabase.Api.Tests;

public class DeploySchemaSqlTests
{
    [Fact]
    public void Fresh_database_init_loads_schema_sql()
    {
        var compose = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "deploy", "docker-compose.yml"));

        Assert.Contains("./schema.sql:/docker-entrypoint-initdb.d/01-schema.sql:ro", compose);
    }

    [Fact]
    public void Inserts_match_the_table_columns_that_exist_when_they_run()
    {
        var analysis = SchemaSql.Analyze(ReadSchema());

        Assert.Empty(analysis.Errors);
        Assert.Contains("animal_images", analysis.InsertedTables);
        Assert.Contains("animals", analysis.InsertedTables);
        Assert.Contains("searches", analysis.InsertedTables);
        Assert.Contains("extinct_animals", analysis.InsertedTables);
        Assert.Contains("extinct_animal_fossil_areas", analysis.InsertedTables);
    }

    [Fact]
    public void Seed_rows_are_committed_after_autocommit_is_turned_off()
    {
        var analysis = SchemaSql.Analyze(ReadSchema());

        Assert.True(analysis.SawAutocommitOff, "schema.sql never turns autocommit off.");
        Assert.False(analysis.HasUncommittedWrites,
            "schema.sql turns autocommit off and then writes seed rows without a final COMMIT.");
        Assert.True(analysis.LastStatementIsCommit,
            "schema.sql must COMMIT after the last seed write so an empty database keeps those rows.");
    }

    private static string ReadSchema() =>
        File.ReadAllText(Path.Combine(FindRepositoryRoot(), "deploy", "schema.sql"));

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AnimalDatabase.Api.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find AnimalDatabase.Api.sln above the test output directory.");
    }

    private sealed class SchemaSql
    {
        public List<string> Errors { get; } = [];
        public HashSet<string> InsertedTables { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool SawAutocommitOff { get; private set; }
        public bool HasUncommittedWrites { get; private set; }
        public bool LastStatementIsCommit { get; private set; }

        public static SchemaSql Analyze(string sql)
        {
            var analysis = new SchemaSql();
            var tables = new Dictionary<string, List<Column>>(StringComparer.OrdinalIgnoreCase);
            var autocommit = true;
            var dirty = false;
            string? lastStatement = null;

            foreach (var statement in SplitStatements(sql))
            {
                lastStatement = statement;
                var normalized = CollapseWhitespace(statement);
                if (StartsWithKeyword(normalized, "CREATE TABLE"))
                {
                    var table = ParseCreateTable(statement);
                    tables[table.Name] = table.Columns;
                    continue;
                }

                if (StartsWithKeyword(normalized, "ALTER TABLE") &&
                    normalized.Contains("ADD COLUMN", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyAddColumns(statement, tables, analysis.Errors);
                    continue;
                }

                if (TryReadAutocommit(normalized, out var enabled))
                {
                    autocommit = enabled;
                    if (!enabled)
                    {
                        analysis.SawAutocommitOff = true;
                    }
                    else
                    {
                        dirty = false;
                    }

                    continue;
                }

                if (StartsWithKeyword(normalized, "COMMIT"))
                {
                    dirty = false;
                    continue;
                }

                if (StartsWithKeyword(normalized, "INSERT INTO"))
                {
                    ValidateInsert(statement, tables, analysis);
                    if (!autocommit)
                    {
                        dirty = true;
                    }

                    continue;
                }

                if ((StartsWithKeyword(normalized, "UPDATE") || StartsWithKeyword(normalized, "DELETE")) &&
                    !autocommit)
                {
                    dirty = true;
                }
            }

            analysis.HasUncommittedWrites = dirty;
            analysis.LastStatementIsCommit = lastStatement is not null &&
                StartsWithKeyword(CollapseWhitespace(lastStatement), "COMMIT");
            return analysis;
        }

        private static void ValidateInsert(
            string statement,
            IReadOnlyDictionary<string, List<Column>> tables,
            SchemaSql analysis)
        {
            var cursor = SkipKeyword(statement, "INSERT INTO");
            var tableName = ReadIdentifier(statement, ref cursor);
            analysis.InsertedTables.Add(tableName);
            if (!tables.TryGetValue(tableName, out var columns))
            {
                analysis.Errors.Add($"INSERT INTO `{tableName}` runs before that table is created.");
                return;
            }

            cursor = SkipWhitespace(statement, cursor);
            List<string>? listedColumns = null;
            if (cursor < statement.Length && statement[cursor] == '(')
            {
                listedColumns = ReadIdentifierList(statement, ref cursor);
            }

            cursor = SkipWhitespace(statement, cursor);
            var targetColumns = listedColumns ?? columns.Select(column => column.Name).ToList();
            if (listedColumns is not null)
            {
                foreach (var listed in listedColumns)
                {
                    if (columns.All(column => !column.Name.Equals(listed, StringComparison.OrdinalIgnoreCase)))
                    {
                        analysis.Errors.Add($"INSERT INTO `{tableName}` names unknown column `{listed}`.");
                    }
                }

                foreach (var required in columns.Where(column => column.Required))
                {
                    if (listedColumns.All(listed => !listed.Equals(required.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        analysis.Errors.Add(
                            $"INSERT INTO `{tableName}` omits required column `{required.Name}`.");
                    }
                }
            }

            if (StartsWithKeyword(statement[cursor..], "VALUES"))
            {
                cursor = SkipKeyword(statement[cursor..], "VALUES") + cursor;
                var rows = SplitTopLevel(statement[cursor..], ',');
                for (var index = 0; index < rows.Count; index++)
                {
                    var row = rows[index].Trim();
                    if (row.Length < 2 || row[0] != '(' || row[^1] != ')')
                    {
                        analysis.Errors.Add($"INSERT INTO `{tableName}` row {index + 1} is not a value tuple.");
                        continue;
                    }

                    var valueCount = SplitTopLevel(row[1..^1], ',').Count;
                    if (valueCount != targetColumns.Count)
                    {
                        var shape = listedColumns is null ? "positional" : "named";
                        analysis.Errors.Add(
                            $"INSERT INTO `{tableName}` row {index + 1} has {valueCount} {shape} values for {targetColumns.Count} columns.");
                    }
                }
            }
            else if (listedColumns is null)
            {
                analysis.Errors.Add(
                    $"INSERT INTO `{tableName}` has no column list and no VALUES rows, so column counts cannot be checked.");
            }
        }

        private static (string Name, List<Column> Columns) ParseCreateTable(string statement)
        {
            var cursor = SkipKeyword(statement, "CREATE TABLE");
            cursor = SkipWhitespace(statement, cursor);
            if (StartsWithKeyword(statement[cursor..], "IF NOT EXISTS"))
            {
                cursor += SkipKeyword(statement[cursor..], "IF NOT EXISTS");
            }

            var name = ReadIdentifier(statement, ref cursor);
            cursor = SkipWhitespace(statement, cursor);
            if (cursor >= statement.Length || statement[cursor] != '(')
            {
                throw new InvalidOperationException($"CREATE TABLE `{name}` is missing a column list.");
            }

            var body = ReadParenthesized(statement, ref cursor);
            var columns = new List<Column>();
            foreach (var part in SplitTopLevel(body, ','))
            {
                var definition = part.Trim();
                if (definition.Length == 0 || IsTableConstraint(definition))
                {
                    continue;
                }

                var columnCursor = 0;
                var columnName = ReadIdentifier(definition, ref columnCursor);
                columns.Add(new Column(columnName, IsRequired(definition[columnCursor..])));
            }

            return (name, columns);
        }

        private static void ApplyAddColumns(
            string statement,
            IDictionary<string, List<Column>> tables,
            List<string> errors)
        {
            var cursor = SkipKeyword(statement, "ALTER TABLE");
            var tableName = ReadIdentifier(statement, ref cursor);
            if (!tables.TryGetValue(tableName, out var columns))
            {
                errors.Add($"ALTER TABLE `{tableName}` runs before that table is created.");
                return;
            }

            foreach (var part in SplitTopLevel(statement[cursor..], ','))
            {
                var clause = part.Trim();
                if (!StartsWithKeyword(clause, "ADD COLUMN"))
                {
                    continue;
                }

                var columnCursor = SkipKeyword(clause, "ADD COLUMN");
                var columnName = ReadIdentifier(clause, ref columnCursor);
                columns.Add(new Column(columnName, IsRequired(clause[columnCursor..])));
            }
        }

        private static bool IsRequired(string definition)
        {
            var normalized = CollapseWhitespace(definition);
            return normalized.Contains("NOT NULL", StringComparison.OrdinalIgnoreCase) &&
                   !normalized.Contains("DEFAULT", StringComparison.OrdinalIgnoreCase) &&
                   !normalized.Contains("AUTO_INCREMENT", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTableConstraint(string definition)
        {
            var normalized = CollapseWhitespace(definition);
            return StartsWithKeyword(normalized, "PRIMARY KEY") ||
                   StartsWithKeyword(normalized, "KEY") ||
                   StartsWithKeyword(normalized, "UNIQUE") ||
                   StartsWithKeyword(normalized, "INDEX") ||
                   StartsWithKeyword(normalized, "CONSTRAINT") ||
                   StartsWithKeyword(normalized, "FOREIGN KEY");
        }

        private static bool TryReadAutocommit(string normalized, out bool enabled)
        {
            enabled = true;
            var compact = normalized.Replace(" ", "", StringComparison.Ordinal);
            if (compact.Equals("SETAUTOCOMMIT=0", StringComparison.OrdinalIgnoreCase) ||
                compact.Equals("AUTOCOMMIT=0", StringComparison.OrdinalIgnoreCase))
            {
                enabled = false;
                return true;
            }

            if (compact.Equals("SETAUTOCOMMIT=1", StringComparison.OrdinalIgnoreCase) ||
                compact.Equals("AUTOCOMMIT=1", StringComparison.OrdinalIgnoreCase))
            {
                enabled = true;
                return true;
            }

            return false;
        }

        private static List<string> SplitStatements(string sql)
        {
            var statements = new List<string>();
            var buffer = new StringBuilder();
            for (var i = 0; i < sql.Length; i++)
            {
                var current = sql[i];
                if (current == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
                {
                    while (i < sql.Length && sql[i] != '\n')
                    {
                        i++;
                    }

                    continue;
                }

                if (current == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/'))
                    {
                        i++;
                    }

                    i++;
                    continue;
                }

                if (current == '\'')
                {
                    AppendString(sql, ref i, buffer);
                    continue;
                }

                if (current == ';')
                {
                    var statement = buffer.ToString().Trim();
                    if (statement.Length > 0)
                    {
                        statements.Add(statement);
                    }

                    buffer.Clear();
                    continue;
                }

                buffer.Append(current);
            }

            var tail = buffer.ToString().Trim();
            if (tail.Length > 0)
            {
                statements.Add(tail);
            }

            return statements;
        }

        private static List<string> SplitTopLevel(string text, char separator)
        {
            var parts = new List<string>();
            var buffer = new StringBuilder();
            var depth = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var current = text[i];
                if (current == '\'')
                {
                    AppendString(text, ref i, buffer);
                    continue;
                }

                if (current == '(')
                {
                    depth++;
                }
                else if (current == ')')
                {
                    depth--;
                }
                else if (current == separator && depth == 0)
                {
                    var part = buffer.ToString().Trim();
                    if (part.Length > 0)
                    {
                        parts.Add(part);
                    }

                    buffer.Clear();
                    continue;
                }

                buffer.Append(current);
            }

            var tail = buffer.ToString().Trim();
            if (tail.Length > 0)
            {
                parts.Add(tail);
            }

            return parts;
        }

        private static void AppendString(string text, ref int index, StringBuilder buffer)
        {
            buffer.Append(text[index]);
            for (index++; index < text.Length; index++)
            {
                buffer.Append(text[index]);
                if (text[index] == '\\' && index + 1 < text.Length)
                {
                    buffer.Append(text[++index]);
                    continue;
                }

                if (text[index] != '\'')
                {
                    continue;
                }

                if (index + 1 < text.Length && text[index + 1] == '\'')
                {
                    buffer.Append(text[++index]);
                    continue;
                }

                return;
            }
        }

        private static string ReadParenthesized(string text, ref int cursor)
        {
            var start = cursor;
            var depth = 0;
            for (; cursor < text.Length; cursor++)
            {
                if (text[cursor] == '\'')
                {
                    SkipString(text, ref cursor);
                    continue;
                }

                if (text[cursor] == '(')
                {
                    depth++;
                }
                else if (text[cursor] == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        var body = text[(start + 1)..cursor];
                        cursor++;
                        return body;
                    }
                }
            }

            throw new InvalidOperationException("Unclosed parenthesis in schema.sql.");
        }

        private static List<string> ReadIdentifierList(string text, ref int cursor)
        {
            var body = ReadParenthesized(text, ref cursor);
            var names = new List<string>();
            foreach (var part in SplitTopLevel(body, ','))
            {
                var itemCursor = 0;
                names.Add(ReadIdentifier(part, ref itemCursor));
            }

            return names;
        }

        private static string ReadIdentifier(string text, ref int cursor)
        {
            cursor = SkipWhitespace(text, cursor);
            if (cursor < text.Length && text[cursor] == '`')
            {
                var end = text.IndexOf('`', cursor + 1);
                if (end < 0)
                {
                    throw new InvalidOperationException("Unclosed identifier in schema.sql.");
                }

                var name = text[(cursor + 1)..end];
                cursor = end + 1;
                return name;
            }

            var start = cursor;
            while (cursor < text.Length && (char.IsLetterOrDigit(text[cursor]) || text[cursor] == '_'))
            {
                cursor++;
            }

            if (cursor == start)
            {
                throw new InvalidOperationException($"Expected an identifier in schema.sql near '{text[start..]}'.");
            }

            return text[start..cursor];
        }

        private static void SkipString(string text, ref int index)
        {
            for (index++; index < text.Length; index++)
            {
                if (text[index] == '\\' && index + 1 < text.Length)
                {
                    index++;
                    continue;
                }

                if (text[index] != '\'')
                {
                    continue;
                }

                if (index + 1 < text.Length && text[index + 1] == '\'')
                {
                    index++;
                    continue;
                }

                return;
            }
        }

        private static int SkipKeyword(string text, string keyword)
        {
            var cursor = SkipWhitespace(text, 0);
            if (!StartsWithKeyword(text[cursor..], keyword))
            {
                throw new InvalidOperationException($"Expected '{keyword}' in schema.sql.");
            }

            cursor += keyword.Length;
            return SkipWhitespace(text, cursor);
        }

        private static bool StartsWithKeyword(string text, string keyword)
        {
            var trimmed = text.TrimStart();
            return trimmed.StartsWith(keyword, StringComparison.OrdinalIgnoreCase) &&
                   (trimmed.Length == keyword.Length || !IsIdentifierChar(trimmed[keyword.Length]));
        }

        private static bool IsIdentifierChar(char value) =>
            char.IsLetterOrDigit(value) || value == '_';

        private static int SkipWhitespace(string text, int cursor)
        {
            while (cursor < text.Length && char.IsWhiteSpace(text[cursor]))
            {
                cursor++;
            }

            return cursor;
        }

        private static string CollapseWhitespace(string text)
        {
            var buffer = new StringBuilder(text.Length);
            var pendingSpace = false;
            foreach (var current in text.Trim())
            {
                if (char.IsWhiteSpace(current))
                {
                    pendingSpace = true;
                    continue;
                }

                if (pendingSpace && buffer.Length > 0)
                {
                    buffer.Append(' ');
                }

                pendingSpace = false;
                buffer.Append(current);
            }

            return buffer.ToString();
        }

        private readonly record struct Column(string Name, bool Required);
    }
}
