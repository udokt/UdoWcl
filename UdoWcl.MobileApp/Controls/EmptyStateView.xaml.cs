namespace UdoWcl.MobileApp.Controls;

/// <summary>
/// Reusable empty-state placeholder (icon + message + optional hint) used across
/// list/collection views (Home rewards, Map stores, Transactions) so a "nothing here yet"
/// state is visually consistent and never looks like a broken/blank screen.
/// </summary>
public partial class EmptyStateView : ContentView
{
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(string), typeof(EmptyStateView), "\U0001F4ED");

    public static readonly BindableProperty MessageProperty =
        BindableProperty.Create(nameof(Message), typeof(string), typeof(EmptyStateView), string.Empty);

    public static readonly BindableProperty HintProperty =
        BindableProperty.Create(nameof(Hint), typeof(string), typeof(EmptyStateView), string.Empty);

    public static readonly BindableProperty ContainerMarginProperty =
        BindableProperty.Create(nameof(ContainerMargin), typeof(Thickness), typeof(EmptyStateView), new Thickness(0, 48, 0, 0));

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public string Hint
    {
        get => (string)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public Thickness ContainerMargin
    {
        get => (Thickness)GetValue(ContainerMarginProperty);
        set => SetValue(ContainerMarginProperty, value);
    }

    public EmptyStateView()
    {
        InitializeComponent();
    }
}
