using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace StoryBox.Localization;

/// <summary>
/// XAML helper: <c>{loc:Tr nav.home}</c> binds a text value to the live localization dictionary.
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key) => Key = key;

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]")
        {
            Source = LocalizationService.Instance,
            Mode = BindingMode.OneWay
        };
}
