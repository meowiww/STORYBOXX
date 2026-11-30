namespace StoryBox.Localization;

/// <summary>
/// Genres are stored in the database as stable English names. The UI shows them
/// through this helper so the Russian interface never falls back to English.
/// </summary>
public static class GenreText
{
    public static string For(string? genre)
    {
        if (string.IsNullOrWhiteSpace(genre)) return string.Empty;
        string trimmed = genre.Trim();
        string key = "genre." + trimmed.ToLowerInvariant().Replace(' ', '-');
        string translated = LocalizationService.Instance.T(key);
        return translated == key ? trimmed : translated;
    }

    public static string Line(IEnumerable<string>? genres)
    {
        if (genres is null) return string.Empty;
        return string.Join(" · ", genres.Where(g => !string.IsNullOrWhiteSpace(g)).Select(For));
    }
}
