using System.Collections.ObjectModel;
using System.Windows.Media;
using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public enum MatchAction
{
    None,
    SendRequest,
    OpenChat,
    Respond
}

public class MatchCardVm
{
    public MatchCardVm(MatchesViewModel owner, MatchCandidate candidate, User me)
    {
        var user = candidate.User;
        var result = candidate.Result;

        UserId = user.Id;
        Email = user.Email;
        PreferredMode = user.PreferredMode;
        Goals = user.Goals.Select(g => g.Goal).ToHashSet();
        OverlapDays = FindOverlapDays(me, user);
        Name = user.DisplayName;
        Group = string.IsNullOrWhiteSpace(user.StudyGroup) ? "Группа не указана" : user.StudyGroup;
        Bio = string.IsNullOrWhiteSpace(user.Bio) ? "Пользователь пока не заполнил описание." : user.Bio;
        Initials = UiHelpers.Initials(user.DisplayName);
        AvatarBrush = UiHelpers.BrushFromHex(user.AvatarColor);
        Photo = AvatarService.CreateBrush(user.AvatarPath);

        Score = result.Score;
        ScoreText = result.Score.ToString("0.#") + "%";
        ScoreBrush = UiHelpers.ScoreBrush(result.Score);
        ScoreSoftBrush = UiHelpers.ScoreSoftBrush(result.Score);
        ScoreWidth = Math.Max(4, result.Score);

        SharedSubjects = result.SharedSubjects;
        OverlapText = Labels.Duration(result.OverlapMinutes);
        ModeText = Labels.Mode(user.PreferredMode);
        SimilarityText = $"Сходство {result.Similarity * 100:0}% · время {result.TimeScore * 100:0}% · уровень {result.LevelScore * 100:0}%";
        ReputationText = MeetingService.ReputationText(user.Id, out var hasReputation, out _, out _);
        HasReputation = hasReputation;

        var request = candidate.Request;
        if (request?.Status == RequestStatus.Accepted)
        {
            IsAccepted = true;
            Action = MatchAction.OpenChat;
            ActionText = "Открыть чат";
            StatusText = "Вы общаетесь";
            StatusBrush = UiHelpers.BrushFromHex("#12A66A");
            StatusSoftBrush = UiHelpers.BrushFromHex("#E4F8EF");
        }
        else if (request?.Status == RequestStatus.Pending && candidate.IsOutgoingRequest)
        {
            Action = MatchAction.None;
            ActionText = "Запрос отправлен";
            StatusText = "Ожидает ответа";
            StatusBrush = UiHelpers.BrushFromHex("#6B7390");
            StatusSoftBrush = UiHelpers.BrushFromHex("#F0F2F8");
        }
        else if (request?.Status == RequestStatus.Pending)
        {
            Action = MatchAction.Respond;
            ActionText = "Ответить на заявку";
            StatusText = "Входящая заявка";
            StatusBrush = UiHelpers.BrushFromHex("#D98A12");
            StatusSoftBrush = UiHelpers.BrushFromHex("#FDF3E2");
        }
        else if (request?.Status == RequestStatus.Declined)
        {
            Action = MatchAction.SendRequest;
            ActionText = "Отправить снова";
            StatusText = "Заявка отклонена";
            StatusBrush = UiHelpers.BrushFromHex("#D64545");
            StatusSoftBrush = UiHelpers.BrushFromHex("#FDECEC");
        }
        else
        {
            Action = MatchAction.SendRequest;
            ActionText = "Отправить запрос";
            StatusText = string.Empty;
        }

        ActionCommand = new RelayCommand(_ => owner.HandleAction(this), _ => IsActionEnabled);
    }

    public int UserId { get; }
    public string Email { get; }
    public LearningMode PreferredMode { get; }
    public IReadOnlySet<StudyGoal> Goals { get; }
    public IReadOnlyList<int> OverlapDays { get; }
    public string Name { get; }
    public string Group { get; }
    public string Bio { get; }
    public string Initials { get; }
    public Brush AvatarBrush { get; }
    public ImageBrush? Photo { get; }

    public double Score { get; }
    public string ScoreText { get; }
    public Brush ScoreBrush { get; }
    public Brush ScoreSoftBrush { get; }
    public double ScoreWidth { get; }

    public IReadOnlyList<string> SharedSubjects { get; }
    public string OverlapText { get; }
    public string ModeText { get; }
    public string SimilarityText { get; }
    public string ReputationText { get; }
    public bool HasReputation { get; }

    public MatchAction Action { get; }
    public string ActionText { get; }
    public bool IsActionEnabled => Action != MatchAction.None;
    public bool IsAccepted { get; }
    public string StatusText { get; }
    public bool HasStatus => StatusText.Length > 0;
    public Brush StatusBrush { get; } = Brushes.Gray;
    public Brush StatusSoftBrush { get; } = Brushes.Transparent;

    public RelayCommand ActionCommand { get; }

    public bool HasOverlapOn(int weekday) => OverlapDays.Contains(weekday);

    /// <summary>Дни недели (0 = понедельник), в которые есть общее свободное время с текущим пользователем.</summary>
    private static IReadOnlyList<int> FindOverlapDays(User me, User other)
    {
        var days = new List<int>();
        for (var day = 0; day < 7; day++)
        {
            var has = false;
            foreach (var a in me.Availabilities)
            {
                foreach (var b in other.Availabilities)
                {
                    if (!MatchEngine.SlotsShareDay(a, b))
                        continue;

                    if (Math.Min(a.EndMinutes, b.EndMinutes) > Math.Max(a.StartMinutes, b.StartMinutes))
                    {
                        has = true;
                        break;
                    }
                }
                if (has)
                    break;
            }

            if (has)
                days.Add(day);
        }
        return days;
    }
}

public class MatchesViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly List<MatchCardVm> _all = new();
    private string _minScoreText = string.Empty;
    private string _notice = string.Empty;
    private string _selectedFormat = FormatFilters[0];
    private string _selectedGoal = GoalFilters[0];
    private string _selectedDay = DayFilters[0];
    private bool _onlineOnly;

    public static IReadOnlyList<string> FormatFilters { get; } = new[]
    {
        "Любой формат", "На равных", "Ментор / наставляемый"
    };

    public static IReadOnlyList<string> GoalFilters { get; } = new[]
    {
        "Любая цель",
        Labels.Goal(StudyGoal.ExamPrep),
        Labels.Goal(StudyGoal.JointProject),
        Labels.Goal(StudyGoal.DeepDive),
        Labels.Goal(StudyGoal.Practice)
    };

    public static IReadOnlyList<string> DayFilters { get; } = new[]
    {
        "Любой день", "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье"
    };

    public MatchesViewModel(ShellViewModel shell)
    {
        _shell = shell;
        RefreshCommand = new RelayCommand(Reload);
        OpenProfileCommand = new RelayCommand(_ => _shell.Navigate("profile"));
        ClearSearchCommand = new RelayCommand(ClearSearch);
        ResetSearchCommand = new RelayCommand(ClearFilters);
        ResetFiltersCommand = new RelayCommand(ClearFilters);
    }

    public ObservableCollection<MatchCardVm> Cards { get; } = new();

    public RelayCommand RefreshCommand { get; }
    public RelayCommand OpenProfileCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand ResetSearchCommand { get; }
    public RelayCommand ResetFiltersCommand { get; }

    /// <summary>Фильтр формата: на равных или ментор / наставляемый.</summary>
    public string SelectedFormat
    {
        get => _selectedFormat;
        set
        {
            if (value is null || !Set(ref _selectedFormat, value))
                return;
            ApplyFilter();
        }
    }

    /// <summary>Фильтр по цели обучения напарника.</summary>
    public string SelectedGoal
    {
        get => _selectedGoal;
        set
        {
            if (value is null || !Set(ref _selectedGoal, value))
                return;
            ApplyFilter();
        }
    }

    /// <summary>Фильтр по дню недели: у напарника есть общее с вами окно в этот день.</summary>
    public string SelectedDay
    {
        get => _selectedDay;
        set
        {
            if (value is null || !Set(ref _selectedDay, value))
                return;
            ApplyFilter();
        }
    }

    /// <summary>Показывать только тех, кто сейчас подключён к TCP-чату (в сети).</summary>
    public bool OnlineOnly
    {
        get => _onlineOnly;
        set
        {
            if (Set(ref _onlineOnly, value))
                ApplyFilter();
        }
    }

    public bool HasActiveFilters => HasSearchFilter || HasExtraFilters;
    private bool HasExtraFilters =>
        _selectedFormat != FormatFilters[0] ||
        _selectedGoal != GoalFilters[0] ||
        _selectedDay != DayFilters[0] ||
        _onlineOnly;

    /// <summary>
    /// Числовой поиск: минимальный BunnyScore в процентах. В поле попадают только цифры (0–100);
    /// пустая строка означает «без ограничения».
    /// </summary>
    public string MinScoreText
    {
        get => _minScoreText;
        set
        {
            var raw = value ?? string.Empty;
            var digits = new string(raw.Where(char.IsDigit).Take(3).ToArray());
            if (digits.Length > 0 && int.Parse(digits) > 100)
                digits = "100";

            if (_minScoreText == digits)
            {
                // Пользователь ввёл нецифровой символ — возвращаем в поле очищенное значение.
                if (raw != digits)
                    OnPropertyChanged(nameof(MinScoreText));
                return;
            }

            _minScoreText = digits;
            OnPropertyChanged(nameof(MinScoreText));
            ApplyFilter();
        }
    }

    public int? MinScore => _minScoreText.Length > 0 && int.TryParse(_minScoreText, out var value) ? value : null;
    public bool HasSearchFilter => MinScore is not null;

    public bool IsEmpty => Cards.Count == 0;
    public bool IsFilterEmpty => _all.Count > 0 && Cards.Count == 0;
    public bool IsNoCandidates => _all.Count == 0;

    public string MatchCountText => Cards.Count.ToString();
    public string SearchSummaryText => HasActiveFilters
        ? $"Показано {Cards.Count} из {_all.Count}"
        : $"Всего {_all.Count}";
    public string AverageScoreText => Cards.Count == 0 ? "—" : $"{Cards.Average(c => c.Score):0}%";
    public string ChatCountText => Cards.Count(c => c.IsAccepted).ToString();

    public string EmptyTitle => _all.Count == 0 ? "Пока нет подходящих напарников" : "Никого не найдено";
    public string EmptyHint => _all.Count == 0
        ? "Добавьте предметы и цели в профиль, отметьте свободные слоты в расписании — и алгоритм пересчитает рекомендации."
        : "Под текущие фильтры никто не подходит. Измените условия или сбросьте фильтры.";

    /// <summary>Текст для нижней строки состояния приложения.</summary>
    public string StatusText
    {
        get
        {
            if (!HasActiveFilters)
                return $"Найдено напарников по вашим критериям: {_all.Count}";

            var parts = new List<string>();
            if (HasSearchFilter)
                parts.Add($"BunnyScore ≥ {MinScore}%");
            if (_selectedFormat != FormatFilters[0])
                parts.Add(_selectedFormat.ToLowerInvariant());
            if (_selectedGoal != GoalFilters[0])
                parts.Add($"цель: {_selectedGoal.ToLowerInvariant()}");
            if (_selectedDay != DayFilters[0])
                parts.Add(_selectedDay.ToLowerInvariant());
            if (_onlineOnly)
                parts.Add("только в сети");

            return $"Фильтры: {string.Join(" · ", parts)} · найдено {Cards.Count} из {_all.Count}";
        }
    }

    public string Notice
    {
        get => _notice;
        private set
        {
            if (Set(ref _notice, value))
                OnPropertyChanged(nameof(HasNotice));
        }
    }

    public bool HasNotice => Notice.Length > 0;

    public void Reload()
    {
        _all.Clear();

        foreach (var candidate in MatchService.GetCandidates(_shell.User.Id))
            _all.Add(new MatchCardVm(this, candidate, _shell.User));

        ApplyFilter();
    }

    public void ClearSearch()
    {
        if (_minScoreText.Length == 0)
            return;

        _minScoreText = string.Empty;
        OnPropertyChanged(nameof(MinScoreText));
        ApplyFilter();
    }

    /// <summary>Сбрасывает все фильтры подбора: порог, формат, цель, день и «только в сети».</summary>
    public void ClearFilters()
    {
        _minScoreText = string.Empty;
        _selectedFormat = FormatFilters[0];
        _selectedGoal = GoalFilters[0];
        _selectedDay = DayFilters[0];
        _onlineOnly = false;

        OnPropertyChanged(nameof(MinScoreText));
        OnPropertyChanged(nameof(SelectedFormat));
        OnPropertyChanged(nameof(SelectedGoal));
        OnPropertyChanged(nameof(SelectedDay));
        OnPropertyChanged(nameof(OnlineOnly));
        ApplyFilter();
    }

    /// <summary>Пересчитывает список, когда изменился состав участников в сети (для фильтра «только в сети»).</summary>
    public void NotifyPresenceChanged()
    {
        if (_onlineOnly)
            ApplyFilter();
    }

    /// <summary>Оставляет в Cards кандидатов, прошедших все активные фильтры.</summary>
    private void ApplyFilter()
    {
        var min = MinScore ?? 0;
        var formatIndex = IndexOf(FormatFilters, _selectedFormat);
        var goalIndex = IndexOf(GoalFilters, _selectedGoal);
        var dayIndex = IndexOf(DayFilters, _selectedDay);

        Cards.Clear();
        foreach (var card in _all)
        {
            if (card.Score < min)
                continue;
            if (formatIndex == 1 && card.PreferredMode != LearningMode.PeerToPeer)
                continue;
            if (formatIndex == 2 && card.PreferredMode != LearningMode.MentorMentee)
                continue;
            if (goalIndex > 0 && !card.Goals.Contains((StudyGoal)(goalIndex - 1)))
                continue;
            if (dayIndex > 0 && !card.HasOverlapOn(dayIndex - 1))
                continue;
            if (_onlineOnly && !_shell.ChatClient.IsOnline(card.Email))
                continue;

            Cards.Add(card);
        }

        OnPropertyChanged(nameof(MinScore));
        OnPropertyChanged(nameof(HasSearchFilter));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsFilterEmpty));
        OnPropertyChanged(nameof(IsNoCandidates));
        OnPropertyChanged(nameof(MatchCountText));
        OnPropertyChanged(nameof(SearchSummaryText));
        OnPropertyChanged(nameof(AverageScoreText));
        OnPropertyChanged(nameof(ChatCountText));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
        OnPropertyChanged(nameof(StatusText));

        _shell.RefreshStatus();
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
                return i;
        }
        return 0;
    }

    public void HandleAction(MatchCardVm card)
    {
        switch (card.Action)
        {
            case MatchAction.OpenChat:
                _shell.NavigateToChat(card.UserId);
                break;

            case MatchAction.Respond:
                _shell.Navigate("requests");
                break;

            case MatchAction.SendRequest:
                var (ok, error) = RequestService.Send(_shell.User.Id, card.UserId);
                if (!ok)
                {
                    Notice = error;
                    return;
                }

                Notice = $"Запрос отправлен: {card.Name}";
                _shell.RefreshAll();
                break;
        }
    }
}
