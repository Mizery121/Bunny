using BunnyApp.Data;
using BunnyApp.Models;

namespace BunnyApp.Services;

public enum NotificationKind
{
    IncomingRequest,
    Message,
    Partner,
    Reminder
}

/// <summary>Уведомление, вычисляемое из текущего состояния заявок, сообщений и расписания.</summary>
public sealed class AppNotification
{
    public string Key { get; init; } = string.Empty;
    public NotificationKind Kind { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public bool IsRead { get; init; }
    public int RequestId { get; init; }
    public int PartnerId { get; init; }
}

/// <summary>
/// Формирует ленту уведомлений пользователя без отдельной таблицы событий:
/// входящие заявки, последние сообщения напарников, новые пары и напоминание
/// о ближайшем занятии вычисляются из таблиц MatchRequests / Messages / Availabilities,
/// а состояние «прочитано» хранится по ключам в NotificationReads.
/// </summary>
public static class NotificationService
{
    private const int PreviewLength = 72;
    private const double ReminderWindowHours = 24;

    private static readonly string[] FullDays =
    {
        "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье"
    };

    public static List<AppNotification> GetForUser(int userId)
    {
        var me = BunnyRepository.GetUserById(userId);
        if (me is null)
            return new List<AppNotification>();

        var readKeys = BunnyRepository.GetReadNotificationKeys(userId);
        var result = new List<AppNotification>();
        var acceptedPartners = new List<User>();

        // 1. Входящие заявки, которые ждут решения.
        foreach (var request in BunnyRepository.GetIncomingRequests(userId))
        {
            if (request.Status != RequestStatus.Pending || request.Sender is null)
                continue;

            var partner = request.Sender;
            var match = MatchEngine.Evaluate(me, partner);
            var detail = match is null
                ? "Хочет готовиться вместе"
                : $"Совпадение {match.Score:0.#}% · {string.Join(" · ", match.SharedSubjects)}";

            var key = $"request:{request.Id}";
            result.Add(new AppNotification
            {
                Key = key,
                Kind = NotificationKind.IncomingRequest,
                Title = $"{partner.DisplayName} хочет стать напарником",
                Detail = detail,
                CreatedAt = request.CreatedAt,
                IsRead = readKeys.Contains(key),
                RequestId = request.Id,
                PartnerId = partner.Id
            });
        }

        // 2. Принятые пары: последнее сообщение напарника либо факт создания пары.
        foreach (var request in BunnyRepository.GetAcceptedRequests(userId))
        {
            var partner = request.SenderId == userId ? request.Receiver : request.Sender;
            if (partner is null)
                continue;

            if (acceptedPartners.All(p => p.Id != partner.Id))
                acceptedPartners.Add(partner);

            var last = request.Messages.LastOrDefault();
            if (last is null)
            {
                var key = $"partner:{request.Id}";
                result.Add(new AppNotification
                {
                    Key = key,
                    Kind = NotificationKind.Partner,
                    Title = $"{partner.DisplayName} — ваш напарник",
                    Detail = "Вы в паре — договоритесь о первом совместном занятии",
                    CreatedAt = request.CreatedAt,
                    IsRead = readKeys.Contains(key),
                    RequestId = request.Id,
                    PartnerId = partner.Id
                });
            }
            else if (last.AuthorId != userId)
            {
                var key = $"message:{last.Id}";
                result.Add(new AppNotification
                {
                    Key = key,
                    Kind = NotificationKind.Message,
                    Title = $"{partner.DisplayName}: {Shorten(last.Content, PreviewLength)}",
                    Detail = "Новое сообщение в чате",
                    CreatedAt = last.SentAt,
                    IsRead = readKeys.Contains(key),
                    RequestId = request.Id,
                    PartnerId = partner.Id
                });
            }
        }

        // 3. Напоминание о ближайшем занятии, если до него не больше суток.
        AddNearestReminder(result, readKeys, me, acceptedPartners);

        return result
            .OrderByDescending(n => n.CreatedAt)
            .ThenBy(n => n.Key, StringComparer.Ordinal)
            .ToList();
    }

    public static int UnreadCount(int userId) =>
        GetForUser(userId).Count(n => !n.IsRead);

    public static void MarkRead(int userId, string key) =>
        BunnyRepository.MarkNotificationRead(userId, key);

    /// <summary>Помечает все непрочитанные уведомления пользователя прочитанными. Возвращает их число.</summary>
    public static int MarkAllRead(int userId)
    {
        var keys = GetForUser(userId)
            .Where(n => !n.IsRead)
            .Select(n => n.Key)
            .ToList();

        if (keys.Count > 0)
            BunnyRepository.MarkNotificationsRead(userId, keys);

        return keys.Count;
    }

    /// <summary>
    /// Помечает прочитанными уведомления по конкретному диалогу (сообщения и факт пары).
    /// Вызывается, когда пользователь открывает чат или пишет в него.
    /// </summary>
    public static bool MarkConversationRead(int userId, int requestId)
    {
        var keys = GetForUser(userId)
            .Where(n => n.RequestId == requestId
                        && n.Kind is NotificationKind.Message or NotificationKind.Partner
                        && !n.IsRead)
            .Select(n => n.Key)
            .ToList();

        if (keys.Count == 0)
            return false;

        BunnyRepository.MarkNotificationsRead(userId, keys);
        return true;
    }

    // =====================================================================
    //  Напоминание о занятии
    // =====================================================================

    private static void AddNearestReminder(
        List<AppNotification> result,
        HashSet<string> readKeys,
        User me,
        IReadOnlyList<User> acceptedPartners)
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var todayIndex = ((int)now.DayOfWeek + 6) % 7; // Пн = 0 … Вс = 6
        var minutesNow = now.Hour * 60 + now.Minute;

        Availability? nearestSlot = null;
        var nearestStart = DateTime.MaxValue;

        foreach (var slot in me.Availabilities)
        {
            // Слот с конкретной датой напоминает только про этот день (и не в прошлом).
            if (slot.Date is { } dated)
            {
                if (dated < today)
                    continue;

                var startsAtDated = dated.ToDateTime(TimeOnly.MinValue).AddMinutes(slot.StartMinutes);
                if (startsAtDated < nearestStart)
                {
                    nearestStart = startsAtDated;
                    nearestSlot = slot;
                }
                continue;
            }

            if (slot.DayOfWeek < 0 || slot.DayOfWeek > 6)
                continue;

            // Идущее прямо сейчас занятие тоже считаем ближайшим.
            var isOngoing = slot.DayOfWeek == todayIndex
                            && slot.StartMinutes <= minutesNow
                            && minutesNow < slot.EndMinutes;
            DateTime startsAt;
            if (isOngoing)
            {
                startsAt = now.Date.AddMinutes(slot.StartMinutes);
            }
            else
            {
                var offset = ((slot.DayOfWeek - todayIndex) % 7 + 7) % 7;
                if (offset == 0 && slot.EndMinutes <= minutesNow)
                    offset = 7;
                startsAt = now.Date.AddDays(offset).AddMinutes(slot.StartMinutes);
                if (offset == 0 && slot.StartMinutes <= minutesNow)
                    continue; // слот уже начался, но ещё не по расписанию «сейчас»
            }

            if (startsAt < nearestStart)
            {
                nearestStart = startsAt;
                nearestSlot = slot;
            }
        }

        if (nearestSlot is null)
            return;

        var lead = nearestStart - now;
        var isNow = lead <= TimeSpan.Zero;
        if (!isNow && lead > TimeSpan.FromHours(ReminderWindowHours))
            return;

        var partner = acceptedPartners
            .Select(p => (Partner: p, Overlap: OverlapForSlot(nearestSlot, p)))
            .Where(x => x.Overlap > 0)
            .OrderByDescending(x => x.Overlap)
            .ThenBy(x => x.Partner.DisplayName)
            .Select(x => x.Partner)
            .FirstOrDefault();

        var subject = SlotSubject(me, partner);
        var dayPrefix = nearestStart.Date == now.Date
            ? "Сегодня"
            : nearestStart.Date == now.Date.AddDays(1)
                ? "Завтра"
                : nearestSlot.Date is not null
                    ? nearestStart.ToString("dd.MM.yyyy")
                    : FullDays[nearestSlot.DayOfWeek];
        var timeRange = $"{FormatTime(nearestSlot.StartMinutes)}–{FormatTime(nearestSlot.EndMinutes)}";
        var withWhom = partner is null
            ? "слот свободен — пригласите напарника"
            : $"с {partner.DisplayName}";

        var title = isNow
            ? $"Занятие «{subject}» уже идёт"
            : $"Занятие «{subject}» через {FormatLead(lead)}";

        var key = $"slot:{nearestSlot.Id}:{nearestStart:yyyyMMddHHmm}";
        result.Add(new AppNotification
        {
            Key = key,
            Kind = NotificationKind.Reminder,
            Title = title,
            Detail = $"{dayPrefix}, {timeRange} · {withWhom}",
            CreatedAt = isNow ? now.AddMinutes(nearestSlot.StartMinutes - minutesNow).ToUniversalTime() : DateTime.UtcNow,
            IsRead = readKeys.Contains(key),
            RequestId = 0,
            PartnerId = partner?.Id ?? 0
        });
    }

    private static int OverlapForSlot(Availability slot, User partner)
    {
        var total = 0;
        foreach (var other in partner.Availabilities)
        {
            if (!MatchEngine.SlotsShareDay(slot, other))
                continue;

            var start = Math.Max(slot.StartMinutes, other.StartMinutes);
            var end = Math.Min(slot.EndMinutes, other.EndMinutes);
            if (end > start)
                total += end - start;
        }
        return total;
    }

    private static string SlotSubject(User me, User? partner)
    {
        if (partner is not null)
        {
            var partnerIds = partner.Subjects.Select(s => s.SubjectId).ToHashSet();
            var shared = me.Subjects
                .Where(s => partnerIds.Contains(s.SubjectId))
                .OrderByDescending(s => s.Level)
                .Select(s => s.Subject?.Title)
                .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            if (!string.IsNullOrWhiteSpace(shared))
                return shared;
        }

        return me.Subjects
                   .OrderByDescending(s => s.Level)
                   .Select(s => s.Subject?.Title)
                   .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
               ?? "учебное занятие";
    }

    private static string FormatLead(TimeSpan lead)
    {
        var totalMinutes = (int)Math.Ceiling(lead.TotalMinutes);
        if (totalMinutes < 60)
            return $"{Math.Max(1, totalMinutes)} мин";

        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        return minutes == 0 ? $"{hours} ч" : $"{hours} ч {minutes} мин";
    }

    private static string FormatTime(int minutes) =>
        $"{Math.Clamp(minutes, 0, 24 * 60) / 60:00}:{Math.Clamp(minutes, 0, 24 * 60) % 60:00}";

    private static string Shorten(string text, int maxLength)
    {
        var normalized = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= maxLength ? normalized : normalized[..(maxLength - 1)].TrimEnd() + "…";
    }
}
