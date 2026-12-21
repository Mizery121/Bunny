using System.Collections.ObjectModel;
using BunnyApp.Data;
using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public class SlotVm
{
    public SlotVm(ScheduleViewModel owner, Availability availability)
    {
        Id = availability.Id;
        TimeText = $"{Labels.Time(availability.StartMinutes)}–{Labels.Time(availability.EndMinutes)}";
        DateText = availability.Date is { } date ? date.ToString("dd.MM.yyyy") : string.Empty;
        IsDated = availability.Date is not null;
        DeleteCommand = new RelayCommand(_ => owner.DeleteSlot(Id));
    }

    public int Id { get; }
    public string TimeText { get; }
    public string DateText { get; }
    public bool IsDated { get; }
    public RelayCommand DeleteCommand { get; }
}

public class DayColumnVm
{
    public DayColumnVm(string title, IEnumerable<SlotVm> slots)
    {
        Title = title;
        Slots = new ObservableCollection<SlotVm>(slots);
    }

    public string Title { get; }
    public ObservableCollection<SlotVm> Slots { get; }
    public bool HasSlots => Slots.Count > 0;
    public bool IsEmpty => Slots.Count == 0;
}

public class ScheduleViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private int _addDayIndex;
    private string _startText = "18:00";
    private string _endText = "20:00";
    private string _error = string.Empty;
    private string _notice = string.Empty;
    private string _totalText = "Пока нет свободных слотов";
    private DateTime? _addDate;
    private bool _syncingDate;

    public ScheduleViewModel(ShellViewModel shell)
    {
        _shell = shell;
        AddCommand = new RelayCommand(AddSlot);
        ClearDateCommand = new RelayCommand(_ => AddDate = null);
    }

    public ObservableCollection<DayColumnVm> Days { get; } = new();
    public string[] DayOptions => Labels.DayFull;
    public int SlotCount => Days.Sum(d => d.Slots.Count);

    public RelayCommand AddCommand { get; }

    public int AddDayIndex
    {
        get => _addDayIndex;
        set
        {
            if (!Set(ref _addDayIndex, value))
                return;

            // Пользователь выбрал день вручную — разовый слот снова становится еженедельным.
            if (!_syncingDate && _addDate is not null)
            {
                _addDate = null;
                OnPropertyChanged(nameof(AddDate));
                OnPropertyChanged(nameof(HasAddDate));
                OnPropertyChanged(nameof(AddDateText));
            }
        }
    }

    /// <summary>Конкретная дата разового слота; null — слот повторяется каждую неделю.</summary>
    public DateTime? AddDate
    {
        get => _addDate;
        set
        {
            if (!Set(ref _addDate, value))
                return;

            OnPropertyChanged(nameof(HasAddDate));
            OnPropertyChanged(nameof(AddDateText));

            if (value is { } date)
            {
                _syncingDate = true;
                AddDayIndex = ((int)date.DayOfWeek + 6) % 7;
                _syncingDate = false;
            }
        }
    }

    public bool HasAddDate => AddDate is not null;
    public string AddDateText => AddDate is { } date ? date.ToString("dd.MM.yyyy") : "каждую неделю";

    public RelayCommand ClearDateCommand { get; }

    public string StartText
    {
        get => _startText;
        set => Set(ref _startText, value);
    }

    public string EndText
    {
        get => _endText;
        set => Set(ref _endText, value);
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => Error.Length > 0;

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

    public string TotalText
    {
        get => _totalText;
        private set => Set(ref _totalText, value);
    }

    public void Reload()
    {
        Days.Clear();

        var all = BunnyRepository.GetAvailabilities(_shell.User.Id);

        for (var day = 0; day < 7; day++)
        {
            var slots = all.Where(a => a.Weekday == day).Select(a => new SlotVm(this, a));
            Days.Add(new DayColumnVm(Labels.DayShort[day], slots));
        }

        var weekly = all.Where(a => !a.IsDated).Sum(a => Math.Max(0, a.EndMinutes - a.StartMinutes));
        var datedCount = all.Count(a => a.IsDated);

        TotalText = all.Count == 0
            ? "Пока нет свободных слотов"
            : $"{weekly / 60} ч {weekly % 60:00} мин в неделю" + (datedCount > 0 ? $" · разовых: {datedCount}" : string.Empty);
    }

    private void AddSlot()
    {
        Error = string.Empty;
        Notice = string.Empty;

        if (!TryParseTime(StartText, out var start) || !TryParseTime(EndText, out var end))
        {
            Error = "Введите время в формате ЧЧ:ММ, например 18:30.";
            return;
        }

        if (start >= end)
        {
            Error = "Начало слота должно быть раньше окончания.";
            return;
        }

        var date = AddDate is { } picked ? DateOnly.FromDateTime(picked) : (DateOnly?)null;
        var candidate = new Availability
        {
            UserId = _shell.User.Id,
            DayOfWeek = date is { } d ? ((int)d.DayOfWeek + 6) % 7 : AddDayIndex,
            StartMinutes = start,
            EndMinutes = end,
            Date = date
        };

        var existing = BunnyRepository.GetAvailabilities(_shell.User.Id)
            .Where(a => MatchEngine.SlotsShareDay(a, candidate));

        if (existing.Any(a => start < a.EndMinutes && end > a.StartMinutes))
        {
            Error = date is null
                ? "Новый слот пересекается с уже добавленным в этот день."
                : "Новый слот пересекается с уже добавленным на эту дату.";
            return;
        }

        BunnyRepository.InsertAvailability(candidate);

        var when = date is { } value
            ? $"{value:dd.MM.yyyy} ({Labels.DayShort[candidate.DayOfWeek]})"
            : Labels.DayFull[AddDayIndex];
        Notice = $"Слот {when}, {Labels.Time(start)}–{Labels.Time(end)} добавлен в расписание.";
        _shell.RefreshAll();
    }

    public void DeleteSlot(int id)
    {
        Error = string.Empty;
        Notice = string.Empty;

        if (!BunnyRepository.DeleteAvailability(id, _shell.User.Id))
            return;

        Notice = "Слот удалён. Подбор напарников обновлён.";
        _shell.RefreshAll();
    }

    private static bool TryParseTime(string? text, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Trim().Replace('.', ':').Split(':');
        if (parts.Length != 2)
            return false;

        if (!int.TryParse(parts[0], out var hours) || !int.TryParse(parts[1], out var mins))
            return false;

        if (hours is < 0 or > 24 || mins is < 0 or > 59)
            return false;
        if (hours == 24 && mins != 0)
            return false;

        minutes = hours * 60 + mins;
        return true;
    }
}
