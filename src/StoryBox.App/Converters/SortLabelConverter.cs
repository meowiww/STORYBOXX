using System.Globalization;
using Avalonia.Data.Converters;
using StoryBox.Localization;
using StoryBox.Models;

namespace StoryBox.Converters;

/// <summary>
/// Shows the stable sort values used by the repositories as localized labels.
/// The value itself is never changed, so filtering and ordering stay untouched.
/// </summary>
public sealed class SortLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string? sort = value as string;
        string? key = sort switch
        {
            BookSort.Popularity => "sort.popularity",
            BookSort.Rating => "sort.rating",
            BookSort.TitleAsc => "sort.titleAsc",
            BookSort.TitleDesc => "sort.titleDesc",
            BookSort.Newest => "sort.newest",
            BookSort.Oldest => "sort.oldest",
            MovieSort.ReleaseDate => "sort.releaseDate",
            _ => null
        };

        return key is null ? value : LocalizationService.Instance.T(key);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
