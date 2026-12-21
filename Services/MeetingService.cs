using BunnyApp.Data;
using BunnyApp.Models;

namespace BunnyApp.Services;

/// <summary>
/// История совместных занятий и отзывов. Каждая запись — одно проведённое занятие:
/// дата, длительность, оценка напарника (1–5) и заметка. Оценки других студентов
/// формируют репутацию напарника, которая показывается в карточках подбора.
/// </summary>
public static class MeetingService
{
    public const int DefaultMinutes = 60;

    public static List<Meeting> GetForUser(int userId) => BunnyRepository.GetMeetings(userId);

    /// <summary>Создаёт запись о проведённом занятии по принятой паре. Возвращает null, если пара недоступна.</summary>
    public static Meeting? AddMeeting(int requestId, int userId, int minutes = DefaultMinutes)
    {
        var request = BunnyRepository.GetRequestById(requestId);
        if (request is null || request.Status != RequestStatus.Accepted)
            return null;
        if (request.SenderId != userId && request.ReceiverId != userId)
            return null;

        var partnerId = request.SenderId == userId ? request.ReceiverId : request.SenderId;

        var meeting = new Meeting
        {
            MatchRequestId = requestId,
            AuthorId = userId,
            PartnerId = partnerId,
            HeldOn = DateOnly.FromDateTime(DateTime.Today),
            Minutes = Math.Clamp(minutes, 15, 12 * 60),
            Rating = 0,
            Note = string.Empty,
            CreatedAt = DateTime.UtcNow
        };

        BunnyRepository.InsertMeeting(meeting);
        meeting.Partner = BunnyRepository.GetUserById(partnerId);
        return meeting;
    }

    public static double AverageRating(int partnerId, out int count)
    {
        var (average, reviews) = BunnyRepository.GetPartnerRating(partnerId);
        count = reviews;
        return average;
    }

    /// <summary>Строка со звёздами: ★★★★☆ (пустые — ☆).</summary>
    public static string Stars(int rating)
    {
        var clamped = Math.Clamp(rating, 0, 5);
        return new string('★', clamped) + new string('☆', 5 - clamped);
    }

    public static string ReputationText(int partnerId, out bool hasRating, out double average, out int count)
    {
        var (value, reviews) = BunnyRepository.GetPartnerRating(partnerId);
        average = value;
        count = reviews;
        hasRating = reviews > 0;

        return hasRating
            ? $"★ {value:0.0} · {reviews} {ReviewsWord(reviews)}"
            : "Пока без отзывов";
    }

    private static string ReviewsWord(int count)
    {
        var mod100 = count % 100;
        var mod10 = count % 10;
        if (mod100 is >= 11 and <= 14)
            return "отзывов";
        return mod10 switch
        {
            1 => "отзыв",
            2 or 3 or 4 => "отзыва",
            _ => "отзывов"
        };
    }
}
