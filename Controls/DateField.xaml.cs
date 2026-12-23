using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BunnyApp.Mvvm;

namespace BunnyApp.Controls;

/// <summary>
/// Поле выбора даты в стиле приложения: кнопка с выбранной датой и всплывающий календарь
/// с переключением месяцев и годов, быстрым выбором «Сегодня» и сбросом даты.
/// </summary>
public partial class DateField : UserControl
{
    private static readonly string[] MonthFull =
    {
        "Январь", "Февраль", "Март", "Апрель", "Май", "Июнь",
        "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь"
    };

    private static readonly string[] MonthShort =
    {
        "янв.", "февр.", "мар.", "апр.", "мая", "июн.",
        "июл.", "авг.", "сент.", "окт.", "нояб.", "дек."
    };

    private static readonly string[] MonthTitle =
    {
        "Янв", "Фев", "Мар", "Апр", "Май", "Июн",
        "Июл", "Авг", "Сен", "Окт", "Ноя", "Дек"
    };

    private static readonly string[] WeekdayShort = { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };

    private const int MinTotalMonth = 12 + 1;              // февраль 1 года — сетка ещё помещается в календарь
    private const int MaxTotalMonth = 9998 * 12 + 11;      // декабрь 9998 года

    private int _viewYear = DateTime.Today.Year;
    private int _viewMonth = DateTime.Today.Month;
    private bool _showMonths;
    private Window? _hostWindow;

    public DateField()
    {
        InitializeComponent();
        UpdateSelection();
    }

    public static readonly DependencyProperty SelectedDateProperty = DependencyProperty.Register(
        nameof(SelectedDate), typeof(DateTime?), typeof(DateField),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedDateChanged));

    /// <summary>Выбранная дата; null — дата не выбрана (слот еженедельный).</summary>
    public DateTime? SelectedDate
    {
        get => (DateTime?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }

    private static void OnSelectedDateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var field = (DateField)d;
        field.UpdateSelection();
        field.RefreshView();
    }

    private static readonly DependencyPropertyKey HasSelectionPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasSelection), typeof(bool), typeof(DateField), new PropertyMetadata(false));

    public static readonly DependencyProperty HasSelectionProperty = HasSelectionPropertyKey.DependencyProperty;

    public bool HasSelection => (bool)GetValue(HasSelectionProperty);

    private static readonly DependencyPropertyKey DisplayTextPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(DisplayText), typeof(string), typeof(DateField), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DisplayTextProperty = DisplayTextPropertyKey.DependencyProperty;

    /// <summary>Дата в человекочитаемом виде: «23 дек. 2026, Ср».</summary>
    public string DisplayText => (string)GetValue(DisplayTextProperty);

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder), typeof(string), typeof(DateField), new PropertyMetadata("Выбрать дату"));

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(DateField),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsOpenChanged));

    /// <summary>Открыт ли всплывающий календарь.</summary>
    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var field = (DateField)d;
        if ((bool)e.NewValue)
        {
            field.PrepareCalendar();
            field.AttachHostWindow();
        }
        else
        {
            field.DetachHostWindow();
        }
    }

    private void AttachHostWindow()
    {
        if (_hostWindow is not null)
            return;

        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is null)
            return;

        _hostWindow.PreviewMouseDown += OnHostPreviewMouseDown;
        _hostWindow.PreviewKeyDown += OnHostPreviewKeyDown;
        _hostWindow.Deactivated += OnHostDeactivated;
        _hostWindow.LocationChanged += OnHostLocationChanged;
        _hostWindow.SizeChanged += OnHostSizeChanged;
    }

    private void DetachHostWindow()
    {
        if (_hostWindow is null)
            return;

        _hostWindow.PreviewMouseDown -= OnHostPreviewMouseDown;
        _hostWindow.PreviewKeyDown -= OnHostPreviewKeyDown;
        _hostWindow.Deactivated -= OnHostDeactivated;
        _hostWindow.LocationChanged -= OnHostLocationChanged;
        _hostWindow.SizeChanged -= OnHostSizeChanged;
        _hostWindow = null;
    }

    private void OnHostPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsOpen)
            return;

        // События из всплывающего окна календаря тоже проходят через окно приложения —
        // клики внутри календаря обрабатывают его собственные кнопки.
        if (IsInsidePopup(e.OriginalSource as DependencyObject))
            return;

        if (FieldToggle.IsMouseOver)
        {
            // Клик по крестику обрабатывает сама кнопка сброса; остальной клик по полю просто закрывает календарь.
            if (InlineClear.IsMouseOver)
                return;

            SetCurrentValue(IsOpenProperty, false);
            e.Handled = true;
            return;
        }

        SetCurrentValue(IsOpenProperty, false);
    }

    private bool IsInsidePopup(DependencyObject? source)
    {
        if (CalPopup.Child is not DependencyObject root)
            return false;

        while (source is not null)
        {
            if (ReferenceEquals(source, root))
                return true;

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private void OnHostPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsOpen || e.Key != Key.Escape)
            return;

        SetCurrentValue(IsOpenProperty, false);
        e.Handled = true;
    }

    private void OnHostDeactivated(object? sender, EventArgs e)
    {
        // Клик по самому календарю активирует его всплывающее окно и деактивирует главное —
        // в этом случае календарь закрывать не нужно.
        if (CalPopup.Child is FrameworkElement popupContent && popupContent.IsMouseOver)
            return;

        SetCurrentValue(IsOpenProperty, false);
    }

    private void OnHostLocationChanged(object? sender, EventArgs e) => SetCurrentValue(IsOpenProperty, false);

    private void OnHostSizeChanged(object sender, SizeChangedEventArgs e) => SetCurrentValue(IsOpenProperty, false);

    private void UpdateSelection()
    {
        var date = SelectedDate?.Date;
        SetValue(HasSelectionPropertyKey, date is not null);
        SetValue(DisplayTextPropertyKey, date is { } d ? FormatDate(d) : string.Empty);
    }

    private static string FormatDate(DateTime date)
        => $"{date.Day} {MonthShort[date.Month - 1]} {date.Year}, {WeekdayShort[DayIndex(date)]}";

    /// <summary>Индекс дня недели с понедельника: 0 — Пн, 6 — Вс.</summary>
    private static int DayIndex(DateTime date) => ((int)date.DayOfWeek + 6) % 7;

    private void PrepareCalendar()
    {
        var anchor = (SelectedDate ?? DateTime.Today).Date;
        _viewYear = anchor.Year;
        _viewMonth = anchor.Month;
        _showMonths = false;
        RefreshView();
    }

    private void RefreshView()
    {
        if (TitleText is null)
            return;

        if (_showMonths)
        {
            TitleText.Text = _viewYear.ToString();
            TitleChevron.Text = "\uE70E";
            PrevButton.ToolTip = "Предыдущий год";
            NextButton.ToolTip = "Следующий год";
            DaysPanel.Visibility = Visibility.Collapsed;
            MonthsItems.Visibility = Visibility.Visible;
            BuildMonths();
        }
        else
        {
            TitleText.Text = $"{MonthFull[_viewMonth - 1]} {_viewYear}";
            TitleChevron.Text = "\uE70D";
            PrevButton.ToolTip = "Предыдущий месяц";
            NextButton.ToolTip = "Следующий месяц";
            DaysPanel.Visibility = Visibility.Visible;
            MonthsItems.Visibility = Visibility.Collapsed;
            BuildDays();
        }
    }

    private void BuildDays()
    {
        var today = DateTime.Today;
        var selected = SelectedDate?.Date;
        var first = new DateTime(_viewYear, _viewMonth, 1);
        var start = first.AddDays(-DayIndex(first));
        var days = new List<CalendarDay>(42);

        for (var i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            days.Add(new CalendarDay
            {
                Day = date.Day.ToString(),
                IsCurrentMonth = date.Month == _viewMonth && date.Year == _viewYear,
                IsToday = date == today,
                IsSelected = selected == date,
                IsWeekend = DayIndex(date) >= 5,
                SelectCommand = new RelayCommand(_ => SelectDate(date))
            });
        }

        DaysItems.ItemsSource = days;
    }

    private void BuildMonths()
    {
        var anchor = (SelectedDate ?? DateTime.Today).Date;
        var months = new List<CalendarMonth>(12);

        for (var month = 1; month <= 12; month++)
        {
            var value = month;
            months.Add(new CalendarMonth
            {
                Title = MonthTitle[month - 1],
                IsCurrent = anchor.Year == _viewYear && anchor.Month == month,
                SelectCommand = new RelayCommand(_ => PickMonth(value))
            });
        }

        MonthsItems.ItemsSource = months;
    }

    private void SelectDate(DateTime date)
    {
        SetCurrentValue(SelectedDateProperty, date.Date);
        SetCurrentValue(IsOpenProperty, false);
    }

    private void PickMonth(int month)
    {
        _viewMonth = month;
        _showMonths = false;
        RefreshView();
    }

    private void MoveView(int delta)
    {
        if (_showMonths)
        {
            _viewYear = Math.Clamp(_viewYear + delta, 1, 9998);
        }
        else
        {
            var total = _viewYear * 12 + (_viewMonth - 1) + delta;
            total = Math.Clamp(total, MinTotalMonth, MaxTotalMonth);
            _viewYear = total / 12;
            _viewMonth = total % 12 + 1;
        }

        RefreshView();
    }

    private void OnPrevClick(object sender, RoutedEventArgs e) => MoveView(-1);

    private void OnNextClick(object sender, RoutedEventArgs e) => MoveView(1);

    private void OnTitleClick(object sender, RoutedEventArgs e)
    {
        _showMonths = !_showMonths;
        RefreshView();
    }

    private void OnTodayClick(object sender, RoutedEventArgs e) => SelectDate(DateTime.Today);

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        SetCurrentValue(SelectedDateProperty, null);
        SetCurrentValue(IsOpenProperty, false);
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        DetachHostWindow();
        if (IsOpen)
            SetCurrentValue(IsOpenProperty, false);
    }
}

/// <summary>Ячейка дня в сетке календаря.</summary>
public sealed class CalendarDay
{
    public string Day { get; init; } = string.Empty;
    public bool IsCurrentMonth { get; init; }
    public bool IsToday { get; init; }
    public bool IsSelected { get; init; }
    public bool IsWeekend { get; init; }
    public ICommand? SelectCommand { get; init; }
}

/// <summary>Месяц в режиме выбора месяца.</summary>
public sealed class CalendarMonth
{
    public string Title { get; init; } = string.Empty;
    public bool IsCurrent { get; init; }
    public ICommand? SelectCommand { get; init; }
}
