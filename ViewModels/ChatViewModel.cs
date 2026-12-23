using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public class ConversationVm : ObservableObject
{
    private string _preview = "Сообщений пока нет";
    private string _timeText = string.Empty;
    private bool _isPartnerOnline;

    public ConversationVm(ChatConversation conversation, int myId)
    {
        RequestId = conversation.Request.Id;
        Partner = conversation.Partner;
        PartnerId = Partner.Id;
        PartnerName = Partner.DisplayName;
        PartnerEmail = Partner.Email;
        PartnerGroup = string.IsNullOrWhiteSpace(Partner.StudyGroup) ? "Группа не указана" : Partner.StudyGroup;
        PartnerInitials = UiHelpers.Initials(Partner.DisplayName);
        AvatarBrush = UiHelpers.BrushFromHex(Partner.AvatarColor);
        Photo = AvatarService.CreateBrush(Partner.AvatarPath);

        var match = conversation.Match;
        ScoreText = match is null ? "—" : $"{match.Score:0.#}%";
        Subtitle = match is null
            ? "Совпадение не рассчитано"
            : $"{string.Join(" · ", match.SharedSubjects)} · {match.Score:0.#}%";

        UpdatePreview(conversation.LastMessage, conversation.LastMessage?.AuthorId == myId);
    }

    public int RequestId { get; }
    public int PartnerId { get; }
    public User Partner { get; }
    public string PartnerName { get; }
    public string PartnerEmail { get; }
    public string PartnerGroup { get; }
    public string PartnerInitials { get; }
    public Brush AvatarBrush { get; }
    public ImageBrush? Photo { get; }
    public string ScoreText { get; }
    public string Subtitle { get; }

    public string Preview
    {
        get => _preview;
        private set => Set(ref _preview, value);
    }

    public string TimeText
    {
        get => _timeText;
        private set => Set(ref _timeText, value);
    }

    /// <summary>Напарник сейчас подключён к TCP-серверу чата.</summary>
    public bool IsPartnerOnline
    {
        get => _isPartnerOnline;
        set
        {
            if (Set(ref _isPartnerOnline, value))
                OnPropertyChanged(nameof(OnlineText));
        }
    }

    public string OnlineText => IsPartnerOnline ? "в сети" : "не в сети";

    public void UpdatePreview(Message? message, bool isMine)
    {
        if (message is null)
        {
            Preview = "Сообщений пока нет";
            TimeText = string.Empty;
            return;
        }

        Preview = (isMine ? "Вы: " : string.Empty) + message.Content;
        TimeText = message.SentAt.ToLocalTime().ToString("HH:mm");
    }
}

public class MessageVm : ObservableObject
{
    private bool _delivered;

    public MessageVm(Message message, bool isMine)
    {
        Uid = message.Uid;
        Text = message.Content;
        TimeText = message.SentAt.ToLocalTime().ToString("HH:mm");
        IsMine = isMine;
        AuthorName = message.Author?.DisplayName ?? string.Empty;
        _delivered = message.Delivered;
    }

    public string Uid { get; }
    public string Text { get; }
    public string TimeText { get; }
    public string AuthorName { get; }
    public bool IsMine { get; }

    public bool Delivered
    {
        get => _delivered;
        set
        {
            if (Set(ref _delivered, value))
                OnPropertyChanged(nameof(DeliveryText));
        }
    }

    /// <summary>Статус доставки по TCP показывается только под своими сообщениями.</summary>
    public string DeliveryText => !IsMine
        ? string.Empty
        : Delivered ? "✓✓ доставлено" : "✓ отправлено · ждёт получателя";

    public Visibility DeliveryVisibility => IsMine ? Visibility.Visible : Visibility.Collapsed;
}

public class ChatViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly DispatcherTimer _typingTimer;
    private ConversationVm? _selected;
    private string _newMessage = string.Empty;
    private bool _isPartnerTyping;

    public ChatViewModel(ShellViewModel shell)
    {
        _shell = shell;
        SendCommand = new RelayCommand(Send, () => CanSend);
        MarkMeetingCommand = new RelayCommand(MarkMeeting, () => HasSelection);

        // Индикатор «печатает…» гаснет сам, если новые кадры typing не приходят.
        _typingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _typingTimer.Tick += (_, _) =>
        {
            _typingTimer.Stop();
            IsPartnerTyping = false;
        };
    }

    public ObservableCollection<ConversationVm> Conversations { get; } = new();
    public ObservableCollection<MessageVm> Messages { get; } = new();

    public RelayCommand SendCommand { get; }
    public RelayCommand MarkMeetingCommand { get; }

    private string _meetingNotice = string.Empty;
    public string MeetingNotice
    {
        get => _meetingNotice;
        private set
        {
            if (Set(ref _meetingNotice, value))
                OnPropertyChanged(nameof(HasMeetingNotice));
        }
    }

    public bool HasMeetingNotice => MeetingNotice.Length > 0;

    public event Action? ScrollToEndRequested;

    public ConversationVm? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value))
                return;

            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(IsSelectionEmpty));
            OnPropertyChanged(nameof(HasConversations));
            OnPropertyChanged(nameof(PartnerPresenceText));
            MeetingNotice = string.Empty;
            MarkMeetingCommand.RaiseCanExecuteChanged();
            SendCommand.RaiseCanExecuteChanged();
            LoadMessages();
        }
    }

    public string NewMessage
    {
        get => _newMessage;
        set
        {
            if (!Set(ref _newMessage, value))
                return;

            OnPropertyChanged(nameof(CanSend));
            SendCommand.RaiseCanExecuteChanged();

            // Сообщаем напарнику, что мы печатаем (не чаще одного кадра в 2 секунды).
            if (value.Trim().Length > 0 && Selected is not null && _shell.ChatClient.IsConnected)
                _shell.ChatClient.SendTyping(Selected.RequestId, _shell.User, Selected.PartnerEmail);
        }
    }

    public bool CanSend => NewMessage.Trim().Length > 0 && Selected is not null;

    public bool HasSelection => Selected is not null;
    public bool IsSelectionEmpty => Selected is null;
    public bool HasConversations => Conversations.Count > 0;
    public bool IsConversationsEmpty => !HasConversations;
    public string ConversationCountText => Conversations.Count.ToString();

    public bool IsPartnerTyping
    {
        get => _isPartnerTyping;
        private set
        {
            if (Set(ref _isPartnerTyping, value))
                OnPropertyChanged(nameof(TypingTextVisibility));
        }
    }

    public Visibility TypingTextVisibility => IsPartnerTyping ? Visibility.Visible : Visibility.Collapsed;

    // ---------------------------------------------------------------------
    //  Состояние TCP-соединения
    // ---------------------------------------------------------------------

    public bool IsConnected => _shell.ChatClient.IsConnected;
    public string ConnectionText => _shell.ChatClient.IsConnected
        ? $"TCP · {_shell.ChatClient.EndpointText} · онлайн"
        : $"TCP · {_shell.ChatClient.EndpointText} · нет связи";

    public string PartnerPresenceText => Selected is null
        ? string.Empty
        : _shell.ChatClient.IsOnline(Selected.PartnerEmail) ? "в сети" : "не в сети";

    /// <summary>Вызывается при изменении состояния соединения (из фонового потока).</summary>
    public void NotifyConnectionChanged()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(ConnectionText));
        OnPropertyChanged(nameof(PartnerPresenceText));
        foreach (var conversation in Conversations)
            conversation.IsPartnerOnline = _shell.ChatClient.IsOnline(conversation.PartnerEmail);
    }

    /// <summary>Список пользователей в сети изменился.</summary>
    public void NotifyPresenceChanged()
    {
        foreach (var conversation in Conversations)
            conversation.IsPartnerOnline = _shell.ChatClient.IsOnline(conversation.PartnerEmail);
        OnPropertyChanged(nameof(PartnerPresenceText));
    }

    public void Reload()
    {
        var previousId = Selected?.RequestId;

        Conversations.Clear();
        foreach (var conversation in ChatService.GetConversations(_shell.User.Id))
        {
            var vm = new ConversationVm(conversation, _shell.User.Id)
            {
                IsPartnerOnline = _shell.ChatClient.IsOnline(conversation.Partner.Email)
            };
            Conversations.Add(vm);
        }

        OnPropertyChanged(nameof(ConversationCountText));
        OnPropertyChanged(nameof(HasConversations));
        OnPropertyChanged(nameof(IsConversationsEmpty));
        OnPropertyChanged(nameof(ConnectionText));

        var keep = previousId is null
            ? null
            : Conversations.FirstOrDefault(c => c.RequestId == previousId);

        Selected = keep ?? Conversations.FirstOrDefault();

        if (Selected is null)
        {
            Messages.Clear();
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(IsSelectionEmpty));
        }
    }

    public void OpenWith(int partnerId)
    {
        var conversation = Conversations.FirstOrDefault(c => c.PartnerId == partnerId);
        if (conversation is null)
        {
            Reload();
            conversation = Conversations.FirstOrDefault(c => c.PartnerId == partnerId);
        }

        if (conversation is not null)
            Selected = conversation;
    }

    private void LoadMessages()
    {
        Messages.Clear();

        if (Selected is null)
            return;

        foreach (var message in ChatService.GetMessages(Selected.RequestId))
            Messages.Add(new MessageVm(message, message.AuthorId == _shell.User.Id));

        // Открытый диалог считается прочитанным: снимаем уведомления по этой паре.
        if (NotificationService.MarkConversationRead(_shell.User.Id, Selected.RequestId))
            _shell.RefreshNotifications();

        OnPropertyChanged(nameof(CanSend));
        MarkMeetingCommand.RaiseCanExecuteChanged();
        ScrollToEndRequested?.Invoke();
    }

    /// <summary>Записывает проведённое занятие с выбранным напарником в историю встреч (дашборд).</summary>
    private void MarkMeeting()
    {
        if (Selected is null)
            return;

        MeetingNotice = _shell.Dashboard.AddMeetingFromChat(Selected.RequestId)
            ? $"Занятие записано в историю встреч (напарник: {Selected.PartnerName}). Оцените его на дашборде."
            : "Не удалось записать занятие: заявка ещё не принята.";
    }

    private void Send()
    {
        var text = NewMessage.Trim();
        if (text.Length == 0 || Selected is null)
            return;

        var conversation = Selected;
        var saved = ChatService.Send(conversation.RequestId, _shell.User.Id, text);
        if (saved is null)
            return;

        saved.Author = _shell.User;
        NewMessage = string.Empty;
        Messages.Add(new MessageVm(saved, isMine: true));
        conversation.UpdatePreview(saved, isMine: true);
        ScrollToEndRequested?.Invoke();

        // Реальная отправка по TCP. Если получатель не в сети, сервер поставит
        // сообщение в очередь и доставит его при подключении напарника.
        _shell.ChatClient.SendChatMessage(saved, _shell.User, conversation.PartnerEmail);
        _shell.RefreshStatus();
    }

    /// <summary>Пришло сообщение от напарника по TCP.</summary>
    public void HandleIncoming(ChatFrame frame)
    {
        var saved = ChatService.SaveRemote(frame, _shell.User.Id);
        if (saved is null)
            return;

        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            var conversation = Conversations.FirstOrDefault(c => c.RequestId == saved.MatchRequestId);
            conversation?.UpdatePreview(saved, isMine: false);

            if (Selected?.RequestId == saved.MatchRequestId)
            {
                if (Messages.All(m => m.Uid != saved.Uid))
                {
                    Messages.Add(new MessageVm(saved, isMine: false));
                    ScrollToEndRequested?.Invoke();
                }

                // Сообщение пришло в открытый диалог — уведомление сразу прочитано.
                NotificationService.MarkConversationRead(_shell.User.Id, saved.MatchRequestId);
            }

            _shell.RefreshNotifications();
            _shell.RefreshStatus();
        });
    }

    /// <summary>Сервер подтвердил (или отложил) доставку нашего сообщения.</summary>
    public void HandleAck(ChatFrame frame)
    {
        if (string.IsNullOrWhiteSpace(frame.Uid) || !frame.Delivered)
            return;

        ChatService.MarkDelivered(frame.Uid);
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            var message = Messages.FirstOrDefault(m => m.Uid == frame.Uid);
            if (message is not null)
                message.Delivered = true;
        });
    }

    /// <summary>Напарник печатает сообщение.</summary>
    public void HandleTyping(ChatFrame frame)
    {
        if (frame.RequestId != Selected?.RequestId)
            return;

        IsPartnerTyping = true;
        _typingTimer.Stop();
        _typingTimer.Start();
    }

    /// <summary>После восстановления соединения досылаем сообщения, которые ещё не доставлены.</summary>
    public void ResendPending()
    {
        if (!_shell.ChatClient.IsConnected)
            return;

        foreach (var conversation in Conversations)
        {
            var partnerEmail = ChatService.GetPartnerEmail(conversation.RequestId, _shell.User.Id);
            if (partnerEmail is null)
                continue;

            foreach (var message in ChatService.GetMessages(conversation.RequestId))
            {
                if (message.AuthorId != _shell.User.Id || message.Delivered || message.Uid.Length == 0)
                    continue;

                _shell.ChatClient.SendChatMessage(message, _shell.User, partnerEmail);
            }
        }
    }
}
