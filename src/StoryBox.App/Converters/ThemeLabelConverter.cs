using System.Globalization;
using Avalonia.Data.Converters;
using StoryBox.Localization;

namespace StoryBox.Converters;

/// <summary>
/// Shows the canonical theme values ("Light", "Dark", "System") as live-localized
/// labels. The stored value never changes, so the theme service keeps working.
/// </summary>
public sealed class ThemeLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string? key = (value as string) switch
        {
            "Light" => "settings.light",
            "Dark" => "settings.dark",
            "System" => "settings.system",
            _ => null
        };

        return key is null ? value : LocalizationService.Instance.T(key);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
