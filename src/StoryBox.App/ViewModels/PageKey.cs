using StoryBox.Localization;

namespace StoryBox.ViewModels;

public enum PageKey
{
    Home,
    Books,
    Movies,
    Series,
    Library,
    Bookmarks,
    History,
    Profile,
    Settings,
    Search
}

public static class PageKeyInfo
{
    public static string Label(PageKey key) => key switch
    {
        PageKey.Home => LocalizationService.Instance.T("nav.home"),
        PageKey.Books => LocalizationService.Instance.T("nav.books"),
        PageKey.Movies => LocalizationService.Instance.T("nav.movies"),
        PageKey.Series => LocalizationService.Instance.T("nav.series"),
        PageKey.Library => LocalizationService.Instance.T("nav.library"),
        PageKey.Bookmarks => LocalizationService.Instance.T("nav.bookmarks"),
        PageKey.History => LocalizationService.Instance.T("nav.history"),
        PageKey.Profile => LocalizationService.Instance.T("nav.profile"),
        PageKey.Settings => LocalizationService.Instance.T("nav.settings"),
        _ => LocalizationService.Instance.T("nav.search")
    };

    public static IReadOnlyList<PageKey> SidebarOrder { get; } =
    [
        PageKey.Home, PageKey.Books, PageKey.Movies, PageKey.Series, PageKey.Library,
        PageKey.Bookmarks, PageKey.History, PageKey.Profile, PageKey.Settings
    ];
}
