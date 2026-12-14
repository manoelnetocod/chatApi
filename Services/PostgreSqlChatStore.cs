using AngularChat.Api.Models;
using Npgsql;

namespace AngularChat.Api.Services;

public sealed class PostgreSqlChatStore : IChatStore
{
    private const int MaxMessageLength = 2000;
    private readonly NpgsqlDataSource _dataSource;

    public PostgreSqlChatStore(string connectionString)
    {
        _dataSource = NpgsqlDataSource.Create(connectionString);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        const string schemaSql = """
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
                avatar_color TEXT NOT NULL,
                is_online BOOLEAN NOT NULL DEFAULT FALSE
            );

            CREATE TABLE IF NOT EXISTS chat_direct_messages (
                id TEXT PRIMARY KEY,
                sender_id TEXT NOT NULL REFERENCES chat_users(id),
                recipient_id TEXT NOT NULL REFERENCES chat_users(id),
                text TEXT NOT NULL,
                timestamp TIMESTAMPTZ NOT NULL,
                CONSTRAINT ck_chat_direct_messages_distinct_users
                    CHECK (sender_id <> recipient_id),
                CONSTRAINT ck_chat_direct_messages_text_length
                    CHECK (char_length(text) BETWEEN 1 AND 2000)
            );

            CREATE INDEX IF NOT EXISTS ix_chat_direct_messages_sender_recipient_timestamp
                ON chat_direct_messages(sender_id, recipient_id, timestamp);

            CREATE INDEX IF NOT EXISTS ix_chat_direct_messages_recipient_sender_timestamp
                ON chat_direct_messages(recipient_id, sender_id, timestamp);

            CREATE INDEX IF NOT EXISTS ix_chat_direct_messages_timestamp
                ON chat_direct_messages(timestamp);
            """;

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = schemaSql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO chat_users (id, name, avatar_color, is_online)
                VALUES (@id, @name, @avatarColor, @isOnline)
                ON CONFLICT (id) DO NOTHING;
                """;

            command.Parameters.AddWithValue("id", "u1");
            command.Parameters.AddWithValue("name", "Você (Admin)");
            command.Parameters.AddWithValue("avatarColor", "#2563eb");
            command.Parameters.AddWithValue("isOnline", true);
            await command.ExecuteNonQueryAsync(cancellationToken);

            command.Parameters["id"].Value = "u2";
            command.Parameters["name"].Value = "Carlos Silva";
            command.Parameters["avatarColor"].Value = "#16a34a";
            await command.ExecuteNonQueryAsync(cancellationToken);

            command.Parameters["id"].Value = "u3";
            command.Parameters["name"].Value = "Mariana Costa";
            command.Parameters["avatarColor"].Value = "#9333ea";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<UserDto>> GetUsersAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, name, avatar_color, is_online
            FROM chat_users
            ORDER BY id;
            """;

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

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

    public async Task<IReadOnlyList<ChatMessageDto>> GetMessagesAsync(
        string? senderId,
        string? recipientId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(senderId) != string.IsNullOrWhiteSpace(recipientId))
        {
            throw new ChatApiException(
                400,
                "senderId and recipientId must be provided together",
                "INVALID_PAIR");
        }

        if (!string.IsNullOrWhiteSpace(senderId)
            && string.Equals(senderId.Trim(), recipientId?.Trim(), StringComparison.Ordinal))
        {
            throw new ChatApiException(
                400,
                "A user cannot send a message to itself",
                "INVALID_RECIPIENT");
        }

        var sql = string.IsNullOrWhiteSpace(senderId)
            ? """
              SELECT m.id, m.sender_id, m.recipient_id,
                     u.name, u.avatar_color, m.text, m.timestamp
              FROM chat_direct_messages m
              INNER JOIN chat_users u ON u.id = m.sender_id
              ORDER BY m.timestamp;
              """
            : """
              SELECT m.id, m.sender_id, m.recipient_id,
                     u.name, u.avatar_color, m.text, m.timestamp
              FROM chat_direct_messages m
              INNER JOIN chat_users u ON u.id = m.sender_id
              WHERE (m.sender_id = @senderId AND m.recipient_id = @recipientId)
                 OR (m.sender_id = @recipientId AND m.recipient_id = @senderId)
              ORDER BY m.timestamp;
              """;

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        if (!string.IsNullOrWhiteSpace(senderId))
        {
            command.Parameters.AddWithValue("senderId", senderId);
            command.Parameters.AddWithValue("recipientId", recipientId!);
        }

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
        SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SenderId))
            throw new ChatApiException(400, "Sender is required", "SENDER_REQUIRED");

        if (string.IsNullOrWhiteSpace(request.RecipientId))
            throw new ChatApiException(400, "Recipient is required", "RECIPIENT_REQUIRED");

        if (string.Equals(request.SenderId.Trim(), request.RecipientId.Trim(), StringComparison.Ordinal))
            throw new ChatApiException(
                400,
                "A user cannot send a message to itself",
                "INVALID_RECIPIENT");

        if (string.IsNullOrWhiteSpace(request.Text))
            throw new ChatApiException(
                400,
                "Message text cannot be empty",
                "EMPTY_MESSAGE");

        var text = request.Text.Trim();
        if (text.Length > MaxMessageLength)
            throw new ChatApiException(
                400,
                $"Message text cannot exceed {MaxMessageLength} characters",
                "MESSAGE_TOO_LONG");

        var senderId = request.SenderId.Trim();
        var recipientId = request.RecipientId.Trim();

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        await using (var existenceCommand = connection.CreateCommand())
        {
            existenceCommand.CommandText = """
                SELECT
                    EXISTS (SELECT 1 FROM chat_users WHERE id = @senderId),
                    EXISTS (SELECT 1 FROM chat_users WHERE id = @recipientId);
                """;
            existenceCommand.Parameters.AddWithValue("senderId", senderId);
            existenceCommand.Parameters.AddWithValue("recipientId", recipientId);

            await using var existenceReader =
                await existenceCommand.ExecuteReaderAsync(cancellationToken);
            if (await existenceReader.ReadAsync(cancellationToken))
            {
                if (!existenceReader.GetBoolean(0))
                    throw new ChatApiException(404, "Sender not found", "SENDER_NOT_FOUND");
                if (!existenceReader.GetBoolean(1))
                    throw new ChatApiException(404, "Recipient not found", "RECIPIENT_NOT_FOUND");
            }
        }

        const string insertSql = """
            WITH inserted AS (
                INSERT INTO chat_direct_messages
                    (id, sender_id, recipient_id, text, timestamp)
                SELECT @id, sender.id, recipient.id, @text, @timestamp
                FROM chat_users sender
                CROSS JOIN chat_users recipient
                WHERE sender.id = @senderId
                  AND recipient.id = @recipientId
                RETURNING id, sender_id, recipient_id, text, timestamp
            )
            SELECT i.id, i.sender_id, i.recipient_id,
                   u.name, u.avatar_color, i.text, i.timestamp
            FROM inserted i
            INNER JOIN chat_users u ON u.id = i.sender_id;
            """;

        await using var command = connection.CreateCommand();
        command.CommandText = insertSql;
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

    public async Task<UserDto?> SetUserOnlineStatusAsync(
        string userId,
        bool isOnline,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE chat_users
            SET is_online = @isOnline
            WHERE id = @id
            RETURNING id, name, avatar_color, is_online;
            """;

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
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
}
