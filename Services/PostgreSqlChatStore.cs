using AngularChat.Api.Models;
using Npgsql;

namespace AngularChat.Api.Services;

public sealed class PostgreSqlChatStore : IChatStore
{
    private const int MaxMessageLength = 4000;
    private readonly NpgsqlDataSource _dataSource;
    private readonly OpenAiSettings _openAiSettings;

    public PostgreSqlChatStore(string connectionString, OpenAiSettings openAiSettings)
    {
        _dataSource = NpgsqlDataSource.Create(connectionString);
        _openAiSettings = openAiSettings;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DO $$
            BEGIN
                IF to_regclass('public.chat_messages') IS NOT NULL
                   AND to_regclass('public.chat_messages_archived') IS NULL
                THEN
                    ALTER TABLE chat_messages RENAME TO chat_messages_archived;
                END IF;
            END $$;

            CREATE TABLE IF NOT EXISTS chat_users (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                email TEXT,
                password_hash TEXT,
                avatar_color TEXT NOT NULL,
                is_online BOOLEAN NOT NULL DEFAULT FALSE,
                last_seen_at TIMESTAMPTZ,
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );

            ALTER TABLE chat_users ADD COLUMN IF NOT EXISTS email TEXT;
            ALTER TABLE chat_users ADD COLUMN IF NOT EXISTS password_hash TEXT;
            ALTER TABLE chat_users ADD COLUMN IF NOT EXISTS last_seen_at TIMESTAMPTZ;
            ALTER TABLE chat_users ADD COLUMN IF NOT EXISTS created_at TIMESTAMPTZ;
            ALTER TABLE chat_users ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ;
            ALTER TABLE chat_users ALTER COLUMN created_at SET DEFAULT NOW();
            ALTER TABLE chat_users ALTER COLUMN updated_at SET DEFAULT NOW();

            CREATE UNIQUE INDEX IF NOT EXISTS ux_chat_users_email
                ON chat_users(lower(email))
                WHERE email IS NOT NULL;

            CREATE TABLE IF NOT EXISTS chat_registration_codes (
                id BIGSERIAL PRIMARY KEY,
                email TEXT NOT NULL,
                name TEXT NOT NULL,
                password_hash TEXT NOT NULL,
                code TEXT NOT NULL,
                expires_at TIMESTAMPTZ NOT NULL,
                is_used BOOLEAN NOT NULL DEFAULT FALSE,
                created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );

            CREATE INDEX IF NOT EXISTS ix_chat_registration_codes_email_created
                ON chat_registration_codes(email, created_at DESC);

            CREATE TABLE IF NOT EXISTS chat_direct_messages (
                id TEXT PRIMARY KEY,
                sender_id TEXT NOT NULL REFERENCES chat_users(id),
                recipient_id TEXT NOT NULL REFERENCES chat_users(id),
                text TEXT NOT NULL,
                timestamp TIMESTAMPTZ NOT NULL,
                CONSTRAINT ck_chat_direct_messages_distinct_users
                    CHECK (sender_id <> recipient_id),
                CONSTRAINT ck_chat_direct_messages_text_length
                    CHECK (char_length(text) BETWEEN 1 AND 4000)
            );

            CREATE INDEX IF NOT EXISTS ix_chat_direct_messages_sender_recipient_timestamp
                ON chat_direct_messages(sender_id, recipient_id, timestamp);
            CREATE INDEX IF NOT EXISTS ix_chat_direct_messages_recipient_sender_timestamp
                ON chat_direct_messages(recipient_id, sender_id, timestamp);
            CREATE INDEX IF NOT EXISTS ix_chat_direct_messages_timestamp
                ON chat_direct_messages(timestamp);
            """;
        command.Parameters.AddWithValue(
            "assistantId",
            _openAiSettings.AssistantUserId);
        command.Parameters.AddWithValue(
            "assistantName",
            _openAiSettings.AssistantUserName);
        command.Parameters.AddWithValue(
            "assistantEmail",
            $"{_openAiSettings.AssistantUserId}@local.chat");
        command.Parameters.AddWithValue(
            "assistantColor",
            _openAiSettings.AssistantAvatarColor);
        command.CommandText += """

            INSERT INTO chat_users
                (id, name, email, password_hash, avatar_color, is_online, created_at, updated_at)
            VALUES
                (@assistantId, @assistantName, @assistantEmail, NULL, @assistantColor, TRUE, NOW(), NOW())
            ON CONFLICT (id) DO UPDATE
            SET name = EXCLUDED.name,
                email = COALESCE(chat_users.email, EXCLUDED.email),
                avatar_color = EXCLUDED.avatar_color,
                is_online = TRUE,
                updated_at = NOW();
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UserDto>> GetUsersAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, avatar_color, is_online
            FROM chat_users
            WHERE email IS NOT NULL
            ORDER BY name;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var users = new List<UserDto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            users.Add(new UserDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3)));
        }
        return users;
    }

    public async Task<IReadOnlyList<ChatMessageDto>> GetMessagesForUserAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        return await ReadMessagesAsync(
            """
            SELECT m.id, m.sender_id, m.recipient_id,
                   u.name, u.avatar_color, m.text, m.timestamp
            FROM chat_direct_messages m
            INNER JOIN chat_users u ON u.id = m.sender_id
            WHERE m.sender_id = @userId OR m.recipient_id = @userId
            ORDER BY m.timestamp;
            """,
            userId,
            null,
            cancellationToken);
    }

    public async Task<IReadOnlyList<ChatMessageDto>> GetConversationAsync(
        string userId,
        string recipientId,
        CancellationToken cancellationToken)
    {
        if (!await RecipientExistsAsync(recipientId, cancellationToken))
            throw new ChatApiException(404, "Recipient not found", "RECIPIENT_NOT_FOUND");
        if (string.Equals(userId, recipientId, StringComparison.Ordinal))
            throw new ChatApiException(422, "A user cannot query a conversation with itself", "INVALID_RECIPIENT");

        return await ReadMessagesAsync(
            """
            SELECT m.id, m.sender_id, m.recipient_id,
                   u.name, u.avatar_color, m.text, m.timestamp
            FROM chat_direct_messages m
            INNER JOIN chat_users u ON u.id = m.sender_id
            WHERE (m.sender_id = @userId AND m.recipient_id = @recipientId)
               OR (m.sender_id = @recipientId AND m.recipient_id = @userId)
            ORDER BY m.timestamp;
            """,
            userId,
            recipientId,
            cancellationToken);
    }

    public async Task<IReadOnlyList<ChatMessageDto>> GetRecentConversationAsync(
        string userId,
        string recipientId,
        int limit,
        CancellationToken cancellationToken)
    {
        var safeLimit = Math.Clamp(limit, 1, 100);
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, sender_id, recipient_id, sender_name, sender_color, text, timestamp
            FROM (
                SELECT m.id, m.sender_id, m.recipient_id,
                       u.name AS sender_name, u.avatar_color AS sender_color,
                       m.text, m.timestamp
                FROM chat_direct_messages m
                INNER JOIN chat_users u ON u.id = m.sender_id
                WHERE (m.sender_id = @userId AND m.recipient_id = @recipientId)
                   OR (m.sender_id = @recipientId AND m.recipient_id = @userId)
                ORDER BY m.timestamp DESC
                LIMIT @limit
            ) recent
            ORDER BY timestamp ASC;
            """;
        command.Parameters.AddWithValue("userId", userId);
        command.Parameters.AddWithValue("recipientId", recipientId);
        command.Parameters.AddWithValue("limit", safeLimit);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var messages = new List<ChatMessageDto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            messages.Add(new ChatMessageDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetFieldValue<DateTimeOffset>(6)));
        }
        return messages;
    }

    private async Task<IReadOnlyList<ChatMessageDto>> ReadMessagesAsync(
        string sql,
        string userId,
        string? recipientId,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("userId", userId);
        if (recipientId is not null)
            command.Parameters.AddWithValue("recipientId", recipientId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var messages = new List<ChatMessageDto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            messages.Add(new ChatMessageDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetFieldValue<DateTimeOffset>(6)));
        }
        return messages;
    }

    public async Task<ChatMessageDto?> AddMessageAsync(
        string senderId,
        SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        var recipientId = request.RecipientId?.Trim() ?? string.Empty;
        var text = request.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(recipientId))
            throw new ChatApiException(400, "Recipient is required", "RECIPIENT_REQUIRED");
        if (string.IsNullOrWhiteSpace(text))
            throw new ChatApiException(400, "Message text cannot be empty", "EMPTY_MESSAGE");
        if (text.Length > MaxMessageLength)
            throw new ChatApiException(400, "Message text is too long", "MESSAGE_TOO_LONG");
        if (string.Equals(senderId, recipientId, StringComparison.Ordinal))
            throw new ChatApiException(422, "A user cannot send a message to itself", "INVALID_RECIPIENT");
        if (!await RecipientExistsAsync(recipientId, cancellationToken))
            throw new ChatApiException(404, "Recipient not found", "RECIPIENT_NOT_FOUND");

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            WITH inserted AS (
                INSERT INTO chat_direct_messages
                    (id, sender_id, recipient_id, text, timestamp)
                VALUES (@id, @senderId, @recipientId, @text, @timestamp)
                RETURNING id, sender_id, recipient_id, text, timestamp
            )
            SELECT i.id, i.sender_id, i.recipient_id,
                   u.name, u.avatar_color, i.text, i.timestamp
            FROM inserted i
            INNER JOIN chat_users u ON u.id = i.sender_id;
            """;
        command.Parameters.AddWithValue("id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("senderId", senderId);
        command.Parameters.AddWithValue("recipientId", recipientId);
        command.Parameters.AddWithValue("text", text);
        command.Parameters.AddWithValue("timestamp", DateTimeOffset.UtcNow);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;
        return new ChatMessageDto(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetFieldValue<DateTimeOffset>(6));
    }

    public async Task<bool> RecipientExistsAsync(
        string recipientId,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EXISTS(
                SELECT 1 FROM chat_users
                WHERE id = @id
            );
            """;
        command.Parameters.AddWithValue("id", recipientId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<UserDto?> SetUserOnlineStatusAsync(
        string userId,
        bool isOnline,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE chat_users
            SET is_online = @isOnline,
                last_seen_at = CASE WHEN @isOnline THEN last_seen_at ELSE NOW() END,
                updated_at = NOW()
            WHERE id = @id
            RETURNING id, name, avatar_color, is_online;
            """;
        command.Parameters.AddWithValue("id", userId);
        command.Parameters.AddWithValue("isOnline", isOnline);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;
        return new UserDto(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetBoolean(3));
    }

    public async Task<UserDto?> TouchUserAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE chat_users
            SET is_online = TRUE, last_seen_at = NOW(), updated_at = NOW()
            WHERE id = @id
            RETURNING id, name, avatar_color, is_online;
            """;
        command.Parameters.AddWithValue("id", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;
        return new UserDto(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetBoolean(3));
    }

    public async Task<(AuthUserDto User, string PasswordHash)?> FindByEmailAsync(
        string email,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, email, password_hash, avatar_color, is_online
            FROM chat_users
            WHERE lower(email) = @email
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("email", email);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)
            || await reader.IsDBNullAsync(3, cancellationToken))
            return null;
        var user = new AuthUserDto(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(4),
            reader.GetBoolean(5));
        return (user, reader.GetString(3));
    }

    public async Task<AuthUserDto?> FindByIdAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, email, avatar_color, is_online
            FROM chat_users
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("id", userId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;
        return new AuthUserDto(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetBoolean(4));
    }

    public async Task<AuthUserDto> RegisterUserAsync(
        string name,
        string email,
        string passwordHash,
        CancellationToken cancellationToken)
    {
        var colors = new[] { "#2563eb", "#16a34a", "#9333ea", "#ea580c", "#0891b2", "#db2777" };
        var color = colors[Random.Shared.Next(colors.Length)];
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO chat_users
                (id, name, email, password_hash, avatar_color, is_online, created_at, updated_at)
            VALUES
                (@id, @name, @email, @passwordHash, @avatarColor, TRUE, NOW(), NOW())
            RETURNING id, name, email, avatar_color, is_online;
            """;
        command.Parameters.AddWithValue("id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("name", name);
        command.Parameters.AddWithValue("email", email);
        command.Parameters.AddWithValue("passwordHash", passwordHash);
        command.Parameters.AddWithValue("avatarColor", color);
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new ChatApiException(500, "Could not create user", "USER_CREATE_FAILED");
            return new AuthUserDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetBoolean(4));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new ChatApiException(409, "Email is already registered", "EMAIL_CONFLICT");
        }
    }

    public async Task<DateTimeOffset> CreateRegistrationCodeAsync(
        string email,
        string name,
        string passwordHash,
        string code,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction =
            await connection.BeginTransactionAsync(cancellationToken);

        await using (var invalidateCommand = connection.CreateCommand())
        {
            invalidateCommand.Transaction = transaction;
            invalidateCommand.CommandText = """
                UPDATE chat_registration_codes
                SET is_used = TRUE
                WHERE lower(email) = @email AND is_used = FALSE;
                """;
            invalidateCommand.Parameters.AddWithValue("email", email);
            await invalidateCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var insertCommand = connection.CreateCommand())
        {
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = """
                INSERT INTO chat_registration_codes
                    (email, name, password_hash, code, expires_at)
                VALUES (@email, @name, @passwordHash, @code, @expiresAt);
                """;
            insertCommand.Parameters.AddWithValue("email", email);
            insertCommand.Parameters.AddWithValue("name", name);
            insertCommand.Parameters.AddWithValue("passwordHash", passwordHash);
            insertCommand.Parameters.AddWithValue("code", code);
            insertCommand.Parameters.AddWithValue("expiresAt", expiresAt);
            await insertCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return expiresAt;
    }

    public async Task InvalidateRegistrationCodesAsync(
        string email,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE chat_registration_codes
            SET is_used = TRUE
            WHERE lower(email) = @email AND is_used = FALSE;
            """;
        command.Parameters.AddWithValue("email", email);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<AuthUserDto?> ConsumeRegistrationCodeAsync(
        string email,
        string code,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction =
            await connection.BeginTransactionAsync(cancellationToken);

        await using var selectCommand = connection.CreateCommand();
        selectCommand.Transaction = transaction;
        selectCommand.CommandText = """
            SELECT id, name, password_hash
            FROM chat_registration_codes
            WHERE lower(email) = @email
              AND code = @code
              AND is_used = FALSE
              AND expires_at >= NOW()
            ORDER BY created_at DESC
            LIMIT 1
            FOR UPDATE;
            """;
        selectCommand.Parameters.AddWithValue("email", email);
        selectCommand.Parameters.AddWithValue("code", code);

        await using var reader = await selectCommand.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            await reader.CloseAsync();
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        var registrationId = reader.GetInt64(0);
        var name = reader.GetString(1);
        var passwordHash = reader.GetString(2);
        await reader.CloseAsync();

        var colors = new[] { "#2563eb", "#16a34a", "#9333ea", "#ea580c", "#0891b2", "#db2777" };
        var color = colors[Random.Shared.Next(colors.Length)];

        AuthUserDto user;
        try
        {
            await using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = """
                INSERT INTO chat_users
                    (id, name, email, password_hash, avatar_color, is_online, created_at, updated_at)
                VALUES
                    (@id, @name, @email, @passwordHash, @avatarColor, TRUE, NOW(), NOW())
                RETURNING id, name, email, avatar_color, is_online;
                """;
            insertCommand.Parameters.AddWithValue("id", Guid.NewGuid().ToString());
            insertCommand.Parameters.AddWithValue("name", name);
            insertCommand.Parameters.AddWithValue("email", email);
            insertCommand.Parameters.AddWithValue("passwordHash", passwordHash);
            insertCommand.Parameters.AddWithValue("avatarColor", color);

            await using var insertReader =
                await insertCommand.ExecuteReaderAsync(cancellationToken);
            if (!await insertReader.ReadAsync(cancellationToken))
                throw new ChatApiException(500, "Could not create user", "USER_CREATE_FAILED");
            user = new AuthUserDto(
                insertReader.GetString(0),
                insertReader.GetString(1),
                insertReader.GetString(2),
                insertReader.GetString(3),
                insertReader.GetBoolean(4));
            await insertReader.CloseAsync();
        }
        catch (PostgresException exception)
            when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await transaction.RollbackAsync(cancellationToken);
            throw new ChatApiException(409, "Email is already registered", "EMAIL_CONFLICT");
        }

        await using (var consumeCommand = connection.CreateCommand())
        {
            consumeCommand.Transaction = transaction;
            consumeCommand.CommandText = """
                UPDATE chat_registration_codes
                SET is_used = TRUE
                WHERE id = @id;
                """;
            consumeCommand.Parameters.AddWithValue("id", registrationId);
            await consumeCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return user;
    }
}
