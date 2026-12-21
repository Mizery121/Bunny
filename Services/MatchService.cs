using BunnyApp.Data;
using BunnyApp.Models;

namespace BunnyApp.Services;

public sealed record MatchCandidate(
    User User,
    MatchResult Result,
    MatchRequest? Request,
    bool IsOutgoingRequest);

public static class MatchService
{
    public static List<MatchCandidate> GetCandidates(int userId)
    {
        var me = BunnyRepository.GetUserById(userId);
        if (me is null)
            return new List<MatchCandidate>();

        var others = BunnyRepository.GetAllUsers(excludeId: userId);
        var requests = BunnyRepository.GetRequestsForUser(userId);

        var result = new List<MatchCandidate>();
        foreach (var other in others)
        {
            var score = MatchEngine.Evaluate(me, other);
            if (score is null)
                continue;

            var request = requests
                .Where(r => r.SenderId == other.Id || r.ReceiverId == other.Id)
                .OrderByDescending(r => r.Status == RequestStatus.Accepted)
                .ThenByDescending(r => r.Status == RequestStatus.Pending)
                .ThenByDescending(r => r.CreatedAt)
                .FirstOrDefault();

            result.Add(new MatchCandidate(other, score, request, request?.SenderId == userId));
        }

        return result
            .OrderByDescending(c => c.Result.Score)
            .ThenByDescending(c => c.Result.OverlapMinutes)
            .ToList();
    }
}
