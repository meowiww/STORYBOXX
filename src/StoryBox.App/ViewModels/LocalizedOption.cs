using CommunityToolkit.Mvvm.ComponentModel;
using StoryBox.Localization;

namespace StoryBox.ViewModels;

/// <summary>A stable filter value paired with a live-localized display label.</summary>
public sealed partial class LocalizedOption : ObservableObject
{
    public LocalizedOption(string value, string locKey)
    {
        Value = value;
        LocKey = locKey;
        _label = LocalizationService.Instance.T(locKey);
    }

    public string Value { get; }
    public string LocKey { get; }

    [ObservableProperty] private string _label;
    [ObservableProperty] private bool _isSelected;

    public void RefreshLabel() => Label = LocalizationService.Instance.T(LocKey);

    public override string ToString() => Label;
}
