using System.Collections.ObjectModel;
using System.Windows.Media;
using BunnyApp.Models;
using BunnyApp.Mvvm;
using BunnyApp.Services;

namespace BunnyApp.ViewModels;

public class RequestRowVm
{
    public RequestRowVm(RequestsViewModel owner, MatchRequest request, User partner, User me, bool incoming)
    {
        RequestId = request.Id;
        UserId = partner.Id;
        IsIncoming = incoming;

        Name = partner.DisplayName;
        Group = string.IsNullOrWhiteSpace(partner.StudyGroup) ? "Группа не указана" : partner.StudyGroup;
        Initials = UiHelpers.Initials(partner.DisplayName);
        AvatarBrush = UiHelpers.BrushFromHex(partner.AvatarColor);
        Photo = AvatarService.CreateBrush(partner.AvatarPath);
        CreatedText = UiHelpers.TimeAgo(request.CreatedAt);

        var match = MatchEngine.Evaluate(me, partner);
        HasScore = match is not null;
        ScoreText = match is null ? "—" : $"{match.Score:0.#}%";
        ScoreBrush = match is null ? UiHelpers.BrushFromHex("#9AA1B9") : UiHelpers.ScoreBrush(match.Score);
        ScoreSoftBrush = match is null ? UiHelpers.BrushFromHex("#F0F2F8") : UiHelpers.ScoreSoftBrush(match.Score);
        SharedText = match is null || match.SharedSubjects.Count == 0
            ? "Общих предметов не найдено"
            : string.Join(" · ", match.SharedSubjects);

        var declined = request.Status == RequestStatus.Declined;
        StatusText = incoming
            ? "Хочет готовиться вместе"
            : declined ? "Заявка отклонена" : "Ожидает ответа";
        StatusBrush = incoming
            ? UiHelpers.BrushFromHex("#D98A12")
            : declined ? UiHelpers.BrushFromHex("#D64545") : UiHelpers.BrushFromHex("#6B7390");
        StatusSoftBrush = incoming
            ? UiHelpers.BrushFromHex("#FDF3E2")
            : declined ? UiHelpers.BrushFromHex("#FDECEC") : UiHelpers.BrushFromHex("#F0F2F8");

        AcceptCommand = new RelayCommand(_ => owner.Accept(this));
        DeclineCommand = new RelayCommand(_ => owner.Decline(this));
    }

    public int RequestId { get; }
    public int UserId { get; }
    public bool IsIncoming { get; }
    public string Name { get; }
    public string Group { get; }
    public string Initials { get; }
    public Brush AvatarBrush { get; }
    public ImageBrush? Photo { get; }
    public string CreatedText { get; }
    public bool HasScore { get; }
    public string ScoreText { get; }
    public Brush ScoreBrush { get; }
    public Brush ScoreSoftBrush { get; }
    public string SharedText { get; }
    public string StatusText { get; }
    public Brush StatusBrush { get; }
    public Brush StatusSoftBrush { get; }

    public RelayCommand AcceptCommand { get; }
    public RelayCommand DeclineCommand { get; }
}

public class RequestsViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;

    public RequestsViewModel(ShellViewModel shell)
    {
        _shell = shell;
    }

    public ObservableCollection<RequestRowVm> Incoming { get; } = new();
    public ObservableCollection<RequestRowVm> Outgoing { get; } = new();

    public int IncomingCount => Incoming.Count;
    public bool HasIncoming => Incoming.Count > 0;
    public bool HasOutgoing => Outgoing.Count > 0;
    public bool IsIncomingEmpty => !HasIncoming;
    public bool IsOutgoingEmpty => !HasOutgoing;
    public string OutgoingCountText => Outgoing.Count.ToString();
    public string IncomingCountText => Incoming.Count.ToString();

    public void Reload()
    {
        Incoming.Clear();
        Outgoing.Clear();

        var me = _shell.User;

        foreach (var request in RequestService.Incoming(me.Id))
        {
            if (request.Sender is not null)
                Incoming.Add(new RequestRowVm(this, request, request.Sender, me, incoming: true));
        }

        foreach (var request in RequestService.Outgoing(me.Id))
        {
            if (request.Receiver is not null)
                Outgoing.Add(new RequestRowVm(this, request, request.Receiver, me, incoming: false));
        }

        OnPropertyChanged(nameof(IncomingCount));
        OnPropertyChanged(nameof(HasIncoming));
        OnPropertyChanged(nameof(HasOutgoing));
        OnPropertyChanged(nameof(IsIncomingEmpty));
        OnPropertyChanged(nameof(IsOutgoingEmpty));
        OnPropertyChanged(nameof(OutgoingCountText));
        OnPropertyChanged(nameof(IncomingCountText));
    }

    public void Accept(RequestRowVm row)
    {
        if (!RequestService.Accept(row.RequestId, _shell.User.Id))
            return;

        _shell.RefreshAll();
        _shell.NavigateToChat(row.UserId);
    }

    public void Decline(RequestRowVm row)
    {
        if (!RequestService.Decline(row.RequestId, _shell.User.Id))
            return;

        _shell.RefreshAll();
    }
}
