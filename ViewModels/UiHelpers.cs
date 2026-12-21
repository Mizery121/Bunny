using System.Windows.Media;

namespace BunnyApp.ViewModels;

public static class UiHelpers
{
    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => (parts[0][..1] + parts[1][..1]).ToUpperInvariant()
        };
    }

    public static Brush BrushFromHex(string hex)
    {
        try
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
            brush.Freeze();
            return brush;
        }
        catch
        {
            return Brushes.SlateBlue;
        }
    }

    public static Brush ScoreBrush(double score) => score switch
    {
        >= 75 => BrushFromHex("#12A66A"),
        >= 55 => BrushFromHex("#4F63E8"),
        _ => BrushFromHex("#D98A12")
    };

    public static Brush ScoreSoftBrush(double score) => score switch
    {
        >= 75 => BrushFromHex("#E4F8EF"),
        >= 55 => BrushFromHex("#EEF0FF"),
        _ => BrushFromHex("#FDF3E2")
    };

    public static string TimeAgo(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return "только что";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} мин назад";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} ч назад";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} дн назад";
        return utc.ToLocalTime().ToString("dd.MM.yyyy");
    }
}
