using System.Globalization;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;

namespace WindowsillNotes.Data;

internal sealed class NotesRepository
{
    private const int SchemaVersion = 1;

    private readonly string _databasePath;
    private readonly SemaphoreSlim _initGate = new(1, 1);

    private bool _initialized;

    public NotesRepository(string databasePath)
    {
        _databasePath = databasePath;
    }

    public async Task<long> CreateNoteAsync(string title, string markdown, CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);

        DateTimeOffset utcNow = DateTimeOffset.UtcNow;

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO notes(title, markdown, created_utc, updated_utc)
            VALUES ($title, $markdown, $createdUtc, $updatedUtc);
            SELECT last_insert_rowid();
            """;

        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$markdown", markdown);
        command.Parameters.AddWithValue("$createdUtc", ToDbTimestamp(utcNow));
        command.Parameters.AddWithValue("$updatedUtc", ToDbTimestamp(utcNow));

        object? result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    public async Task UpdateNoteAsync(long id, string title, string markdown, CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE notes
            SET title = $title,
                markdown = $markdown,
                updated_utc = $updatedUtc
            WHERE id = $id;
            """;

        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$markdown", markdown);
        command.Parameters.AddWithValue("$updatedUtc", ToDbTimestamp(DateTimeOffset.UtcNow));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteNoteAsync(long id, CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            DELETE FROM notes
            WHERE id = $id;
            """;

        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<NoteDetail?> GetNoteAsync(long id, CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, title, markdown, created_utc, updated_utc
            FROM notes
            WHERE id = $id
            LIMIT 1;
            """;

        command.Parameters.AddWithValue("$id", id);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new NoteDetail(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            ParseTimestamp(reader.GetString(3)),
            ParseTimestamp(reader.GetString(4)));
    }

    public async Task<NotesPage> GetNotesPageAsync(
        string searchText,
        DateTimeOffset? cursorUpdatedUtc,
        long? cursorId,
        int pageSize,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);

        int pageSizeWithSentinel = pageSize + 1;
        string trimmedSearch = searchText.Trim();

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();

        if (string.IsNullOrWhiteSpace(trimmedSearch))
        {
            command.CommandText =
                """
                SELECT n.id, n.title, n.updated_utc
                FROM notes n
                WHERE (
                    $cursorUpdatedUtc IS NULL
                    OR n.updated_utc < $cursorUpdatedUtc
                    OR (n.updated_utc = $cursorUpdatedUtc AND n.id < $cursorId)
                )
                ORDER BY n.updated_utc DESC, n.id DESC
                LIMIT $limit;
                """;
        }
        else
        {
            string ftsQuery = BuildFtsQuery(trimmedSearch);
            if (string.IsNullOrEmpty(ftsQuery))
            {
                return new NotesPage([], null, null, false);
            }

            command.CommandText =
                """
                SELECT n.id, n.title, n.updated_utc
                FROM notes_fts f
                INNER JOIN notes n ON n.id = f.rowid
                WHERE notes_fts MATCH $searchQuery
                  AND (
                      $cursorUpdatedUtc IS NULL
                      OR n.updated_utc < $cursorUpdatedUtc
                      OR (n.updated_utc = $cursorUpdatedUtc AND n.id < $cursorId)
                  )
                ORDER BY n.updated_utc DESC, n.id DESC
                LIMIT $limit;
                """;

            command.Parameters.AddWithValue("$searchQuery", ftsQuery);
        }

        command.Parameters.AddWithValue("$limit", pageSizeWithSentinel);
        command.Parameters.AddWithValue(
            "$cursorUpdatedUtc",
            cursorUpdatedUtc.HasValue
                ? ToDbTimestamp(cursorUpdatedUtc.Value)
                : DBNull.Value);
        command.Parameters.AddWithValue(
            "$cursorId",
            cursorId.HasValue
                ? cursorId.Value
                : DBNull.Value);

        var items = new List<NoteSummary>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(
                new NoteSummary(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    ParseTimestamp(reader.GetString(2))));
        }

        bool hasMore = items.Count > pageSize;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        if (items.Count == 0)
        {
            return new NotesPage(items, null, null, false);
        }

        NoteSummary nextCursor = items[^1];
        return new NotesPage(items, nextCursor.Id, nextCursor.UpdatedUtc, hasMore);
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _initGate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            string? directoryPath = System.IO.Path.GetDirectoryName(_databasePath);
            if (!string.IsNullOrWhiteSpace(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }

            await using var connection = await OpenConnectionAsync(cancellationToken);

            await using (var pragmaCommand = connection.CreateCommand())
            {
                pragmaCommand.CommandText = "PRAGMA user_version;";
                long currentVersion = Convert.ToInt64(
                    await pragmaCommand.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);

                if (currentVersion >= SchemaVersion)
                {
                    _initialized = true;
                    return;
                }
            }

            await using (var schemaCommand = connection.CreateCommand())
            {
                schemaCommand.CommandText =
                    """
                    PRAGMA journal_mode = WAL;

                    CREATE TABLE IF NOT EXISTS notes (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        title TEXT NOT NULL,
                        markdown TEXT NOT NULL,
                        created_utc TEXT NOT NULL,
                        updated_utc TEXT NOT NULL
                    );

                    CREATE VIRTUAL TABLE IF NOT EXISTS notes_fts
                    USING fts5(title, markdown, content='notes', content_rowid='id');

                    CREATE TRIGGER IF NOT EXISTS notes_ai
                    AFTER INSERT ON notes
                    BEGIN
                        INSERT INTO notes_fts(rowid, title, markdown)
                        VALUES (new.id, new.title, new.markdown);
                    END;

                    CREATE TRIGGER IF NOT EXISTS notes_ad
                    AFTER DELETE ON notes
                    BEGIN
                        INSERT INTO notes_fts(notes_fts, rowid, title, markdown)
                        VALUES ('delete', old.id, old.title, old.markdown);
                    END;

                    CREATE TRIGGER IF NOT EXISTS notes_au
                    AFTER UPDATE ON notes
                    BEGIN
                        INSERT INTO notes_fts(notes_fts, rowid, title, markdown)
                        VALUES ('delete', old.id, old.title, old.markdown);

                        INSERT INTO notes_fts(rowid, title, markdown)
                        VALUES (new.id, new.title, new.markdown);
                    END;

                    CREATE INDEX IF NOT EXISTS idx_notes_updated_id ON notes(updated_utc DESC, id DESC);

                    INSERT INTO notes_fts(notes_fts) VALUES ('rebuild');

                    PRAGMA user_version = 1;
                    """;

                await schemaCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        };

        var connection = new SqliteConnection(builder.ToString());
        return OpenInternalAsync(connection, cancellationToken);
    }

    private static async Task<SqliteConnection> OpenInternalAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static string BuildFtsQuery(string searchText)
    {
        MatchCollection matches = Regex.Matches(searchText, "[\\p{L}\\p{N}_-]+", RegexOptions.CultureInvariant);
        if (matches.Count == 0)
        {
            return string.Empty;
        }

        var terms = new List<string>(matches.Count);
        foreach (Match match in matches)
        {
            string value = match.Value;
            if (!string.IsNullOrWhiteSpace(value))
            {
                terms.Add($"\"{value}\"*");
            }
        }

        return string.Join(" AND ", terms);
    }

    private static string ToDbTimestamp(DateTimeOffset value)
        => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}