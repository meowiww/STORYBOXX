using Avalonia;
using Avalonia.Controls;

namespace StoryBox.Views.Controls;

public partial class BookCard : UserControl
{
    public static readonly StyledProperty<double> CardWidthProperty =
        AvaloniaProperty.Register<BookCard, double>(nameof(CardWidth), 176);

    public static readonly StyledProperty<double> CoverHeightProperty =
        AvaloniaProperty.Register<BookCard, double>(nameof(CoverHeight), 264);

    public BookCard()
    {
        InitializeComponent();
    }

    public double CardWidth
    {
        get => GetValue(CardWidthProperty);
        set => SetValue(CardWidthProperty, value);
    }

    public double CoverHeight
    {
        get => GetValue(CoverHeightProperty);
        set => SetValue(CoverHeightProperty, value);
    }
}
