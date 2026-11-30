using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Win39.App.Controls;

[ContentProperty(nameof(CardContent))]
public partial class GlassCard : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(GlassCard),
        new PropertyMetadata(null, OnHeaderChanged));

    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle),
        typeof(string),
        typeof(GlassCard),
        new PropertyMetadata(null, OnHeaderChanged));

    public static readonly DependencyProperty HeaderActionProperty = DependencyProperty.Register(
        nameof(HeaderAction),
        typeof(object),
        typeof(GlassCard),
        new PropertyMetadata(null, OnHeaderChanged));

    public static readonly DependencyProperty CardContentProperty = DependencyProperty.Register(
        nameof(CardContent),
        typeof(object),
        typeof(GlassCard),
        new PropertyMetadata(null));

    public static readonly DependencyProperty CardPaddingProperty = DependencyProperty.Register(
        nameof(CardPadding),
        typeof(Thickness),
        typeof(GlassCard),
        new PropertyMetadata(new Thickness(16)));

    public static readonly DependencyProperty HasHeaderProperty = DependencyProperty.Register(
        nameof(HasHeader),
        typeof(bool),
        typeof(GlassCard),
        new PropertyMetadata(false));

    public GlassCard()
    {
        InitializeComponent();
    }

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Subtitle
    {
        get => (string?)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public object? HeaderAction
    {
        get => GetValue(HeaderActionProperty);
        set => SetValue(HeaderActionProperty, value);
    }

    public object? CardContent
    {
        get => GetValue(CardContentProperty);
        set => SetValue(CardContentProperty, value);
    }

    public Thickness CardPadding
    {
        get => (Thickness)GetValue(CardPaddingProperty);
        set => SetValue(CardPaddingProperty, value);
    }

    public bool HasHeader
    {
        get => (bool)GetValue(HasHeaderProperty);
        private set => SetValue(HasHeaderProperty, value);
    }

    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GlassCard card)
        {
            card.HasHeader = !string.IsNullOrWhiteSpace(card.Title)
                || !string.IsNullOrWhiteSpace(card.Subtitle)
                || card.HeaderAction is not null;
        }
    }
}
