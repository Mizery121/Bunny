using BunnyApp.Data;
using BunnyApp.Models;

namespace BunnyApp.Services;

public static class RequestService
{
    public static (bool Ok, string Error) Send(int senderId, int receiverId)
    {
        if (senderId == receiverId)
            return (false, "Нельзя отправить заявку самому себе.");

        if (BunnyRepository.HasActiveRequest(senderId, receiverId))
            return (false, "Заявка уже отправлена или вы уже общаетесь.");

        BunnyRepository.InsertRequest(new MatchRequest
        {
            SenderId = senderId,
            ReceiverId = receiverId,
            Status = RequestStatus.Pending,
            CreatedAt = DateTime.UtcNow
        });
        return (true, string.Empty);
    }

    public static bool Accept(int requestId, int userId)
    {
        var request = BunnyRepository.GetRequestById(requestId);
        if (request is null || request.ReceiverId != userId || request.Status != RequestStatus.Pending)
            return false;

        BunnyRepository.UpdateRequestStatus(request.Id, RequestStatus.Accepted);

        // Первое сообщение от отправителя заявки — чтобы диалог не начинался с пустого экрана.
        BunnyRepository.InsertMessage(new Message
        {
            MatchRequestId = request.Id,
            AuthorId = request.SenderId,
            Content = "Привет! Спасибо за отклик. Когда удобно встретиться и с чего начнём?",
            SentAt = DateTime.UtcNow,
            Delivered = true
        });

        return true;
    }

    public static bool Decline(int requestId, int userId)
    {
        var request = BunnyRepository.GetRequestById(requestId);
        if (request is null || request.ReceiverId != userId || request.Status != RequestStatus.Pending)
            return false;

        BunnyRepository.UpdateRequestStatus(request.Id, RequestStatus.Declined);
        return true;
    }

    public static List<MatchRequest> Incoming(int userId) => BunnyRepository.GetIncomingRequests(userId);

    public static List<MatchRequest> Outgoing(int userId) => BunnyRepository.GetOutgoingRequests(userId);

    public static List<MatchRequest> Accepted(int userId) => BunnyRepository.GetAcceptedRequests(userId);
}
