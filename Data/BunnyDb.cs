using System.IO;
using Microsoft.Data.Sqlite;

namespace BunnyApp.Data;

public static class AppPaths
{
    public static string DataDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BunnyStudy");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string DatabasePath => Path.Combine(DataDirectory, "bunny.db");

    /// <summary>Каталог загруженных фотографий профиля.</summary>
    public static string AvatarsDirectory
    {
        get
        {
            var dir = Path.Combine(DataDirectory, "avatars");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}

/// <summary>
/// Точка входа в базу данных. Работа с СУБД идёт напрямую через ADO.NET
/// (провайдер Microsoft.Data.Sqlite): открываем SqliteConnection, создаём схему
/// DDL-скриптом и выполняем параметризованные команды SqliteCommand.
/// ORM (Entity Framework) не используется.
/// </summary>
public static class BunnyDb
{
    public static string ConnectionString => $"Data Source={AppPaths.DatabasePath}";

    /// <summary>
    /// Открывает новое подключение к файлу bunny.db.
    /// PRAGMA foreign_keys включает контроль внешних ключей (в SQLite по умолчанию выключен).
    /// </summary>
    public static SqliteConnection Open()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();

        return connection;
    }

    /// <summary>
    /// Создаёт таблицы и индексы, если их ещё нет. Скрипт идемпотентный,
    /// поэтому его безопасно выполнять при каждом запуске приложения.
    /// </summary>
    public static void EnsureCreated()
    {
        using var connection = Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = Schema;
            command.ExecuteNonQuery();
        }

        // Мягкая миграция уже существующей базы: добавляем новые колонки, если их ещё нет.
        EnsureColumn(connection, "Availabilities", "Date", "TEXT NULL");
        EnsureColumn(connection, "Messages", "Uid", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "Messages", "Delivered", "INTEGER NOT NULL DEFAULT 1");
        EnsureColumn(connection, "Users", "AvatarPath", "TEXT NOT NULL DEFAULT ''");

        using (var index = connection.CreateCommand())
        {
            index.CommandText = "CREATE INDEX IF NOT EXISTS IX_Messages_Uid ON Messages (Uid);";
            index.ExecuteNonQuery();
        }
    }

    /// <summary>Добавляет колонку через ALTER TABLE, если в таблице её нет (идемпотентно).</summary>
    private static void EnsureColumn(SqliteConnection connection, string table, string column, string definition)
    {
        using (var check = connection.CreateCommand())
        {
            check.CommandText = $"PRAGMA table_info({table});";
            using var reader = check.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS Users (
            Id            INTEGER PRIMARY KEY AUTOINCREMENT,
            Email         TEXT    NOT NULL COLLATE NOCASE UNIQUE,
            PasswordHash  TEXT    NOT NULL,
            DisplayName   TEXT    NOT NULL,
            StudyGroup    TEXT    NOT NULL DEFAULT '',
            Bio           TEXT    NOT NULL DEFAULT '',
            PreferredMode INTEGER NOT NULL DEFAULT 0,
            AvatarColor   TEXT    NOT NULL DEFAULT '#5B6CFF',
            AvatarPath    TEXT    NOT NULL DEFAULT '',
            CreatedAt     TEXT    NOT NULL
        );

        CREATE TABLE IF NOT EXISTS Subjects (
            Id       INTEGER PRIMARY KEY AUTOINCREMENT,
            Title    TEXT NOT NULL UNIQUE,
            Category TEXT NOT NULL DEFAULT ''
        );

        CREATE TABLE IF NOT EXISTS UserSubjects (
            Id        INTEGER PRIMARY KEY AUTOINCREMENT,
            UserId    INTEGER NOT NULL REFERENCES Users(Id)    ON DELETE CASCADE,
            SubjectId INTEGER NOT NULL REFERENCES Subjects(Id) ON DELETE CASCADE,
            Level     INTEGER NOT NULL DEFAULT 1,
            UNIQUE (UserId, SubjectId)
        );

        CREATE TABLE IF NOT EXISTS UserGoals (
            Id     INTEGER PRIMARY KEY AUTOINCREMENT,
            UserId INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
            Goal   INTEGER NOT NULL,
            UNIQUE (UserId, Goal)
        );

        CREATE TABLE IF NOT EXISTS CustomGoals (
            Id     INTEGER PRIMARY KEY AUTOINCREMENT,
            UserId INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
            Title  TEXT    NOT NULL COLLATE NOCASE,
            UNIQUE (UserId, Title)
        );

        CREATE TABLE IF NOT EXISTS Availabilities (
            Id           INTEGER PRIMARY KEY AUTOINCREMENT,
            UserId       INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
            DayOfWeek    INTEGER NOT NULL,
            StartMinutes INTEGER NOT NULL,
            EndMinutes   INTEGER NOT NULL,
            Date         TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS MatchRequests (
            Id         INTEGER PRIMARY KEY AUTOINCREMENT,
            SenderId   INTEGER NOT NULL REFERENCES Users(Id) ON DELETE RESTRICT,
            ReceiverId INTEGER NOT NULL REFERENCES Users(Id) ON DELETE RESTRICT,
            Status     INTEGER NOT NULL DEFAULT 0,
            CreatedAt  TEXT    NOT NULL
        );

        CREATE TABLE IF NOT EXISTS Messages (
            Id             INTEGER PRIMARY KEY AUTOINCREMENT,
            MatchRequestId INTEGER NOT NULL REFERENCES MatchRequests(Id) ON DELETE CASCADE,
            AuthorId       INTEGER NOT NULL REFERENCES Users(Id)          ON DELETE RESTRICT,
            Content        TEXT    NOT NULL,
            SentAt         TEXT    NOT NULL,
            Uid            TEXT    NOT NULL DEFAULT '',
            Delivered      INTEGER NOT NULL DEFAULT 1
        );

        CREATE TABLE IF NOT EXISTS Meetings (
            Id             INTEGER PRIMARY KEY AUTOINCREMENT,
            MatchRequestId INTEGER NOT NULL REFERENCES MatchRequests(Id) ON DELETE CASCADE,
            AuthorId       INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
            PartnerId      INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
            HeldOn         TEXT    NOT NULL,
            Minutes        INTEGER NOT NULL DEFAULT 60,
            Rating         INTEGER NOT NULL DEFAULT 0,
            Note           TEXT    NOT NULL DEFAULT '',
            CreatedAt      TEXT    NOT NULL
        );

        CREATE TABLE IF NOT EXISTS EmailCodes (
            Id        INTEGER PRIMARY KEY AUTOINCREMENT,
            Email     TEXT    NOT NULL COLLATE NOCASE,
            Code      TEXT    NOT NULL,
            ExpiresAt TEXT    NOT NULL,
            IsUsed    INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS NotificationReads (
            UserId          INTEGER NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
            NotificationKey TEXT    NOT NULL,
            ReadAt          TEXT    NOT NULL,
            PRIMARY KEY (UserId, NotificationKey)
        );

        CREATE INDEX IF NOT EXISTS IX_UserSubjects_UserId   ON UserSubjects (UserId);
        CREATE INDEX IF NOT EXISTS IX_UserGoals_UserId      ON UserGoals (UserId);
        CREATE INDEX IF NOT EXISTS IX_CustomGoals_UserId    ON CustomGoals (UserId);
        CREATE INDEX IF NOT EXISTS IX_Availabilities_UserId ON Availabilities (UserId);
        CREATE INDEX IF NOT EXISTS IX_MatchRequests_Sender   ON MatchRequests (SenderId);
        CREATE INDEX IF NOT EXISTS IX_MatchRequests_Receiver ON MatchRequests (ReceiverId);
        CREATE INDEX IF NOT EXISTS IX_Messages_Request       ON Messages (MatchRequestId);
        CREATE INDEX IF NOT EXISTS IX_Meetings_Author        ON Meetings (AuthorId);
        CREATE INDEX IF NOT EXISTS IX_Meetings_Partner       ON Meetings (PartnerId);
        CREATE INDEX IF NOT EXISTS IX_EmailCodes_Email       ON EmailCodes (Email);
        """;
}
