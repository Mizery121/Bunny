using System.Collections.ObjectModel;
using System.Windows.Media;
using BunnyApp.Data;
using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public sealed class StatCardVm
{
    public string Title { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string Badge { get; init; } = string.Empty;
    public Brush BadgeBrush { get; init; } = Brushes.Gray;
    public Brush BadgeSoftBrush { get; init; } = Brushes.LightGray;
    public string Glyph { get; init; } = string.Empty;
    public Brush IconBrush { get; init; } = Brushes.Gray;
    public Brush IconSoftBrush { get; init; } = Brushes.LightGray;
}

public sealed class UpcomingVm
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public Brush StripeBrush { get; init; } = Brushes.Transparent;
    public RelayCommand OpenCommand { get; init; } = null!;
}

public sealed class SubjectProgressVm
{
    public string Title { get; init; } = string.Empty;
    public string PercentText { get; init; } = string.Empty;
    public double Percent { get; init; }
    public Brush Brush { get; init; } = Brushes.Gray;
    public string Tooltip { get; init; } = string.Empty;
}

public sealed class DayActivityVm
{
    public string DayLabel { get; init; } = string.Empty;
    public double BarHeight { get; init; }
    public Brush BarBrush { get; init; } = Brushes.LightGray;
    public Brush LabelBrush { get; init; } = Brushes.Gray;
    public string Tooltip { get; init; } = string.Empty;
}

/// <summary>Одна кликабельная звезда оценки встречи (1–5).</summary>
public sealed class RatingStarVm : ObservableObject
{
    private static readonly Brush FilledBrush = UiHelpers.BrushFromHex("#F2A33C");
    private static readonly Brush EmptyBrush = UiHelpers.BrushFromHex("#C9CEDC");

    private bool _isFilled;

    public RatingStarVm(int value, Action<int> select)
    {
        Value = value;
        Tooltip = $"Оценка {value} из 5";
        Command = new RelayCommand(_ => select(Value));
    }

    public int Value { get; }
    public string Tooltip { get; }
    public RelayCommand Command { get; }

    public bool IsFilled
    {
        get => _isFilled;
        set
        {
            if (!Set(ref _isFilled, value))
                return;

            OnPropertyChanged(nameof(Glyph));
            OnPropertyChanged(nameof(Brush));
        }
    }

    public string Glyph => _isFilled ? "★" : "☆";
    public Brush Brush => _isFilled ? FilledBrush : EmptyBrush;
}

/// <summary>Строка истории встреч: дата, напарник, оценка и заметка.</summary>
public sealed class MeetingVm : ObservableObject
{
    private readonly DashboardViewModel _owner;
    private readonly Meeting _meeting;
    private int _rating;
    private string _note;
    private bool _loading = true;

    public MeetingVm(DashboardViewModel owner, Meeting meeting, string subjectText)
    {
        _owner = owner;
        _meeting = meeting;
        _rating = meeting.Rating;
        _note = meeting.Note;

        Id = meeting.Id;
        PartnerName = meeting.Partner?.DisplayName ?? "Напарник";
        PartnerId = meeting.PartnerId;
        Initials = UiHelpers.Initials(PartnerName);
        AvatarBrush = UiHelpers.BrushFromHex(meeting.Partner?.AvatarColor ?? "#5B6CFF");
        Photo = AvatarService.CreateBrush(meeting.Partner?.AvatarPath);
        DateText = meeting.HeldOn.ToString("dd.MM.yyyy");
        MinutesText = Labels.Duration(meeting.Minutes);
        SubjectText = subjectText;

        DeleteCommand = new RelayCommand(_ => owner.DeleteMeeting(this));

        for (var value = 1; value <= 5; value++)
            Stars.Add(new RatingStarVm(value, SetRating) { IsFilled = value <= _rating });

        _loading = false;
    }

    public ObservableCollection<RatingStarVm> Stars { get; } = new();

    public int Id { get; }
    public int PartnerId { get; }
    public string PartnerName { get; }
    public string Initials { get; }
    public Brush AvatarBrush { get; }
    public ImageBrush? Photo { get; }
    public string DateText { get; }
    public string MinutesText { get; }
    public string SubjectText { get; }
    public RelayCommand DeleteCommand { get; }

    public int Rating
    {
        get => _rating;
        set
        {
            var clamped = Math.Clamp(value, 0, 5);
            if (_rating == clamped)
                return;

            _rating = clamped;
            _meeting.Rating = clamped;

            foreach (var star in Stars)
                star.IsFilled = star.Value <= clamped;

            OnPropertyChanged(nameof(Rating));
            OnPropertyChanged(nameof(StarsText));
            OnPropertyChanged(nameof(RatingText));
            OnPropertyChanged(nameof(HasRating));

            if (!_loading)
                _owner.SaveMeeting(this);
        }
    }

    private void SetRating(int value) => Rating = value == _rating ? 0 : value;

    public string StarsText => MeetingService.Stars(_rating);
    public bool HasRating => _rating > 0;

    public string RatingText => _rating switch
    {
        0 => "Без оценки",
        1 => "1 из 5 · плохо",
        2 => "2 из 5 · так себе",
        3 => "3 из 5 · нормально",
        4 => "4 из 5 · хорошо",
        _ => "5 из 5 · отлично"
    };

    public string Note
    {
        get => _note;
        set
        {
            if (!Set(ref _note, value))
                return;

            _meeting.Note = value;
            if (!_loading)
                _owner.SaveMeeting(this);
        }
    }
}

/// <summary>
/// Дашборд: сводка учебной активности по данным БД —
/// слоты расписания, принятые пары, часы, рейтинг по совместимости,
/// ближайшие занятия, уровни по предметам и активность по дням недели.
/// </summary>
public class DashboardViewModel : ObservableObject
{
    private const double MaxBarHeight = 82;

    private static readonly string[] ShortDays = { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };

    private static readonly string[] FullDays =
    {
        "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье"
    };

    private static readonly string[] StripePalette = { "#3B82F6", "#F97316", "#22C55E", "#8B5CF6" };
    private static readonly string[] ProgressPalette = { "#3B82F6", "#F97316", "#22C55E", "#8B5CF6" };

    private readonly ShellViewModel _shell;

    public DashboardViewModel(ShellViewModel shell)
    {
        _shell = shell;
        OpenScheduleCommand = new RelayCommand(_ => _shell.Navigate("schedule"));
        OpenMatchesCommand = new RelayCommand(_ => _shell.Navigate("matches"));
        OpenProfileCommand = new RelayCommand(_ => _shell.Navigate("profile"));
    }

    public RelayCommand OpenScheduleCommand { get; }
    public RelayCommand OpenMatchesCommand { get; }
    public RelayCommand OpenProfileCommand { get; }

    public ObservableCollection<StatCardVm> Stats { get; } = new();
    public ObservableCollection<UpcomingVm> Upcoming { get; } = new();
    public ObservableCollection<SubjectProgressVm> Subjects { get; } = new();
    public ObservableCollection<DayActivityVm> Days { get; } = new();
    public ObservableCollection<MeetingVm> Meetings { get; } = new();

    public bool HasUpcoming => Upcoming.Count > 0;
    public bool IsUpcomingEmpty => !HasUpcoming;
    public bool HasSubjects => Subjects.Count > 0;
    public bool IsSubjectsEmpty => !HasSubjects;
    public bool HasSubjectsNote => SubjectsNote.Length > 0;
    public bool HasMeetings => Meetings.Count > 0;
    public bool IsMeetingsEmpty => !HasMeetings;

    private string _subjectsNote = string.Empty;
    public string SubjectsNote
    {
        get => _subjectsNote;
        private set
        {
            if (Set(ref _subjectsNote, value))
                OnPropertyChanged(nameof(HasSubjectsNote));
        }
    }

    public void Reload()
    {
        Stats.Clear();
        Upcoming.Clear();
        Subjects.Clear();
        Days.Clear();
        Meetings.Clear();

        var me = _shell.User;
        var accepted = RequestService.Accepted(me.Id);
        var partners = GetAcceptedPartners(me.Id, accepted);

        BuildStats(me, accepted, partners);
        BuildUpcoming(me, partners);
        BuildSubjects(me);
        BuildDays(me);
        BuildMeetings(me);

        OnPropertyChanged(nameof(HasUpcoming));
        OnPropertyChanged(nameof(IsUpcomingEmpty));
        OnPropertyChanged(nameof(HasSubjects));
        OnPropertyChanged(nameof(IsSubjectsEmpty));
        OnPropertyChanged(nameof(HasMeetings));
        OnPropertyChanged(nameof(IsMeetingsEmpty));
    }

    // =====================================================================
    //  Верхние карточки-показатели
    // =====================================================================

    private void BuildStats(User me, IReadOnlyList<MatchRequest> accepted, IReadOnlyList<User> partners)
    {
        var slotCount = me.Availabilities.Count;
        var sharedSlots = me.Availabilities.Count(slot => partners.Any(p => OverlapForSlot(slot, p) > 0));
        var totalMinutes = me.Availabilities.Sum(a => Math.Max(0, a.EndMinutes - a.StartMinutes));
        var rank = ComputeRatingRank(me.Id);

        var green = (UiHelpers.BrushFromHex("#12A66A"), UiHelpers.BrushFromHex("#E4F8EF"));
        var blue = (UiHelpers.BrushFromHex("#4F63E8"), UiHelpers.BrushFromHex("#EEF0FF"));
        var amber = (UiHelpers.BrushFromHex("#D98A12"), UiHelpers.BrushFromHex("#FDF3E2"));
        var violet = (UiHelpers.BrushFromHex("#8B5CF6"), UiHelpers.BrushFromHex("#F3EEFF"));

        // 1. Занятий на неделе — количество свободных слотов в расписании.
        var (slotBadge, slotColors) = sharedSlots > 0
            ? ($"{sharedSlots} общих", green)
            : slotCount > 0 ? ("нет общих", amber) : ("добавьте слоты", amber);
        Stats.Add(new StatCardVm
        {
            Title = "Занятий на неделе",
            Value = slotCount.ToString(),
            Badge = slotBadge,
            BadgeBrush = slotColors.Item1,
            BadgeSoftBrush = slotColors.Item2,
            Glyph = "\uE787",
            IconBrush = blue.Item1,
            IconSoftBrush = blue.Item2
        });

        // 2. Активные напарники — принятые заявки.
        Stats.Add(new StatCardVm
        {
            Title = "Активные напарники",
            Value = partners.Count.ToString(),
            Badge = partners.Count > 0 ? "в паре" : "пока нет",
            BadgeBrush = partners.Count > 0 ? blue.Item1 : amber.Item1,
            BadgeSoftBrush = partners.Count > 0 ? blue.Item2 : amber.Item2,
            Glyph = "\uE716",
            IconBrush = green.Item1,
            IconSoftBrush = green.Item2
        });

        // 3. Часов учёбы — суммарная длительность слотов в неделю.
        var hours = Math.Round(totalMinutes / 60.0, 1);
        var hoursText = FormatNumber(hours);
        var hoursPair = totalMinutes > 0 ? green : amber;
        Stats.Add(new StatCardVm
        {
            Title = "Часов учёбы",
            Value = hoursText,
            Badge = totalMinutes > 0 ? "в неделю" : "пусто",
            BadgeBrush = hoursPair.Item1,
            BadgeSoftBrush = hoursPair.Item2,
            Glyph = "\uE823",
            IconBrush = amber.Item1,
            IconSoftBrush = amber.Item2
        });

        // 4. Место в рейтинге — по средней совместимости с тремя лучшими кандидатами.
        var studentCount = BunnyRepository.GetAllUsers().Count;
        Stats.Add(new StatCardVm
        {
            Title = "Место в рейтинге",
            Value = $"#{rank}",
            Badge = $"из {studentCount}",
            BadgeBrush = amber.Item1,
            BadgeSoftBrush = amber.Item2,
            Glyph = "\uE734",
            IconBrush = violet.Item1,
            IconSoftBrush = violet.Item2
        });
    }

    /// <summary>
    /// Рейтинг студента: средний BunnyScore с тремя самыми совместимыми
    /// однокурсниками. Студенты без подходящих кандидатов получают 0.
    /// </summary>
    private static int ComputeRatingRank(int myId)
    {
        var users = BunnyRepository.GetAllUsers();
        var rated = new List<(int Id, double Rating)>();

        foreach (var user in users)
        {
            var scores = new List<double>();
            foreach (var other in users)
            {
                if (other.Id == user.Id)
                    continue;
                var result = MatchEngine.Evaluate(user, other);
                if (result is not null)
                    scores.Add(result.Score);
            }

            var rating = scores.Count == 0
                ? 0
                : scores.OrderByDescending(s => s).Take(3).Average();
            rated.Add((user.Id, rating));
        }

        var ordered = rated
            .OrderByDescending(x => x.Rating)
            .ThenBy(x => x.Id)
            .ToList();
        var index = ordered.FindIndex(x => x.Id == myId);
        return index < 0 ? ordered.Count : index + 1;
    }

    // =====================================================================
    //  Ближайшие занятия
    // =====================================================================

    private void BuildUpcoming(User me, IReadOnlyList<User> partners)
    {
        var now = DateTime.Now;
        var todayIndex = ((int)now.DayOfWeek + 6) % 7; // Пн = 0 … Вс = 6
        var minutesNow = now.Hour * 60 + now.Minute;

        var ordered = new List<(Availability Slot, DateTime StartsAt)>();

        foreach (var slot in me.Availabilities)
        {
            if (slot.Date is { } date)
            {
                var startsAtDated = date.ToDateTime(TimeOnly.MinValue).AddMinutes(slot.StartMinutes);
                if (startsAtDated < now && startsAtDated.AddMinutes(slot.EndMinutes - slot.StartMinutes) < now)
                    continue;

                ordered.Add((slot, startsAtDated));
                continue;
            }

            var offset = ((slot.DayOfWeek - todayIndex) % 7 + 7) % 7;
            if (offset == 0 && slot.EndMinutes <= minutesNow)
                offset = 7;

            ordered.Add((slot, now.Date.AddDays(offset).AddMinutes(slot.StartMinutes)));
        }

        foreach (var (slot, startsAt) in ordered.OrderBy(x => x.StartsAt))
        {
            var matching = partners
                .Select(p => (Partner: p, Overlap: OverlapForSlot(slot, p)))
                .Where(x => x.Overlap > 0)
                .OrderByDescending(x => x.Overlap)
                .ThenBy(x => x.Partner.DisplayName)
                .ToList();

            var partner = matching.FirstOrDefault().Partner;
            var dayPrefix = startsAt.Date == now.Date
                ? "Сегодня"
                : startsAt.Date == now.Date.AddDays(1)
                    ? "Завтра"
                    : slot.Date is not null
                        ? startsAt.ToString("dd.MM.yyyy")
                        : FullDays[slot.Weekday];
            var timeRange = $"{FormatTime(slot.StartMinutes)}–{FormatTime(slot.EndMinutes)}";

            string title;
            string subtitle;
            RelayCommand command;

            if (partner is null)
            {
                title = "Свободное время";
                subtitle = $"{dayPrefix}, {timeRange} · слот свободен, пригласите напарника";
                command = new RelayCommand(_ => _shell.Navigate("matches"));
            }
            else
            {
                title = SharedSubjectTitle(me, partner);
                var extra = matching.Count > 1 ? $" и ещё {matching.Count - 1}" : string.Empty;
                subtitle = $"{dayPrefix}, {timeRange} · {partner.DisplayName}{extra}";
                var partnerId = partner.Id;
                command = new RelayCommand(_ => _shell.NavigateToChat(partnerId));
            }

            Upcoming.Add(new UpcomingVm
            {
                Title = title,
                Subtitle = subtitle,
                StripeBrush = UiHelpers.BrushFromHex(StripePalette[Upcoming.Count % StripePalette.Length]),
                OpenCommand = command
            });

            if (Upcoming.Count == 3)
                break;
        }
    }

    // =====================================================================
    //  Прогресс по предметам (уровни из профиля)
    // =====================================================================

    private void BuildSubjects(User me)
    {
        var all = me.Subjects
            .Where(s => s.Subject is not null)
            .OrderByDescending(s => s.Level)
            .ThenBy(s => s.SubjectId)
            .ToList();

        for (var i = 0; i < all.Count && i < 4; i++)
        {
            var subject = all[i];
            var percent = subject.Level switch
            {
                1 => 40,
                2 => 70,
                _ => 92
            };

            Subjects.Add(new SubjectProgressVm
            {
                Title = subject.Subject?.Title ?? $"Предмет #{subject.SubjectId}",
                Percent = percent,
                PercentText = $"{percent}%",
                Brush = UiHelpers.BrushFromHex(ProgressPalette[i % ProgressPalette.Length]),
                Tooltip = $"Уровень: {Labels.Level(subject.Level)} · {subject.Subject?.Category ?? "предмет"}"
            });
        }

        SubjectsNote = all.Count > 4 ? $"Показаны 4 из {all.Count} предметов — остальные в профиле" : string.Empty;
    }

    // =====================================================================
    //  Активность по дням недели
    // =====================================================================

    private void BuildDays(User me)
    {
        var minutesByDay = new int[7];
        foreach (var slot in me.Availabilities)
        {
            if (slot.Weekday < 0 || slot.Weekday > 6)
                continue;
            minutesByDay[slot.Weekday] += Math.Max(0, slot.EndMinutes - slot.StartMinutes);
        }

        var max = minutesByDay.Max();
        var maxIndex = Array.IndexOf(minutesByDay, max);

        for (var day = 0; day < 7; day++)
        {
            var minutes = minutesByDay[day];
            var isMax = max > 0 && day == maxIndex;
            var ratio = max > 0 ? (double)minutes / max : 0;

            var brush = minutes <= 0
                ? "#ECEEF6"
                : isMax ? "#5B6CFF"
                : ratio >= 0.66 ? "#93A0FF"
                : ratio >= 0.33 ? "#BCC5FF"
                : "#DDE2FF";

            Days.Add(new DayActivityVm
            {
                DayLabel = ShortDays[day],
                BarHeight = minutes <= 0 ? 6 : Math.Max(10, Math.Round(MaxBarHeight * ratio)),
                BarBrush = UiHelpers.BrushFromHex(brush),
                LabelBrush = UiHelpers.BrushFromHex(isMax ? "#1C2340" : "#6B7390"),
                Tooltip = $"{FullDays[day]}: {(minutes <= 0 ? "нет слотов" : FormatDuration(minutes))}"
            });
        }
    }

    // =====================================================================
    //  История встреч и отзывы
    // =====================================================================

    private void BuildMeetings(User me)
    {
        foreach (var meeting in MeetingService.GetForUser(me.Id).Take(5))
        {
            var partner = BunnyRepository.GetUserById(meeting.PartnerId);
            var subject = partner is null ? "Совместное занятие" : SharedSubjectTitle(me, partner);
            Meetings.Add(new MeetingVm(this, meeting, subject));
        }
    }

    /// <summary>Добавляет запись о проведённом занятии из чата.</summary>
    public bool AddMeetingFromChat(int requestId)
    {
        var meeting = MeetingService.AddMeeting(requestId, _shell.User.Id);
        if (meeting is null)
            return false;

        var subject = meeting.Partner is null
            ? "Совместное занятие"
            : SharedSubjectTitle(_shell.User, meeting.Partner);

        Meetings.Insert(0, new MeetingVm(this, meeting, subject));
        if (Meetings.Count > 5)
            Meetings.RemoveAt(Meetings.Count - 1);

        OnPropertyChanged(nameof(HasMeetings));
        OnPropertyChanged(nameof(IsMeetingsEmpty));
        _shell.RefreshStatus();
        return true;
    }

    internal void SaveMeeting(MeetingVm meeting)
    {
        BunnyRepository.UpdateMeeting(meeting.Id, _shell.User.Id, meeting.Rating, meeting.Note);
        _shell.RefreshStatus();
    }

    internal void DeleteMeeting(MeetingVm meeting)
    {
        if (!BunnyRepository.DeleteMeeting(meeting.Id, _shell.User.Id))
            return;

        Meetings.Remove(meeting);
        OnPropertyChanged(nameof(HasMeetings));
        OnPropertyChanged(nameof(IsMeetingsEmpty));
        _shell.RefreshStatus();
    }

    // =====================================================================
    //  Вспомогательные методы
    // =====================================================================

    private static List<User> GetAcceptedPartners(int myId, IReadOnlyList<MatchRequest> accepted)
    {
        var partners = new List<User>();
        var seen = new HashSet<int>();

        foreach (var request in accepted)
        {
            var partner = request.SenderId == myId ? request.Receiver : request.Sender;
            if (partner is not null && seen.Add(partner.Id))
                partners.Add(partner);
        }

        return partners;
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

    private static string SharedSubjectTitle(User me, User partner)
    {
        var partnerSubjectIds = partner.Subjects.Select(s => s.SubjectId).ToHashSet();
        var titles = me.Subjects
            .Where(s => partnerSubjectIds.Contains(s.SubjectId))
            .Select(s => s.Subject?.Title)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t!)
            .Distinct()
            .Take(2)
            .ToList();

        return titles.Count > 0 ? string.Join(" · ", titles) : "Совместная подготовка";
    }

    private static string FormatTime(int minutes) =>
        $"{Math.Clamp(minutes, 0, 24 * 60) / 60:00}:{Math.Clamp(minutes, 0, 24 * 60) % 60:00}";

    private static string FormatNumber(double value)
    {
        var rounded = Math.Round(value, 1);
        var text = Math.Abs(rounded - Math.Round(rounded)) < 0.001
            ? Math.Round(rounded).ToString("0")
            : rounded.ToString("0.#");
        return text.Replace('.', ',');
    }

    private static string FormatDuration(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;
        if (hours == 0)
            return $"{rest} мин";
        return rest == 0 ? $"{hours} ч" : $"{hours} ч {rest} мин";
    }
}
