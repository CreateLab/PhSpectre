using CommunityToolkit.Mvvm.ComponentModel;
using PhSpectre.Services.Raw;

namespace PhSpectre.Avalonia.ViewModels;

public partial class SettingsViewModel
{
    [ObservableProperty] private bool _developRaw;

    public bool RawDevelopAvailable => RawDevelopment.IsAvailable;

    partial void OnDevelopRawChanged(bool value) => RawDevelopment.Enabled = value;
}
