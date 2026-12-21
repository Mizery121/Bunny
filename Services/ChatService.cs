using BunnyApp.Data;
using BunnyApp.Models;

namespace BunnyApp.Services;

public sealed record ChatConversation(
    MatchRequest Request,
    User Partner,
    Message? LastMessage,
    MatchResult? Match);

public static class ChatService
{
    public static List<ChatConversation> GetConversations(int userId)
    {
        var me = BunnyRepository.GetUserById(userId);
        if (me is null)
            return new List<ChatConversation>();

        var requests = BunnyRepository.GetAcceptedRequests(userId);

        var conversations = new List<ChatConversation>();
        foreach (var request in requests)
        {
            var partner = request.SenderId == userId ? request.Receiver : request.Sender;
            if (partner is null)
                continue;

            conversations.Add(new ChatConversation(
                request,
                partner,
                request.Messages.OrderByDescending(m => m.SentAt).FirstOrDefault(),
                MatchEngine.Evaluate(me, partner)));
        }

        return conversations
            .OrderByDescending(c => c.LastMessage?.SentAt ?? c.Request.CreatedAt)
            .ToList();
    }

    public static List<Message> GetMessages(int requestId) => BunnyRepository.GetMessages(requestId);

    public static Message? Send(int requestId, int authorId, string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;

        var request = BunnyRepository.GetRequestById(requestId);
        if (request is null || request.Status != RequestStatus.Accepted)
            return null;
        if (request.SenderId != authorId && request.ReceiverId != authorId)
            return null;

        var message = new Message
        {
            MatchRequestId = requestId,
            AuthorId = authorId,
            Content = text.Length > 2000 ? text[..2000] : text,
            SentAt = DateTime.UtcNow,
            Uid = Guid.NewGuid().ToString("N"),
            Delivered = false
        };

        BunnyRepository.InsertMessage(message);
        return message;
    }

    /// <summary>Email второго участника принятой пары (или null, если запрос не найден).</summary>
    public static string? GetPartnerEmail(int requestId, int authorId)
    {
        var request = BunnyRepository.GetRequestById(requestId);
        if (request is null || request.Status != RequestStatus.Accepted)
            return null;
        if (request.SenderId != authorId && request.ReceiverId != authorId)
            return null;
        if (request.Sender?.Email is null || request.Receiver?.Email is null)
            return null;

        return request.SenderId == authorId ? request.Receiver.Email : request.Sender.Email;
    }

    /// <summary>
    /// Сохраняет сообщение, пришедшее по TCP от напарника. Возвращает null, если кадр
    /// не относится к принятой паре этого пользователя или сообщение уже сохранено (дубль по Uid).
    /// </summary>
    public static Message? SaveRemote(ChatFrame frame, int myUserId)
    {
        if (string.IsNullOrWhiteSpace(frame.Uid))
            return null;

        var request = BunnyRepository.GetRequestById(frame.RequestId);
        if (request is null || request.Status != RequestStatus.Accepted)
            return null;
        if (request.SenderId != myUserId && request.ReceiverId != myUserId)
            return null;

        var authorId = request.SenderId == myUserId ? request.ReceiverId : request.SenderId;

        // Оба экземпляра на одном компьютере видят одну базу, поэтому сообщение
        // могло быть сохранено отправителем раньше. Возвращаем его для показа в UI.
        var existing = BunnyRepository.GetMessageByUid(frame.Uid);
        if (existing is not null)
        {
            existing.Author ??= request.SenderId == existing.AuthorId ? request.Sender : request.Receiver;
            return existing;
        }

        var content = (frame.Content ?? string.Empty).Trim();
        if (content.Length == 0)
            return null;

        var message = new Message
        {
            MatchRequestId = request.Id,
            AuthorId = authorId,
            Content = content.Length > 2000 ? content[..2000] : content,
            SentAt = frame.SentAt == default ? DateTime.UtcNow : frame.SentAt.ToUniversalTime(),
            Uid = frame.Uid,
            Delivered = true
        };

        BunnyRepository.InsertMessage(message);
        message.Author = request.SenderId == authorId ? request.Sender : request.Receiver;
        return message;
    }

    /// <summary>Помечает исходящее сообщение доставленным получателю по TCP.</summary>
    public static void MarkDelivered(string uid) => BunnyRepository.MarkMessageDelivered(uid);

    /// <summary>
    /// Демонстрационный ответчик: приложение локальное, второго пользователя
    /// онлайн нет, поэтому напарник «отвечает» заготовками. Это явно описано
    /// в документации и не выдаётся за реальный обмен сообщениями.
    /// </summary>
    public static string SimulatedReply(User partner, string userText)
    {
        var subject = partner.Subjects.FirstOrDefault()?.Subject?.Title ?? "предмет";
        var lower = userText.ToLowerInvariant();

        if (lower.Contains("привет") || lower.Contains("здравств"))
            return $"Привет! Да, я тоже готовлюсь по «{subject}». Давай созвонимся вечером?";

        if (lower.Contains("когда") || lower.Contains("время") || lower.Contains("удобно"))
            return "Мне удобно в 18:30 в библиотеке. Если хочешь — можем созвониться в Discord.";

        var variants = new[]
        {
            $"Отлично, я как раз разбираю задачи по «{subject}». Скинь, что не получается.",
            "Согласен. Тогда договорились — возьму конспект и сборник задач.",
            "Я посмотрел расписание: всё подходит. Встретимся в читальном зале на втором этаже.",
            "Супер! Давай перед встречей списком тем, чтобы не тратить время."
        };

        var index = Math.Abs(userText.Aggregate(17, (acc, ch) => acc * 31 + ch)) % variants.Length;
        return variants[index];
    }
}
