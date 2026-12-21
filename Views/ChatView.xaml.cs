using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BunnyApp.ViewModels;

namespace BunnyApp.Views;

public partial class ChatView : UserControl
{
    private ChatViewModel? _viewModel;

    public ChatView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach();
        Loaded += (_, _) => ScrollToEnd();
        Unloaded += (_, _) => Detach();
    }

    private void Attach()
    {
        Detach();

        if (DataContext is not ChatViewModel viewModel)
            return;

        _viewModel = viewModel;
        viewModel.ScrollToEndRequested += ScrollToEnd;
        viewModel.Messages.CollectionChanged += Messages_CollectionChanged;
    }

    private void Detach()
    {
        if (_viewModel is null)
            return;

        _viewModel.ScrollToEndRequested -= ScrollToEnd;
        _viewModel.Messages.CollectionChanged -= Messages_CollectionChanged;
        _viewModel = null;
    }

    private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScrollToEnd();

    private void ScrollToEnd() =>
        Dispatcher.BeginInvoke(new Action(() => MessagesScroll.ScrollToEnd()), DispatcherPriority.Background);
}
