using BunnyApp.Models;

namespace BunnyApp.Services;

public sealed record MatchResult(
    double Score,
    double Similarity,
    double TimeScore,
    double LevelScore,
    int OverlapMinutes,
    IReadOnlyList<string> SharedSubjects);

/// <summary>
/// Алгоритм подбора BunnyScore.
/// 1) жёсткие ограничения: общий предмет и пересечение расписания >= 45 минут в неделю;
/// 2) косинусное сходство вектора «предметы + цели»;
/// 3) направленные оценки P(A→B) и P(B→A);
/// 4) гармоническое среднее двух оценок — итоговый процент совпадения.
/// </summary>
public static class MatchEngine
{
    public const int MinOverlapMinutes = 45;
    public const double MinScorePercent = 40.0;

    public static MatchResult? Evaluate(User me, User other)
    {
        if (me.Id == other.Id)
            return null;

        var sharedIds = me.Subjects.Select(s => s.SubjectId)
            .Intersect(other.Subjects.Select(s => s.SubjectId))
            .ToList();

        if (sharedIds.Count == 0)
            return null;

        var overlap = OverlapMinutes(me, other);
        if (overlap < MinOverlapMinutes)
            return null;

        var similarity = CosineSimilarity(BuildVector(me), BuildVector(other));
        if (similarity <= 0)
            return null;

        var pForward = DirectedScore(me, other, similarity, overlap);
        var pBackward = DirectedScore(other, me, similarity, overlap);
        if (pForward + pBackward <= 0)
            return null;

        var harmonic = 2 * pForward * pBackward / (pForward + pBackward);
        var score = Math.Round(harmonic * 100, 1);
        if (score < MinScorePercent)
            return null;

        var titles = me.Subjects
            .Where(s => sharedIds.Contains(s.SubjectId))
            .Select(s => s.Subject?.Title ?? $"Предмет #{s.SubjectId}")
            .Distinct()
            .ToList();

        return new MatchResult(
            score,
            Math.Round(similarity, 3),
            Math.Round(TimeScore(me, overlap), 3),
            Math.Round(LevelScore(me, other), 3),
            overlap,
            titles);
    }

    public static int OverlapMinutes(User a, User b)
    {
        var total = 0;
        foreach (var slotA in a.Availabilities)
        {
            foreach (var slotB in b.Availabilities)
            {
                if (!SlotsShareDay(slotA, slotB))
                    continue;

                var start = Math.Max(slotA.StartMinutes, slotB.StartMinutes);
                var end = Math.Min(slotA.EndMinutes, slotB.EndMinutes);
                if (end > start)
                    total += end - start;
            }
        }
        return total;
    }

    /// <summary>
    /// Совпадают ли слоты по календарному дню: два слота с датами — только в один и тот же день;
    /// слот с датой и еженедельный слот — если у них совпадает день недели (дата хранит свой день недели).
    /// </summary>
    public static bool SlotsShareDay(Availability a, Availability b)
    {
        if (a.Date is not null && b.Date is not null)
            return a.Date == b.Date;

        return a.Weekday == b.Weekday;
    }

    public static int TotalMinutes(User user) =>
        user.Availabilities.Sum(a => Math.Max(0, a.EndMinutes - a.StartMinutes));

    private static double DirectedScore(User source, User target, double similarity, int overlap)
    {
        var time = TimeScore(source, overlap);
        var level = LevelScore(source, target);
        return (0.50 * similarity) + (0.30 * time) + (0.20 * level);
    }

    private static double TimeScore(User source, int overlap)
    {
        var total = TotalMinutes(source);
        return total <= 0 ? 0 : Math.Min(1.0, (double)overlap / total);
    }

    private static double LevelScore(User source, User target)
    {
        var shared = source.Subjects
            .Where(s => target.Subjects.Any(t => t.SubjectId == s.SubjectId))
            .ToList();

        if (shared.Count == 0)
            return 0;

        double sum = 0;
        foreach (var subject in shared)
        {
            var otherLevel = target.Subjects.First(t => t.SubjectId == subject.SubjectId).Level;
            var diff = Math.Abs(subject.Level - otherLevel);

            sum += source.PreferredMode == LearningMode.PeerToPeer
                ? diff switch { 0 => 1.0, 1 => 0.6, _ => 0.2 }
                : diff switch { 1 => 1.0, 2 => 0.7, _ => 0.5 };
        }

        return sum / shared.Count;
    }

    private static Dictionary<string, double> BuildVector(User user)
    {
        var vector = new Dictionary<string, double>();
        foreach (var subject in user.Subjects)
            vector[$"s{subject.SubjectId}"] = subject.Level;
        foreach (var goal in user.Goals)
            vector[$"g{(int)goal.Goal}"] = 1.0;

        // Свои цели сравниваются по нормализованному названию: одинаковые цели сближают пользователей.
        foreach (var custom in user.CustomGoals)
        {
            var key = NormalizeCustomGoal(custom.Title);
            if (key.Length > 0)
                vector[$"c:{key}"] = 1.0;
        }

        return vector;
    }

    public static string NormalizeCustomGoal(string? title) =>
        string.Join(' ', (title ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Trim()
            .ToLowerInvariant();

    private static double CosineSimilarity(Dictionary<string, double> a, Dictionary<string, double> b)
    {
        double dot = 0, normA = 0, normB = 0;

        foreach (var (key, value) in a)
        {
            normA += value * value;
            if (b.TryGetValue(key, out var otherValue))
                dot += value * otherValue;
        }

        foreach (var value in b.Values)
            normB += value * value;

        if (normA == 0 || normB == 0)
            return 0;

        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }
}
