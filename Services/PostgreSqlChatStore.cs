using AngularChat.Api.Models;
using Npgsql;

namespace AngularChat.Api.Services;

public sealed class PostgreSqlChatStore : IChatStore
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgreSqlChatStore(string connectionString)
    {
        _dataSource = NpgsqlDataSource.Create(connectionString);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);

        const string schemaSql = """
            CREATE TABLE IF NOT EXISTS chat_users (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                avatar_color TEXT NOT NULL,
                is_online BOOLEAN NOT NULL DEFAULT FALSE
            );

            CREATE TABLE IF NOT EXISTS chat_messages (
                id TEXT PRIMARY KEY,
                sender_id TEXT NOT NULL REFERENCES chat_users(id),
                text TEXT NOT NULL,
                timestamp TIMESTAMPTZ NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_chat_messages_timestamp
                ON chat_messages(timestamp);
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

    public async Task<IReadOnlyList<ChatMessageDto>> GetMessagesAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT m.id, m.sender_id, u.name, u.avatar_color, m.text, m.timestamp
            FROM chat_messages m
            INNER JOIN chat_users u ON u.id = m.sender_id
            ORDER BY m.timestamp;
            """;

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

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
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return messages;
    }

    public async Task<ChatMessageDto?> AddMessageAsync(
        SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH inserted AS (
                INSERT INTO chat_messages (id, sender_id, text, timestamp)
                SELECT @id, u.id, @text, @timestamp
                FROM chat_users u
                WHERE u.id = @senderId
                RETURNING id, sender_id, text, timestamp
            )
            SELECT i.id, i.sender_id, u.name, u.avatar_color, i.text, i.timestamp
            FROM inserted i
            INNER JOIN chat_users u ON u.id = i.sender_id;
            """;

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("senderId", request.SenderId);
        command.Parameters.AddWithValue("text", request.Text.Trim());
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
            reader.GetFieldValue<DateTimeOffset>(5));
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
