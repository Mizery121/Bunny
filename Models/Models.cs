using System.ComponentModel.DataAnnotations;

namespace BunnyApp.Models;

public enum LearningMode
{
    PeerToPeer = 0,
    MentorMentee = 1
}

public enum RequestStatus
{
    Pending = 0,
    Accepted = 1,
    Declined = 2
}

public enum StudyGoal
{
    ExamPrep = 0,
    JointProject = 1,
    DeepDive = 2,
    Practice = 3
}

public class User
{
    public int Id { get; set; }

    [MaxLength(120)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(200)]
    public string PasswordHash { get; set; } = string.Empty;

    [MaxLength(80)]
    public string DisplayName { get; set; } = string.Empty;

    [MaxLength(40)]
    public string StudyGroup { get; set; } = string.Empty;

    [MaxLength(400)]
    public string Bio { get; set; } = string.Empty;

    public LearningMode PreferredMode { get; set; }

    [MaxLength(16)]
    public string AvatarColor { get; set; } = "#5B6CFF";

    /// <summary>Относительный путь к загруженному фото профиля (например, avatars\user_1.png).</summary>
    [MaxLength(260)]
    public string AvatarPath { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<UserSubject> Subjects { get; set; } = new();
    public List<UserGoal> Goals { get; set; } = new();
    public List<CustomGoal> CustomGoals { get; set; } = new();
    public List<Availability> Availabilities { get; set; } = new();
}

public class Subject
{
    public int Id { get; set; }

    [MaxLength(80)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(60)]
    public string Category { get; set; } = string.Empty;
}

public class UserSubject
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int SubjectId { get; set; }

    /// <summary>1 — начинающий, 2 — средний, 3 — продвинутый.</summary>
    public int Level { get; set; }

    public User? User { get; set; }
    public Subject? Subject { get; set; }
}

public class UserGoal
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public StudyGoal Goal { get; set; }

    public User? User { get; set; }
}

/// <summary>Своя (пользовательская) цель подготовки, добавленная студентом в профиле.</summary>
public class CustomGoal
{
    public int Id { get; set; }
    public int UserId { get; set; }

    [MaxLength(60)]
    public string Title { get; set; } = string.Empty;

    public User? User { get; set; }
}

public class Availability
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int DayOfWeek { get; set; }

    /// <summary>Минуты от полуночи.</summary>
    public int StartMinutes { get; set; }

    public int EndMinutes { get; set; }

    /// <summary>Конкретная дата разового слота; null — слот повторяется каждую неделю.</summary>
    public DateOnly? Date { get; set; }

    public bool IsDated => Date is not null;

    /// <summary>День недели слота (Пн = 0 … Вс = 6). Для слота с датой вычисляется из даты.</summary>
    public int Weekday => Date is { } date ? ((int)date.DayOfWeek + 6) % 7 : DayOfWeek;

    public User? User { get; set; }
}

public class MatchRequest
{
    public int Id { get; set; }
    public int SenderId { get; set; }
    public int ReceiverId { get; set; }
    public RequestStatus Status { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User? Sender { get; set; }
    public User? Receiver { get; set; }
    public List<Message> Messages { get; set; } = new();
}

public class Message
{
    public int Id { get; set; }
    public int MatchRequestId { get; set; }
    public int AuthorId { get; set; }

    [MaxLength(2000)]
    public string Content { get; set; } = string.Empty;

    public DateTime SentAt { get; set; } = DateTime.UtcNow;

    /// <summary>Уникальный идентификатор сообщения для TCP-обмена и подтверждений доставки.</summary>
    [MaxLength(40)]
    public string Uid { get; set; } = string.Empty;

    /// <summary>Сообщение доставлено получателю по TCP (или это сообщение из истории).</summary>
    public bool Delivered { get; set; }

    public MatchRequest? MatchRequest { get; set; }
    public User? Author { get; set; }
}

/// <summary>Проведённое совместное занятие и отзыв о напарнике.</summary>
public class Meeting
{
    public int Id { get; set; }
    public int MatchRequestId { get; set; }

    /// <summary>Кто оставил запись и оценку.</summary>
    public int AuthorId { get; set; }

    /// <summary>О ком отзыв (второй участник пары).</summary>
    public int PartnerId { get; set; }

    public DateOnly HeldOn { get; set; }
    public int Minutes { get; set; } = 60;

    /// <summary>Оценка 1–5; 0 — занятие ещё не оценено.</summary>
    public int Rating { get; set; }

    [MaxLength(300)]
    public string Note { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public MatchRequest? MatchRequest { get; set; }
    public User? Partner { get; set; }
}

/// <summary>Одноразовый код подтверждения почты, отправленный при регистрации.</summary>
public class EmailCode
{
    public int Id { get; set; }

    [MaxLength(120)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(6)]
    public string Code { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }
    public bool IsUsed { get; set; }
}

public static class Labels
{
    public static readonly string[] LevelNames = { "Начальный", "Средний", "Продвинутый" };

    public static string Level(int level) => level switch
    {
        1 => "Начальный",
        2 => "Средний",
        3 => "Продвинутый",
        _ => "Не указан"
    };

    public static string Goal(StudyGoal goal) => goal switch
    {
        StudyGoal.ExamPrep => "Подготовка к экзамену",
        StudyGoal.JointProject => "Совместный проект",
        StudyGoal.DeepDive => "Разбор сложных тем",
        StudyGoal.Practice => "Практика и задачи",
        _ => "Другое"
    };

    public static string Mode(LearningMode mode) => mode == LearningMode.PeerToPeer
        ? "На равных"
        : "Наставник / ученик";

    public static readonly string[] DayShort = { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };
    public static readonly string[] DayFull = { "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье" };

    public static string Time(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    public static string Duration(int minutes) =>
        minutes >= 60 ? $"{minutes / 60} ч {minutes % 60:00} мин" : $"{minutes} мин";
}
