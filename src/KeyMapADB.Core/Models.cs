using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace KeyMapADB.Core;

public enum DeviceState
{
    Online,
    Unauthorized,
    Offline,
    NoPermissions,
    Unknown
}

public enum ConnectionKind
{
    Usb,
    Wireless,
    Emulator,
    Unknown
}

public sealed class DeviceInfo : ObservableObject
{
    private string _serial = string.Empty;
    private string _model = string.Empty;
    private string _manufacturer = string.Empty;
    private string _androidVersion = string.Empty;
    private string _sdk = string.Empty;
    private string _rawState = "unknown";
    private DeviceState _state = DeviceState.Unknown;
    private ConnectionKind _connectionKind = ConnectionKind.Unknown;
    private int? _screenWidth;
    private int? _screenHeight;
    private int? _density;
    private string _transportId = string.Empty;

    public string Serial { get => _serial; set { if (SetProperty(ref _serial, value)) { OnPropertyChanged(nameof(DisplayName)); } } }
    public string Model { get => _model; set { if (SetProperty(ref _model, value)) { OnPropertyChanged(nameof(DisplayName)); } } }
    public string Manufacturer { get => _manufacturer; set => SetProperty(ref _manufacturer, value); }
    public string AndroidVersion { get => _androidVersion; set => SetProperty(ref _androidVersion, value); }
    public string Sdk { get => _sdk; set => SetProperty(ref _sdk, value); }
    public string RawState { get => _rawState; set => SetProperty(ref _rawState, value); }
    public DeviceState State { get => _state; set { if (SetProperty(ref _state, value)) { OnPropertyChanged(nameof(IsOnline)); OnPropertyChanged(nameof(StateText)); } } }
    public ConnectionKind ConnectionKind { get => _connectionKind; set { if (SetProperty(ref _connectionKind, value)) { OnPropertyChanged(nameof(ConnectionText)); } } }
    public int? ScreenWidth { get => _screenWidth; set { if (SetProperty(ref _screenWidth, value)) { OnPropertyChanged(nameof(ScreenText)); } } }
    public int? ScreenHeight { get => _screenHeight; set { if (SetProperty(ref _screenHeight, value)) { OnPropertyChanged(nameof(ScreenText)); } } }
    public int? Density { get => _density; set => SetProperty(ref _density, value); }
    public string TransportId { get => _transportId; set => SetProperty(ref _transportId, value); }

    public bool IsOnline => State == DeviceState.Online;

    public string DisplayName => !string.IsNullOrWhiteSpace(Model) ? Model : Serial;

    public string StateText => State switch
    {
        DeviceState.Online => "已连接",
        DeviceState.Unauthorized => "等待授权",
        DeviceState.Offline => "离线",
        DeviceState.NoPermissions => "无权限",
        _ => "未知"
    };

    public string ConnectionText => ConnectionKind switch
    {
        ConnectionKind.Usb => "USB",
        ConnectionKind.Wireless => "无线",
        ConnectionKind.Emulator => "模拟器",
        _ => "未知"
    };

    public string ScreenText => ScreenWidth is > 0 && ScreenHeight is > 0
        ? $"{ScreenWidth} × {ScreenHeight}"
        : "未知";

    [JsonIgnore]
    public string DetailText => $"{Serial}  ·  {ConnectionText}  ·  {StateText}";
}

public sealed class MappingItem : ObservableObject
{
    private string _id = Guid.NewGuid().ToString("N");
    private string _name = string.Empty;
    private int _virtualKey;
    private int _x;
    private int _y;
    private int _count = 1;
    private int _intervalMs = 100;
    private bool _enabled = true;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public int VirtualKey
    {
        get => _virtualKey;
        set
        {
            if (SetProperty(ref _virtualKey, value))
            {
                OnPropertyChanged(nameof(KeyDisplay));
                OnPropertyChanged(nameof(DetailText));
            }
        }
    }

    public int X { get => _x; set { if (SetProperty(ref _x, value)) { OnPropertyChanged(nameof(DetailText)); } } }
    public int Y { get => _y; set { if (SetProperty(ref _y, value)) { OnPropertyChanged(nameof(DetailText)); } } }
    public int Count { get => _count; set { if (SetProperty(ref _count, value)) { OnPropertyChanged(nameof(DetailText)); } } }
    public int IntervalMs { get => _intervalMs; set { if (SetProperty(ref _intervalMs, value)) { OnPropertyChanged(nameof(DetailText)); } } }
    public bool Enabled { get => _enabled; set { if (SetProperty(ref _enabled, value)) { OnPropertyChanged(nameof(DetailText)); } } }

    [JsonIgnore]
    public string KeyDisplay => KeyNames.Get(VirtualKey);

    [JsonIgnore]
    public string DetailText => $"({X}, {Y})  ·  {Count} 次  ·  间隔 {IntervalMs} ms";

    [JsonIgnore]
    public string EnabledText => Enabled ? "已启用" : "已禁用";

    public MappingItem Clone(bool newId = true) => new()
    {
        Id = newId ? Guid.NewGuid().ToString("N") : Id,
        Name = Name,
        VirtualKey = VirtualKey,
        X = X,
        Y = Y,
        Count = Count,
        IntervalMs = IntervalMs,
        Enabled = Enabled
    };
}

public sealed class MappingProfile : ObservableObject
{
    private string _id = Guid.NewGuid().ToString("N");
    private string _name = "默认方案";
    private int? _referenceWidth;
    private int? _referenceHeight;
    private string? _lastDeviceSerial;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public int? ReferenceWidth { get => _referenceWidth; set => SetProperty(ref _referenceWidth, value); }
    public int? ReferenceHeight { get => _referenceHeight; set => SetProperty(ref _referenceHeight, value); }
    public string? LastDeviceSerial { get => _lastDeviceSerial; set => SetProperty(ref _lastDeviceSerial, value); }
    public ObservableCollection<MappingItem> Mappings { get; set; } = new();

    [JsonIgnore]
    public int EnabledCount => Mappings.Count(m => m.Enabled);

    [JsonIgnore]
    public string Summary => $"{Mappings.Count} 条映射 · {EnabledCount} 条启用";

    [JsonIgnore]
    public string ReferenceText => ReferenceWidth is > 0 && ReferenceHeight is > 0
        ? $"{ReferenceWidth} × {ReferenceHeight}"
        : "未校准";

    public void RaiseSummaryChanged()
    {
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(ReferenceText));
    }

    public override string ToString() => Name;
}

public sealed class AppSettings : ObservableObject
{
    private string _adbPath = string.Empty;
    private bool _suppressMappedKeys = true;
    private bool _ignoreInjectedKeys;
    private bool _rawInputOnly;
    private bool _minimizeToTray = true;
    private bool _startMinimized;
    private bool _verboseLogging;
    private bool _killAdbOnExit = true;
    private bool _useNativeHotkeyToast = true;
    private int _minTriggerIntervalMs = 80;
    private string? _lastDeviceSerial;
    private string _hotkeyToggle = string.Empty;
    private string _hotkeyStop = string.Empty;

    /// <summary>Empty means auto-detect (bundled / PATH / Android SDK).</summary>
    public string AdbPath { get => _adbPath; set => SetProperty(ref _adbPath, value); }

    /// <summary>Swallow the mapped key so the foreground Windows app does not also react to it.</summary>
    public bool SuppressMappedKeys { get => _suppressMappedKeys; set => SetProperty(ref _suppressMappedKeys, value); }

    /// <summary>Ignore synthetic keyboard events (useful to prevent feedback loops; off by default for automation tests).</summary>
    public bool IgnoreInjectedKeys { get => _ignoreInjectedKeys; set => SetProperty(ref _ignoreInjectedKeys, value); }

    /// <summary>Read keys with Raw Input only. Works in games that block WH_KEYBOARD_LL, but cannot swallow the key.</summary>
    public bool RawInputOnly { get => _rawInputOnly; set => SetProperty(ref _rawInputOnly, value); }

    public bool MinimizeToTray { get => _minimizeToTray; set => SetProperty(ref _minimizeToTray, value); }
    public bool StartMinimized { get => _startMinimized; set => SetProperty(ref _startMinimized, value); }
    public bool VerboseLogging { get => _verboseLogging; set => SetProperty(ref _verboseLogging, value); }
    public bool KillAdbOnExit { get => _killAdbOnExit; set => SetProperty(ref _killAdbOnExit, value); }

    /// <summary>Show global-hotkey feedback through Windows notifications instead of the in-app toast.</summary>
    public bool UseNativeHotkeyToast { get => _useNativeHotkeyToast; set => SetProperty(ref _useNativeHotkeyToast, value); }

    public int MinTriggerIntervalMs { get => _minTriggerIntervalMs; set => SetProperty(ref _minTriggerIntervalMs, value); }
    public string? LastDeviceSerial { get => _lastDeviceSerial; set => SetProperty(ref _lastDeviceSerial, value); }
    public string HotkeyToggle { get => _hotkeyToggle; set => SetProperty(ref _hotkeyToggle, value); }
    public string HotkeyStop { get => _hotkeyStop; set => SetProperty(ref _hotkeyStop, value); }
}

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 1;
    public string ActiveProfileId { get; set; } = string.Empty;
    public ObservableCollection<MappingProfile> Profiles { get; set; } = new();
    public AppSettings Settings { get; set; } = new();

    public static AppConfig CreateDefault()
    {
        var profile = new MappingProfile { Name = "默认方案" };
        return new AppConfig
        {
            ActiveProfileId = profile.Id,
            Profiles = new ObservableCollection<MappingProfile> { profile }
        };
    }

    [JsonIgnore]
    public MappingProfile? ActiveProfile
        => Profiles.FirstOrDefault(p => p.Id == ActiveProfileId) ?? Profiles.FirstOrDefault();

    /// <summary>Fixes structural problems from imported or hand-edited files.</summary>
    public void Normalize()
    {
        SchemaVersion = 1;
        Settings ??= new AppSettings();
        Profiles ??= new ObservableCollection<MappingProfile>();
        if (Profiles.Count == 0)
        {
            Profiles.Add(new MappingProfile { Name = "默认方案" });
        }

        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Id) || !usedIds.Add(profile.Id))
            {
                profile.Id = Guid.NewGuid().ToString("N");
                usedIds.Add(profile.Id);
            }

            var baseName = string.IsNullOrWhiteSpace(profile.Name) ? "未命名方案" : profile.Name.Trim();
            var name = baseName;
            var suffix = 2;
            while (!usedNames.Add(name))
            {
                name = $"{baseName} ({suffix++})";
            }

            profile.Name = name;
            profile.Mappings ??= new ObservableCollection<MappingItem>();

            var usedKeys = new HashSet<int>();
            var usedMappingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mapping in profile.Mappings)
            {
                if (string.IsNullOrWhiteSpace(mapping.Id) || !usedMappingIds.Add(mapping.Id))
                {
                    mapping.Id = Guid.NewGuid().ToString("N");
                    usedMappingIds.Add(mapping.Id);
                }

                if (string.IsNullOrWhiteSpace(mapping.Name))
                {
                    mapping.Name = "未命名映射";
                }

                mapping.Count = Math.Clamp(mapping.Count, 1, 100);
                mapping.IntervalMs = Math.Clamp(mapping.IntervalMs, 0, 60_000);
                mapping.X = Math.Max(0, mapping.X);
                mapping.Y = Math.Max(0, mapping.Y);
                if (!KeyNames.IsBindable(mapping.VirtualKey))
                {
                    mapping.Enabled = false;
                }

                // Duplicate keys are ambiguous. Keep the first enabled mapping and disable the rest.
                if (mapping.Enabled && !usedKeys.Add(mapping.VirtualKey))
                {
                    mapping.Enabled = false;
                }
            }

            profile.RaiseSummaryChanged();
        }

        if (string.IsNullOrWhiteSpace(ActiveProfileId) || Profiles.All(p => p.Id != ActiveProfileId))
        {
            ActiveProfileId = Profiles[0].Id;
        }

        Settings.MinTriggerIntervalMs = Math.Clamp(Settings.MinTriggerIntervalMs, 0, 5_000);
    }
}
