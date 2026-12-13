using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using KeyMapADB.Core;
using KeyMapADB.Dialogs;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace KeyMapADB.Web;

/// <summary>
/// Typed JSON bridge between the WPF host and the React/Arco UI.
/// Commands are handled on the WPF dispatcher; state snapshots are pushed after changes.
/// </summary>
public sealed class WebUiBridge : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly WebView2 _webView;
    private readonly MainViewModel _vm;
    private readonly string _screenshotFolder;
    private readonly DispatcherTimer _stateTimer;
    private string? _screenshotFileName;
    private bool _disposed;

    public WebUiBridge(WebView2 webView, MainViewModel viewModel, string screenshotFolder)
    {
        _webView = webView;
        _vm = viewModel;
        _screenshotFolder = screenshotFolder;
        PrepareScreenshotFolder();
        _stateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _stateTimer.Tick += (_, _) =>
        {
            _stateTimer.Stop();
            SendState();
        };
    }

    private void PrepareScreenshotFolder()
    {
        try
        {
            Directory.CreateDirectory(_screenshotFolder);
            foreach (var path in Directory.EnumerateFiles(_screenshotFolder, "screenshot-*.png"))
            {
                try
                {
                    File.Delete(path);
                }
                catch
                {
                    // A stale file must never block startup.
                }
            }
        }
        catch
        {
            // The real screenshot write will report a useful error if the folder is unusable.
        }
    }

    /// <summary>Raised when React asks for a native window chrome theme change.</summary>
    public event Action<bool>? ThemeChanged;

    /// <summary>Raised after the two global hotkey strings change.</summary>
    public event Action? HotkeysChanged;

    /// <summary>Raised while the settings recorder is capturing a combination.</summary>
    public event Action<bool>? HotkeysSuspended;

    public void Attach()
    {
        if (_webView.CoreWebView2 is null)
        {
            throw new InvalidOperationException("WebView2 尚未初始化。");
        }

        _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.Editor.PropertyChanged += OnViewModelPropertyChanged;
        _vm.Settings.PropertyChanged += OnViewModelPropertyChanged;
        _vm.Devices.CollectionChanged += OnCollectionChanged;
        _vm.Profiles.CollectionChanged += OnCollectionChanged;
        _vm.Logs.CollectionChanged += OnCollectionChanged;
        _vm.LanCandidates.CollectionChanged += OnCollectionChanged;
        SendState();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stateTimer.Stop();
        if (_webView.CoreWebView2 is not null)
        {
            _webView.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
        }

        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Editor.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Settings.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Devices.CollectionChanged -= OnCollectionChanged;
        _vm.Profiles.CollectionChanged -= OnCollectionChanged;
        _vm.Logs.CollectionChanged -= OnCollectionChanged;
        _vm.LanCandidates.CollectionChanged -= OnCollectionChanged;
    }

    public void SendState()
    {
        if (_disposed || _webView.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            var state = BuildState();
            _webView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "state",
                state
            }, JsonOptions));
        }
        catch (Exception)
        {
            // The WebView may be navigating or closing.
        }
    }

    private void ScheduleState()
    {
        if (_disposed || _webView.CoreWebView2 is null)
        {
            return;
        }

        if (!_stateTimer.IsEnabled)
        {
            _stateTimer.Start();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        ScheduleState();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        ScheduleState();
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string? id = null;
        try
        {
            var json = e.TryGetWebMessageAsString();
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("type", out var type) ||
                type.GetString() != "command")
            {
                return;
            }

            id = root.TryGetProperty("id", out var idElement) ? idElement.GetString() : null;
            var command = root.TryGetProperty("command", out var commandElement) ? commandElement.GetString() : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(command))
            {
                return;
            }

            var payload = root.TryGetProperty("payload", out var payloadElement)
                ? payloadElement.Clone()
                : default;
            var data = await ExecuteAsync(command, payload);
            PostResponse(id, true, data);
        }
        catch (Exception ex)
        {
            if (id is not null)
            {
                PostResponse(id, false, null, ex.Message);
            }
        }
        finally
        {
            SendState();
        }
    }

    private async Task<object?> ExecuteAsync(string command, JsonElement payload)
    {
        switch (command)
        {
            case "app.getState":
                return BuildState();

            case "app.setTheme":
            {
                var theme = GetString(payload, "theme");
                ThemeChanged?.Invoke(!theme.Equals("light", StringComparison.OrdinalIgnoreCase));
                return true;
            }

            case "app.restartAdmin":
                await _vm.RestartAsAdminAsync();
                return true;

            case "app.openConfig":
            case "config.open":
                _vm.OpenConfigFolder();
                return true;

            case "device.refresh":
                await _vm.RefreshDevicesAsync();
                return true;

            case "device.select":
            {
                var serial = GetString(payload, "serial");
                var device = _vm.Devices.FirstOrDefault(d =>
                    d.Serial.Equals(serial, StringComparison.OrdinalIgnoreCase));
                if (device is null)
                {
                    throw new InvalidOperationException("设备不存在。");
                }

                _vm.SelectedDevice = device;
                return true;
            }

            case "device.scanLan":
                await _vm.ScanLanAsync();
                return true;

            case "device.connectLan":
            {
                var instance = GetString(payload, "instanceName");
                var candidate = _vm.LanCandidates.FirstOrDefault(c =>
                    c.InstanceName.Equals(instance, StringComparison.OrdinalIgnoreCase));
                if (candidate is null)
                {
                    throw new InvalidOperationException("候选设备不存在，请重新扫描。");
                }

                return await _vm.ConnectLanCandidateAsync(candidate);
            }

            case "device.connectWireless":
            {
                var host = GetRequiredString(payload, "host");
                var port = GetRequiredInt(payload, "port");
                var pairingPort = GetOptionalInt(payload, "pairingPort");
                var pairingCode = GetString(payload, "pairingCode");
                return await _vm.ConnectWirelessOptionsAsync(new WirelessOptions(host, port, pairingPort, pairingCode));
            }

            case "device.enableTcpip":
            {
                var host = GetRequiredString(payload, "host");
                var port = GetRequiredInt(payload, "port");
                await _vm.EnableTcpipOptionsAsync(host, port);
                return true;
            }

            case "device.disconnect":
            {
                var serial = GetString(payload, "serial");
                SelectIfPresent(serial);
                var restartUsbAdb = GetOptionalBool(payload, "restartUsbAdb");
                await _vm.DisconnectWithoutConfirmAsync(restartUsbAdb);
                return true;
            }

            case "device.reconnect":
            {
                var serial = GetString(payload, "serial");
                SelectIfPresent(serial);
                await _vm.ReconnectAsync();
                return true;
            }

            case "adb.restart":
                await _vm.RestartAdbAsync();
                return true;

            case "adb.test":
            case "adb.browse":
            case "adb.testOnly":
                if (command == "adb.browse")
                {
                    await _vm.BrowseAdbAsync();
                }
                else
                {
                    await _vm.TestAdbAsync();
                }

                return true;

            case "profiles.add":
                await _vm.AddProfileAsync();
                return true;

            case "profiles.select":
            {
                var id = GetRequiredString(payload, "id");
                var profile = _vm.Profiles.FirstOrDefault(p => p.Id == id);
                if (profile is null)
                {
                    throw new InvalidOperationException("方案不存在。");
                }

                _vm.SelectedProfile = profile;
                return true;
            }

            case "profiles.rename":
            {
                var name = GetRequiredString(payload, "name");
                return _vm.RenameProfileTo(name);
            }

            case "profiles.duplicate":
                await _vm.DuplicateProfileAsync();
                return true;

            case "profiles.delete":
                return _vm.DeleteProfileWithoutConfirm();

            case "profiles.import":
                await _vm.ImportProfilesAsync();
                return true;

            case "profiles.export":
                _vm.ExportProfiles();
                return true;

            case "mapping.beginAdd":
                _vm.BeginAddMapping();
                return true;

            case "mapping.ensureEditor":
                _vm.EnsureEditor();
                return true;

            case "mapping.beginEdit":
            {
                var id = GetRequiredString(payload, "id");
                var mapping = _vm.SelectedProfile?.Mappings.FirstOrDefault(m => m.Id == id);
                if (mapping is null)
                {
                    throw new InvalidOperationException("映射不存在。");
                }

                _vm.BeginEditMapping(mapping);
                return true;
            }

            case "mapping.delete":
            {
                var id = GetRequiredString(payload, "id");
                var mapping = _vm.SelectedProfile?.Mappings.FirstOrDefault(m => m.Id == id);
                if (mapping is null)
                {
                    throw new InvalidOperationException("映射不存在。");
                }

                _vm.DeleteMappingWithoutConfirm(mapping);
                return true;
            }

            case "mapping.setEnabled":
            {
                var id = GetRequiredString(payload, "id");
                var enabled = GetRequiredBool(payload, "enabled");
                var mapping = _vm.SelectedProfile?.Mappings.FirstOrDefault(m => m.Id == id);
                if (mapping is null)
                {
                    throw new InvalidOperationException("映射不存在。");
                }

                _vm.SetMappingEnabled(mapping, enabled);
                return true;
            }

            case "mapping.captureKey":
                await _vm.CaptureKeyAsync();
                return !_vm.Editor.IsCapturing;

            case "mapping.save":
            {
                _vm.Editor.Name = GetString(payload, "name");
                _vm.Editor.VirtualKey = GetRequiredInt(payload, "virtualKey");
                _vm.Editor.XText = GetString(payload, "x");
                _vm.Editor.YText = GetString(payload, "y");
                _vm.Editor.CountText = GetString(payload, "count");
                _vm.Editor.IntervalText = GetString(payload, "intervalMs");
                _vm.Editor.Enabled = GetRequiredBool(payload, "enabled");
                _vm.SaveEditorMapping();
                return !_vm.Editor.HasValidationError;
            }

            case "mapping.cancel":
                _vm.CancelEditor();
                return true;

            case "mapping.rescale":
                _vm.RescaleMappingsWithoutConfirm();
                return true;

            case "screenshot.capture":
            {
                var version = _vm.ScreenshotVersion;
                await _vm.CaptureScreenshotAsync();
                if (_vm.ScreenshotVersion == version)
                {
                    return false;
                }

                _screenshotFileName = null;
                return true;
            }

            case "screenshot.get":
                return BuildScreenshotPayload();

            case "screenshot.save":
                return SaveScreenshot();

            case "run.start":
                await _vm.StartListeningAsync();
                return true;

            case "run.pause":
                _vm.PauseListening();
                return true;

            case "run.stop":
                await _vm.StopListeningAsync();
                return true;

            case "logs.clear":
                _vm.ClearLogs();
                return true;

            case "logs.open":
                _vm.OpenLogFolder();
                return true;

            case "settings.update":
                return ApplySetting(payload);

            default:
                throw new InvalidOperationException($"未知命令：{command}");
        }
    }

    private object BuildScreenshotPayload()
    {
        var bytes = _vm.ScreenshotBytes;
        if (bytes is null)
        {
            return new
            {
                available = false,
                width = 0,
                height = 0,
                version = _vm.ScreenshotVersion,
                url = (string?)null
            };
        }

        if (_screenshotFileName is null)
        {
            Directory.CreateDirectory(_screenshotFolder);
            var version = _vm.ScreenshotVersion;
            _screenshotFileName = $"screenshot-{version}-{DateTime.UtcNow.Ticks}.png";
            File.WriteAllBytes(Path.Combine(_screenshotFolder, _screenshotFileName), bytes);
        }

        var fileName = _screenshotFileName;
        return new
        {
            available = true,
            width = _vm.ScreenshotWidth,
            height = _vm.ScreenshotHeight,
            version = _vm.ScreenshotVersion,
            serial = _vm.ScreenshotSerial,
            url = $"https://shot.local/{fileName}"
        };
    }

    private bool SaveScreenshot()
    {
        if (_vm.ScreenshotBytes is null)
        {
            return false;
        }

        var dialog = new SaveFileDialog
        {
            Title = "保存设备截图",
            Filter = "PNG 图片 (*.png)|*.png",
            FileName = $"rankeymap-{DateTime.Now:yyyyMMdd-HHmmss}.png"
        };
        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        _vm.SaveScreenshot(dialog.FileName);
        return true;
    }

    private object ApplySetting(JsonElement payload)
    {
        var key = GetRequiredString(payload, "key");
        var value = payload.TryGetProperty("value", out var element) ? element : default;
        switch (key)
        {
            case "adbPath":
                _vm.Settings.AdbPath = value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? string.Empty
                    : string.Empty;
                break;
            case "suppressMappedKeys":
                _vm.Settings.SuppressMappedKeys = value.GetBoolean();
                break;
            case "ignoreInjectedKeys":
                _vm.Settings.IgnoreInjectedKeys = value.GetBoolean();
                break;
            case "rawInputOnly":
                _vm.Settings.RawInputOnly = value.GetBoolean();
                break;
            case "minimizeToTray":
                _vm.Settings.MinimizeToTray = value.GetBoolean();
                break;
            case "startMinimized":
                _vm.Settings.StartMinimized = value.GetBoolean();
                break;
            case "verboseLogging":
                _vm.Settings.VerboseLogging = value.GetBoolean();
                break;
            case "killAdbOnExit":
                _vm.Settings.KillAdbOnExit = value.GetBoolean();
                break;
            case "useNativeHotkeyToast":
                _vm.Settings.UseNativeHotkeyToast = value.GetBoolean();
                break;
            case "hotkeyToggle":
                _vm.Settings.HotkeyToggle = value.GetString() ?? string.Empty;
                HotkeysChanged?.Invoke();
                break;
            case "hotkeyStop":
                _vm.Settings.HotkeyStop = value.GetString() ?? string.Empty;
                HotkeysChanged?.Invoke();
                break;
            case "hotkeys.suspend":
                HotkeysSuspended?.Invoke(true);
                break;
            case "hotkeys.resume":
                HotkeysSuspended?.Invoke(false);
                break;
            case "minTriggerIntervalMs":
                _vm.Settings.MinTriggerIntervalMs = Math.Clamp(value.GetInt32(), 0, 60_000);
                break;
            default:
                throw new InvalidOperationException($"未知设置项：{key}");
        }

        _vm.ScheduleSaveForBridge();
        return true;
    }

    private void SelectIfPresent(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return;
        }

        var device = _vm.Devices.FirstOrDefault(d =>
            d.Serial.Equals(serial, StringComparison.OrdinalIgnoreCase));
        if (device is not null)
        {
            _vm.SelectedDevice = device;
        }
    }

    private void PostResponse(string id, bool ok, object? data, string? error = null)
    {
        if (_webView.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            _webView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "response",
                id,
                ok,
                data,
                error
            }, JsonOptions));
        }
        catch
        {
            // Ignore a closing WebView.
        }
    }

    private object BuildState()
    {
        var selected = _vm.SelectedDevice;
        return new
        {
            version = _vm.VersionText,
            build = _vm.BuildText,
            adbReady = _vm.AdbReady,
            adbPath = _vm.AdbPathDisplay,
            adbVersion = _vm.AdbVersionDisplay,
            adbSource = _vm.AdbSourceDisplay,
            isElevated = _vm.IsElevated,
            elevationText = _vm.ElevationText,
            isBusy = _vm.IsBusy,
            busyText = _vm.BusyText,
            currentPage = _vm.CurrentPage,
            statusText = _vm.StatusText,
            runState = _vm.RunState.ToString(),
            runStateTitle = _vm.RunStateTitle,
            runStateDescription = _vm.RunStateDescription,
            triggerCount = _vm.TriggerCount,
            lastTriggerText = _vm.LastTriggerText,
            lastTriggerDetail = _vm.LastTriggerDetail,
            profileSummary = _vm.ProfileSummary,
            deviceSummaryText = _vm.DeviceSummaryText,
            devices = _vm.Devices.Select(ToDeviceDto).ToArray(),
            selectedDeviceSerial = selected?.Serial,
            profiles = _vm.Profiles.Select(ToProfileDto).ToArray(),
            activeProfileId = _vm.SelectedProfile?.Id,
            settings = new
            {
                adbPath = _vm.Settings.AdbPath,
                suppressMappedKeys = _vm.Settings.SuppressMappedKeys,
                ignoreInjectedKeys = _vm.Settings.IgnoreInjectedKeys,
                rawInputOnly = _vm.Settings.RawInputOnly,
                minimizeToTray = _vm.Settings.MinimizeToTray,
                startMinimized = _vm.Settings.StartMinimized,
                verboseLogging = _vm.Settings.VerboseLogging,
                killAdbOnExit = _vm.Settings.KillAdbOnExit,
                useNativeHotkeyToast = _vm.Settings.UseNativeHotkeyToast,
                hotkeyToggle = _vm.Settings.HotkeyToggle,
                hotkeyStop = _vm.Settings.HotkeyStop,
                minTriggerIntervalMs = _vm.Settings.MinTriggerIntervalMs
            },
            logs = _vm.Logs.TakeLast(300).Select(entry => new
            {
                time = entry.TimeText,
                level = entry.Level.ToString(),
                levelText = entry.LevelText,
                message = entry.Message
            }).ToArray(),
            lanCandidates = _vm.LanCandidates.Select(candidate => new
            {
                instanceName = candidate.InstanceName,
                deviceName = candidate.DeviceName,
                serial = candidate.Serial,
                apiLevel = candidate.ApiLevel,
                host = candidate.Host,
                connectPort = candidate.ConnectPort,
                pairingPort = candidate.PairingPort,
                displayName = candidate.DisplayName,
                endpoint = candidate.Endpoint,
                pairingEndpoint = candidate.PairingEndpoint,
                canConnect = candidate.CanConnect,
                canPair = candidate.CanPair,
                serialText = candidate.SerialText,
                apiText = candidate.ApiText,
                pairingText = candidate.PairingText
            }).ToArray(),
            isScanningLan = _vm.IsScanningLan,
            lanScanStatus = _vm.LanScanStatus,
            screenshot = new
            {
                available = _vm.ScreenshotBytes is not null,
                width = _vm.ScreenshotWidth,
                height = _vm.ScreenshotHeight,
                info = _vm.ScreenshotInfo,
                version = _vm.ScreenshotVersion,
                serial = _vm.ScreenshotSerial,
                url = _vm.ScreenshotBytes is null || _screenshotFileName is null
                    ? null
                    : $"https://shot.local/{_screenshotFileName}"
            },
            editor = new
            {
                isNew = _vm.Editor.IsNew,
                editingId = _vm.Editor.EditingId,
                name = _vm.Editor.Name,
                virtualKey = _vm.Editor.VirtualKey,
                keyDisplay = _vm.Editor.KeyDisplay,
                hasKey = _vm.Editor.HasKey,
                xText = _vm.Editor.XText,
                yText = _vm.Editor.YText,
                countText = _vm.Editor.CountText,
                intervalText = _vm.Editor.IntervalText,
                enabled = _vm.Editor.Enabled,
                isCapturing = _vm.Editor.IsCapturing,
                validationError = _vm.Editor.ValidationError,
                hasValidationError = _vm.Editor.HasValidationError,
                headerText = _vm.Editor.HeaderText,
                saveButtonText = _vm.Editor.SaveButtonText
            },
            toastSequence = _vm.ToastSequence,
            toastMessage = _vm.ToastMessage,
            toastKind = _vm.ToastKind.ToString(),
            configPath = _vm.ConfigPath,
            logDirectory = _vm.LogDirectory
        };
    }

    private static object ToDeviceDto(DeviceInfo device) => new
    {
        serial = device.Serial,
        displayName = device.DisplayName,
        model = device.Model,
        manufacturer = device.Manufacturer,
        androidVersion = device.AndroidVersion,
        sdk = device.Sdk,
        state = device.State.ToString(),
        stateText = device.StateText,
        connectionKind = device.ConnectionKind.ToString(),
        connectionText = device.ConnectionText,
        screenWidth = device.ScreenWidth,
        screenHeight = device.ScreenHeight,
        screenText = device.ScreenText,
        density = device.Density,
        transportId = device.TransportId,
        isOnline = device.IsOnline
    };

    private static object ToProfileDto(MappingProfile profile) => new
    {
        id = profile.Id,
        name = profile.Name,
        summary = profile.Summary,
        referenceWidth = profile.ReferenceWidth,
        referenceHeight = profile.ReferenceHeight,
        referenceText = profile.ReferenceText,
        enabledCount = profile.EnabledCount,
        mappings = profile.Mappings.Select(mapping => new
        {
            id = mapping.Id,
            name = mapping.Name,
            virtualKey = mapping.VirtualKey,
            keyDisplay = mapping.KeyDisplay,
            x = mapping.X,
            y = mapping.Y,
            count = mapping.Count,
            intervalMs = mapping.IntervalMs,
            enabled = mapping.Enabled
        }).ToArray()
    };

    private static string GetString(JsonElement payload, string name)
    {
        return payload.ValueKind == JsonValueKind.Object &&
               payload.TryGetProperty(name, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static string GetRequiredString(JsonElement payload, string name)
    {
        var value = GetString(payload, name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"参数缺失：{name}");
        }

        return value;
    }

    private static int GetRequiredInt(JsonElement payload, string name)
    {
        if (payload.ValueKind == JsonValueKind.Object &&
            payload.TryGetProperty(name, out var value) &&
            value.TryGetInt32(out var result))
        {
            return result;
        }

        throw new InvalidOperationException($"参数缺失或无效：{name}");
    }

    private static int? GetOptionalInt(JsonElement payload, string name)
    {
        if (payload.ValueKind == JsonValueKind.Object &&
            payload.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var result))
        {
            return result;
        }

        return null;
    }

    private static bool GetRequiredBool(JsonElement payload, string name)
    {
        if (payload.ValueKind == JsonValueKind.Object &&
            payload.TryGetProperty(name, out var value) &&
            value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        throw new InvalidOperationException($"参数缺失或无效：{name}");
    }

    private static bool GetOptionalBool(JsonElement payload, string name)
    {
        return payload.ValueKind == JsonValueKind.Object &&
               payload.TryGetProperty(name, out var value) &&
               value.ValueKind is JsonValueKind.True or JsonValueKind.False &&
               value.GetBoolean();
    }
}
