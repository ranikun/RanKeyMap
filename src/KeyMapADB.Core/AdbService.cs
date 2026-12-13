using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace KeyMapADB.Core;

public sealed record AdbResult(
    string Command,
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    TimeSpan Duration)
{
    public bool Success => !TimedOut && ExitCode == 0;

    public string Message
    {
        get
        {
            var text = string.IsNullOrWhiteSpace(StandardError) ? StandardOutput : StandardError;
            return text.Trim();
        }
    }
}

public sealed class AdbException : Exception
{
    public AdbException(string message) : base(message)
    {
    }
}

public sealed class AdbService
{
    private readonly ILogSink _log;
    private string _adbPath = string.Empty;
    private DateTime _lastMissingWarning = DateTime.MinValue;

    public AdbService(ILogSink? log = null)
    {
        _log = log ?? NullLogSink.Instance;
    }

    public string AdbPath => _adbPath;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_adbPath) && File.Exists(_adbPath);
    public string VersionText { get; private set; } = "未检测";
    public string SourceText { get; private set; } = string.Empty;

    /// <summary>Configures and verifies an adb executable. When path is empty, auto-detection is used.</summary>
    public async Task<bool> ConfigureAsync(string? configuredPath, CancellationToken cancellationToken = default)
    {
        var location = AdbLocator.Find(configuredPath);
        if (location is null)
        {
            _adbPath = string.Empty;
            VersionText = "未找到 adb";
            SourceText = "请将 platform-tools 放到程序目录，或在设置中指定 adb.exe。";
            if (DateTime.UtcNow - _lastMissingWarning > TimeSpan.FromSeconds(30))
            {
                _lastMissingWarning = DateTime.UtcNow;
                _log.Log(LogLevel.Warning, "未找到 adb.exe。请安装 Android Platform-Tools 或在设置中指定路径。");
            }

            return false;
        }

        _adbPath = location.Path;
        SourceText = location.Source;
        var result = await RunAsync(new[] { "version" }, TimeSpan.FromSeconds(10), cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
        {
            _adbPath = string.Empty;
            VersionText = "adb 无法启动";
            _log.Log(LogLevel.Error, $"adb 启动失败：{result.Message}");
            return false;
        }

        VersionText = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim() ?? "adb";
        _log.Log(LogLevel.Success, $"ADB 已就绪：{_adbPath}（{SourceText}）");
        return true;
    }

    public async Task<AdbResult> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        string? displayCommand = null)
    {
        if (!IsConfigured)
        {
            return new AdbResult("adb", -1, string.Empty, "adb.exe 未配置或不存在。", false, TimeSpan.Zero);
        }

        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(20);
        var display = displayCommand ?? "adb " + string.Join(' ', arguments);
        var startInfo = new ProcessStartInfo(_adbPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(effectiveTimeout);
        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Error, $"无法启动 adb：{ex.Message}");
            return new AdbResult(display, -1, string.Empty, ex.Message, false, stopwatch.Elapsed);
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellationToken.IsCancellationRequested;
            TryKill(process);
        }

        var stdout = stdoutTask is { IsCompletedSuccessfully: true } ? stdoutTask.Result : string.Empty;
        var stderr = stderrTask is { IsCompletedSuccessfully: true } ? stderrTask.Result : string.Empty;
        var result = new AdbResult(
            display,
            process.HasExited ? process.ExitCode : -1,
            stdout,
            timedOut ? (string.IsNullOrWhiteSpace(stderr) ? $"命令超时（{effectiveTimeout.TotalSeconds:0.#} 秒）。" : stderr) : stderr,
            timedOut,
            stopwatch.Elapsed);

        if (result.Success)
        {
            _log.Log(LogLevel.Debug, $"{display} · {result.Duration.TotalMilliseconds:0} ms");
        }
        else
        {
            _log.Log(LogLevel.Warning, $"{display} 失败：{result.Message}");
        }

        return result;
    }

    /// <summary>Runs a binary-safe adb exec-out command and returns stdout bytes.</summary>
    public async Task<byte[]> ExecOutAsync(
        string serial,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        string? displayCommand = null)
    {
        if (!IsConfigured)
        {
            throw new AdbException("adb.exe 未配置或不存在。");
        }

        var args = new List<string> { "-s", serial };
        args.AddRange(arguments);
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(30);
        var display = displayCommand ?? "adb " + string.Join(' ', args);
        var startInfo = new ProcessStartInfo(_adbPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in args)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(effectiveTimeout);
        var stopwatch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = startInfo };
        process.Start();

        using var buffer = new MemoryStream();
        var copyTask = process.StandardOutput.BaseStream.CopyToAsync(buffer, timeoutCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            await copyTask.ConfigureAwait(false);
            await stderrTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellationToken.IsCancellationRequested;
            TryKill(process);
        }

        var stderr = stderrTask is { IsCompletedSuccessfully: true } ? stderrTask.Result : string.Empty;
        if (timedOut)
        {
            throw new AdbException($"截图命令超时（{effectiveTimeout.TotalSeconds:0.#} 秒）。");
        }

        if (process.ExitCode != 0)
        {
            throw new AdbException(string.IsNullOrWhiteSpace(stderr) ? $"adb 退出码 {process.ExitCode}" : stderr.Trim());
        }

        var bytes = buffer.ToArray();
        _log.Log(LogLevel.Debug, $"{display} · {bytes.Length} bytes · {stopwatch.ElapsedMilliseconds} ms");
        return bytes;
    }

    public async Task<IReadOnlyList<DeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(new[] { "devices", "-l" }, TimeSpan.FromSeconds(15), cancellationToken,
            "adb devices -l").ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException(result.Message);
        }

        return AdbDeviceParser.ParseDevices(result.StandardOutput)
            .Select(snapshot => new DeviceInfo
            {
                Serial = snapshot.Serial,
                RawState = snapshot.RawState,
                State = snapshot.State,
                ConnectionKind = snapshot.ConnectionKind,
                Model = snapshot.Model,
                TransportId = snapshot.TransportId
            })
            .ToList();
    }

    /// <summary>
    /// Discovers Android wireless-debugging endpoints via adb's mdns daemon and raw mDNS.
    /// Discovery does not pair or authorize a device; the UI must ask for the pairing code.
    /// </summary>
    public async Task<IReadOnlyList<LanDeviceCandidate>> DiscoverMdnsAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new AdbException("adb.exe 未配置或不存在。");
        }

        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(3.2);
        var records = new List<MdnsServiceRecord>();
        try
        {
            records.AddRange(await MdnsProbe.QueryAsync(effectiveTimeout, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Log(LogLevel.Debug, $"mDNS 探测失败：{ex.Message}");
        }

        try
        {
            var adbResult = await RunAsync(new[] { "mdns", "services" }, TimeSpan.FromSeconds(10), cancellationToken,
                "adb mdns services").ConfigureAwait(false);
            if (adbResult.Success)
            {
                records.AddRange(AdbDeviceParser.ParseMdnsServices(adbResult.StandardOutput));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Log(LogLevel.Debug, $"adb mdns services 失败：{ex.Message}");
        }

        var builders = new Dictionary<string, LanCandidateBuilder>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in records)
        {
            var key = string.IsNullOrWhiteSpace(record.InstanceName)
                ? record.Host
                : record.InstanceName;
            if (!builders.TryGetValue(key, out var builder))
            {
                builder = new LanCandidateBuilder(record.InstanceName, record.Host);
                builders[key] = builder;
            }

            builder.Merge(record);
        }

        var candidates = builders.Values
            .Select(b => b.Build())
            .Where(c => !string.IsNullOrWhiteSpace(c.Host) && (c.CanConnect || c.CanPair))
            .OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _log.Log(LogLevel.Info, $"mDNS 发现 {candidates.Count} 个无线调试候选设备。");
        return candidates;
    }

    private sealed class LanCandidateBuilder
    {
        private readonly string _instanceName;
        private string _host;
        private string? _deviceName;
        private string? _serial;
        private string? _api;
        private int? _connectPort;
        private int? _pairingPort;

        public LanCandidateBuilder(string instanceName, string host)
        {
            _instanceName = instanceName;
            _host = host;
        }

        public void Merge(MdnsServiceRecord record)
        {
            if (!string.IsNullOrWhiteSpace(record.Host) &&
                (string.IsNullOrWhiteSpace(_host) || (!_host.Contains('.') && !_host.Contains(':'))))
            {
                _host = record.Host;
            }

            _deviceName ??= record.DeviceName;
            _serial ??= record.Serial;
            _api ??= record.ApiLevel;
            if (record.IsPairing)
            {
                _pairingPort ??= record.Port;
            }
            else
            {
                _connectPort ??= record.Port;
            }
        }

        public LanDeviceCandidate Build()
            => new(_instanceName, _deviceName, _serial, _api, _host, _connectPort, _pairingPort);
    }

    public sealed record DeviceDetails(
        string Manufacturer,
        string Model,
        string AndroidVersion,
        string Sdk,
        int? ScreenWidth,
        int? ScreenHeight,
        int? Density);

    /// <summary>Reads device properties without mutating the caller's model (safe from a worker thread).</summary>
    public async Task<DeviceDetails> QueryDetailsAsync(string serial, CancellationToken cancellationToken = default)
    {
        var manufacturer = string.Empty;
        var model = string.Empty;
        var android = string.Empty;
        var sdk = string.Empty;
        var props = await RunAsync(
            new[] { "-s", serial, "shell", "getprop ro.product.manufacturer; getprop ro.product.model; getprop ro.build.version.release; getprop ro.build.version.sdk" },
            TimeSpan.FromSeconds(12),
            cancellationToken,
            $"adb -s {serial} shell getprop").ConfigureAwait(false);
        if (props.Success)
        {
            var lines = props.StandardOutput.Replace("\r\n", "\n").Split('\n');
            if (lines.Length >= 1)
            {
                manufacturer = lines[0].Trim();
            }

            if (lines.Length >= 2 && !string.IsNullOrWhiteSpace(lines[1]))
            {
                model = lines[1].Trim();
            }

            if (lines.Length >= 3)
            {
                android = lines[2].Trim();
            }

            if (lines.Length >= 4)
            {
                sdk = lines[3].Trim();
            }
        }

        int? width = null;
        int? height = null;
        int? density = null;
        var size = await RunAsync(
            new[] { "-s", serial, "shell", "wm size; wm density; dumpsys display" },
            TimeSpan.FromSeconds(18),
            cancellationToken,
            $"adb -s {serial} shell display info").ConfigureAwait(false);
        if (size.Success)
        {
            (width, height) = AdbDeviceParser.ParseCurrentDisplaySize(size.StandardOutput);
            if (width is not null)
            {
                // dumpsys display reports the current orientation (e.g. 2400x1080 in landscape).
            }
            else
            {
                (width, height) = AdbDeviceParser.ParseWmSize(size.StandardOutput);
            }

            density = AdbDeviceParser.ParseDensity(size.StandardOutput);
        }

        return new DeviceDetails(manufacturer, model, android, sdk, width, height, density);
    }

    /// <summary>Reads the current rotated display size, falling back to wm size.</summary>
    public async Task<(int? Width, int? Height)> GetCurrentDisplaySizeAsync(
        string serial,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            new[] { "-s", serial, "shell", "dumpsys display | grep mCurrentDisplayRect" },
            TimeSpan.FromSeconds(10),
            cancellationToken,
            $"adb -s {serial} current display size").ConfigureAwait(false);
        if (result.Success)
        {
            var (width, height) = AdbDeviceParser.ParseCurrentDisplaySize(result.StandardOutput);
            if (width is not null)
            {
                return (width, height);
            }
        }

        var full = await RunAsync(
            new[] { "-s", serial, "shell", "dumpsys display" },
            TimeSpan.FromSeconds(15),
            cancellationToken,
            $"adb -s {serial} dumpsys display").ConfigureAwait(false);
        if (full.Success)
        {
            var (width, height) = AdbDeviceParser.ParseCurrentDisplaySize(full.StandardOutput);
            if (width is not null)
            {
                return (width, height);
            }
        }

        var fallback = await RunAsync(
            new[] { "-s", serial, "shell", "wm size" },
            TimeSpan.FromSeconds(8),
            cancellationToken,
            $"adb -s {serial} wm size").ConfigureAwait(false);
        return fallback.Success
            ? AdbDeviceParser.ParseWmSize(fallback.StandardOutput)
            : (null, null);
    }

    /// <summary>Fills model, Android version and screen size for an authorized device.</summary>
    public async Task HydrateAsync(DeviceInfo device, CancellationToken cancellationToken = default)
    {
        if (!device.IsOnline)
        {
            return;
        }

        var details = await QueryDetailsAsync(device.Serial, cancellationToken).ConfigureAwait(false);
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
    }

    public async Task<(byte[] Bytes, int Width, int Height)> ScreenshotAsync(
        string serial,
        CancellationToken cancellationToken = default)
    {
        byte[] bytes;
        try
        {
            bytes = await ExecOutAsync(serial, new[] { "exec-out", "screencap", "-p" },
                TimeSpan.FromSeconds(40), cancellationToken,
                $"adb -s {serial} exec-out screencap -p").ConfigureAwait(false);
        }
        catch (AdbException first)
        {
            _log.Log(LogLevel.Warning, $"exec-out 截图失败，改用文件回退：{first.Message}");
            var remote = $"/sdcard/adbkeymap-{Guid.NewGuid():N}.png";
            var capture = await RunAsync(new[] { "-s", serial, "shell", "screencap", "-p", remote },
                TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            if (!capture.Success)
            {
                throw new AdbException($"截图失败：{capture.Message}");
            }

            var temp = Path.Combine(Path.GetTempPath(), $"adbkeymap-{Guid.NewGuid():N}.png");
            try
            {
                var pull = await RunAsync(new[] { "-s", serial, "pull", remote, temp },
                    TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
                if (!pull.Success || !File.Exists(temp))
                {
                    throw new AdbException($"拉取截图失败：{pull.Message}");
                }

                bytes = await File.ReadAllBytesAsync(temp, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try { File.Delete(temp); } catch { /* best effort */ }
                }

                _ = RunAsync(new[] { "-s", serial, "shell", "rm", "-f", remote },
                    TimeSpan.FromSeconds(8), CancellationToken.None);
            }
        }

        if (!PngInfo.HasSignature(bytes))
        {
            if (bytes.Length > 0)
            {
                var preview = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 160));
                _log.Log(LogLevel.Error, $"截图不是 PNG（前 160 字节）：{preview}");
            }

            throw new AdbException("设备返回的截图不是有效的 PNG 数据。");
        }

        var (width, height) = PngInfo.ReadSize(bytes);
        return (bytes, width, height);
    }

    public Task<AdbResult> ConnectAsync(string endpoint, CancellationToken cancellationToken = default)
        => RunAsync(new[] { "connect", endpoint }, TimeSpan.FromSeconds(20), cancellationToken);

    public Task<AdbResult> PairAsync(string endpoint, string code, CancellationToken cancellationToken = default)
        => RunAsync(new[] { "pair", endpoint, code }, TimeSpan.FromSeconds(60), cancellationToken,
            $"adb pair {endpoint} ******");

    public Task<AdbResult> DisconnectAsync(string endpoint, CancellationToken cancellationToken = default)
        => RunAsync(new[] { "disconnect", endpoint }, TimeSpan.FromSeconds(15), cancellationToken);

    public Task<AdbResult> TcpIpAsync(string serial, int port, CancellationToken cancellationToken = default)
        => RunAsync(new[] { "-s", serial, "tcpip", port.ToString() }, TimeSpan.FromSeconds(20), cancellationToken);

    public async Task<AdbResult> RestartServerAsync(CancellationToken cancellationToken = default)
    {
        var kill = await RunAsync(new[] { "kill-server" }, TimeSpan.FromSeconds(10), cancellationToken,
            "adb kill-server").ConfigureAwait(false);
        var start = await RunAsync(new[] { "start-server" }, TimeSpan.FromSeconds(20), cancellationToken,
            "adb start-server").ConfigureAwait(false);
        return start.Success ? start : kill;
    }

    /// <summary>
    /// Stops the ADB server used by this app. The server is a shared background
    /// process, so it is stopped only on application shutdown.
    /// </summary>
    public async Task StopServerAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return;
        }

        try
        {
            await RunAsync(new[] { "kill-server" }, TimeSpan.FromSeconds(5), cancellationToken,
                "adb kill-server").ConfigureAwait(false);
        }
        catch
        {
            // Fall through to the process-level fallback.
        }

        // adb kill-server can return before the detached server has fully exited.
        await Task.Delay(150, cancellationToken).ConfigureAwait(false);

        try
        {
            foreach (var process in Process.GetProcessesByName("adb"))
            {
                try
                {
                    var executable = process.MainModule?.FileName;
                    if (string.Equals(executable, _adbPath, StringComparison.OrdinalIgnoreCase))
                    {
                        process.Kill();
                        process.WaitForExit(2000);
                    }
                }
                catch
                {
                    // Process may already have exited or be inaccessible.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            // Shutdown must never fail because an adb process was inaccessible.
        }
    }

    public async Task<string?> GetWlanIpAsync(string serial, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            new[] { "-s", serial, "shell", "ip route; ip -f inet addr show wlan0" },
            TimeSpan.FromSeconds(12),
            cancellationToken,
            $"adb -s {serial} shell ip").ConfigureAwait(false);
        return result.Success ? AdbDeviceParser.ParseWlanIp(result.StandardOutput) : null;
    }

    /// <summary>Sends all taps in one adb shell invocation so the interval is executed on-device.</summary>
    public async Task TapAsync(
        string serial,
        int x,
        int y,
        int count,
        int intervalMs,
        int? screenWidth,
        int? screenHeight,
        CancellationToken cancellationToken = default)
    {
        if (screenWidth is > 0 && x >= screenWidth)
        {
            throw new ArgumentOutOfRangeException(nameof(x), $"X={x} 超出屏幕宽度 {screenWidth}。");
        }

        if (screenHeight is > 0 && y >= screenHeight)
        {
            throw new ArgumentOutOfRangeException(nameof(y), $"Y={y} 超出屏幕高度 {screenHeight}。");
        }

        var script = TapScriptBuilder.Build(x, y, count, intervalMs);
        var budget = TimeSpan.FromMilliseconds(Math.Max(15_000, count * (intervalMs + 1_500) + 8_000));
        var result = await RunAsync(new[] { "-s", serial, "shell", script }, budget, cancellationToken,
            $"adb -s {serial} shell input tap {x} {y} ×{count}" + (count > 1 ? $" @{intervalMs}ms" : string.Empty))
            .ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (!result.Success)
        {
            throw new AdbException(result.Message);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Process may have exited between the check and Kill.
        }
    }
}

public sealed record AdbLocation(string Path, string Source);

public static class AdbLocator
{
    public static AdbLocation? Find(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var expanded = Environment.ExpandEnvironmentVariables(configuredPath.Trim().Trim('"'));
            if (File.Exists(expanded))
            {
                return new AdbLocation(Path.GetFullPath(expanded), "设置");
            }

            // A stale configured path should not prevent the bundled/PATH adb from working.
        }

        var candidates = new List<AdbLocation>();
        var baseDirectory = AppContext.BaseDirectory;
        candidates.Add(new AdbLocation(Path.Combine(baseDirectory, "platform-tools", "adb.exe"), "程序内置"));
        candidates.Add(new AdbLocation(Path.Combine(baseDirectory, "adb.exe"), "程序目录"));

        var sdkRoots = new[]
        {
            Environment.GetEnvironmentVariable("ANDROID_HOME"),
            Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk")
        };
        foreach (var root in sdkRoots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            candidates.Add(new AdbLocation(Path.Combine(root!, "platform-tools", "adb.exe"), "Android SDK"));
        }

        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                candidates.Add(new AdbLocation(Path.Combine(directory.Trim(), "adb.exe"), "PATH"));
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate.Path))
            {
                return new AdbLocation(Path.GetFullPath(candidate.Path), candidate.Source);
            }
        }

        return null;
    }
}