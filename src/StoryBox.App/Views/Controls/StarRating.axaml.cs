using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace StoryBox.Views.Controls;

/// <summary>
/// One shared star-rating group. Empty stars are outlined; the selected rating is filled
/// with the STORYBOX bronze star colour. The control stores only the rating value, so the
/// page view model remains the single source of truth for saving and restoring reviews.
/// </summary>
public partial class StarRating : UserControl
{
    private static readonly IBrush Filled = new SolidColorBrush(Color.Parse("#C08A3E"));
    private static readonly IBrush Empty = new SolidColorBrush(Color.Parse("#88786B"));

    public static readonly StyledProperty<int> RatingProperty =
        AvaloniaProperty.Register<StarRating, int>(nameof(Rating), defaultBindingMode: BindingMode.TwoWay);

    public StarRating()
    {
        InitializeComponent();
        UpdateStars();
    }

    public int Rating
    {
        get => GetValue(RatingProperty);
        set => SetValue(RatingProperty, Math.Clamp(value, 0, 5));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RatingProperty) UpdateStars();
    }

    private void OnStarClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button && int.TryParse(button.Tag?.ToString(), out int value))
            Rating = Math.Clamp(value, 1, 5);
    }

    private void UpdateStars()
    {
        for (int index = 1; index <= 5; index++)
        {
            if (this.FindControl<TextBlock>($"Star{index}") is not { } star) continue;
            star.Text = index <= Rating ? "★" : "☆";
            star.Foreground = index <= Rating ? Filled : Empty;
        }
    }
}
