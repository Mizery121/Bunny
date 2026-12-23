using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BunnyApp.Controls;

/// <summary>
/// Круглый аватар пользователя: инициалы на цветном фоне и (при наличии) фотография поверх.
/// Если <see cref="Photo"/> равен null, показывается цветной круг с инициалами.
/// </summary>
public partial class AvatarView : UserControl
{
    public static readonly DependencyProperty DiameterProperty = DependencyProperty.Register(
        nameof(Diameter), typeof(double), typeof(AvatarView),
        new PropertyMetadata(40.0, OnDiameterChanged));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(AvatarView),
        new PropertyMetadata(new CornerRadius(20)));

    public static readonly DependencyProperty InitialsFontSizeProperty = DependencyProperty.Register(
        nameof(InitialsFontSize), typeof(double), typeof(AvatarView),
        new PropertyMetadata(14.0));

    public static readonly DependencyProperty InitialsProperty = DependencyProperty.Register(
        nameof(Initials), typeof(string), typeof(AvatarView),
        new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty AvatarBrushProperty = DependencyProperty.Register(
        nameof(AvatarBrush), typeof(Brush), typeof(AvatarView),
        new PropertyMetadata(null));

    public static readonly DependencyProperty PhotoProperty = DependencyProperty.Register(
        nameof(Photo), typeof(ImageBrush), typeof(AvatarView),
        new PropertyMetadata(null));

    public AvatarView()
    {
        InitializeComponent();
    }

    public double Diameter
    {
        get => (double)GetValue(DiameterProperty);
        set => SetValue(DiameterProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public double InitialsFontSize
    {
        get => (double)GetValue(InitialsFontSizeProperty);
        set => SetValue(InitialsFontSizeProperty, value);
    }

    public string Initials
    {
        get => (string)GetValue(InitialsProperty);
        set => SetValue(InitialsProperty, value);
    }

    public Brush? AvatarBrush
    {
        get => (Brush?)GetValue(AvatarBrushProperty);
        set => SetValue(AvatarBrushProperty, value);
    }

    public ImageBrush? Photo
    {
        get => (ImageBrush?)GetValue(PhotoProperty);
        set => SetValue(PhotoProperty, value);
    }

    private static void OnDiameterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AvatarView view && e.NewValue is double diameter)
            view.CornerRadius = new CornerRadius(diameter / 2.0);
    }
}
