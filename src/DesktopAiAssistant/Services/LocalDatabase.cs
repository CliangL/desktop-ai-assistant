using System.Globalization;
using System.IO;
using DesktopAiAssistant.Models;
using Microsoft.Data.Sqlite;

namespace DesktopAiAssistant.Services;

public sealed class LocalDatabase
{
    private const int CurrentSchemaVersion = 1;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private bool _initialized;

    public LocalDatabase()
        : this(AppPaths.DatabasePath)
    {
    }

    public LocalDatabase(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        DatabasePath = databasePath;
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        };

        _connectionString = builder.ToString();
    }

    public string DatabasePath { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _initializeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            AppPaths.EnsureCreated();
            var databaseDirectory = Path.GetDirectoryName(DatabasePath);
            if (!string.IsNullOrWhiteSpace(databaseDirectory))
            {
                Directory.CreateDirectory(databaseDirectory);
            }

            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, """
                PRAGMA journal_mode = WAL;
                PRAGMA foreign_keys = ON;

                CREATE TABLE IF NOT EXISTS chat_sessions (
                    id TEXT PRIMARY KEY NOT NULL,
                    title TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS chat_messages (
                    id TEXT PRIMARY KEY NOT NULL,
                    session_id TEXT NOT NULL,
                    role TEXT NOT NULL,
                    content TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    FOREIGN KEY (session_id) REFERENCES chat_sessions(id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS chat_attachments (
                    id TEXT PRIMARY KEY NOT NULL,
                    message_id TEXT NOT NULL,
                    file_name TEXT NOT NULL,
                    local_path TEXT NOT NULL,
                    content_type TEXT NULL,
                    size_bytes INTEGER NOT NULL,
                    created_at TEXT NOT NULL,
                    FOREIGN KEY (message_id) REFERENCES chat_messages(id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS app_settings (
                    key TEXT PRIMARY KEY NOT NULL,
                    value TEXT NULL,
                    updated_at TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS ix_chat_sessions_updated_at ON chat_sessions(updated_at DESC);
                CREATE INDEX IF NOT EXISTS ix_chat_messages_session_id_created_at ON chat_messages(session_id, created_at);
                CREATE INDEX IF NOT EXISTS ix_chat_messages_content ON chat_messages(content);
                CREATE INDEX IF NOT EXISTS ix_chat_attachments_message_id ON chat_attachments(message_id);

                PRAGMA user_version = 1;
                """, cancellationToken).ConfigureAwait(false);

            _initialized = true;
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    public async Task<IReadOnlyList<ChatSession>> GetSessionsAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = SessionListSql + " ORDER BY s.updated_at DESC, s.created_at DESC;";

        var sessions = new List<ChatSession>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sessions.Add(ReadSession(reader));
        }

        return sessions;
    }

    public async Task<IReadOnlyList<ChatSession>> SearchSessionsAsync(
        string? searchText,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var trimmedSearchText = searchText?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedSearchText))
        {
            return await GetSessionsAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = SessionListSql + """
             WHERE s.title LIKE $pattern ESCAPE '\'
                OR EXISTS (
                    SELECT 1
                    FROM chat_messages m
                    WHERE m.session_id = s.id
                      AND m.content LIKE $pattern ESCAPE '\'
                )
             ORDER BY s.updated_at DESC, s.created_at DESC;
            """;
        command.Parameters.AddWithValue("$pattern", $"%{EscapeLikePattern(trimmedSearchText)}%");

        var sessions = new List<ChatSession>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sessions.Add(ReadSession(reader));
        }

        return sessions;
    }

    public async Task<ChatSession> CreateSessionAsync(
        string? title = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var session = new ChatSession
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = NormalizeSessionTitle(title),
            CreatedAt = now,
            UpdatedAt = now
        };

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO chat_sessions (id, title, created_at, updated_at)
            VALUES ($id, $title, $createdAt, $updatedAt);
            """;
        command.Parameters.AddWithValue("$id", session.Id);
        command.Parameters.AddWithValue("$title", session.Title);
        command.Parameters.AddWithValue("$createdAt", FormatDateTime(session.CreatedAt));
        command.Parameters.AddWithValue("$updatedAt", FormatDateTime(session.UpdatedAt));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return session;
    }

    public async Task RenameSessionAsync(
        string sessionId,
        string title,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE chat_sessions
            SET title = $title,
                updated_at = $updatedAt
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", sessionId);
        command.Parameters.AddWithValue("$title", NormalizeSessionTitle(title));
        command.Parameters.AddWithValue("$updatedAt", FormatDateTime(DateTimeOffset.UtcNow));

        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected == 0)
        {
            throw new InvalidOperationException($"Session '{sessionId}' was not found.");
        }
    }

    public async Task<ChatMessage> AddMessageAsync(
        string sessionId,
        ChatMessageRole role,
        string content,
        IEnumerable<ChatAttachment>? attachments = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(content);

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var message = new ChatMessage
        {
            Id = Guid.NewGuid().ToString("N"),
            SessionId = sessionId,
            Role = role,
            Content = content,
            CreatedAt = now
        };

        var normalizedAttachments = attachments?
            .Select(attachment => attachment with
            {
                Id = string.IsNullOrWhiteSpace(attachment.Id) ? Guid.NewGuid().ToString("N") : attachment.Id,
                MessageId = message.Id,
                CreatedAt = attachment.CreatedAt == default ? now : attachment.CreatedAt
            })
            .ToArray() ?? Array.Empty<ChatAttachment>();

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction();

        if (!await SessionExistsAsync(connection, transaction, sessionId, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Session '{sessionId}' was not found.");
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO chat_messages (id, session_id, role, content, created_at)
                VALUES ($id, $sessionId, $role, $content, $createdAt);
                """;
            command.Parameters.AddWithValue("$id", message.Id);
            command.Parameters.AddWithValue("$sessionId", message.SessionId);
            command.Parameters.AddWithValue("$role", message.Role.ToString());
            command.Parameters.AddWithValue("$content", message.Content);
            command.Parameters.AddWithValue("$createdAt", FormatDateTime(message.CreatedAt));

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var attachment in normalizedAttachments)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO chat_attachments (
                    id,
                    message_id,
                    file_name,
                    local_path,
                    content_type,
                    size_bytes,
                    created_at
                )
                VALUES (
                    $id,
                    $messageId,
                    $fileName,
                    $localPath,
                    $contentType,
                    $sizeBytes,
                    $createdAt
                );
                """;
            command.Parameters.AddWithValue("$id", attachment.Id);
            command.Parameters.AddWithValue("$messageId", attachment.MessageId);
            command.Parameters.AddWithValue("$fileName", attachment.FileName);
            command.Parameters.AddWithValue("$localPath", attachment.LocalPath);
            command.Parameters.AddWithValue("$contentType", (object?)attachment.ContentType ?? DBNull.Value);
            command.Parameters.AddWithValue("$sizeBytes", attachment.SizeBytes);
            command.Parameters.AddWithValue("$createdAt", FormatDateTime(attachment.CreatedAt));

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE chat_sessions
                SET updated_at = $updatedAt
                WHERE id = $sessionId;
                """;
            command.Parameters.AddWithValue("$sessionId", sessionId);
            command.Parameters.AddWithValue("$updatedAt", FormatDateTime(now));

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        transaction.Commit();
        return message with { Attachments = normalizedAttachments };
    }

    public async Task<IReadOnlyList<ChatMessage>> GetMessagesAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                m.id,
                m.session_id,
                m.role,
                m.content,
                m.created_at,
                a.id,
                a.message_id,
                a.file_name,
                a.local_path,
                a.content_type,
                a.size_bytes,
                a.created_at
            FROM chat_messages m
            LEFT JOIN chat_attachments a ON a.message_id = m.id
            WHERE m.session_id = $sessionId
            ORDER BY m.created_at ASC, m.rowid ASC, a.created_at ASC, a.rowid ASC;
            """;
        command.Parameters.AddWithValue("$sessionId", sessionId);

        var messageOrder = new List<string>();
        var messages = new Dictionary<string, ChatMessageBuilder>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var messageId = reader.GetString(0);
            if (!messages.TryGetValue(messageId, out var message))
            {
                message = new ChatMessageBuilder
                {
                    Id = messageId,
                    SessionId = reader.GetString(1),
                    Role = ParseRole(reader.GetString(2)),
                    Content = reader.GetString(3),
                    CreatedAt = ParseDateTime(reader.GetString(4))
                };
                messages.Add(messageId, message);
                messageOrder.Add(messageId);
            }

            if (!reader.IsDBNull(5))
            {
                message.Attachments.Add(new ChatAttachment
                {
                    Id = reader.GetString(5),
                    MessageId = reader.GetString(6),
                    FileName = reader.GetString(7),
                    LocalPath = reader.GetString(8),
                    ContentType = reader.IsDBNull(9) ? null : reader.GetString(9),
                    SizeBytes = reader.GetInt64(10),
                    CreatedAt = ParseDateTime(reader.GetString(11))
                });
            }
        }

        return messageOrder
            .Select(id => messages[id].Build())
            .ToArray();
    }

    public async Task ClearAllRecordsAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction();
        await ExecuteNonQueryAsync(connection, """
            DELETE FROM chat_attachments;
            DELETE FROM chat_messages;
            DELETE FROM chat_sessions;
            """, cancellationToken, transaction).ConfigureAwait(false);
        transaction.Commit();
    }

    public Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        return ClearAllRecordsAsync(cancellationToken);
    }

    public async Task<string?> GetSettingAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM app_settings WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);

        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value == null || value == DBNull.Value ? null : (string)value;
    }

    public async Task<IReadOnlyDictionary<string, string?>> GetSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, value FROM app_settings;";

        var settings = new Dictionary<string, string?>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            settings[reader.GetString(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
        }

        return settings;
    }

    public async Task SetSettingAsync(
        string key,
        string? value,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO app_settings (key, value, updated_at)
            VALUES ($key, $value, $updatedAt)
            ON CONFLICT(key) DO UPDATE SET
                value = excluded.value,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", (object?)value ?? DBNull.Value);
        command.Parameters.AddWithValue("$updatedAt", FormatDateTime(DateTimeOffset.UtcNow));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteSettingAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM app_settings WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string SessionListSql = """
        SELECT
            s.id,
            s.title,
            s.created_at,
            s.updated_at,
            (
                SELECT m.content
                FROM chat_messages m
                WHERE m.session_id = s.id
                ORDER BY m.created_at DESC, m.rowid DESC
                LIMIT 1
            ) AS last_message_preview,
            (
                SELECT COUNT(*)
                FROM chat_messages m
                WHERE m.session_id = s.id
            ) AS message_count
        FROM chat_sessions s
        """;

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys = ON;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        return connection;
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        string commandText,
        CancellationToken cancellationToken,
        SqliteTransaction? transaction = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = commandText;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> SessionExistsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sessionId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM chat_sessions WHERE id = $sessionId LIMIT 1;";
        command.Parameters.AddWithValue("$sessionId", sessionId);

        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value != null && value != DBNull.Value;
    }

    private static ChatSession ReadSession(SqliteDataReader reader)
    {
        return new ChatSession
        {
            Id = reader.GetString(0),
            Title = reader.GetString(1),
            CreatedAt = ParseDateTime(reader.GetString(2)),
            UpdatedAt = ParseDateTime(reader.GetString(3)),
            LastMessagePreview = reader.IsDBNull(4) ? null : CreatePreview(reader.GetString(4)),
            MessageCount = reader.GetInt32(5)
        };
    }

    private static string NormalizeSessionTitle(string? title)
    {
        var trimmed = title?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? "新会话" : trimmed;
    }

    private static string EscapeLikePattern(string value)
    {
        return value
            .Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);
    }

    private static string CreatePreview(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= 160 ? trimmed : trimmed[..160];
    }

    private static string FormatDateTime(DateTimeOffset value)
    {
        return value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    private static DateTimeOffset ParseDateTime(string value)
    {
        return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }

    private static ChatMessageRole ParseRole(string value)
    {
        return Enum.TryParse<ChatMessageRole>(value, ignoreCase: true, out var role)
            ? role
            : ChatMessageRole.User;
    }

    private sealed class ChatMessageBuilder
    {
        public string Id { get; init; } = string.Empty;

        public string SessionId { get; init; } = string.Empty;

        public ChatMessageRole Role { get; init; }

        public string Content { get; init; } = string.Empty;

        public DateTimeOffset CreatedAt { get; init; }

        public List<ChatAttachment> Attachments { get; } = [];

        public ChatMessage Build()
        {
            return new ChatMessage
            {
                Id = Id,
                SessionId = SessionId,
                Role = Role,
                Content = Content,
                CreatedAt = CreatedAt,
                Attachments = Attachments.ToArray()
            };
        }
    }
}
