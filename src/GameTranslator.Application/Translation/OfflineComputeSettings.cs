using System.ComponentModel;
using GameTranslator.Application.Abstractions;

namespace GameTranslator.Application.Translation;

public enum OfflineComputeMode { Auto, CPU, GPU }

public sealed class OfflineComputeSettings : INotifyPropertyChanged
{
    private const string Key = "translation.offline.computeMode";
    private readonly ISettingsService? settings;
    private volatile OfflineComputeMode mode;
    private string device = string.Empty;

    public OfflineComputeSettings(ISettingsService? settings = null)
    {
        this.settings = settings;
        if (Enum.TryParse<OfflineComputeMode>(settings?.GetValue<string>(Key), out var saved) && Enum.IsDefined(saved))
            mode = saved;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public OfflineComputeMode[] Modes { get; } = Enum.GetValues<OfflineComputeMode>();
    public OfflineComputeMode Mode
    {
        get => mode;
        set
        {
            if (value == mode || !Enum.IsDefined(value)) return;
            settings?.SetValue(Key, value.ToString());
            mode = value;
            PropertyChanged?.Invoke(this, new(nameof(Mode)));
        }
    }

    public string Device
    {
        get => device;
        set
        {
            if (device == value) return;
            device = value;
            PropertyChanged?.Invoke(this, new(nameof(Device)));
        }
    }
}
