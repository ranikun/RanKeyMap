using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KeyMapADB.Core;
using KeyMapADB.Dialogs;
using KeyMapADB.Services;
using KeyMapADB.ViewModels;
using Microsoft.Win32;

namespace KeyMapADB;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>Per-operation result, so concurrent hotkey actions never share toast state.</summary>
public sealed record HotkeyResult(string Message, ToastKind Kind);

public sealed class MainViewModel : ObservableObject, IAsyncDisposable
{
    private readonly ConfigService _configService;
    private readonly AdbService _adb;
    private readonly OrderedKeyboardEventDispatcher _inputEvents;
    private readonly KeyboardHookService _hook;
    private readonly RawKeyboardInputService _rawKeyboard;
    private readonly ConcurrentDictionary<int, long> _lastInputTicks = new();
    private readonly MappingRunner _runner;
    private readonly LogService _log;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly object _suppressLock = new();
    private readonly HashSet<string> _hydrating = new(StringComparer.OrdinalIgnoreCase);
    private AppConfig _config;
    private MappingProfile? _selectedProfile;
    private DeviceInfo? _selectedDevice;
    private BitmapSource? _screenshot;
    private byte[]? _screenshotBytes;
    private string? _screenshotSerial;
    private int _screenshotWidth;
    private int _screenshotHeight;
    private DateTime _screenshotTime;
    private HashSet<int> _suppressKeys = new();
    private TaskCompletionSource<KeyCaptureResult>? _captureSource;
    private bool _savePending;
    private bool _initialized;
    private bool _disposed;
    private bool _isBusy;
    private bool _isScanningLan;
    private string _lanScanStatus = "点击“扫描局域网”查找同一 Wi-Fi 下开启无线调试的设备。";
    private string _busyText = string.Empty;
    private string _statusText = "就绪";
    private string _toastMessage = string.Empty;
    private bool _toastVisible;
    private Brush _toastBrush = Brushes.Transparent;
    private int _triggerCount;
    private int _toastSequence;
    private int _screenshotVersion;
    private ToastKind _toastKind = ToastKind.Info;
    private string _lastTriggerText = "尚无触发";
    private string _lastTriggerDetail = "按下已绑定按键后，这里会显示结果。";
    private RunnerState _runState = RunnerState.Stopped;

    public MainViewModel()
    {
        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADBKeyMap");
        _log = new LogService(Dispatcher.CurrentDispatcher, appData);
        _log.Verbose = false;
        _configService = new ConfigService(appData, _log);
        _config = _configService.Load();
        _log.Verbose = _config.Settings.VerboseLogging;
        _adb = new AdbService(_log);
        _runner = new MappingRunner(_adb, _log);
        Editor = new MappingEditorViewModel();
        _dispatcher = Dispatcher.CurrentDispatcher;
        _inputEvents = new OrderedKeyboardEventDispatcher();
        _hook = new KeyboardHookService(_inputEvents);
        _rawKeyboard = new RawKeyboardInputService(_inputEvents);

        Profiles = _config.Profiles;
        Logs = _log.Entries;
        LogDirectory = _log.LogDirectory;
        ConfigDirectory = _configService.BaseDirectory;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _saveTimer.Tick += (_, _) => FlushSave();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastVisible = false;
        };

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _pollTimer.Tick += async (_, _) => await RefreshDevicesAsync(silent: true);

        Commands = new AppCommands(this);
        _hook.ShouldSuppress = ShouldSuppress;
        _inputEvents.KeyDown += OnOrderedKeyDown;
        _inputEvents.EventsDropped += count =>
            _dispatcher.BeginInvoke(() =>
                _log.Log(LogLevel.Warning, $"键盘事件队列已满，已丢弃 {count} 个事件。"));
        _runner.StateChanged += (_, state) => _dispatcher.BeginInvoke(() => ApplyRunnerState(state));
        _runner.Completed += (_, result) => _dispatcher.BeginInvoke(() => OnTriggerCompleted(result));
        _config.Settings.PropertyChanged += SettingsOnPropertyChanged;

        foreach (var profile in _config.Profiles)
        {
            AttachProfile(profile);
        }

        Profiles.CollectionChanged += ProfilesOnCollectionChanged;

        _selectedProfile = _config.ActiveProfile;
        if (_selectedProfile is not null)
        {
            _config.ActiveProfileId = _selectedProfile.Id;
        }

        _selectedDevice = null;
        UpdateSuppressKeys();
        _log.Log(LogLevel.Info, "ADB KeyMap 已启动。");
        _log.Log(LogLevel.Info, $"配置文件：{_configService.ConfigPath}");
    }

    public AppCommands Commands { get; }
    public MappingEditorViewModel Editor { get; }
    public ObservableCollection<MappingProfile> Profiles { get; }
    public ObservableCollection<LogEntry> Logs { get; }
    public AppSettings Settings => _config.Settings;
    public string ConfigPath => _configService.ConfigPath;
    public string ConfigDirectory { get; }
    public string LogDirectory { get; }
    public string VersionText => "2.1.2";
    public string BuildText => ".NET 8 · WebView2 · Arco Design";

    public event EventHandler<string>? NavigationRequested;

    /// <summary>True when the mapping keyboard hook is available to forward hotkeys.</summary>
    public event Action<bool>? KeyboardHookStateChanged;

    public string CurrentPage { get; private set; } = "device";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
            }
        }
    }

    public bool IsNotBusy => !IsBusy;

    public string BusyText { get => _busyText; private set => SetProperty(ref _busyText, value); }

    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }

    public string AdbPathDisplay => _adb.IsConfigured ? _adb.AdbPath : "未找到 adb.exe";
    public string AdbVersionDisplay => _adb.IsConfigured ? _adb.VersionText : "ADB 未就绪";
    public bool IsElevated => ElevationService.IsElevated;
    public bool IsNotElevated => !IsElevated;
    public string ElevationText => IsElevated ? "管理员权限" : "标准权限";
    public string AdbSourceDisplay => string.IsNullOrWhiteSpace(_adb.SourceText) ? "请安装 Android Platform-Tools" : _adb.SourceText;
    public bool AdbReady => _adb.IsConfigured;

    public MappingProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (!SetProperty(ref _selectedProfile, value))
            {
                return;
            }

            if (value is not null)
            {
                _config.ActiveProfileId = value.Id;
            }

            OnPropertyChanged(nameof(ProfileSummary));
            OnPropertyChanged(nameof(HasEnabledMappings));
            OnPropertyChanged(nameof(ReferenceText));
            UpdateSuppressKeys();
            UpdateStatusText();
            ScheduleSave();
        }
    }

    public string ProfileSummary => SelectedProfile?.Summary ?? "无映射方案";
    public bool HasEnabledMappings => SelectedProfile?.Mappings.Any(m => m.Enabled) == true;

    public DeviceInfo? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (!SetProperty(ref _selectedDevice, value))
            {
                return;
            }

            if (_screenshot is not null &&
                (value is null || !string.Equals(_screenshotSerial, value.Serial, StringComparison.OrdinalIgnoreCase)))
            {
                ClearScreenshot("设备已切换，原有截图已清除，请重新截图校准坐标。");
            }

            Settings.LastDeviceSerial = value?.Serial;
            if (value is not null && SelectedProfile is not null)
            {
                SelectedProfile.LastDeviceSerial = value.Serial;
            }

            OnPropertyChanged(nameof(SelectedDeviceOnline));
            OnPropertyChanged(nameof(DeviceScreenText));
            OnPropertyChanged(nameof(DeviceSummaryText));
            OnPropertyChanged(nameof(ReferenceText));
            OnPropertyChanged(nameof(ResolutionMismatch));
            UpdateStatusText();
        }
    }

    public bool SelectedDeviceOnline => SelectedDevice?.IsOnline == true;
    public string DeviceScreenText => SelectedDevice?.ScreenText ?? "未知";
    public string DeviceSummaryText => SelectedDevice is null
        ? "尚未选择设备"
        : $"{SelectedDevice.DisplayName} · {SelectedDevice.ConnectionText} · {SelectedDevice.StateText}";

    public RunnerState RunState
    {
        get => _runState;
        private set
        {
            if (!SetProperty(ref _runState, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsPaused));
            OnPropertyChanged(nameof(IsStopped));
            OnPropertyChanged(nameof(RunStateTitle));
            OnPropertyChanged(nameof(RunStateDescription));
            OnPropertyChanged(nameof(RunStateBrush));
            OnPropertyChanged(nameof(StartButtonText));
            UpdateStatusText();
        }
    }

    public bool IsRunning => RunState == RunnerState.Running;
    public bool IsPaused => RunState == RunnerState.Paused;
    public bool IsStopped => RunState == RunnerState.Stopped;
    public string StartButtonText => RunState == RunnerState.Paused ? "继续监听" : "开始监听";

    public string RunStateTitle => RunState switch
    {
        RunnerState.Running => "正在监听",
        RunnerState.Paused => "已暂停",
        _ => "未启动"
    };

    public string RunStateDescription => RunState switch
    {
        RunnerState.Running => "全局键盘钩子已启用，按下的映射键会立即发送到 Android 设备。",
        RunnerState.Paused => "钩子仍保留，但不会触发新的点击；可随时继续。",
        _ => "选择设备与映射方案后启动。程序最小化或隐藏到托盘时仍会工作。"
    };

    public Brush RunStateBrush => (Brush)(Application.Current.TryFindResource(
        RunState switch
        {
            RunnerState.Running => "SuccessBrush",
            RunnerState.Paused => "WarningBrush",
            _ => "TextMutedBrush"
        }) ?? Brushes.Gray);

    public int TriggerCount { get => _triggerCount; private set => SetProperty(ref _triggerCount, value); }
    public int ToastSequence { get => _toastSequence; private set => SetProperty(ref _toastSequence, value); }
    public ToastKind ToastKind => _toastKind;
    public int ScreenshotVersion { get => _screenshotVersion; private set => SetProperty(ref _screenshotVersion, value); }
    public byte[]? ScreenshotBytes => _screenshotBytes;
    public string? ScreenshotSerial => _screenshotSerial;
    public string LastTriggerText { get => _lastTriggerText; private set => SetProperty(ref _lastTriggerText, value); }
    public string LastTriggerDetail { get => _lastTriggerDetail; private set => SetProperty(ref _lastTriggerDetail, value); }

    public BitmapSource? Screenshot
    {
        get => _screenshot;
        private set
        {
            if (SetProperty(ref _screenshot, value))
            {
                OnPropertyChanged(nameof(HasScreenshot));
                OnPropertyChanged(nameof(ScreenshotInfo));
                OnPropertyChanged(nameof(ResolutionMismatch));
            }
        }
    }

    public bool HasScreenshot => Screenshot is not null;
    public int ScreenshotWidth => _screenshotWidth;
    public int ScreenshotHeight => _screenshotHeight;
    public string ScreenshotInfo => Screenshot is null
        ? "尚未截取屏幕"
        : $"{_screenshotWidth} × {_screenshotHeight} · {_screenshotTime:HH:mm:ss}" +
          (SelectedDevice is null ? string.Empty : $" · {SelectedDevice.DisplayName}");

    public string ReferenceText => SelectedProfile?.ReferenceText ?? "未校准";

    public string ResolutionMismatch
    {
        get
        {
            var profile = SelectedProfile;
            if (profile?.ReferenceWidth is not > 0 || profile.ReferenceHeight is not > 0)
            {
                return string.Empty;
            }

            var currentWidth = Screenshot is not null ? _screenshotWidth : SelectedDevice?.ScreenWidth;
            var currentHeight = Screenshot is not null ? _screenshotHeight : SelectedDevice?.ScreenHeight;
            if (currentWidth is null || currentHeight is null)
            {
                return string.Empty;
            }

            return currentWidth == profile.ReferenceWidth && currentHeight == profile.ReferenceHeight
                ? string.Empty
                : $"当前屏幕 {currentWidth}×{currentHeight} 与方案校准尺寸 {profile.ReferenceWidth}×{profile.ReferenceHeight} 不同。可重新取点，或按比例换算。";
        }
    }

    public string ToastMessage { get => _toastMessage; private set => SetProperty(ref _toastMessage, value); }
    public bool ToastVisible { get => _toastVisible; private set => SetProperty(ref _toastVisible, value); }
    public Brush ToastBrush { get => _toastBrush; private set => SetProperty(ref _toastBrush, value); }

    public async Task InitializeAsync(bool autostart, bool startMinimized)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await ConfigureAdbAsync(showToast: false);
        await RefreshDevicesAsync(silent: true);
        _pollTimer.Start();

        if (startMinimized)
        {
            _log.Log(LogLevel.Info, "已按参数最小化启动。");
        }

        if (autostart)
        {
            await StartListeningAsync();
        }
    }

    public void Navigate(string page)
    {
        if (page == "editor" && Editor.VirtualKey == 0 && string.IsNullOrWhiteSpace(Editor.Name))
        {
            Editor.LoadNew(SelectedProfile);
        }

        CurrentPage = page;
        OnPropertyChanged(nameof(CurrentPage));
        NavigationRequested?.Invoke(this, page);
    }

    public void SetHotkeyHandler(Func<int, bool, bool>? handler)
    {
        _hook.HotkeyHandler = handler;
    }

    private HotkeyResult Notify(string message, ToastKind kind, bool showToast)
    {
        if (showToast)
        {
            ShowToast(message, kind);
        }

        return new HotkeyResult(message, kind);
    }

    public void ShowToast(string message, ToastKind kind = ToastKind.Info)
    {
        ToastMessage = message;
        _toastKind = kind;
        OnPropertyChanged(nameof(ToastKind));
        ToastBrush = (Brush)(Application.Current.TryFindResource(kind switch
        {
            ToastKind.Success => "SuccessBrush",
            ToastKind.Warning => "WarningBrush",
            ToastKind.Error => "DangerBrush",
            _ => "AccentBrush"
        }) ?? Brushes.Gray);

        ToastSequence++;
        ToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private async Task ConfigureAdbAsync(bool showToast)
    {
        IsBusy = true;
        BusyText = "正在检测 ADB…";
        try
        {
            var ok = await _adb.ConfigureAsync(Settings.AdbPath);
            OnPropertyChanged(nameof(AdbPathDisplay));
            OnPropertyChanged(nameof(AdbVersionDisplay));
            OnPropertyChanged(nameof(AdbSourceDisplay));
            OnPropertyChanged(nameof(AdbReady));
            if (showToast)
            {
                ShowToast(ok ? "ADB 已就绪" : "未找到可用的 adb.exe", ok ? ToastKind.Success : ToastKind.Error);
            }
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
            UpdateStatusText();
        }
    }

    public async Task RefreshDevicesAsync(bool silent = false)
    {
        if (!await _refreshGate.WaitAsync(0))
        {
            return;
        }

        try
        {
            if (!_adb.IsConfigured)
            {
                var configured = await _adb.ConfigureAsync(Settings.AdbPath);
                OnPropertyChanged(nameof(AdbPathDisplay));
                OnPropertyChanged(nameof(AdbVersionDisplay));
                OnPropertyChanged(nameof(AdbSourceDisplay));
                OnPropertyChanged(nameof(AdbReady));
                if (!configured)
                {
                    UpdateStatusText();
                    return;
                }
            }

            var snapshots = await _adb.GetDevicesAsync();
            var previousSerial = SelectedDevice?.Serial;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var snapshot in snapshots)
            {
                seen.Add(snapshot.Serial);
                var device = Devices.FirstOrDefault(d => d.Serial.Equals(snapshot.Serial, StringComparison.OrdinalIgnoreCase));
                if (device is null)
                {
                    device = new DeviceInfo { Serial = snapshot.Serial };
                    Devices.Add(device);
                }

                device.RawState = snapshot.RawState;
                device.State = snapshot.State;
                device.ConnectionKind = snapshot.ConnectionKind;
                device.TransportId = snapshot.TransportId;
                if (!string.IsNullOrWhiteSpace(snapshot.Model))
                {
                    device.Model = snapshot.Model;
                }

                if (device.IsOnline && (device.ScreenWidth is null || string.IsNullOrWhiteSpace(device.AndroidVersion)))
                {
                    _ = HydrateDeviceAsync(device);
                }
            }

            foreach (var stale in Devices.Where(d => !seen.Contains(d.Serial)).ToList())
            {
                Devices.Remove(stale);
            }

            if (SelectedDevice is null || !Devices.Contains(SelectedDevice))
            {
                SelectedDevice = Devices.FirstOrDefault(d =>
                                     string.Equals(d.Serial, Settings.LastDeviceSerial, StringComparison.OrdinalIgnoreCase))
                                 ?? Devices.FirstOrDefault(d => d.IsOnline)
                                 ?? Devices.FirstOrDefault();
            }

            if (RunState != RunnerState.Stopped &&
                (SelectedDevice is null || !SelectedDevice.IsOnline || SelectedDevice.Serial != previousSerial))
            {
                _runner.Pause();
                ShowToast("目标设备已断开或切换，监听已暂停。", ToastKind.Warning);
            }

            if (RunState == RunnerState.Running && SelectedDevice is { IsOnline: true } activeDevice)
            {
                var (width, height) = await _adb.GetCurrentDisplaySizeAsync(activeDevice.Serial);
                if (width is > 0 && height is > 0)
                {
                    activeDevice.ScreenWidth = width;
                    activeDevice.ScreenHeight = height;
                    if (_runner.ScreenWidth != width || _runner.ScreenHeight != height)
                    {
                        _runner.Pause();
                        _log.Log(LogLevel.Warning,
                            $"检测到屏幕尺寸变化：{_runner.ScreenWidth}×{_runner.ScreenHeight} → {width}×{height}，已暂停监听。");
                        ShowToast(
                            $"屏幕方向/分辨率已变化（当前 {width}×{height}），监听已暂停。请重新截图校准后继续。",
                            ToastKind.Warning);
                    }
                }
            }

            OnPropertyChanged(nameof(DeviceSummaryText));
            OnPropertyChanged(nameof(DeviceScreenText));
            OnPropertyChanged(nameof(SelectedDeviceOnline));
            UpdateStatusText();
            if (!silent && Devices.Count == 0)
            {
                ShowToast("未检测到设备。请连接 USB 并授权 USB 调试，或使用无线调试。", ToastKind.Warning);
            }
        }
        catch (Exception ex) when (!silent)
        {
            _log.Log(LogLevel.Error, $"刷新设备失败：{ex.Message}");
            ShowToast("刷新设备失败，请检查 ADB。", ToastKind.Error);
        }
        catch
        {
            // A background poll failure is already logged by AdbService.
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public ObservableCollection<DeviceInfo> Devices { get; } = new();
    public ObservableCollection<LanDeviceCandidate> LanCandidates { get; } = new();

    public bool IsScanningLan
    {
        get => _isScanningLan;
        private set
        {
            if (SetProperty(ref _isScanningLan, value))
            {
                OnPropertyChanged(nameof(IsNotScanningLan));
            }
        }
    }

    public bool IsNotScanningLan => !IsScanningLan;

    public string LanScanStatus
    {
        get => _lanScanStatus;
        private set => SetProperty(ref _lanScanStatus, value);
    }

    private async Task HydrateDeviceAsync(DeviceInfo device)
    {
        lock (_hydrating)
        {
            if (!_hydrating.Add(device.Serial))
            {
                return;
            }
        }

        try
        {
            var details = await _adb.QueryDetailsAsync(device.Serial);
            await _dispatcher.InvokeAsync(() =>
            {
                if (!Devices.Contains(device))
                {
                    return;
                }

                device.Manufacturer = details.Manufacturer;
                if (!string.IsNullOrWhiteSpace(details.Model))
                {
                    device.Model = details.Model;
                }

                device.AndroidVersion = details.AndroidVersion;
                device.Sdk = details.Sdk;
                device.ScreenWidth = details.ScreenWidth;
                device.ScreenHeight = details.ScreenHeight;
                device.Density = details.Density;
                OnPropertyChanged(nameof(DeviceSummaryText));
                OnPropertyChanged(nameof(DeviceScreenText));
                OnPropertyChanged(nameof(ResolutionMismatch));
                UpdateStatusText();
            });
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Debug, $"读取设备详情失败：{ex.Message}");
        }
        finally
        {
            lock (_hydrating)
            {
                _hydrating.Remove(device.Serial);
            }
        }
    }

    public async Task CaptureScreenshotAsync()
    {
        if (SelectedDevice is null || !SelectedDevice.IsOnline)
        {
            ShowToast("请先连接并选择一台在线设备。", ToastKind.Warning);
            return;
        }

        IsBusy = true;
        BusyText = "正在截取 Android 屏幕…";
        try
        {
            var serial = SelectedDevice.Serial;
            var (bytes, width, height) = await _adb.ScreenshotAsync(serial);
            var image = new BitmapImage();
            using (var stream = new MemoryStream(bytes))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
            }

            image.Freeze();
            _screenshotBytes = bytes;
            _screenshotSerial = serial;
            _screenshotWidth = width;
            _screenshotHeight = height;
            _screenshotTime = DateTime.Now;
            Screenshot = image;
            ScreenshotVersion++;
            if (SelectedDevice is not null)
            {
                SelectedDevice.ScreenWidth = width;
                SelectedDevice.ScreenHeight = height;
            }

            OnPropertyChanged(nameof(ScreenshotInfo));
            OnPropertyChanged(nameof(ResolutionMismatch));

            if (SelectedProfile is not null)
            {
                SelectedProfile.ReferenceWidth ??= width;
                SelectedProfile.ReferenceHeight ??= height;
                SelectedProfile.LastDeviceSerial = serial;
                SelectedProfile.RaiseSummaryChanged();
            }

            _log.Log(LogLevel.Success, $"已截取屏幕：{width}×{height}（{bytes.Length / 1024} KB）。");
            ShowToast("截图已就绪，点击画面选择坐标。", ToastKind.Success);
            UpdateStatusText();
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Error, $"截图失败：{ex.Message}");
            ShowToast("截图失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    public void SaveScreenshot(string path)
    {
        if (_screenshotBytes is null)
        {
            ShowToast("当前没有可保存的截图。", ToastKind.Warning);
            return;
        }

        File.WriteAllBytes(path, _screenshotBytes);
        _log.Log(LogLevel.Success, $"截图已保存：{path}");
        ShowToast("截图已保存。", ToastKind.Success);
    }

    private void ClearScreenshot(string reason)
    {
        if (_screenshot is null)
        {
            return;
        }

        _screenshotBytes = null;
        _screenshotSerial = null;
        _screenshotWidth = 0;
        _screenshotHeight = 0;
        Screenshot = null;
        ScreenshotVersion++;
        OnPropertyChanged(nameof(ScreenshotInfo));
        OnPropertyChanged(nameof(ResolutionMismatch));
        _log.Log(LogLevel.Info, reason);
        ShowToast(reason, ToastKind.Info);
    }

    public void BeginAddMapping()
    {
        Editor.LoadNew(SelectedProfile);
        Navigate("editor");
    }

    /// <summary>Initializes an empty editor when the user opens the editor nav directly.</summary>
    public void EnsureEditor()
    {
        if (string.IsNullOrWhiteSpace(Editor.Name) &&
            string.IsNullOrWhiteSpace(Editor.EditingId) &&
            Editor.VirtualKey == 0)
        {
            Editor.LoadNew(SelectedProfile);
        }
    }

    public void BeginEditMapping(MappingItem mapping)
    {
        Editor.Load(mapping);
        Navigate("editor");
    }

    public void DeleteMappingWithoutConfirm(MappingItem mapping)
    {
        if (SelectedProfile is null)
        {
            return;
        }

        SelectedProfile.Mappings.Remove(mapping);
        SelectedProfile.RaiseSummaryChanged();
        UpdateSuppressKeys();
        ScheduleSave();
        _log.Log(LogLevel.Info, $"已删除映射：{mapping.Name}");
        ShowToast("映射已删除。", ToastKind.Success);
    }

    public void SetMappingEnabled(MappingItem mapping, bool enabled)
    {
        mapping.Enabled = enabled;
        SelectedProfile?.RaiseSummaryChanged();
        UpdateSuppressKeys();
        ScheduleSave();
        _log.Log(LogLevel.Info, $"映射“{mapping.Name}”已{(enabled ? "启用" : "禁用")}。");
    }

    public async Task DeleteMappingAsync(MappingItem mapping)
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var confirmed = await DialogService.ConfirmAsync(
            "删除映射",
            $"确定删除“{mapping.Name}”（{mapping.KeyDisplay}）吗？",
            "删除",
            danger: true);
        if (!confirmed)
        {
            return;
        }

        DeleteMappingWithoutConfirm(mapping);
    }

    public void SaveEditorMapping()
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            ShowToast("请先创建一个映射方案。", ToastKind.Warning);
            return;
        }

        var width = Screenshot is not null ? _screenshotWidth : SelectedDevice?.ScreenWidth;
        var height = Screenshot is not null ? _screenshotHeight : SelectedDevice?.ScreenHeight;
        if (!Editor.TryBuild(profile, width, height, out var built) || built is null)
        {
            return;
        }

        if (Editor.IsNew)
        {
            profile.Mappings.Add(built);
        }
        else
        {
            var target = profile.Mappings.FirstOrDefault(m => m.Id == Editor.EditingId);
            if (target is null)
            {
                profile.Mappings.Add(built);
            }
            else
            {
                target.Name = built.Name;
                target.VirtualKey = built.VirtualKey;
                target.X = built.X;
                target.Y = built.Y;
                target.Count = built.Count;
                target.IntervalMs = built.IntervalMs;
                target.Enabled = built.Enabled;
            }
        }

        if (width is > 0 && profile.ReferenceWidth is null)
        {
            profile.ReferenceWidth = width;
            profile.ReferenceHeight = height;
        }

        profile.RaiseSummaryChanged();
        UpdateSuppressKeys();
        ScheduleSave();
        _log.Log(LogLevel.Success,
            $"已保存映射“{built.Name}”：{built.KeyDisplay} → ({built.X}, {built.Y}) ×{built.Count}，间隔 {built.IntervalMs} ms。");
        ShowToast("映射已保存。", ToastKind.Success);
        Navigate("mappings");
    }

    public void CancelEditor()
    {
        Editor.ValidationError = string.Empty;
        Navigate("mappings");
    }

    public async Task CaptureKeyAsync()
    {
        if (Editor.IsCapturing)
        {
            return;
        }

        var startedHook = false;
        var startedRaw = false;
        var rawInputOnly = Settings.RawInputOnly;
        try
        {
            if (!rawInputOnly && !_hook.IsRunning)
            {
                try
                {
                    _hook.Start();
                    startedHook = true;
                }
                catch (Exception ex)
                {
                    _log.Log(LogLevel.Warning, $"低层键盘钩子不可用，尝试 Raw Input：{ex.Message}");
                }
            }

            if (!_rawKeyboard.IsRunning)
            {
                try
                {
                    _rawKeyboard.Start();
                    startedRaw = true;
                }
                catch (Exception ex)
                {
                    _log.Log(LogLevel.Warning, $"Raw Input 不可用：{ex.Message}");
                }
            }

            if (!_hook.IsRunning && !_rawKeyboard.IsRunning)
            {
                ShowToast("键盘钩子与 Raw Input 均不可用，无法捕获按键。", ToastKind.Error);
                return;
            }

            var source = new TaskCompletionSource<KeyCaptureResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _captureSource, source);
            Editor.IsCapturing = true;
            Editor.ValidationError = string.Empty;
            UpdateSuppressKeys();
            _log.Log(LogLevel.Info,
                $"等待按键输入…（Esc 取消，钩子：{(_hook.IsRunning ? "开" : "关")}，Raw Input：{(_rawKeyboard.IsRunning ? "开" : "关")}）");

            KeyCaptureResult result;
            try
            {
                result = await source.Task.WaitAsync(TimeSpan.FromSeconds(20));
            }
            catch (TimeoutException)
            {
                result = new KeyCaptureResult(KeyCaptureStatus.TimedOut);
            }

            switch (result.Status)
            {
                case KeyCaptureStatus.Success:
                    Editor.SetKey(result.VirtualKey);
                    _log.Log(LogLevel.Success, $"已捕获按键：{result.KeyName}");
                    ShowToast($"已绑定 {result.KeyName}", ToastKind.Success);
                    break;
                case KeyCaptureStatus.Cancelled:
                    ShowToast("已取消按键捕获。", ToastKind.Info);
                    break;
                case KeyCaptureStatus.TimedOut:
                    ShowToast("等待按键超时，请重试。", ToastKind.Warning);
                    break;
                default:
                    ShowToast("键盘捕获不可用，无法捕获按键。", ToastKind.Error);
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Error, $"捕获按键失败：{ex.Message}");
            ShowToast("无法启动键盘监听。", ToastKind.Error);
        }
        finally
        {
            Editor.IsCapturing = false;
            Interlocked.Exchange(ref _captureSource, null);
            UpdateSuppressKeys();
            if (RunState == RunnerState.Stopped)
            {
                if (startedHook)
                {
                    _hook.Stop();
                }

                if (startedRaw)
                {
                    _rawKeyboard.Stop();
                }
            }
        }
    }

    private void CompleteCapture(int virtualKey)
    {
        var source = Volatile.Read(ref _captureSource);
        if (source is null)
        {
            return;
        }

        KeyCaptureResult result;
        if (virtualKey == 0x1B)
        {
            result = new KeyCaptureResult(KeyCaptureStatus.Cancelled);
        }
        else if (KeyNames.IsBindable(virtualKey))
        {
            result = new KeyCaptureResult(KeyCaptureStatus.Success, virtualKey, KeyNames.Get(virtualKey));
        }
        else
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _captureSource, null, source) == source)
        {
            source.TrySetResult(result);
        }
    }

    public async Task AddProfileAsync()
    {
        var number = 1;
        string name;
        do
        {
            name = $"方案 {number++}";
        }
        while (Profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));

        var profile = new MappingProfile { Name = name };
        Profiles.Add(profile);
        SelectedProfile = profile;
        ScheduleSave();
        _log.Log(LogLevel.Success, $"已新建方案：{name}");
        ShowToast("已新建映射方案。", ToastKind.Success);
        await Task.CompletedTask;
    }

    public async Task RenameProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var name = await DialogService.PromptAsync("重命名方案", "方案名称", SelectedProfile.Name);
        if (name is null)
        {
            return;
        }

        name = name.Trim();
        if (name.Length == 0)
        {
            ShowToast("方案名称不能为空。", ToastKind.Warning);
            return;
        }

        if (Profiles.Any(p => p != SelectedProfile && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            ShowToast("已存在同名方案。", ToastKind.Warning);
            return;
        }

        SelectedProfile.Name = name;
        ScheduleSave();
        _log.Log(LogLevel.Info, $"方案已重命名为：{name}");
    }

    public async Task DuplicateProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var name = SelectedProfile.Name + " 副本";
        var suffix = 2;
        while (Profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            name = $"{SelectedProfile.Name} 副本 {suffix++}";
        }

        var copy = new MappingProfile
        {
            Name = name,
            ReferenceWidth = SelectedProfile.ReferenceWidth,
            ReferenceHeight = SelectedProfile.ReferenceHeight,
            LastDeviceSerial = SelectedProfile.LastDeviceSerial
        };
        foreach (var mapping in SelectedProfile.Mappings)
        {
            copy.Mappings.Add(mapping.Clone());
        }

        Profiles.Add(copy);
        SelectedProfile = copy;
        ScheduleSave();
        _log.Log(LogLevel.Success, $"已复制方案：{name}");
        ShowToast("方案已复制。", ToastKind.Success);
        await Task.CompletedTask;
    }

    public bool RenameProfileTo(string name)
    {
        if (SelectedProfile is null)
        {
            return false;
        }

        name = name.Trim();
        if (name.Length == 0)
        {
            ShowToast("方案名称不能为空。", ToastKind.Warning);
            return false;
        }

        if (Profiles.Any(p => p != SelectedProfile && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            ShowToast("已存在同名方案。", ToastKind.Warning);
            return false;
        }

        SelectedProfile.Name = name;
        ScheduleSave();
        _log.Log(LogLevel.Info, $"方案已重命名为：{name}");
        return true;
    }

    public bool DeleteProfileWithoutConfirm()
    {
        if (SelectedProfile is null)
        {
            return false;
        }

        if (Profiles.Count == 1)
        {
            ShowToast("至少保留一个映射方案。", ToastKind.Warning);
            return false;
        }

        var removed = SelectedProfile;
        Profiles.Remove(removed);
        SelectedProfile = Profiles.FirstOrDefault();
        ScheduleSave();
        _log.Log(LogLevel.Info, $"已删除方案：{removed.Name}");
        ShowToast("方案已删除。", ToastKind.Success);
        return true;
    }

    public async Task DeleteProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        if (Profiles.Count == 1)
        {
            ShowToast("至少保留一个映射方案。", ToastKind.Warning);
            return;
        }

        var confirmed = await DialogService.ConfirmAsync(
            "删除方案",
            $"确定删除方案“{SelectedProfile.Name}”及其中 {SelectedProfile.Mappings.Count} 条映射吗？",
            "删除",
            danger: true);
        if (!confirmed)
        {
            return;
        }

        DeleteProfileWithoutConfirm();
    }

    public async Task ImportProfilesAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入映射配置",
            Filter = "ADB KeyMap 配置 (*.json)|*.json|所有文件 (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var imported = _configService.Import(dialog.FileName);
            ConfigService.MergeProfiles(_config, imported);
            foreach (var profile in Profiles)
            {
                AttachProfile(profile);
            }

            SelectedProfile = Profiles.LastOrDefault();
            ScheduleSave();
            _log.Log(LogLevel.Success, $"已从 {Path.GetFileName(dialog.FileName)} 导入 {imported.Profiles.Count} 个方案。");
            ShowToast("配置已导入。", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Error, $"导入失败：{ex.Message}");
            ShowToast("导入失败：" + ex.Message, ToastKind.Error);
        }

        await Task.CompletedTask;
    }

    public void ExportProfiles()
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出映射配置",
            Filter = "ADB KeyMap 配置 (*.json)|*.json",
            FileName = $"ADBKeyMap-{DateTime.Now:yyyyMMdd-HHmm}.json"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            _configService.Export(_config, dialog.FileName);
            _log.Log(LogLevel.Success, $"配置已导出：{dialog.FileName}");
            ShowToast("配置已导出。", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Error, $"导出失败：{ex.Message}");
            ShowToast("导出失败：" + ex.Message, ToastKind.Error);
        }
    }

    public async Task RescaleMappingsAsync()
    {
        var profile = SelectedProfile;
        if (profile is null || Screenshot is null)
        {
            ShowToast("请先截取当前设备屏幕。", ToastKind.Warning);
            return;
        }

        if (profile.ReferenceWidth is not > 0 || profile.ReferenceHeight is not > 0)
        {
            profile.ReferenceWidth = _screenshotWidth;
            profile.ReferenceHeight = _screenshotHeight;
            ScheduleSave();
            ShowToast("已记录当前校准尺寸。", ToastKind.Success);
            return;
        }

        if (profile.ReferenceWidth == _screenshotWidth && profile.ReferenceHeight == _screenshotHeight)
        {
            ShowToast("当前方案已按此分辨率校准，无需换算。", ToastKind.Info);
            return;
        }

        var confirmed = await DialogService.ConfirmAsync(
            "按比例换算坐标",
            $"将把方案中的 {profile.Mappings.Count} 条坐标从 {profile.ReferenceWidth}×{profile.ReferenceHeight} 换算到 {_screenshotWidth}×{_screenshotHeight}。是否继续？",
            "换算");
        if (!confirmed)
        {
            return;
        }

        var sx = (double)_screenshotWidth / profile.ReferenceWidth.Value;
        var sy = (double)_screenshotHeight / profile.ReferenceHeight.Value;
        foreach (var mapping in profile.Mappings)
        {
            mapping.X = Math.Clamp((int)Math.Round(mapping.X * sx), 0, _screenshotWidth - 1);
            mapping.Y = Math.Clamp((int)Math.Round(mapping.Y * sy), 0, _screenshotHeight - 1);
        }

        profile.ReferenceWidth = _screenshotWidth;
        profile.ReferenceHeight = _screenshotHeight;
        profile.RaiseSummaryChanged();
        ScheduleSave();
        _log.Log(LogLevel.Success, $"坐标已按比例换算到 {_screenshotWidth}×{_screenshotHeight}。");
        ShowToast("坐标已换算。", ToastKind.Success);
    }

    public void RescaleMappingsWithoutConfirm()
    {
        var profile = SelectedProfile;
        if (profile is null || Screenshot is null)
        {
            ShowToast("请先截取当前设备屏幕。", ToastKind.Warning);
            return;
        }

        if (profile.ReferenceWidth is not > 0 || profile.ReferenceHeight is not > 0)
        {
            profile.ReferenceWidth = _screenshotWidth;
            profile.ReferenceHeight = _screenshotHeight;
            ScheduleSave();
            ShowToast("已记录当前校准尺寸。", ToastKind.Success);
            return;
        }

        if (profile.ReferenceWidth == _screenshotWidth && profile.ReferenceHeight == _screenshotHeight)
        {
            ShowToast("当前方案已按此分辨率校准，无需换算。", ToastKind.Info);
            return;
        }

        var sx = (double)_screenshotWidth / profile.ReferenceWidth.Value;
        var sy = (double)_screenshotHeight / profile.ReferenceHeight.Value;
        foreach (var mapping in profile.Mappings)
        {
            mapping.X = Math.Clamp((int)Math.Round(mapping.X * sx), 0, _screenshotWidth - 1);
            mapping.Y = Math.Clamp((int)Math.Round(mapping.Y * sy), 0, _screenshotHeight - 1);
        }

        profile.ReferenceWidth = _screenshotWidth;
        profile.ReferenceHeight = _screenshotHeight;
        profile.RaiseSummaryChanged();
        ScheduleSave();
        _log.Log(LogLevel.Success, $"坐标已按比例换算到 {_screenshotWidth}×{_screenshotHeight}。");
        ShowToast("坐标已换算。", ToastKind.Success);
    }

    public Task StartListeningAsync() => StartListeningCoreAsync(showToast: true);

    public Task<HotkeyResult> StartListeningForHotkeyAsync() =>
        StartListeningCoreAsync(showToast: false);

    private async Task<HotkeyResult> StartListeningCoreAsync(bool showToast)
    {
        if (SelectedDevice is null || !SelectedDevice.IsOnline)
        {
            return Notify("请先选择一台在线设备。", ToastKind.Warning, showToast);
        }

        if (SelectedProfile is null || !SelectedProfile.Mappings.Any(m => m.Enabled))
        {
            return Notify("当前方案没有启用的映射。", ToastKind.Warning, showToast);
        }

        if (!_adb.IsConfigured)
        {
            return Notify("ADB 未就绪，无法启动。", ToastKind.Error, showToast);
        }

        if (!IsElevated)
        {
            _log.Log(LogLevel.Info,
                "当前为标准权限；若腾讯游戏以管理员运行时按键无效，请在设置中使用“以管理员身份重启”。");
        }

        try
        {
            var serial = SelectedDevice.Serial;
            var (currentWidth, currentHeight) = await _adb.GetCurrentDisplaySizeAsync(serial);
            if (Screenshot is not null &&
                string.Equals(_screenshotSerial, serial, StringComparison.OrdinalIgnoreCase) &&
                currentWidth is > 0 && currentHeight is > 0 &&
                (currentWidth != _screenshotWidth || currentHeight != _screenshotHeight))
            {
                var rotationResult = Notify(
                    $"屏幕已旋转或分辨率变化（截图 {_screenshotWidth}×{_screenshotHeight}，当前 {currentWidth}×{currentHeight}）。请重新截图校准后再启动。",
                    ToastKind.Warning,
                    showToast);
                _log.Log(LogLevel.Warning,
                    $"拒绝启动：截图尺寸 {_screenshotWidth}×{_screenshotHeight} 与当前显示 {currentWidth}×{currentHeight} 不一致。");
                return rotationResult;
            }

            var screenWidth = currentWidth ?? (Screenshot is not null ? _screenshotWidth : SelectedDevice.ScreenWidth);
            var screenHeight = currentHeight ?? (Screenshot is not null ? _screenshotHeight : SelectedDevice.ScreenHeight);
            if (currentWidth is > 0)
            {
                SelectedDevice.ScreenWidth = currentWidth;
                SelectedDevice.ScreenHeight = currentHeight;
            }

            if (RunState == RunnerState.Paused && _runner.Serial == serial)
            {
                if (_runner.ScreenWidth == screenWidth && _runner.ScreenHeight == screenHeight)
                {
                    _runner.Resume();
                }
                else
                {
                    await _runner.StopAsync();
                    _runner.MinTriggerIntervalMs = Settings.MinTriggerIntervalMs;
                    _runner.Start(serial, screenWidth, screenHeight);
                }
            }
            else
            {
                TriggerCount = 0;
                LastTriggerText = "尚无触发";
                LastTriggerDetail = "按下已绑定按键后，这里会显示结果。";
                await _runner.StopAsync();
                _runner.MinTriggerIntervalMs = Settings.MinTriggerIntervalMs;
                _runner.Start(serial, screenWidth, screenHeight);
            }

            if (!_hook.IsRunning)
            {
                try
                {
                    _hook.Start();
                }
                catch (Exception ex)
                {
                    _log.Log(LogLevel.Warning, $"低层键盘钩子启动失败：{ex.Message}");
                }
            }

            if (Settings.RawInputOnly && _hook.IsRunning)
            {
                _hook.Stop();
                _log.Log(LogLevel.Info, "已启用 Raw Input 兼容模式，低层键盘钩子不参与触发。");
            }

            if (!_rawKeyboard.IsRunning)
            {
                try
                {
                    _rawKeyboard.Start();
                }
                catch (Exception ex)
                {
                    _log.Log(LogLevel.Warning, $"Raw Input 启动失败：{ex.Message}");
                }
            }

            if (!_hook.IsRunning && !_rawKeyboard.IsRunning)
            {
                throw new InvalidOperationException("键盘钩子和 Raw Input 均无法启动。");
            }

            if (Settings.RawInputOnly)
            {
                if (!_rawKeyboard.IsRunning)
                {
                    throw new InvalidOperationException("Raw Input 兼容模式无法启动。");
                }

                _log.Log(LogLevel.Warning,
                    "Raw Input 兼容模式：按键可以触发映射，但不会从游戏中拦截原键。");
                Notify("Raw Input 兼容模式：可捕获游戏按键，但原键仍会传给游戏。", ToastKind.Warning, showToast);
            }
            else if (!_hook.IsRunning)
            {
                _log.Log(LogLevel.Warning,
                    "低层键盘钩子不可用，已切换到 Raw Input 兼容模式；按键可以触发，但无法从游戏中拦截。");
                Notify("已使用 Raw Input 兼容模式：可捕获游戏按键，但无法拦截原键。", ToastKind.Warning, showToast);
            }
            else if (!_rawKeyboard.IsRunning)
            {
                _log.Log(LogLevel.Info, "Raw Input 不可用，仅使用低层键盘钩子。");
            }

            KeyboardHookStateChanged?.Invoke(_hook.IsRunning);

            UpdateSuppressKeys();
            _log.Log(LogLevel.Success,
                $"开始监听：{SelectedDevice.DisplayName} / {SelectedProfile.Name} / {SelectedProfile.EnabledCount} 条映射。");
            return Notify("监听已启动。最小化或关闭到托盘后仍会生效。", ToastKind.Success, showToast);
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Error, $"启动监听失败：{ex.Message}");
            await _runner.StopAsync();
            _hook.Stop();
            _rawKeyboard.Stop();
            ApplyRunnerState(RunnerState.Stopped);
            return Notify("启动失败：" + ex.Message, ToastKind.Error, showToast);
        }
    }

    public void PauseListening() => PauseListeningCore(showToast: true);

    private HotkeyResult PauseListeningCore(bool showToast)
    {
        _runner.Pause();
        UpdateSuppressKeys();
        return Notify("监听已暂停。", ToastKind.Info, showToast);
    }

    public Task StopListeningAsync() => StopListeningCoreAsync(showToast: true);

    public Task<HotkeyResult> StopListeningForHotkeyAsync() =>
        StopListeningCoreAsync(showToast: false);

    private async Task<HotkeyResult> StopListeningCoreAsync(bool showToast)
    {
        await _runner.StopAsync();
        _hook.Stop();
        _rawKeyboard.Stop();
        KeyboardHookStateChanged?.Invoke(false);
        UpdateSuppressKeys();
        return Notify("监听已停止。", ToastKind.Info, showToast);
    }

    public Task ToggleListeningAsync() => ToggleListeningCoreAsync(showToast: true);

    public Task<HotkeyResult> ToggleListeningForHotkeyAsync() =>
        ToggleListeningCoreAsync(showToast: false);

    private async Task<HotkeyResult> ToggleListeningCoreAsync(bool showToast)
    {
        if (RunState == RunnerState.Running)
        {
            return PauseListeningCore(showToast);
        }

        return await StartListeningCoreAsync(showToast);
    }

    public async Task RestartAdbAsync()
    {
        IsBusy = true;
        BusyText = "正在重启 ADB 服务…";
        try
        {
            var result = await _adb.RestartServerAsync();
            _log.Log(result.Success ? LogLevel.Success : LogLevel.Error,
                result.Success ? "ADB 服务已重启。" : $"ADB 服务重启失败：{result.Message}");
            await RefreshDevicesAsync();
            ShowToast(result.Success ? "ADB 服务已重启。" : "ADB 服务重启失败。",
                result.Success ? ToastKind.Success : ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    public async Task BrowseAdbAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 adb.exe",
            Filter = "adb.exe|adb.exe|可执行文件 (*.exe)|*.exe",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        Settings.AdbPath = dialog.FileName;
        await ConfigureAdbAsync(showToast: true);
        await RefreshDevicesAsync();
    }

    public async Task TestAdbAsync()
    {
        await ConfigureAdbAsync(showToast: true);
        await RefreshDevicesAsync(silent: true);
    }

    public Task RestartAsAdminAsync()
    {
        if (IsElevated)
        {
            ShowToast("当前已经是管理员权限。", ToastKind.Info);
            return Task.CompletedTask;
        }

        if (!ElevationService.TryRestartElevated(out var error))
        {
            ShowToast("管理员重启失败：" + error, ToastKind.Error);
        }

        return Task.CompletedTask;
    }

    public async Task ConnectWirelessAsync()
    {
        var options = DialogService.ShowWirelessDialog();
        if (options is null)
        {
            return;
        }

        await ConnectWirelessOptionsAsync(options);
    }

    public async Task<bool> ConnectWirelessOptionsAsync(WirelessOptions options)
    {
        IsBusy = true;
        BusyText = "正在连接无线设备…";
        try
        {
            if (!string.IsNullOrWhiteSpace(options.PairingCode))
            {
                var pairEndpoint = $"{options.Host}:{options.PairingPort}";
                var pair = await _adb.PairAsync(pairEndpoint, options.PairingCode.Trim());
                _log.Log(pair.Success ? LogLevel.Success : LogLevel.Error,
                    pair.Success ? $"配对成功：{pairEndpoint}" : $"配对失败：{pair.Message}");
                if (!pair.Success)
                {
                    ShowToast("配对失败：" + pair.Message, ToastKind.Error);
                    LanScanStatus = "配对失败：" + pair.Message;
                    return false;
                }
            }

            var endpoint = $"{options.Host}:{options.Port}";
            var result = await _adb.ConnectAsync(endpoint);
            var ok = result.Success && result.StandardOutput.Contains("connected", StringComparison.OrdinalIgnoreCase);
            _log.Log(ok ? LogLevel.Success : LogLevel.Error, ok ? $"无线连接成功：{endpoint}" : $"无线连接失败：{result.Message}");
            if (!ok)
            {
                ShowToast("连接失败：" + result.Message, ToastKind.Error);
                LanScanStatus = "连接失败：" + result.Message;
                return false;
            }

            await RefreshDevicesAsync(silent: true);
            SelectedDevice = Devices.FirstOrDefault(d => d.Serial.Equals(endpoint, StringComparison.OrdinalIgnoreCase))
                             ?? SelectedDevice;
            ShowToast("无线设备已连接。", ToastKind.Success);
            LanScanStatus = $"已连接 {endpoint}。";
            return true;
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    public async Task ScanLanAsync()
    {
        if (IsScanningLan)
        {
            return;
        }

        if (!_adb.IsConfigured)
        {
            await ConfigureAdbAsync(showToast: false);
        }

        if (!_adb.IsConfigured)
        {
            LanScanStatus = "ADB 未就绪，无法扫描局域网。";
            ShowToast("请先配置 ADB。", ToastKind.Warning);
            return;
        }

        IsScanningLan = true;
        LanScanStatus = "正在通过 adb mdns services / mDNS 扫描…";
        LanCandidates.Clear();
        try
        {
            var candidates = await _adb.DiscoverMdnsAsync(TimeSpan.FromSeconds(3.2));
            foreach (var candidate in candidates)
            {
                LanCandidates.Add(candidate);
            }

            LanScanStatus = candidates.Count == 0
                ? "未发现无线调试设备。请确认手机与电脑在同一 Wi-Fi，并已开启“无线调试”。"
                : $"发现 {candidates.Count} 个候选设备；连接前可能需要配对。";
            if (candidates.Count > 0)
            {
                var named = candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.DeviceName));
                _log.Log(LogLevel.Success,
                    $"局域网发现：{string.Join("、", candidates.Select(c => c.DisplayName))}");
                ShowToast(named is not null
                    ? $"发现 {named.DisplayName}（{named.Endpoint}）"
                    : $"发现 {candidates.Count} 个无线调试候选设备。", ToastKind.Success);
            }
            else
            {
                _log.Log(LogLevel.Info, "局域网扫描未发现无线调试设备。");
                ShowToast("未发现无线调试设备。", ToastKind.Warning);
            }
        }
        catch (Exception ex)
        {
            LanScanStatus = "扫描失败：" + ex.Message;
            _log.Log(LogLevel.Error, $"局域网扫描失败：{ex.Message}");
            ShowToast("局域网扫描失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsScanningLan = false;
        }
    }

    public async Task<bool> ConnectLanCandidateAsync(LanDeviceCandidate candidate)
    {
        if (!candidate.CanConnect)
        {
            LanScanStatus = "该候选没有可用的连接端口。";
            return false;
        }

        IsBusy = true;
        BusyText = $"正在连接 {candidate.DisplayName}…";
        LanScanStatus = $"正在连接 {candidate.Endpoint}…";
        try
        {
            var result = await _adb.ConnectAsync(candidate.Endpoint);
            var ok = result.Success && result.StandardOutput.Contains("connected", StringComparison.OrdinalIgnoreCase);
            if (!ok)
            {
                var message = result.Message;
                _log.Log(LogLevel.Warning, $"局域网设备连接失败：{message}");
                LanScanStatus = message.Contains("authenticate", StringComparison.OrdinalIgnoreCase)
                    ? "设备已发现，但当前电脑尚未配对。请重新打开手机无线调试配对页面并重新扫描，或使用“连接无线设备”手动输入配对码。"
                    : "连接失败：" + message;
                ShowToast("连接失败：" + message, ToastKind.Error);
                return false;
            }

            _log.Log(LogLevel.Success, $"局域网连接成功：{candidate.Endpoint}");
            await RefreshDevicesAsync(silent: true);
            SelectedDevice = Devices.FirstOrDefault(d =>
                                 string.Equals(d.Serial, candidate.Endpoint, StringComparison.OrdinalIgnoreCase))
                             ?? SelectedDevice;
            LanScanStatus = $"已连接 {candidate.DisplayName}（{candidate.Endpoint}）。";
            ShowToast($"{candidate.DisplayName} 已连接。", ToastKind.Success);
            return true;
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    public async Task<bool> PairLanCandidateAsync(LanDeviceCandidate candidate)
    {
        if (!candidate.CanPair)
        {
            LanScanStatus = "该设备当前没有广播配对端口，请先在手机上重新打开无线调试配对页面。";
            return false;
        }

        var options = DialogService.ShowWirelessDialog(new WirelessOptions(
            candidate.Host,
            candidate.ConnectPort ?? 5555,
            candidate.PairingPort,
            null));
        if (options is null)
        {
            return false;
        }

        return await ConnectWirelessOptionsAsync(options);
    }

    public async Task EnableTcpipAsync()
    {
        if (SelectedDevice is null || !SelectedDevice.IsOnline)
        {
            ShowToast("请先通过 USB 连接并选择设备。", ToastKind.Warning);
            return;
        }

        if (SelectedDevice.ConnectionKind == ConnectionKind.Wireless)
        {
            ShowToast("当前已是无线连接。", ToastKind.Info);
            return;
        }

        var ip = await _adb.GetWlanIpAsync(SelectedDevice.Serial);
        var options = DialogService.ShowTcpipDialog(ip ?? string.Empty);
        if (options is null)
        {
            return;
        }

        await EnableTcpipOptionsAsync(options.Host, options.Port);
    }

    public async Task EnableTcpipOptionsAsync(string host, int port)
    {
        if (SelectedDevice is null || !SelectedDevice.IsOnline)
        {
            ShowToast("请先通过 USB 连接并选择设备。", ToastKind.Warning);
            return;
        }

        if (SelectedDevice.ConnectionKind == ConnectionKind.Wireless)
        {
            ShowToast("当前已是无线连接。", ToastKind.Info);
            return;
        }

        IsBusy = true;
        BusyText = "正在启用无线 ADB…";
        try
        {
            var tcpip = await _adb.TcpIpAsync(SelectedDevice.Serial, port);
            if (!tcpip.Success)
            {
                ShowToast("启用 TCP/IP 失败：" + tcpip.Message, ToastKind.Error);
                return;
            }

            await Task.Delay(1200);
            var endpoint = $"{host}:{port}";
            var connect = await _adb.ConnectAsync(endpoint);
            var ok = connect.Success && connect.StandardOutput.Contains("connected", StringComparison.OrdinalIgnoreCase);
            _log.Log(ok ? LogLevel.Success : LogLevel.Warning,
                ok ? $"已切换到无线 ADB：{endpoint}" : $"无线连接未成功：{connect.Message}");
            await RefreshDevicesAsync(silent: true);
            ShowToast(ok ? "无线 ADB 已连接。" : "设备已切换 TCP/IP，请检查网络后重试连接。",
                ok ? ToastKind.Success : ToastKind.Warning);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    /// <summary>Disconnect used by the React bridge; USB confirmation is owned by the Arco modal.</summary>
    public async Task DisconnectWithoutConfirmAsync(bool restartUsbAdb)
    {
        if (SelectedDevice is null)
        {
            return;
        }

        var device = SelectedDevice;
        if (device.ConnectionKind == ConnectionKind.Wireless)
        {
            var result = await _adb.DisconnectAsync(device.Serial);
            _log.Log(result.Success ? LogLevel.Info : LogLevel.Warning,
                result.Success ? $"已断开无线设备：{device.Serial}" : $"断开失败：{result.Message}");
            await RefreshDevicesAsync(silent: true);
            ShowToast("已断开无线连接。", ToastKind.Info);
            return;
        }

        if (restartUsbAdb)
        {
            await RestartAdbAsync();
        }
    }

    public async Task DisconnectAsync()
    {
        if (SelectedDevice is null)
        {
            return;
        }

        var device = SelectedDevice;
        if (device.ConnectionKind == ConnectionKind.Wireless)
        {
            var result = await _adb.DisconnectAsync(device.Serial);
            _log.Log(result.Success ? LogLevel.Info : LogLevel.Warning,
                result.Success ? $"已断开无线设备：{device.Serial}" : $"断开失败：{result.Message}");
            await RefreshDevicesAsync(silent: true);
            ShowToast("已断开无线连接。", ToastKind.Info);
            return;
        }

        var confirmed = await DialogService.ConfirmAsync(
            "USB 连接",
            "USB 设备无法由软件逻辑断开，请直接拔下数据线。\n\n是否改为重启 ADB 服务（会断开所有设备并重新枚举）？",
            "重启 ADB");
        if (confirmed)
        {
            await RestartAdbAsync();
        }
    }

    public async Task ReconnectAsync()
    {
        if (SelectedDevice is null)
        {
            await RefreshDevicesAsync();
            return;
        }

        if (SelectedDevice.ConnectionKind == ConnectionKind.Wireless)
        {
            var result = await _adb.ConnectAsync(SelectedDevice.Serial);
            _log.Log(result.Success ? LogLevel.Success : LogLevel.Error,
                result.Success ? $"已重新连接：{SelectedDevice.Serial}" : $"重连失败：{result.Message}");
            await RefreshDevicesAsync(silent: true);
        }
        else
        {
            await RestartAdbAsync();
        }
    }

    public void ClearLogs() => _log.Clear();

    public void OpenLogFolder() => OpenFolder(LogDirectory, "已打开日志目录。");

    public void OpenConfigFolder() => OpenFolder(ConfigDirectory, "已打开配置目录。");

    private void OpenFolder(string path, string successMessage)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
            ShowToast(successMessage, ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowToast("无法打开目录：" + ex.Message, ToastKind.Error);
        }
    }

    public void ScheduleSaveForBridge() => ScheduleSave();

    public void SaveNow()    {
        _saveTimer.Stop();
        FlushSave();
    }

    private void ScheduleSave()
    {
        _savePending = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void FlushSave()
    {
        _saveTimer.Stop();
        if (!_savePending)
        {
            return;
        }

        try
        {
            _config.ActiveProfileId = SelectedProfile?.Id ?? _config.ActiveProfileId;
            _configService.Save(_config);
            _savePending = false;
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Error, $"保存配置失败：{ex.Message}");
            ShowToast("保存配置失败：" + ex.Message, ToastKind.Error);
        }
    }

    private void AttachProfile(MappingProfile profile)
    {
        profile.PropertyChanged -= ProfileOnPropertyChanged;
        profile.PropertyChanged += ProfileOnPropertyChanged;
        profile.Mappings.CollectionChanged -= MappingsOnCollectionChanged;
        profile.Mappings.CollectionChanged += MappingsOnCollectionChanged;
        foreach (var mapping in profile.Mappings)
        {
            AttachMapping(mapping);
        }
    }

    private void DetachProfile(MappingProfile profile)
    {
        profile.PropertyChanged -= ProfileOnPropertyChanged;
        profile.Mappings.CollectionChanged -= MappingsOnCollectionChanged;
        foreach (var mapping in profile.Mappings)
        {
            mapping.PropertyChanged -= MappingOnPropertyChanged;
        }
    }

    private void ProfilesOnCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (MappingProfile profile in e.NewItems)
            {
                AttachProfile(profile);
            }
        }

        if (e.OldItems is not null)
        {
            foreach (MappingProfile profile in e.OldItems)
            {
                DetachProfile(profile);
            }
        }

        if (SelectedProfile is null || !Profiles.Contains(SelectedProfile))
        {
            SelectedProfile = Profiles.FirstOrDefault();
        }

        UpdateStatusText();
        ScheduleSave();
    }

    private void AttachMapping(MappingItem mapping)
    {
        mapping.PropertyChanged -= MappingOnPropertyChanged;
        mapping.PropertyChanged += MappingOnPropertyChanged;
    }

    private void MappingsOnCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (MappingItem mapping in e.NewItems)
            {
                AttachMapping(mapping);
            }
        }

        SelectedProfile?.RaiseSummaryChanged();
        OnPropertyChanged(nameof(ProfileSummary));
        OnPropertyChanged(nameof(HasEnabledMappings));
        UpdateSuppressKeys();
        ScheduleSave();
    }

    private void MappingOnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        SelectedProfile?.RaiseSummaryChanged();
        OnPropertyChanged(nameof(ProfileSummary));
        OnPropertyChanged(nameof(HasEnabledMappings));
        UpdateSuppressKeys();
        ScheduleSave();
    }

    private void ProfileOnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MappingProfile.Name) or nameof(MappingProfile.ReferenceWidth) or nameof(MappingProfile.ReferenceHeight))
        {
            OnPropertyChanged(nameof(ProfileSummary));
            OnPropertyChanged(nameof(ReferenceText));
            OnPropertyChanged(nameof(ResolutionMismatch));
        }

        ScheduleSave();
    }

    private void SettingsOnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.VerboseLogging))
        {
            _log.Verbose = Settings.VerboseLogging;
        }

        if (e.PropertyName is nameof(AppSettings.SuppressMappedKeys) or nameof(AppSettings.IgnoreInjectedKeys))
        {
            UpdateSuppressKeys();
        }

        if (e.PropertyName == nameof(AppSettings.MinTriggerIntervalMs))
        {
            _runner.MinTriggerIntervalMs = Settings.MinTriggerIntervalMs;
        }

        if (e.PropertyName == nameof(AppSettings.AdbPath))
        {
            OnPropertyChanged(nameof(AdbPathDisplay));
        }

        ScheduleSave();
    }

    private bool ShouldSuppress(int virtualKey, bool injected)
    {
        if (Editor.IsCapturing)
        {
            return true;
        }

        if (RunState != RunnerState.Running)
        {
            return false;
        }

        if (injected && Settings.IgnoreInjectedKeys)
        {
            return false;
        }

        lock (_suppressLock)
        {
            return _suppressKeys.Contains(virtualKey);
        }
    }

    private void OnOrderedKeyDown(OrderedKeyEventArgs e)
    {
        HandleKeyDown(
            e.VirtualKey,
            e.IsInjected,
            e.IsRepeat,
            e.Source == KeyboardInputSource.Hook ? "hook" : "raw");
    }

    private void HandleKeyDown(int virtualKey, bool injected, bool isRepeat, string source)
    {
        if (Editor.IsCapturing || Volatile.Read(ref _captureSource) is not null)
        {
            CompleteCapture(virtualKey);
            return;
        }

        if (isRepeat)
        {
            return;
        }

        if (injected && Settings.IgnoreInjectedKeys)
        {
            return;
        }

        if (RunState != RunnerState.Running)
        {
            return;
        }

        // Both backends can see the same key. The first one wins, so a normal
        // desktop key is not clicked twice; in a game only Raw Input may arrive.
        var now = Stopwatch.GetTimestamp();
        var duplicate = false;
        _lastInputTicks.AddOrUpdate(
            virtualKey,
            now,
            (_, previous) =>
            {
                duplicate = (now - previous) * 1000.0 / Stopwatch.Frequency < 120;
                return duplicate ? previous : now;
            });
        if (duplicate)
        {
            return;
        }

        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        var mapping = profile.Mappings.FirstOrDefault(m => m.Enabled && m.VirtualKey == virtualKey);
        if (mapping is null)
        {
            return;
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (RunState != RunnerState.Running || Editor.IsCapturing)
            {
                return;
            }

            _runner.TryEnqueue(mapping);
        });
    }

    private void UpdateSuppressKeys()
    {
        var keys = new HashSet<int>();
        if (RunState == RunnerState.Running &&
            Settings.SuppressMappedKeys &&
            !Editor.IsCapturing &&
            SelectedProfile is not null)
        {
            foreach (var mapping in SelectedProfile.Mappings.Where(m => m.Enabled && m.VirtualKey > 0))
            {
                keys.Add(mapping.VirtualKey);
            }
        }

        lock (_suppressLock)
        {
            _suppressKeys = keys;
        }
    }

    private void ApplyRunnerState(RunnerState state)
    {
        RunState = state;
        UpdateSuppressKeys();
        UpdateStatusText();
    }

    private void OnTriggerCompleted(TriggerResult result)
    {
        TriggerCount++;
        LastTriggerText = $"{result.MappingName} · {KeyNames.Get(result.VirtualKey)}";
        LastTriggerDetail = result.Success
            ? $"{DateTime.Now:HH:mm:ss} · {result.Count} 次 · {result.Duration.TotalMilliseconds:0} ms"
            : $"{DateTime.Now:HH:mm:ss} · 失败：{result.Error}";
    }

    private void UpdateStatusText()
    {
        var devices = Devices.Count;
        var state = RunState switch
        {
            RunnerState.Running => "监听中",
            RunnerState.Paused => "已暂停",
            _ => "未监听"
        };
        StatusText = $"{state}  ·  {devices} 台设备  ·  {SelectedProfile?.Summary ?? "无方案"}  ·  ADB {(AdbReady ? "就绪" : "未就绪")}";
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pollTimer.Stop();
        _saveTimer.Stop();
        _toastTimer.Stop();
        SaveNow();
        await _runner.DisposeAsync();
        if (Settings.KillAdbOnExit)
        {
            await _adb.StopServerAsync();
        }
        _hook.Dispose();
        _rawKeyboard.Dispose();
        _inputEvents.Dispose();
        _log.Dispose();
    }
}

/// <summary>Command surface kept in one place so the view can stay declarative.</summary>
public sealed class AppCommands
{
    public AppCommands(MainViewModel vm)
    {
        RefreshDevices = new AsyncRelayCommand(() => vm.RefreshDevicesAsync());
        RestartAsAdmin = new AsyncRelayCommand(vm.RestartAsAdminAsync);
        StartListening = new AsyncRelayCommand(vm.StartListeningAsync, () => !vm.IsRunning);
        PauseListening = new RelayCommand(vm.PauseListening, () => vm.IsRunning);
        StopListening = new AsyncRelayCommand(vm.StopListeningAsync, () => !vm.IsStopped);
        ToggleListening = new AsyncRelayCommand(vm.ToggleListeningAsync);

        CaptureScreenshot = new AsyncRelayCommand(vm.CaptureScreenshotAsync);
        CaptureKey = new AsyncRelayCommand(vm.CaptureKeyAsync, () => !vm.Editor.IsCapturing);
        AddMapping = new RelayCommand(vm.BeginAddMapping);
        EditMapping = new RelayCommand(p => { if (p is MappingItem item) vm.BeginEditMapping(item); });
        DeleteMapping = new AsyncRelayCommand(p => p is MappingItem item ? vm.DeleteMappingAsync(item) : Task.CompletedTask);
        SaveMapping = new RelayCommand(vm.SaveEditorMapping);
        CancelMapping = new RelayCommand(vm.CancelEditor);
        RescaleMappings = new AsyncRelayCommand(vm.RescaleMappingsAsync);

        AddProfile = new AsyncRelayCommand(vm.AddProfileAsync);
        RenameProfile = new AsyncRelayCommand(vm.RenameProfileAsync);
        DuplicateProfile = new AsyncRelayCommand(vm.DuplicateProfileAsync);
        DeleteProfile = new AsyncRelayCommand(vm.DeleteProfileAsync);
        ImportProfiles = new AsyncRelayCommand(vm.ImportProfilesAsync);
        ExportProfiles = new RelayCommand(vm.ExportProfiles);

        RestartAdb = new AsyncRelayCommand(vm.RestartAdbAsync);
        BrowseAdb = new AsyncRelayCommand(vm.BrowseAdbAsync);
        TestAdb = new AsyncRelayCommand(vm.TestAdbAsync);
        ConnectWireless = new AsyncRelayCommand(vm.ConnectWirelessAsync);
        EnableTcpip = new AsyncRelayCommand(vm.EnableTcpipAsync);
        Disconnect = new AsyncRelayCommand(vm.DisconnectAsync);
        Reconnect = new AsyncRelayCommand(vm.ReconnectAsync);

        ClearLogs = new RelayCommand(vm.ClearLogs);
        OpenLogFolder = new RelayCommand(vm.OpenLogFolder);
        OpenConfigFolder = new RelayCommand(vm.OpenConfigFolder);

        Navigate = new RelayCommand(p => vm.Navigate(p as string ?? "device"));
    }

    public ICommand RefreshDevices { get; }
    public ICommand RestartAsAdmin { get; }
    public ICommand StartListening { get; }
    public ICommand PauseListening { get; }
    public ICommand StopListening { get; }
    public ICommand ToggleListening { get; }
    public ICommand CaptureScreenshot { get; }
    public ICommand CaptureKey { get; }
    public ICommand AddMapping { get; }
    public ICommand EditMapping { get; }
    public ICommand DeleteMapping { get; }
    public ICommand SaveMapping { get; }
    public ICommand CancelMapping { get; }
    public ICommand RescaleMappings { get; }
    public ICommand AddProfile { get; }
    public ICommand RenameProfile { get; }
    public ICommand DuplicateProfile { get; }
    public ICommand DeleteProfile { get; }
    public ICommand ImportProfiles { get; }
    public ICommand ExportProfiles { get; }
    public ICommand RestartAdb { get; }
    public ICommand BrowseAdb { get; }
    public ICommand TestAdb { get; }
    public ICommand ConnectWireless { get; }
    public ICommand EnableTcpip { get; }
    public ICommand Disconnect { get; }
    public ICommand Reconnect { get; }
    public ICommand ClearLogs { get; }
    public ICommand OpenLogFolder { get; }
    public ICommand OpenConfigFolder { get; }
    public ICommand Navigate { get; }
}
