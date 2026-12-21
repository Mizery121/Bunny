using System.Collections.ObjectModel;
using System.Windows.Media;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

/// <summary>Строка ленты уведомлений с командами действия.</summary>
public class NotificationItemVm : ObservableObject
{
    private bool _isRead;

    public NotificationItemVm(NotificationsViewModel owner, AppNotification notification)
    {
        Key = notification.Key;
        Kind = notification.Kind;
        RequestId = notification.RequestId;
        PartnerId = notification.PartnerId;
        _isRead = notification.IsRead;

        Title = notification.Title;
        Detail = notification.Detail;
        TimeText = UiHelpers.TimeAgo(notification.CreatedAt);

        var (glyph, color, soft) = notification.Kind switch
        {
            NotificationKind.IncomingRequest => ("\uE77B", "#D98A12", "#FDF3E2"),
            NotificationKind.Message => ("\uE8BD", "#5B6CFF", "#EEF0FF"),
            NotificationKind.Reminder => ("\uE787", "#12A66A", "#E4F8EF"),
            _ => ("\uE716", "#4F63E8", "#EEF0FF")
        };
        Glyph = glyph;
        IconBrush = UiHelpers.BrushFromHex(color);
        IconSoftBrush = UiHelpers.BrushFromHex(soft);

        IsRequest = notification.Kind == NotificationKind.IncomingRequest;
        IsGeneral = !IsRequest;

        ActionLabel = notification.Kind switch
        {
            NotificationKind.Reminder when notification.PartnerId <= 0 => "Открыть расписание",
            _ => "Перейти в чат"
        };

        AcceptCommand = new RelayCommand(_ => owner.Accept(this));
        DeclineCommand = new RelayCommand(_ => owner.Decline(this));
        OpenCommand = new RelayCommand(_ => owner.Open(this));
        MarkReadCommand = new RelayCommand(_ => owner.MarkRead(this));
    }

    public string Key { get; }
    public NotificationKind Kind { get; }
    public int RequestId { get; }
    public int PartnerId { get; }
    public string Title { get; }
    public string Detail { get; }
    public string TimeText { get; }
    public string Glyph { get; }
    public Brush IconBrush { get; }
    public Brush IconSoftBrush { get; }
    public bool IsRequest { get; }
    public bool IsGeneral { get; }
    public string ActionLabel { get; }

    public RelayCommand AcceptCommand { get; }
    public RelayCommand DeclineCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand MarkReadCommand { get; }

    public bool IsRead
    {
        get => _isRead;
        set
        {
            if (Set(ref _isRead, value))
                OnPropertyChanged(nameof(IsUnread));
        }
    }

    public bool IsUnread => !_isRead;
}

/// <summary>
/// Экран «Уведомления»: лента входящих заявок, сообщений напарников и напоминаний
/// о занятиях с фильтрами, отметкой прочтения и действиями прямо из списка.
/// </summary>
public class NotificationsViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly List<NotificationItemVm> _all = new();
    private string _filter = "all";

    public NotificationsViewModel(ShellViewModel shell)
    {
        _shell = shell;

        SetFilterCommand = new RelayCommand(p => SetFilter(p as string ?? "all"));
        ReadAllCommand = new RelayCommand(_ => ReadAll());
    }

    public ObservableCollection<NotificationItemVm> Items { get; } = new();

    public RelayCommand SetFilterCommand { get; }
    public RelayCommand ReadAllCommand { get; }

    // ---------------------------------------------------------------------
    //  Фильтры
    // ---------------------------------------------------------------------

    public bool IsAllFilter => _filter == "all";
    public bool IsUnreadFilter => _filter == "unread";
    public bool IsRequestsFilter => _filter == "requests";
    public bool IsActivityFilter => _filter == "activity";

    public string AllFilterText => $"Все · {_all.Count}";
    public string UnreadFilterText => $"Непрочитанные · {_all.Count(i => i.IsUnread)}";
    public string RequestsFilterText => $"Заявки · {_all.Count(i => i.IsRequest)}";
    public string ActivityFilterText => $"Активность · {_all.Count(i => !i.IsRequest)}";

    // ---------------------------------------------------------------------
    //  Сводка
    // ---------------------------------------------------------------------

    public int UnreadCount => _all.Count(i => i.IsUnread);
    public int TotalCount => _all.Count;
    public bool HasUnread => UnreadCount > 0;
    public string UnreadSummary => UnreadCount > 0
        ? $"Непрочитанных: {UnreadCount} из {TotalCount}"
        : TotalCount > 0 ? "Все уведомления прочитаны" : string.Empty;

    public bool HasItems => Items.Count > 0;
    public bool IsEmpty => !HasItems;

    public string EmptyTitle => _filter switch
    {
        "unread" when _all.Count > 0 => "Непрочитанных нет",
        "requests" when _all.Count > 0 => "Входящих заявок нет",
        "activity" when _all.Count > 0 => "Новых сообщений и напоминаний нет",
        _ => "Пока тихо"
    };

    public string EmptyHint => _filter switch
    {
        "unread" when _all.Count > 0 => "Вы прочитали все уведомления — новые появятся здесь.",
        "requests" when _all.Count > 0 => "Когда кто-то захочет готовиться вместе, заявка появится здесь.",
        "activity" when _all.Count > 0 => "Сообщения напарников и напоминания о занятиях появятся здесь.",
        _ => "Здесь появятся входящие заявки, новые сообщения и напоминания о занятиях."
    };

    // ---------------------------------------------------------------------
    //  Загрузка и фильтрация
    // ---------------------------------------------------------------------

    public void Reload()
    {
        _all.Clear();
        foreach (var notification in NotificationService.GetForUser(_shell.User.Id))
            _all.Add(new NotificationItemVm(this, notification));

        ApplyFilter();
    }

    public void SetFilter(string filter)
    {
        if (filter is not ("all" or "unread" or "requests" or "activity"))
            filter = "all";

        if (_filter == filter)
        {
            // Повторный клик по активному чипу: ToggleButton снял IsChecked локально —
            // повторно поднимаем свойства, чтобы OneWay-привязка вернула его обратно.
            RaiseFilterFlags();
            return;
        }

        _filter = filter;
        ApplyFilter();
        RaiseFilterFlags();
    }

    private void RaiseFilterFlags()
    {
        OnPropertyChanged(nameof(IsAllFilter));
        OnPropertyChanged(nameof(IsUnreadFilter));
        OnPropertyChanged(nameof(IsRequestsFilter));
        OnPropertyChanged(nameof(IsActivityFilter));
    }

    private void ApplyFilter()
    {
        IEnumerable<NotificationItemVm> filtered = _filter switch
        {
            "unread" => _all.Where(i => i.IsUnread),
            "requests" => _all.Where(i => i.IsRequest),
            "activity" => _all.Where(i => !i.IsRequest),
            _ => _all
        };

        Items.Clear();
        foreach (var item in filtered)
            Items.Add(item);

        RaiseCounters();
    }

    private void RaiseCounters()
    {
        RaiseFilterFlags();
        OnPropertyChanged(nameof(AllFilterText));
        OnPropertyChanged(nameof(UnreadFilterText));
        OnPropertyChanged(nameof(RequestsFilterText));
        OnPropertyChanged(nameof(ActivityFilterText));
        OnPropertyChanged(nameof(UnreadCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(UnreadSummary));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
    }

    // ---------------------------------------------------------------------
    //  Действия
    // ---------------------------------------------------------------------

    public void MarkRead(NotificationItemVm item)
    {
        if (item.IsRead)
            return;

        NotificationService.MarkRead(_shell.User.Id, item.Key);
        item.IsRead = true;

        ApplyFilter();
        _shell.RefreshBadges();
    }

    public void ReadAll()
    {
        if (NotificationService.MarkAllRead(_shell.User.Id) == 0)
            return;

        foreach (var item in _all)
            item.IsRead = true;

        ApplyFilter();
        _shell.RefreshBadges();
    }

    public void Open(NotificationItemVm item)
    {
        if (!item.IsRead)
        {
            NotificationService.MarkRead(_shell.User.Id, item.Key);
            item.IsRead = true;
            RaiseCounters();
        }

        _shell.RefreshBadges();

        if (item.PartnerId > 0)
            _shell.NavigateToChat(item.PartnerId);
        else
            _shell.Navigate("schedule");
    }

    public void Accept(NotificationItemVm item)
    {
        if (!RequestService.Accept(item.RequestId, _shell.User.Id))
            return;

        NotificationService.MarkRead(_shell.User.Id, item.Key);
        _shell.RefreshAll();
        _shell.NavigateToChat(item.PartnerId);
    }

    public void Decline(NotificationItemVm item)
    {
        if (!RequestService.Decline(item.RequestId, _shell.User.Id))
            return;

        NotificationService.MarkRead(_shell.User.Id, item.Key);
        _shell.RefreshAll();
    }
}
