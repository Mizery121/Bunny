using System.Globalization;
using Microsoft.Data.Sqlite;
using BunnyApp.Models;

namespace BunnyApp.Data;

/// <summary>
/// Репозиторий поверх ADO.NET. Каждый метод открывает подключение через BunnyDb.Open(),
/// выполняет параметризованные SQL-команды и вручную собирает объекты предметной модели
/// (User, MatchRequest, Message и т.д.). Никакого ORM и «магического» трекинга изменений нет:
/// изменения сохраняются явными вызовами INSERT / UPDATE / DELETE.
/// </summary>
public static class BunnyRepository
{
    // =====================================================================
    //  Пользователи и профиль
    // =====================================================================

    public static bool EmailExists(string email)
    {
        using var conn = BunnyDb.Open();
        return ScalarLong(conn, "SELECT COUNT(*) FROM Users WHERE Email = $email;", ("$email", email)) > 0;
    }

    public static User? GetUserByEmail(string email)
    {
        using var conn = BunnyDb.Open();
        return QueryUsers(conn, "WHERE u.Email = $value", ("$value", email)).FirstOrDefault();
    }

    public static User? GetUserById(int id)
    {
        using var conn = BunnyDb.Open();
        return QueryUsers(conn, "WHERE u.Id = $value", ("$value", id)).FirstOrDefault();
    }

    /// <summary>Все пользователи с полностью загруженным профилем (предметы, цели, расписание).</summary>
    public static List<User> GetAllUsers(int? excludeId = null)
    {
        using var conn = BunnyDb.Open();
        return excludeId is null
            ? QueryUsers(conn, string.Empty)
            : QueryUsers(conn, "WHERE u.Id <> $value", ("$value", excludeId.Value));
    }

    /// <summary>Добавляет пользователя (только строку Users) и возвращает его новый Id.</summary>
    public static int InsertUser(User user)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (Email, PasswordHash, DisplayName, StudyGroup, Bio, PreferredMode, AvatarColor, AvatarPath, CreatedAt)
            VALUES ($email, $hash, $name, $group, $bio, $mode, $color, $avatar, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$email", user.Email);
        cmd.Parameters.AddWithValue("$hash", user.PasswordHash);
        cmd.Parameters.AddWithValue("$name", user.DisplayName);
        cmd.Parameters.AddWithValue("$group", user.StudyGroup);
        cmd.Parameters.AddWithValue("$bio", user.Bio);
        cmd.Parameters.AddWithValue("$mode", (int)user.PreferredMode);
        cmd.Parameters.AddWithValue("$color", user.AvatarColor);
        cmd.Parameters.AddWithValue("$avatar", user.AvatarPath);
        cmd.Parameters.AddWithValue("$created", user.CreatedAt);

        user.Id = Convert.ToInt32(cmd.ExecuteScalar());
        return user.Id;
    }

    /// <summary>
    /// Сохраняет профиль пользователя одной транзакцией: обновляет основные поля,
    /// синхронизирует выбранные предметы (с уровнями) и цели подготовки.
    /// </summary>
    public static void SaveUserProfile(
        User user,
        IReadOnlyDictionary<int, int> subjectLevels,
        IReadOnlyCollection<StudyGoal> goals,
        IReadOnlyCollection<string>? customGoals = null)
    {
        using var conn = BunnyDb.Open();
        using var tx = conn.BeginTransaction();

        Execute(conn, tx, """
            UPDATE Users
            SET DisplayName = $name, StudyGroup = $group, Bio = $bio, PreferredMode = $mode
            WHERE Id = $id;
            """,
            ("$name", user.DisplayName),
            ("$group", user.StudyGroup),
            ("$bio", user.Bio),
            ("$mode", (int)user.PreferredMode),
            ("$id", user.Id));

        // --- Предметы: что было в БД ---
        var existingSubjects = new Dictionary<int, int>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT SubjectId, Level FROM UserSubjects WHERE UserId = $user;";
            cmd.Parameters.AddWithValue("$user", user.Id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                existingSubjects[reader.GetInt32(0)] = reader.GetInt32(1);
        }

        foreach (var subjectId in existingSubjects.Keys.Where(id => !subjectLevels.ContainsKey(id)))
        {
            Execute(conn, tx,
                "DELETE FROM UserSubjects WHERE UserId = $user AND SubjectId = $subject;",
                ("$user", user.Id), ("$subject", subjectId));
        }

        foreach (var (subjectId, level) in subjectLevels)
        {
            if (existingSubjects.TryGetValue(subjectId, out var oldLevel))
            {
                if (oldLevel != level)
                {
                    Execute(conn, tx,
                        "UPDATE UserSubjects SET Level = $level WHERE UserId = $user AND SubjectId = $subject;",
                        ("$level", level), ("$user", user.Id), ("$subject", subjectId));
                }
            }
            else
            {
                Execute(conn, tx,
                    "INSERT INTO UserSubjects (UserId, SubjectId, Level) VALUES ($user, $subject, $level);",
                    ("$user", user.Id), ("$subject", subjectId), ("$level", level));
            }
        }

        // --- Цели подготовки ---
        var existingGoals = new HashSet<StudyGoal>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT Goal FROM UserGoals WHERE UserId = $user;";
            cmd.Parameters.AddWithValue("$user", user.Id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                existingGoals.Add((StudyGoal)reader.GetInt32(0));
        }

        foreach (var goal in existingGoals.Where(g => !goals.Contains(g)))
            Execute(conn, tx, "DELETE FROM UserGoals WHERE UserId = $user AND Goal = $goal;", ("$user", user.Id), ("$goal", (int)goal));

        foreach (var goal in goals.Where(g => !existingGoals.Contains(g)))
            Execute(conn, tx, "INSERT INTO UserGoals (UserId, Goal) VALUES ($user, $goal);", ("$user", user.Id), ("$goal", (int)goal));

        // --- Свои цели подготовки (произвольный текст) ---
        var wantedCustom = (customGoals ?? Array.Empty<string>())
            .Select(NormalizeGoalTitle)
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var existingCustom = new List<(int Id, string Title)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT Id, Title FROM CustomGoals WHERE UserId = $user;";
            cmd.Parameters.AddWithValue("$user", user.Id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                existingCustom.Add((reader.GetInt32(0), reader.GetString(1)));
        }

        foreach (var (id, title) in existingCustom.Where(c => !wantedCustom.Contains(c.Title, StringComparer.OrdinalIgnoreCase)))
            Execute(conn, tx, "DELETE FROM CustomGoals WHERE Id = $id;", ("$id", id));

        foreach (var title in wantedCustom.Where(t => !existingCustom.Any(c => string.Equals(c.Title, t, StringComparison.OrdinalIgnoreCase))))
            Execute(conn, tx, "INSERT INTO CustomGoals (UserId, Title) VALUES ($user, $title);", ("$user", user.Id), ("$title", title));

        tx.Commit();
    }

    /// <summary>Обновляет путь к фотографии профиля (пустая строка — фото удалено).</summary>
    public static void UpdateUserAvatar(int userId, string avatarPath)
    {
        using var conn = BunnyDb.Open();
        Execute(conn, null,
            "UPDATE Users SET AvatarPath = $path WHERE Id = $id;",
            ("$path", avatarPath ?? string.Empty),
            ("$id", userId));
    }

    /// <summary>Нормализует название своей цели: обрезает пробелы, схлопывает повторяющиеся и ограничивает длину.</summary>
    public static string NormalizeGoalTitle(string? title)
    {
        var normalized = string.Join(' ', (title ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length > 60 ? normalized[..60].TrimEnd() : normalized;
    }

    // =====================================================================
    //  Предметы
    // =====================================================================

    public static List<Subject> GetSubjects()
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Title, Category FROM Subjects ORDER BY Id;";

        var subjects = new List<Subject>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            subjects.Add(new Subject
            {
                Id = reader.GetInt32(0),
                Title = reader.GetString(1),
                Category = reader.GetString(2)
            });
        }
        return subjects;
    }

    public static int InsertSubject(Subject subject)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Subjects (Title, Category) VALUES ($title, $category);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$title", subject.Title);
        cmd.Parameters.AddWithValue("$category", subject.Category);

        subject.Id = Convert.ToInt32(cmd.ExecuteScalar());
        return subject.Id;
    }

    /// <summary>
    /// Возвращает предмет из справочника по названию (без учёта регистра) или добавляет новый.
    /// Нужен для выбора «своих» предметов в профиле.
    /// </summary>
    public static Subject GetOrCreateSubject(string title, string category)
    {
        var cleanTitle = string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (cleanTitle.Length > 80)
            cleanTitle = cleanTitle[..80].TrimEnd();

        var existing = GetSubjects().FirstOrDefault(s => string.Equals(s.Title, cleanTitle, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            return existing;

        var subject = new Subject
        {
            Title = cleanTitle,
            Category = string.IsNullOrWhiteSpace(category) ? "Другое" : category.Trim()
        };
        InsertSubject(subject);
        return subject;
    }

    // =====================================================================
    //  Расписание (свободные слоты)
    // =====================================================================

    public static List<Availability> GetAvailabilities(int userId)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, UserId, DayOfWeek, StartMinutes, EndMinutes, Date
            FROM Availabilities
            WHERE UserId = $user
            ORDER BY DayOfWeek, StartMinutes, Id;
            """;
        cmd.Parameters.AddWithValue("$user", userId);

        var slots = new List<Availability>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            slots.Add(new Availability
            {
                Id = reader.GetInt32(0),
                UserId = reader.GetInt32(1),
                DayOfWeek = reader.GetInt32(2),
                StartMinutes = reader.GetInt32(3),
                EndMinutes = reader.GetInt32(4),
                Date = ReadDate(reader, 5)
            });
        }
        return slots;
    }

    public static int InsertAvailability(Availability availability)
    {
        // Если у слота задана конкретная дата, день недели всегда берём из неё.
        if (availability.Date is { } date)
            availability.DayOfWeek = ((int)date.DayOfWeek + 6) % 7;

        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Availabilities (UserId, DayOfWeek, StartMinutes, EndMinutes, Date)
            VALUES ($user, $day, $start, $end, $date);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$user", availability.UserId);
        cmd.Parameters.AddWithValue("$day", availability.DayOfWeek);
        cmd.Parameters.AddWithValue("$start", availability.StartMinutes);
        cmd.Parameters.AddWithValue("$end", availability.EndMinutes);
        cmd.Parameters.AddWithValue("$date", availability.Date is { } d
            ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : DBNull.Value);

        availability.Id = Convert.ToInt32(cmd.ExecuteScalar());
        return availability.Id;
    }

    public static bool DeleteAvailability(int id, int userId)
    {
        using var conn = BunnyDb.Open();
        return Execute(conn, null,
            "DELETE FROM Availabilities WHERE Id = $id AND UserId = $user;",
            ("$id", id), ("$user", userId)) > 0;
    }

    // =====================================================================
    //  История встреч и отзывы
    // =====================================================================

    public static List<Meeting> GetMeetings(int userId)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT m.Id, m.MatchRequestId, m.AuthorId, m.PartnerId, m.HeldOn, m.Minutes,
                   m.Rating, m.Note, m.CreatedAt, u.DisplayName, u.AvatarColor, u.AvatarPath
            FROM Meetings m
            JOIN Users u ON u.Id = m.PartnerId
            WHERE m.AuthorId = $user
            ORDER BY m.HeldOn DESC, m.Id DESC;
            """;
        cmd.Parameters.AddWithValue("$user", userId);

        var list = new List<Meeting>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new Meeting
            {
                Id = reader.GetInt32(0),
                MatchRequestId = reader.GetInt32(1),
                AuthorId = reader.GetInt32(2),
                PartnerId = reader.GetInt32(3),
                HeldOn = ReadDate(reader, 4) ?? DateOnly.FromDateTime(DateTime.Today),
                Minutes = reader.GetInt32(5),
                Rating = reader.GetInt32(6),
                Note = reader.GetString(7),
                CreatedAt = ReadUtcDate(reader, 8),
                Partner = new User
                {
                    Id = reader.GetInt32(3),
                    DisplayName = reader.GetString(9),
                    AvatarColor = reader.GetString(10),
                    AvatarPath = reader.GetString(11)
                }
            });
        }
        return list;
    }

    public static int InsertMeeting(Meeting meeting)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Meetings (MatchRequestId, AuthorId, PartnerId, HeldOn, Minutes, Rating, Note, CreatedAt)
            VALUES ($request, $author, $partner, $held, $minutes, $rating, $note, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$request", meeting.MatchRequestId);
        cmd.Parameters.AddWithValue("$author", meeting.AuthorId);
        cmd.Parameters.AddWithValue("$partner", meeting.PartnerId);
        cmd.Parameters.AddWithValue("$held", meeting.HeldOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$minutes", meeting.Minutes);
        cmd.Parameters.AddWithValue("$rating", meeting.Rating);
        cmd.Parameters.AddWithValue("$note", meeting.Note);
        cmd.Parameters.AddWithValue("$created", meeting.CreatedAt);

        meeting.Id = Convert.ToInt32(cmd.ExecuteScalar());
        return meeting.Id;
    }

    /// <summary>Обновляет оценку и заметку о встрече (только автор записи).</summary>
    public static bool UpdateMeeting(int id, int userId, int rating, string? note)
    {
        using var conn = BunnyDb.Open();
        return Execute(conn, null, """
            UPDATE Meetings SET Rating = $rating, Note = $note
            WHERE Id = $id AND AuthorId = $user;
            """,
            ("$rating", Math.Clamp(rating, 0, 5)),
            ("$note", NormalizeGoalTitle(note)),
            ("$id", id),
            ("$user", userId)) > 0;
    }

    public static bool DeleteMeeting(int id, int userId)
    {
        using var conn = BunnyDb.Open();
        return Execute(conn, null,
            "DELETE FROM Meetings WHERE Id = $id AND AuthorId = $user;",
            ("$id", id), ("$user", userId)) > 0;
    }

    /// <summary>Средняя оценка напарника по отзывам других студентов и число отзывов.</summary>
    public static (double Average, int Count) GetPartnerRating(int partnerId)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT AVG(Rating), COUNT(*) FROM Meetings WHERE PartnerId = $partner AND Rating > 0;";
        cmd.Parameters.AddWithValue("$partner", partnerId);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read() || reader.IsDBNull(0))
            return (0, 0);

        return (reader.GetDouble(0), reader.GetInt32(1));
    }

    // =====================================================================
    //  Заявки на совместную подготовку
    // =====================================================================

    public static bool HasActiveRequest(int userA, int userB)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*) FROM MatchRequests
            WHERE ((SenderId = $a AND ReceiverId = $b) OR (SenderId = $b AND ReceiverId = $a))
              AND Status IN (0, 1);
            """;
        cmd.Parameters.AddWithValue("$a", userA);
        cmd.Parameters.AddWithValue("$b", userB);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>Заявка по Id (без вложенных профилей и сообщений).</summary>
    public static MatchRequest? GetRequestById(int id)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, SenderId, ReceiverId, Status, CreatedAt FROM MatchRequests WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadRequest(reader) : null;
    }

    public static int InsertRequest(MatchRequest request)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO MatchRequests (SenderId, ReceiverId, Status, CreatedAt)
            VALUES ($sender, $receiver, $status, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$sender", request.SenderId);
        cmd.Parameters.AddWithValue("$receiver", request.ReceiverId);
        cmd.Parameters.AddWithValue("$status", (int)request.Status);
        cmd.Parameters.AddWithValue("$created", request.CreatedAt);

        request.Id = Convert.ToInt32(cmd.ExecuteScalar());
        return request.Id;
    }

    public static void UpdateRequestStatus(int requestId, RequestStatus status)
    {
        using var conn = BunnyDb.Open();
        Execute(conn, null,
            "UPDATE MatchRequests SET Status = $status WHERE Id = $id;",
            ("$status", (int)status), ("$id", requestId));
    }

    /// <summary>Все заявки, в которых пользователь отправитель или получатель (без вложений).</summary>
    public static List<MatchRequest> GetRequestsForUser(int userId)
    {
        using var conn = BunnyDb.Open();
        var requests = new List<MatchRequest>();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SenderId, ReceiverId, Status, CreatedAt
            FROM MatchRequests
            WHERE SenderId = $user OR ReceiverId = $user;
            """;
        cmd.Parameters.AddWithValue("$user", userId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            requests.Add(ReadRequest(reader));

        return requests;
    }

    public static List<MatchRequest> GetIncomingRequests(int userId)
    {
        using var conn = BunnyDb.Open();
        return QueryRequestsWithProfiles(conn,
            "WHERE r.ReceiverId = $user AND r.Status = $pending ORDER BY r.CreatedAt DESC, r.Id DESC",
            ("$user", userId), ("$pending", (int)RequestStatus.Pending));
    }

    public static List<MatchRequest> GetOutgoingRequests(int userId)
    {
        using var conn = BunnyDb.Open();
        return QueryRequestsWithProfiles(conn,
            "WHERE r.SenderId = $user AND r.Status <> $accepted ORDER BY r.CreatedAt DESC, r.Id DESC",
            ("$user", userId), ("$accepted", (int)RequestStatus.Accepted));
    }

    public static List<MatchRequest> GetAcceptedRequests(int userId)
    {
        using var conn = BunnyDb.Open();
        return QueryRequestsWithProfiles(conn,
            "WHERE (r.SenderId = $user OR r.ReceiverId = $user) AND r.Status = $accepted ORDER BY r.CreatedAt DESC, r.Id DESC",
            ("$user", userId), ("$accepted", (int)RequestStatus.Accepted));
    }

    // =====================================================================
    //  Сообщения чата
    // =====================================================================

    public static List<Message> GetMessages(int requestId)
    {
        using var conn = BunnyDb.Open();
        return ReadMessages(conn, "WHERE m.MatchRequestId = $request", ("$request", requestId));
    }

    public static int InsertMessage(Message message)
    {
        if (string.IsNullOrWhiteSpace(message.Uid))
            message.Uid = Guid.NewGuid().ToString("N");

        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Messages (MatchRequestId, AuthorId, Content, SentAt, Uid, Delivered)
            VALUES ($request, $author, $content, $sent, $uid, $delivered);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$request", message.MatchRequestId);
        cmd.Parameters.AddWithValue("$author", message.AuthorId);
        cmd.Parameters.AddWithValue("$content", message.Content);
        cmd.Parameters.AddWithValue("$sent", message.SentAt);
        cmd.Parameters.AddWithValue("$uid", message.Uid);
        cmd.Parameters.AddWithValue("$delivered", message.Delivered ? 1 : 0);

        message.Id = Convert.ToInt32(cmd.ExecuteScalar());
        return message.Id;
    }

    public static Message? GetMessageByUid(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return null;

        using var conn = BunnyDb.Open();
        var list = ReadMessages(conn, "WHERE m.Uid = $uid", ("$uid", uid));
        return list.FirstOrDefault();
    }

    public static void MarkMessageDelivered(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        using var conn = BunnyDb.Open();
        Execute(conn, null, "UPDATE Messages SET Delivered = 1 WHERE Uid = $uid;", ("$uid", uid));
    }

    // =====================================================================
    //  Коды подтверждения почты
    // =====================================================================

    /// <summary>
    /// Сохраняет новый код для адреса и помечает прежние непогашенные коды как использованные
    /// (актуален только последний отправленный код). Возвращает Id записи.
    /// </summary>
    public static int InsertEmailCode(string email, string code, DateTime expiresAt)
    {
        using var conn = BunnyDb.Open();
        using var tx = conn.BeginTransaction();

        Execute(conn, tx,
            "UPDATE EmailCodes SET IsUsed = 1 WHERE Email = $email AND IsUsed = 0;",
            ("$email", email));

        int id;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO EmailCodes (Email, Code, ExpiresAt, IsUsed)
                VALUES ($email, $code, $expires, 0);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$email", email);
            cmd.Parameters.AddWithValue("$code", code);
            cmd.Parameters.AddWithValue("$expires", expiresAt);
            id = Convert.ToInt32(cmd.ExecuteScalar());
        }

        tx.Commit();
        return id;
    }

    /// <summary>Последний неиспользованный код для адреса (или null).</summary>
    public static EmailCode? GetLatestEmailCode(string email)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Email, Code, ExpiresAt, IsUsed
            FROM EmailCodes
            WHERE Email = $email AND IsUsed = 0
            ORDER BY Id DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$email", email);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return null;

        return new EmailCode
        {
            Id = reader.GetInt32(0),
            Email = reader.GetString(1),
            Code = reader.GetString(2),
            ExpiresAt = ReadUtcDate(reader, 3),
            IsUsed = reader.GetInt32(4) != 0
        };
    }

    public static void MarkEmailCodeUsed(int id)
    {
        using var conn = BunnyDb.Open();
        Execute(conn, null, "UPDATE EmailCodes SET IsUsed = 1 WHERE Id = $id;", ("$id", id));
    }

    // =====================================================================
    //  Состояние уведомлений (прочитанность вычисляемых уведомлений)
    // =====================================================================

    public static HashSet<string> GetReadNotificationKeys(int userId)
    {
        using var conn = BunnyDb.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT NotificationKey FROM NotificationReads WHERE UserId = $user;";
        cmd.Parameters.AddWithValue("$user", userId);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            keys.Add(reader.GetString(0));

        return keys;
    }

    public static void MarkNotificationRead(int userId, string key)
    {
        using var conn = BunnyDb.Open();
        Execute(conn, null,
            "INSERT OR IGNORE INTO NotificationReads (UserId, NotificationKey, ReadAt) VALUES ($user, $key, $at);",
            ("$user", userId), ("$key", key), ("$at", DateTime.UtcNow));
    }

    /// <summary>Помечает набор уведомлений прочитанными одной транзакцией.</summary>
    public static void MarkNotificationsRead(int userId, IEnumerable<string> keys)
    {
        using var conn = BunnyDb.Open();
        using var tx = conn.BeginTransaction();
        var now = DateTime.UtcNow;

        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            Execute(conn, tx,
                "INSERT OR IGNORE INTO NotificationReads (UserId, NotificationKey, ReadAt) VALUES ($user, $key, $at);",
                ("$user", userId), ("$key", key), ("$at", now));
        }

        tx.Commit();
    }

    // =====================================================================
    //  Внутренние помощники: чтение и сборка объектов
    // =====================================================================

    private static List<User> QueryUsers(SqliteConnection conn, string where, params (string Name, object Value)[] args)
    {
        var users = new List<User>();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT u.Id, u.Email, u.PasswordHash, u.DisplayName, u.StudyGroup, u.Bio,
                       u.PreferredMode, u.AvatarColor, u.AvatarPath, u.CreatedAt
                FROM Users u
                {where}
                ORDER BY u.Id;
                """;
            AddParams(cmd, args);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                users.Add(new User
                {
                    Id = reader.GetInt32(0),
                    Email = reader.GetString(1),
                    PasswordHash = reader.GetString(2),
                    DisplayName = reader.GetString(3),
                    StudyGroup = reader.GetString(4),
                    Bio = reader.GetString(5),
                    PreferredMode = (LearningMode)reader.GetInt32(6),
                    AvatarColor = reader.GetString(7),
                    AvatarPath = reader.GetString(8),
                    CreatedAt = ReadUtcDate(reader, 9)
                });
            }
        }

        LoadProfiles(conn, users);
        return users;
    }

    /// <summary>
    /// Догружает связанные данные для набора пользователей тремя запросами
    /// (предметы, цели, слоты) вместо N+1 запросов на каждого пользователя.
    /// </summary>
    private static void LoadProfiles(SqliteConnection conn, IReadOnlyCollection<User> users)
    {
        if (users.Count == 0)
            return;

        var byId = users.ToDictionary(u => u.Id);
        var inClause = BuildInClause(byId.Keys, out var idArgs);

        // Предметы и уровень
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT us.Id, us.UserId, us.SubjectId, us.Level, s.Title, s.Category
                FROM UserSubjects us
                JOIN Subjects s ON s.Id = us.SubjectId
                WHERE us.UserId IN ({inClause})
                ORDER BY us.Id;
                """;
            AddParams(cmd, idArgs);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var link = new UserSubject
                {
                    Id = reader.GetInt32(0),
                    UserId = reader.GetInt32(1),
                    SubjectId = reader.GetInt32(2),
                    Level = reader.GetInt32(3),
                    Subject = new Subject
                    {
                        Id = reader.GetInt32(2),
                        Title = reader.GetString(4),
                        Category = reader.GetString(5)
                    }
                };

                if (byId.TryGetValue(link.UserId, out var owner))
                {
                    link.User = owner;
                    owner.Subjects.Add(link);
                }
            }
        }

        // Цели подготовки
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT Id, UserId, Goal
                FROM UserGoals
                WHERE UserId IN ({inClause})
                ORDER BY Id;
                """;
            AddParams(cmd, idArgs);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var link = new UserGoal
                {
                    Id = reader.GetInt32(0),
                    UserId = reader.GetInt32(1),
                    Goal = (StudyGoal)reader.GetInt32(2)
                };

                if (byId.TryGetValue(link.UserId, out var owner))
                {
                    link.User = owner;
                    owner.Goals.Add(link);
                }
            }
        }

        // Свои цели подготовки
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT Id, UserId, Title
                FROM CustomGoals
                WHERE UserId IN ({inClause})
                ORDER BY Id;
                """;
            AddParams(cmd, idArgs);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var link = new CustomGoal
                {
                    Id = reader.GetInt32(0),
                    UserId = reader.GetInt32(1),
                    Title = reader.GetString(2)
                };

                if (byId.TryGetValue(link.UserId, out var owner))
                {
                    link.User = owner;
                    owner.CustomGoals.Add(link);
                }
            }
        }

        // Свободные слоты расписания
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT Id, UserId, DayOfWeek, StartMinutes, EndMinutes, Date
                FROM Availabilities
                WHERE UserId IN ({inClause})
                ORDER BY Id;
                """;
            AddParams(cmd, idArgs);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var link = new Availability
                {
                    Id = reader.GetInt32(0),
                    UserId = reader.GetInt32(1),
                    DayOfWeek = reader.GetInt32(2),
                    StartMinutes = reader.GetInt32(3),
                    EndMinutes = reader.GetInt32(4),
                    Date = ReadDate(reader, 5)
                };

                if (byId.TryGetValue(link.UserId, out var owner))
                {
                    link.User = owner;
                    owner.Availabilities.Add(link);
                }
            }
        }
    }

    /// <summary>
    /// Выбирает заявки по условию и «поднимает» связанные данные вручную:
    /// профили отправителя и получателя, а также сообщения каждой заявки.
    /// </summary>
    private static List<MatchRequest> QueryRequestsWithProfiles(
        SqliteConnection conn, string where, params (string Name, object Value)[] args)
    {
        var requests = new List<MatchRequest>();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT r.Id, r.SenderId, r.ReceiverId, r.Status, r.CreatedAt
                FROM MatchRequests r
                {where};
                """;
            AddParams(cmd, args);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                requests.Add(ReadRequest(reader));
        }

        if (requests.Count == 0)
            return requests;

        // 1. Профили всех участников заявок
        var userIds = requests.Select(r => r.SenderId)
            .Concat(requests.Select(r => r.ReceiverId))
            .Distinct()
            .ToList();

        var userIn = BuildInClause(userIds, out var userArgs);
        var users = new List<User>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT u.Id, u.Email, u.PasswordHash, u.DisplayName, u.StudyGroup, u.Bio,
                       u.PreferredMode, u.AvatarColor, u.AvatarPath, u.CreatedAt
                FROM Users u
                WHERE u.Id IN ({userIn});
                """;
            AddParams(cmd, userArgs);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                users.Add(new User
                {
                    Id = reader.GetInt32(0),
                    Email = reader.GetString(1),
                    PasswordHash = reader.GetString(2),
                    DisplayName = reader.GetString(3),
                    StudyGroup = reader.GetString(4),
                    Bio = reader.GetString(5),
                    PreferredMode = (LearningMode)reader.GetInt32(6),
                    AvatarColor = reader.GetString(7),
                    AvatarPath = reader.GetString(8),
                    CreatedAt = ReadUtcDate(reader, 9)
                });
            }
        }
        LoadProfiles(conn, users);
        var byId = users.ToDictionary(u => u.Id);

        // 2. Сообщения всех заявок одним запросом
        var requestIn = BuildInClause(requests.Select(r => r.Id), out var requestArgs);
        var messages = ReadMessages(conn, $"WHERE m.MatchRequestId IN ({requestIn})", requestArgs);
        var messagesByRequest = messages.GroupBy(m => m.MatchRequestId).ToDictionary(g => g.Key, g => g.ToList());

        // 3. Связываем объекты в памяти
        foreach (var request in requests)
        {
            if (byId.TryGetValue(request.SenderId, out var sender))
                request.Sender = sender;
            if (byId.TryGetValue(request.ReceiverId, out var receiver))
                request.Receiver = receiver;
            if (messagesByRequest.TryGetValue(request.Id, out var list))
                request.Messages = list;
        }

        return requests;
    }

    private static List<Message> ReadMessages(SqliteConnection conn, string where, params (string Name, object Value)[] args)
    {
        var result = new List<Message>();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT m.Id, m.MatchRequestId, m.AuthorId, m.Content, m.SentAt, a.DisplayName, m.Uid, m.Delivered
            FROM Messages m
            JOIN Users a ON a.Id = m.AuthorId
            {where}
            ORDER BY m.SentAt, m.Id;
            """;
        AddParams(cmd, args);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new Message
            {
                Id = reader.GetInt32(0),
                MatchRequestId = reader.GetInt32(1),
                AuthorId = reader.GetInt32(2),
                Content = reader.GetString(3),
                SentAt = ReadUtcDate(reader, 4),
                Author = new User { Id = reader.GetInt32(2), DisplayName = reader.GetString(5) },
                Uid = reader.GetString(6),
                Delivered = reader.GetInt32(7) != 0
            });
        }

        return result;
    }

    private static MatchRequest ReadRequest(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt32(0),
        SenderId = reader.GetInt32(1),
        ReceiverId = reader.GetInt32(2),
        Status = (RequestStatus)reader.GetInt32(3),
        CreatedAt = ReadUtcDate(reader, 4)
    };

    /// <summary>SQLite хранит даты как текст UTC; возвращаем DateTime с Kind = Utc.</summary>
    private static DateTime ReadUtcDate(SqliteDataReader reader, int ordinal) =>
        DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc);

    /// <summary>Читает необязательную дату слота в формате yyyy-MM-dd (или null).</summary>
    private static DateOnly? ReadDate(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
            return null;

        var text = reader.GetString(ordinal);
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    private static int Execute(
        SqliteConnection conn, SqliteTransaction? tx, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        AddParams(cmd, args);
        return cmd.ExecuteNonQuery();
    }

    private static long ScalarLong(SqliteConnection conn, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        AddParams(cmd, args);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static void AddParams(SqliteCommand cmd, params (string Name, object Value)[] args)
    {
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value);
    }

    /// <summary>
    /// Строит список параметров для IN (...): (1, 2, 3) превращается в ($p0, $p1, $p2).
    /// Значения передаются параметрами, а не подстановкой строк — защита от SQL-инъекций.
    /// </summary>
    private static string BuildInClause(IEnumerable<int> ids, out (string Name, object Value)[] args)
    {
        var names = new List<string>();
        var values = new List<(string, object)>();

        foreach (var id in ids)
        {
            var name = "$p" + values.Count;
            values.Add((name, id));
            names.Add(name);
        }

        args = values.ToArray();
        return string.Join(", ", names);
    }
}
