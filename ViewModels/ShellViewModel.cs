using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public class ShellViewModel : ObservableObject
{
    private readonly Action _onLogout;
    private readonly DispatcherTimer _clockTimer;
    private User _user;
    private object? _currentPage;
    private string _pageKey = "dashboard";
    private string _pageTitle = string.Empty;
    private string _pageSubtitle = string.Empty;
    private ImageBrush? _avatarPhotoBrush;

    public ShellViewModel(User user, Action onLogout)
    {
        _user = user;
        _onLogout = onLogout;
        RefreshAvatarPhoto();

        ChatClient = new ChatClient(ChatSettings.Load());

        Dashboard = new DashboardViewModel(this);
        Matches = new MatchesViewModel(this);
        Requests = new RequestsViewModel(this);
        Chat = new ChatViewModel(this);
        Schedule = new ScheduleViewModel(this);
        Notifications = new NotificationsViewModel(this);
        Profile = new ProfileViewModel(this);

        // TCP-чат: подключаемся к серверу (локальному встроенному или удалённому).
        ChatClient.MessageReceived += frame => Chat.HandleIncoming(frame);
        ChatClient.AckReceived += frame => Chat.HandleAck(frame);
        ChatClient.TypingReceived += frame => Dispatch(() => Chat.HandleTyping(frame));
        ChatClient.PresenceChanged += _ => Dispatch(() =>
        {
            Chat.NotifyPresenceChanged();
            Matches.NotifyPresenceChanged();
            RefreshStatus();
        });
        ChatClient.StateChanged += () => Dispatch(() =>
        {
            Chat.NotifyConnectionChanged();
            Matches.NotifyPresenceChanged();
            if (ChatClient.IsConnected)
                Chat.ResendPending();
            RefreshStatus();
        });
        ChatClient.Start(user);

        NavigateCommand = new RelayCommand(p => Navigate(p as string ?? "dashboard"));
        LogoutCommand = new RelayCommand(Logout);
        RefreshCommand = new RelayCommand(RefreshAll);

        Requests.Reload();
        Notifications.Reload();
        Navigate("dashboard");

        // Часы в строке состояния: обновляем раз в 20 секунд.
        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _clockTimer.Tick += (_, _) => OnPropertyChanged(nameof(ClockText));
        _clockTimer.Start();
    }

    public User User => _user;
    public ChatClient ChatClient { get; }
    public DashboardViewModel Dashboard { get; }
    public MatchesViewModel Matches { get; }
    public RequestsViewModel Requests { get; }
    public ChatViewModel Chat { get; }
    public ScheduleViewModel Schedule { get; }
    public NotificationsViewModel Notifications { get; }
    public ProfileViewModel Profile { get; }

    public RelayCommand NavigateCommand { get; }
    public RelayCommand LogoutCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public object? CurrentPage
    {
        get => _currentPage;
        private set => Set(ref _currentPage, value);
    }

    public string PageKey => _pageKey;

    public string PageTitle
    {
        get => _pageTitle;
        private set
        {
            if (Set(ref _pageTitle, value))
                OnPropertyChanged(nameof(Breadcrumb));
        }
    }

    public string PageSubtitle
    {
        get => _pageSubtitle;
        private set => Set(ref _pageSubtitle, value);
    }

    public string Breadcrumb => $"Главная / {PageTitle}";

    public string UserName => _user.DisplayName;
    public string UserGroup => string.IsNullOrWhiteSpace(_user.StudyGroup) ? "Группа не указана" : _user.StudyGroup;
    public string UserInitials => UiHelpers.Initials(_user.DisplayName);
    public string UserEmail => _user.Email;
    public Brush AvatarBrush => UiHelpers.BrushFromHex(_user.AvatarColor);

    /// <summary>Фото профиля в виде кисти для круглого аватара; null, если фото не загружено.</summary>
    public ImageBrush? UserAvatarPhotoBrush => _avatarPhotoBrush;
    public bool UserHasPhoto => _avatarPhotoBrush is not null;

    private void RefreshAvatarPhoto() => _avatarPhotoBrush = AvatarService.CreateBrush(_user.AvatarPath);

    public string Greeting
    {
        get
        {
            var hour = DateTime.Now.Hour;
            var hello = hour switch
            {
                < 6 => "Доброй ночи",
                < 12 => "Доброе утро",
                < 18 => "Добрый день",
                _ => "Добрый вечер"
            };
            var firstName = _user.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "студент";
            return $"{hello}, {firstName}";
        }
    }

    public int IncomingCount => Requests.IncomingCount;
    public bool HasIncoming => IncomingCount > 0;

    public int UnreadNotificationsCount => Notifications.UnreadCount;
    public bool HasUnreadNotifications => UnreadNotificationsCount > 0;
    public string UnreadNotificationsText => UnreadNotificationsCount > 99 ? "99+" : UnreadNotificationsCount.ToString();

    private int _unreadChatCount;
    public int UnreadChatCount => _unreadChatCount;
    public bool HasUnreadChat => _unreadChatCount > 0;
    public string UnreadChatText => _unreadChatCount > 99 ? "99+" : _unreadChatCount.ToString();

    public bool IsDashboardPage => _pageKey == "dashboard";
    public bool IsMatchesPage => _pageKey == "matches";
    public bool IsRequestsPage => _pageKey == "requests";
    public bool IsChatPage => _pageKey == "chat";
    public bool IsSchedulePage => _pageKey == "schedule";
    public bool IsNotificationsPage => _pageKey == "notifications";
    public bool IsProfilePage => _pageKey == "profile";

    // ---------------------------------------------------------------------
    //  Строка состояния (нижняя полоса окна)
    // ---------------------------------------------------------------------

    /// <summary>Короткое описание состояния текущего раздела для строки состояния.</summary>
    public string StatusText => _pageKey switch
    {
        "dashboard" => "Активный учебный семестр",
        "matches" => Matches.StatusText,
        "requests" => $"Входящих заявок: {Requests.IncomingCount} · исходящих: {Requests.Outgoing.Count}",
        "chat" => Chat.HasConversations
            ? $"Диалогов: {Chat.ConversationCountText} · {Chat.ConnectionText}"
            : $"Нет активных диалогов · {Chat.ConnectionText}",
        "schedule" => $"Слотов в расписании: {Schedule.SlotCount} · {Schedule.TotalText}",
        "notifications" => Notifications.TotalCount == 0
            ? "Уведомлений нет"
            : $"Непрочитанных: {Notifications.UnreadCount} из {Notifications.TotalCount}",
        "profile" => Profile.Status.Length > 0 ? Profile.Status : "Все изменения сохранены",
        _ => "Готово"
    };

    public string StatusLine => $"Статус: {StatusText}";
    public string SyncText => "Синхронизировано";
    public string AppVersionText => "Bunny v1.1";
    public string ClockText => DateTime.Now.ToString("dd.MM.yyyy HH:mm");

    /// <summary>Пересчитывает текст строки состояния (вызывают страницы после изменения данных).</summary>
    public void RefreshStatus()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusLine));
        OnPropertyChanged(nameof(ClockText));
    }

    /// <summary>Выполняет действие в UI-потоке (события TCP-чата приходят из фона).</summary>
    private static void Dispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }

    private void Logout()
    {
        ChatClient.Stop();
        _clockTimer.Stop();
        _onLogout();
    }

    public void Navigate(string key)
    {
        switch (key)
        {
            case "dashboard":
                Dashboard.Reload();
                SetPage("dashboard", Dashboard, "Дашборд",
                    "Сводка вашей учебной активности на эту неделю");
                break;

            case "matches":
                Matches.Reload();
                SetPage("matches", Matches, "Подбор напарников",
                    "Кандидаты, отсортированные по BunnyScore");
                break;

            case "requests":
                Requests.Reload();
                SetPage("requests", Requests, "Заявки",
                    "Входящие и исходящие запросы на совместную подготовку");
                break;

            case "chat":
                Chat.Reload();
                SetPage("chat", Chat, "Чат",
                    "Обсудите тему, время и место встречи");
                break;

            case "schedule":
                Schedule.Reload();
                SetPage("schedule", Schedule, "Расписание",
                    "Отметьте свободные слоты — алгоритм учтёт пересечения");
                break;

            case "notifications":
                Notifications.Reload();
                SetPage("notifications", Notifications, "Уведомления",
                    "Заявки, сообщения и напоминания о занятиях");
                break;

            case "profile":
                Profile.Reload();
                SetPage("profile", Profile, "Профиль",
                    "Предметы, цели и формат подготовки");
                break;

            default:
                Dashboard.Reload();
                SetPage("dashboard", Dashboard, "Дашборд",
                    "Сводка вашей учебной активности на эту неделю");
                break;
        }

        RefreshBadges();
    }

    public void NavigateToChat(int partnerId)
    {
        Chat.Reload();
        Chat.OpenWith(partnerId);
        Notifications.Reload();
        SetPage("chat", Chat, "Чат", "Обсудите тему, время и место встречи");
        RefreshBadges();
    }

    public void RefreshAll()
    {
        Matches.Reload();
        Requests.Reload();
        Notifications.Reload();

        switch (_pageKey)
        {
            case "dashboard":
                Dashboard.Reload();
                break;
            case "chat":
                Chat.Reload();
                break;
            case "schedule":
                Schedule.Reload();
                break;
            case "profile":
                Profile.Reload();
                break;
        }

        RefreshBadges();
    }

    /// <summary>Перечитывает ленту уведомлений и обновляет счётчики в сайдбаре.</summary>
    public void RefreshNotifications()
    {
        Notifications.Reload();
        RefreshBadges();
    }

    /// <summary>Поднимает уведомления об изменении бейджей в боковой панели.</summary>
    public void RefreshBadges()
    {
        // Непрочитанные сообщения чата = непрочитанные уведомления вида Message
        // (по одному на диалог). Счётчик показывается на пункте «Чат».
        _unreadChatCount = NotificationService.GetForUser(_user.Id)
            .Count(n => !n.IsRead && n.Kind == NotificationKind.Message);

        OnPropertyChanged(nameof(IncomingCount));
        OnPropertyChanged(nameof(HasIncoming));
        OnPropertyChanged(nameof(UnreadNotificationsCount));
        OnPropertyChanged(nameof(HasUnreadNotifications));
        OnPropertyChanged(nameof(UnreadNotificationsText));
        OnPropertyChanged(nameof(UnreadChatCount));
        OnPropertyChanged(nameof(HasUnreadChat));
        OnPropertyChanged(nameof(UnreadChatText));
        RefreshStatus();
    }

    public void ReloadUser()
    {
        var fresh = AuthService.GetById(_user.Id);
        if (fresh is null)
            return;

        _user = fresh;
        AppSession.SignIn(fresh);
        RefreshAvatarPhoto();

        OnPropertyChanged(nameof(User));
        OnPropertyChanged(nameof(UserName));
        OnPropertyChanged(nameof(UserGroup));
        OnPropertyChanged(nameof(UserInitials));
        OnPropertyChanged(nameof(UserEmail));
        OnPropertyChanged(nameof(AvatarBrush));
        OnPropertyChanged(nameof(UserAvatarPhotoBrush));
        OnPropertyChanged(nameof(UserHasPhoto));
        OnPropertyChanged(nameof(Greeting));
    }

    private void SetPage(string key, object page, string title, string subtitle)
    {
        _pageKey = key;
        CurrentPage = page;
        PageTitle = title;
        PageSubtitle = subtitle;

        OnPropertyChanged(nameof(PageKey));
        OnPropertyChanged(nameof(IsDashboardPage));
        OnPropertyChanged(nameof(IsMatchesPage));
        OnPropertyChanged(nameof(IsRequestsPage));
        OnPropertyChanged(nameof(IsChatPage));
        OnPropertyChanged(nameof(IsSchedulePage));
        OnPropertyChanged(nameof(IsNotificationsPage));
        OnPropertyChanged(nameof(IsProfilePage));
    }
}
