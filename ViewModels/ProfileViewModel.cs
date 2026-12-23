using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using Microsoft.Win32;
using BunnyApp.Data;
using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public class GoalOptionVm : ObservableObject
{
    private bool _isSelected;

    public GoalOptionVm(StudyGoal goal, bool isSelected)
    {
        Goal = goal;
        Title = Labels.Goal(goal);
        _isSelected = isSelected;
    }

    public StudyGoal Goal { get; }
    public string Title { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }
}

public class SubjectOptionVm : ObservableObject
{
    private bool _isSelected;
    private int _levelIndex;

    public SubjectOptionVm(Subject subject, bool isSelected, int levelIndex)
    {
        SubjectId = subject.Id;
        Title = subject.Title;
        Category = subject.Category;
        _isSelected = isSelected;
        _levelIndex = levelIndex;
    }

    public int SubjectId { get; }
    public string Title { get; }
    public string Category { get; }
    public string[] LevelNames => Labels.LevelNames;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public int LevelIndex
    {
        get => _levelIndex;
        set => Set(ref _levelIndex, value);
    }
}

/// <summary>Своя цель подготовки (произвольная формулировка студента).</summary>
public class CustomGoalVm
{
    public CustomGoalVm(ProfileViewModel owner, string title)
    {
        Title = title;
        RemoveCommand = new RelayCommand(_ => owner.RemoveCustomGoal(this));
    }

    public string Title { get; }
    public RelayCommand RemoveCommand { get; }
}

public class ProfileViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private string _displayName = string.Empty;
    private string _studyGroup = string.Empty;
    private string _bio = string.Empty;
    private int _modeIndex;
    private string _status = string.Empty;
    private bool _isStatusError;
    private string _subjectsCountText = "0";
    private string _goalsCountText = "0";
    private string _modeText = string.Empty;
    private string _newSubjectTitle = string.Empty;
    private string _newCustomGoalTitle = string.Empty;
    private string _customItemsNotice = string.Empty;
    private string _photoNotice = string.Empty;
    private bool _photoNoticeError;

    public ProfileViewModel(ShellViewModel shell)
    {
        _shell = shell;
        SaveCommand = new RelayCommand(Save);
        AddSubjectCommand = new RelayCommand(AddCustomSubject);
        AddCustomGoalCommand = new RelayCommand(AddCustomGoal);
        PickPhotoCommand = new RelayCommand(PickPhoto);
        RemovePhotoCommand = new RelayCommand(RemovePhoto);
    }

    public RelayCommand SaveCommand { get; }
    public RelayCommand AddSubjectCommand { get; }
    public RelayCommand AddCustomGoalCommand { get; }
    public RelayCommand PickPhotoCommand { get; }
    public RelayCommand RemovePhotoCommand { get; }

    public ObservableCollection<SubjectOptionVm> Subjects { get; } = new();
    public ObservableCollection<GoalOptionVm> Goals { get; } = new();
    public ObservableCollection<CustomGoalVm> CustomGoals { get; } = new();

    public string NewSubjectTitle
    {
        get => _newSubjectTitle;
        set => Set(ref _newSubjectTitle, value);
    }

    public string NewCustomGoalTitle
    {
        get => _newCustomGoalTitle;
        set => Set(ref _newCustomGoalTitle, value);
    }

    public string CustomItemsNotice
    {
        get => _customItemsNotice;
        private set
        {
            if (Set(ref _customItemsNotice, value))
                OnPropertyChanged(nameof(HasCustomItemsNotice));
        }
    }

    public bool HasCustomItemsNotice => CustomItemsNotice.Length > 0;

    public string Email => _shell.UserEmail;
    public string Initials => _shell.UserInitials;
    public Brush AvatarBrush => _shell.AvatarBrush;
    public string GroupInfo => _shell.UserGroup;

    public ImageBrush? AvatarPhotoBrush => _shell.UserAvatarPhotoBrush;
    public bool HasPhoto => _shell.UserHasPhoto;
    public string PhotoHint => HasPhoto
        ? "Нажмите на фото, чтобы сменить"
        : "Нажмите на фото, чтобы загрузить";

    public string PhotoNotice
    {
        get => _photoNotice;
        private set
        {
            if (Set(ref _photoNotice, value))
                OnPropertyChanged(nameof(HasPhotoNotice));
        }
    }

    public bool HasPhotoNotice => PhotoNotice.Length > 0;

    public bool PhotoNoticeError
    {
        get => _photoNoticeError;
        private set
        {
            if (Set(ref _photoNoticeError, value))
                OnPropertyChanged(nameof(PhotoNoticeBrush));
        }
    }

    public Brush PhotoNoticeBrush => PhotoNoticeError
        ? UiHelpers.BrushFromHex("#D64545")
        : UiHelpers.BrushFromHex("#12A66A");

    public string DisplayName
    {
        get => _displayName;
        set => Set(ref _displayName, value);
    }

    public string StudyGroup
    {
        get => _studyGroup;
        set => Set(ref _studyGroup, value);
    }

    public string Bio
    {
        get => _bio;
        set => Set(ref _bio, value);
    }

    public int ModeIndex
    {
        get => _modeIndex;
        set => Set(ref _modeIndex, value);
    }

    public string Status
    {
        get => _status;
        private set
        {
            if (Set(ref _status, value))
                OnPropertyChanged(nameof(HasStatus));
        }
    }

    public bool HasStatus => Status.Length > 0;

    public bool IsStatusError
    {
        get => _isStatusError;
        private set
        {
            if (Set(ref _isStatusError, value))
                OnPropertyChanged(nameof(StatusBrush));
        }
    }

    public Brush StatusBrush => IsStatusError
        ? UiHelpers.BrushFromHex("#D64545")
        : UiHelpers.BrushFromHex("#12A66A");

    public string SubjectsCountText
    {
        get => _subjectsCountText;
        private set => Set(ref _subjectsCountText, value);
    }

    public string GoalsCountText
    {
        get => _goalsCountText;
        private set => Set(ref _goalsCountText, value);
    }

    public string ModeText
    {
        get => _modeText;
        private set => Set(ref _modeText, value);
    }

    public void Reload()
    {
        var user = BunnyRepository.GetUserById(_shell.User.Id);
        if (user is null)
            return;

        _displayName = user.DisplayName;
        _studyGroup = user.StudyGroup;
        _bio = user.Bio;
        _modeIndex = user.PreferredMode == LearningMode.MentorMentee ? 1 : 0;

        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(StudyGroup));
        OnPropertyChanged(nameof(Bio));
        OnPropertyChanged(nameof(ModeIndex));
        OnPropertyChanged(nameof(Email));
        OnPropertyChanged(nameof(GroupInfo));
        NotifyAvatarChanged();

        Subjects.Clear();
        foreach (var subject in BunnyRepository.GetSubjects())
        {
            var existing = user.Subjects.FirstOrDefault(s => s.SubjectId == subject.Id);
            Subjects.Add(new SubjectOptionVm(
                subject,
                existing is not null,
                existing is null ? 1 : Math.Clamp(existing.Level - 1, 0, 2)));
        }

        Goals.Clear();
        foreach (var goal in Enum.GetValues<StudyGoal>())
            Goals.Add(new GoalOptionVm(goal, user.Goals.Any(g => g.Goal == goal)));

        CustomGoals.Clear();
        foreach (var goal in user.CustomGoals.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase))
            CustomGoals.Add(new CustomGoalVm(this, goal.Title));

        CustomItemsNotice = string.Empty;
        PhotoNotice = string.Empty;
        PhotoNoticeError = false;
        RefreshCounts(user.PreferredMode);
    }

    private void NotifyAvatarChanged()
    {
        OnPropertyChanged(nameof(AvatarPhotoBrush));
        OnPropertyChanged(nameof(HasPhoto));
        OnPropertyChanged(nameof(PhotoHint));
        OnPropertyChanged(nameof(Initials));
        OnPropertyChanged(nameof(AvatarBrush));
    }

    /// <summary>Открывает диалог выбора фото и сразу сохраняет его в профиль.</summary>
    private void PickPhoto()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Фото профиля",
            Filter = "Изображения (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|Все файлы (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            var relativePath = AvatarService.Import(_shell.User.Id, dialog.FileName);
            BunnyRepository.UpdateUserAvatar(_shell.User.Id, relativePath);
            ApplyAvatarChange("Фото профиля обновлено.", isError: false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            PhotoNotice = ex.Message;
            PhotoNoticeError = true;
        }
    }

    /// <summary>Убирает фото профиля и возвращает аватар с инициалами.</summary>
    private void RemovePhoto()
    {
        var current = BunnyRepository.GetUserById(_shell.User.Id)?.AvatarPath;
        if (string.IsNullOrEmpty(current) && !_shell.UserHasPhoto)
            return;

        AvatarService.Remove(current);
        BunnyRepository.UpdateUserAvatar(_shell.User.Id, string.Empty);
        ApplyAvatarChange("Фото профиля удалено.", isError: false);
    }

    private void ApplyAvatarChange(string message, bool isError)
    {
        _shell.ReloadUser();
        NotifyAvatarChanged();
        PhotoNotice = message;
        PhotoNoticeError = isError;
        _shell.RefreshStatus();
    }

    private void RefreshCounts(LearningMode mode)
    {
        SubjectsCountText = Subjects.Count(s => s.IsSelected).ToString();
        GoalsCountText = (Goals.Count(g => g.IsSelected) + CustomGoals.Count).ToString();
        ModeText = Labels.Mode(mode);
    }

    /// <summary>Добавляет свой предмет: создаёт его в справочнике Subjects и сразу отмечает в профиле.</summary>
    private void AddCustomSubject()
    {
        Status = string.Empty;
        IsStatusError = false;

        var title = BunnyRepository.NormalizeGoalTitle(NewSubjectTitle);
        if (title.Length < 2)
        {
            CustomItemsNotice = "Название предмета должно содержать минимум 2 символа.";
            return;
        }

        var subject = BunnyRepository.GetOrCreateSubject(title, "Другое");
        var existing = Subjects.FirstOrDefault(s => s.SubjectId == subject.Id);
        if (existing is not null)
        {
            existing.IsSelected = true;
            CustomItemsNotice = $"Предмет «{subject.Title}» уже есть в списке — он отмечен.";
        }
        else
        {
            var vm = new SubjectOptionVm(subject, isSelected: true, levelIndex: 1);
            Subjects.Add(vm);
            CustomItemsNotice = $"Предмет «{subject.Title}» добавлен в профиль.";
        }

        NewSubjectTitle = string.Empty;
        RefreshCounts(CurrentMode());
    }

    /// <summary>Добавляет свою цель подготовки (произвольная формулировка).</summary>
    private void AddCustomGoal()
    {
        Status = string.Empty;
        IsStatusError = false;

        var title = BunnyRepository.NormalizeGoalTitle(NewCustomGoalTitle);
        if (title.Length < 2)
        {
            CustomItemsNotice = "Название цели должно содержать минимум 2 символа.";
            return;
        }

        if (CustomGoals.Any(g => string.Equals(g.Title, title, StringComparison.OrdinalIgnoreCase)))
        {
            CustomItemsNotice = $"Цель «{title}» уже добавлена.";
            return;
        }

        CustomGoals.Add(new CustomGoalVm(this, title));
        NewCustomGoalTitle = string.Empty;
        CustomItemsNotice = $"Цель «{title}» добавлена. Не забудьте сохранить профиль.";
        RefreshCounts(CurrentMode());
    }

    internal void RemoveCustomGoal(CustomGoalVm goal)
    {
        CustomGoals.Remove(goal);
        CustomItemsNotice = $"Цель «{goal.Title}» убрана. Не забудьте сохранить профиль.";
        RefreshCounts(CurrentMode());
    }

    private LearningMode CurrentMode() =>
        ModeIndex == 1 ? LearningMode.MentorMentee : LearningMode.PeerToPeer;

    private void Save()
    {
        Status = string.Empty;
        IsStatusError = false;

        var name = DisplayName.Trim();
        if (name.Length < 2)
        {
            Status = "Имя должно содержать минимум 2 символа.";
            IsStatusError = true;
            return;
        }

        // ADO.NET не отслеживает изменения объектов, поэтому сохраняем профиль явно:
        // основные поля + полный набор выбранных предметов (с уровнями) и целей.
        var updated = new User
        {
            Id = _shell.User.Id,
            DisplayName = name,
            StudyGroup = StudyGroup.Trim(),
            Bio = Bio.Trim(),
            PreferredMode = CurrentMode()
        };

        var selectedSubjects = Subjects
            .Where(s => s.IsSelected)
            .ToDictionary(s => s.SubjectId, s => s.LevelIndex + 1);

        var selectedGoals = Goals
            .Where(g => g.IsSelected)
            .Select(g => g.Goal)
            .ToList();

        var customGoals = CustomGoals.Select(g => g.Title).ToList();

        BunnyRepository.SaveUserProfile(updated, selectedSubjects, selectedGoals, customGoals);

        // Сначала перечитываем профиль и все разделы (Reload сбрасывает Status),
        // затем показываем результат сохранения в карточке и в строке состояния.
        _shell.ReloadUser();
        _shell.RefreshAll();

        Status = "Профиль сохранён — рекомендации пересчитаны.";
        IsStatusError = false;
        _shell.RefreshStatus();
    }
}
