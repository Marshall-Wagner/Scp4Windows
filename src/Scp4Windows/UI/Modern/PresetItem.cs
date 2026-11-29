using System.ComponentModel;
using System.Runtime.CompilerServices;
using Scp4Windows.Core;

namespace Scp4Windows.UI.Modern;

/// <summary>One saved preset in the Settings page list.</summary>
public sealed class PresetItem(CustomizationPreset preset) : INotifyPropertyChanged
{
    private bool _isActive;
    private long _deleteArmedUntil;

    public CustomizationPreset Preset { get; } = preset;
    public string Name => Preset.Name;
    public string Summary => Preset.Summary();

    /// <summary>The current settings are exactly this preset.</summary>
    public bool IsActive
    {
        get => _isActive;
        private set => Set(ref _isActive, value);
    }

    /// <summary>Delete takes two clicks; the first one arms it for a few seconds.</summary>
    public bool DeleteArmed => _deleteArmedUntil != 0;
    public string DeleteText => DeleteArmed ? "Click again to delete" : "Delete";

    public void Refresh(AppSettings settings, long now)
    {
        IsActive = Preset.Matches(settings);
        if (_deleteArmedUntil != 0 && now >= _deleteArmedUntil) SetDeleteArmed(false, now);
    }

    public void SetDeleteArmed(bool armed, long now)
    {
        long until = armed ? now + 4000 : 0;
        if (until == _deleteArmedUntil) return;
        _deleteArmedUntil = until;
        OnPropertyChanged(nameof(DeleteArmed));
        OnPropertyChanged(nameof(DeleteText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
