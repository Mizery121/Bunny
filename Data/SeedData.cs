using BunnyApp.Models;
using BunnyApp.Services;

namespace BunnyApp.Data;

/// <summary>
/// Демонстрационные данные: предметы, студенты, заявки и переписка.
/// Нужны, чтобы приложение было удобно проверять сразу после первого запуска.
/// Записи добавляются через репозиторий ADO.NET (BunnyRepository).
/// </summary>
public static class SeedData
{
    public const string DemoEmail = "demo@bunny.app";
    public const string DemoPassword = "demo1234";

    public static void EnsureSeeded()
    {
        if (BunnyRepository.GetAllUsers().Count > 0)
            return;

        var subjects = new[]
        {
            new Subject { Title = "Математический анализ", Category = "Математика" },
            new Subject { Title = "Линейная алгебра", Category = "Математика" },
            new Subject { Title = "Дискретная математика", Category = "Математика" },
            new Subject { Title = "Программирование (C#)", Category = "IT" },
            new Subject { Title = "Базы данных", Category = "IT" },
            new Subject { Title = "Сети и телекоммуникации", Category = "IT" },
            new Subject { Title = "Физика", Category = "Естественные науки" },
            new Subject { Title = "Английский язык", Category = "Языки" },
            new Subject { Title = "История", Category = "Гуманитарные науки" },
            new Subject { Title = "Экономика", Category = "Экономика" }
        };
        foreach (var subject in subjects)
            BunnyRepository.InsertSubject(subject);

        Subject S(string title) => subjects.First(s => s.Title == title);

        User Make(
            string email,
            string name,
            string group,
            string bio,
            LearningMode mode,
            string color,
            (string Subject, int Level)[] subjectLevels,
            StudyGoal[] goals,
            (int Day, string From, string To)[] slots)
        {
            var user = new User
            {
                Email = email,
                PasswordHash = PasswordHasher.Hash(email, DemoPassword),
                DisplayName = name,
                StudyGroup = group,
                Bio = bio,
                PreferredMode = mode,
                AvatarColor = color
            };

            foreach (var (subjectTitle, level) in subjectLevels)
                user.Subjects.Add(new UserSubject { SubjectId = S(subjectTitle).Id, Level = level });

            foreach (var goal in goals)
                user.Goals.Add(new UserGoal { Goal = goal });

            foreach (var (day, from, to) in slots)
            {
                user.Availabilities.Add(new Availability
                {
                    DayOfWeek = day,
                    StartMinutes = ParseTime(from),
                    EndMinutes = ParseTime(to)
                });
            }

            return user;
        }

        var me = Make(
            DemoEmail,
            "Алексей Смирнов",
            "ИС-22-1",
            "Готовлюсь к сессии, люблю разбирать задачи по шагам. Ищу напарников для регулярной подготовки.",
            LearningMode.PeerToPeer,
            "#5B6CFF",
            new[] { ("Математический анализ", 2), ("Программирование (C#)", 3), ("Базы данных", 1) },
            new[] { StudyGoal.ExamPrep, StudyGoal.Practice },
            new[] { (0, "18:00", "21:00"), (2, "18:00", "21:00"), (5, "11:00", "15:00") });

        var maria = Make(
            "maria@bunny.app",
            "Мария Ковалёва",
            "ИС-22-2",
            "Матанализ даётся не сразу, зато люблю физику. Давай разбираться вместе.",
            LearningMode.PeerToPeer,
            "#F0719A",
            new[] { ("Математический анализ", 2), ("Физика", 2) },
            new[] { StudyGoal.ExamPrep },
            new[] { (0, "19:00", "22:00"), (3, "18:00", "21:00") });

        var igor = Make(
            "igor@bunny.app",
            "Игорь Лебедев",
            "ИС-21-1",
            "Пишу на C#, делаю учебный проект по базам данных. Ищу команду и обмен опытом.",
            LearningMode.PeerToPeer,
            "#38BDF8",
            new[] { ("Программирование (C#)", 3), ("Базы данных", 2) },
            new[] { StudyGoal.JointProject, StudyGoal.Practice },
            new[] { (0, "17:00", "20:00"), (2, "19:00", "22:00"), (5, "10:00", "13:00") });

        var anna = Make(
            "anna@bunny.app",
            "Анна Фёдорова",
            "ПМ-21-3",
            "Помогаю разобраться в матанализе и дискретке, сама прокачиваю алгоритмы.",
            LearningMode.MentorMentee,
            "#A78BFA",
            new[] { ("Математический анализ", 3), ("Дискретная математика", 2) },
            new[] { StudyGoal.DeepDive, StudyGoal.ExamPrep },
            new[] { (0, "18:00", "20:00"), (2, "18:00", "20:00"), (5, "12:00", "16:00") });

        var pavel = Make(
            "pavel@bunny.app",
            "Павел Орлов",
            "ИС-23-1",
            "Только начал путь в IT. Ищу того, кто объяснит сети и поможет с практикой.",
            LearningMode.MentorMentee,
            "#34D399",
            new[] { ("Программирование (C#)", 1), ("Сети и телекоммуникации", 1) },
            new[] { StudyGoal.Practice, StudyGoal.DeepDive },
            new[] { (1, "18:00", "21:00"), (3, "18:00", "21:00"), (5, "11:00", "14:00") });

        var sofia = Make(
            "sofia@bunny.app",
            "Софья Белова",
            "ЛМ-22-1",
            "Английский для меня — рабочий инструмент. Готовлюсь к экзамену, могу помочь с практикой речи.",
            LearningMode.PeerToPeer,
            "#FBBF24",
            new[] { ("Английский язык", 3), ("История", 2) },
            new[] { StudyGoal.ExamPrep },
            new[] { (0, "20:00", "22:00"), (4, "18:00", "21:00") });

        var nikita = Make(
            "nikita@bunny.app",
            "Никита Гусев",
            "ИС-21-2",
            "Собираю команду на курсовой по БД. Есть опыт с SQL и ADO.NET.",
            LearningMode.PeerToPeer,
            "#F97316",
            new[] { ("Базы данных", 3), ("Программирование (C#)", 2) },
            new[] { StudyGoal.JointProject },
            new[] { (2, "18:00", "22:00"), (5, "12:00", "15:00") });

        var elena = Make(
            "elena@bunny.app",
            "Елена Захарова",
            "ЭК-22-1",
            "Экономика и матанализ — мой набор. Люблю системные конспекты и разбор задач.",
            LearningMode.PeerToPeer,
            "#22D3EE",
            new[] { ("Математический анализ", 1), ("Экономика", 2) },
            new[] { StudyGoal.ExamPrep, StudyGoal.Practice },
            new[] { (0, "18:00", "21:00"), (6, "12:00", "16:00") });

        var timur = Make(
            "timur@bunny.app",
            "Тимур Волков",
            "ФТ-22-2",
            "Физика и матанализ. Ищу напарника для глубокого разбора тем, а не зубрёжки.",
            LearningMode.MentorMentee,
            "#8B5CF6",
            new[] { ("Физика", 3), ("Математический анализ", 2) },
            new[] { StudyGoal.DeepDive },
            new[] { (4, "18:00", "21:00"), (5, "10:00", "14:00") });

        foreach (var user in new[] { me, maria, igor, anna, pavel, sofia, nikita, elena, timur })
            PersistUser(user);

        // Принятая заявка с готовой перепиской — чтобы экран чата сразу был живым.
        var accepted = new MatchRequest
        {
            SenderId = maria.Id,
            ReceiverId = me.Id,
            Status = RequestStatus.Accepted,
            CreatedAt = DateTime.UtcNow.AddDays(-4)
        };
        BunnyRepository.InsertRequest(accepted);

        var messages = new[]
        {
            (maria.Id, "Привет! Вижу, у нас совпадает матанализ 🙂", 5.5),
            (me.Id, "Привет! Да, готовлюсь к экзамену. Можем разобрать пределы и ряды?", 5.3),
            (maria.Id, "Давай в понедельник после пар, в библиотеке?", 5.0),
            (me.Id, "Отлично, в 18:30 подойдёт?", 4.8),
            (maria.Id, "Договорились! Возьму конспект и сборник задач.", 4.7)
        };

        foreach (var (authorId, text, hoursAgo) in messages)
        {
            BunnyRepository.InsertMessage(new Message
            {
                MatchRequestId = accepted.Id,
                AuthorId = authorId,
                Content = text,
                SentAt = DateTime.UtcNow.AddHours(-hoursAgo),
                Delivered = true
            });
        }

        // Входящая заявка от Игоря и исходящая к Анне.
        BunnyRepository.InsertRequest(new MatchRequest
        {
            SenderId = igor.Id,
            ReceiverId = me.Id,
            Status = RequestStatus.Pending,
            CreatedAt = DateTime.UtcNow.AddHours(-6)
        });
        BunnyRepository.InsertRequest(new MatchRequest
        {
            SenderId = me.Id,
            ReceiverId = anna.Id,
            Status = RequestStatus.Pending,
            CreatedAt = DateTime.UtcNow.AddHours(-2)
        });
    }

    /// <summary>Сохраняет пользователя вместе с предметами, целями и слотами расписания.</summary>
    private static void PersistUser(User user)
    {
        BunnyRepository.InsertUser(user);

        var levels = user.Subjects.ToDictionary(s => s.SubjectId, s => s.Level);
        var goals = user.Goals.Select(g => g.Goal).ToList();
        BunnyRepository.SaveUserProfile(user, levels, goals);

        foreach (var slot in user.Availabilities)
        {
            slot.UserId = user.Id;
            BunnyRepository.InsertAvailability(slot);
        }
    }

    private static int ParseTime(string value)
    {
        var parts = value.Split(':');
        return int.Parse(parts[0]) * 60 + int.Parse(parts[1]);
    }
}
