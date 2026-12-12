#pragma warning disable CA1416 // This verifier targets Windows (raw input probe).
using System.Text.Json;
using KeyMapADB.Core;

if (args.Any(a => a.Equals("--raw-input", StringComparison.OrdinalIgnoreCase)))
{
    using var rawInput = new RawKeyboardInputService();
    rawInput.KeyDown += (_, e) =>
        Console.WriteLine($"RAW DOWN vk={e.VirtualKey} name={e.KeyName} scan={e.ScanCode} repeat={e.IsRepeat}");
    rawInput.KeyUp += (_, e) =>
        Console.WriteLine($"RAW UP   vk={e.VirtualKey} name={e.KeyName}");
    rawInput.Start();
    Console.WriteLine("Raw Input 监听中（8 秒）…");
    Thread.Sleep(TimeSpan.FromSeconds(8));
    rawInput.Stop();
    return 0;
}

var log = new ConsoleLog();
var adb = new AdbService(log);
var adbPath = GetOption(args, "--adb") ?? string.Empty;
if (!await adb.ConfigureAsync(adbPath))
{
    Console.Error.WriteLine("ADB 不可用。请使用 --adb 指定 adb.exe，或将 platform-tools 放到程序目录。");
    return 2;
}

if (args.Any(a => a.Equals("--mdns-parse", StringComparison.OrdinalIgnoreCase)))
{
    MdnsProbe.Trace = message => Console.Error.WriteLine("[mDNS] " + message);
    var index = Array.FindIndex(args, a => a.Equals("--mdns-parse", StringComparison.OrdinalIgnoreCase));
    var file = index >= 0 && index + 1 < args.Length ? args[index + 1] : string.Empty;
    if (!File.Exists(file))
    {
        Console.Error.WriteLine("请提供 --mdns-parse <hex-file>");
        return 8;
    }

    var packet = Convert.FromHexString(File.ReadAllText(file).Trim());
    var parsed = MdnsProbe.ParseResponse(packet);
    Console.WriteLine(JsonSerializer.Serialize(parsed, new JsonSerializerOptions { WriteIndented = true }));
    return parsed.Count == 0 ? 9 : 0;
}

if (args.Any(a => a.Equals("--mdns-raw", StringComparison.OrdinalIgnoreCase)))
{
    MdnsProbe.Trace = message => Console.Error.WriteLine("[mDNS] " + message);
    var raw = await MdnsProbe.QueryAsync(TimeSpan.FromSeconds(4));
    Console.WriteLine(JsonSerializer.Serialize(raw, new JsonSerializerOptions { WriteIndented = true }));
    return raw.Count == 0 ? 7 : 0;
}

if (args.Any(a => a.Equals("--discover", StringComparison.OrdinalIgnoreCase)))
{
    var discovered = await adb.DiscoverMdnsAsync(TimeSpan.FromSeconds(4));
    Console.WriteLine(JsonSerializer.Serialize(discovered, new JsonSerializerOptions { WriteIndented = true }));
    return discovered.Count == 0 ? 6 : 0;
}

var devices = await adb.GetDevicesAsync();
var serial = GetOption(args, "--serial") ?? devices.FirstOrDefault(d => d.IsOnline)?.Serial;
if (serial is null)
{
    Console.Error.WriteLine("没有在线设备。请连接 USB 并授权，或先 adb connect。");
    return 3;
}

var device = devices.FirstOrDefault(d => d.Serial.Equals(serial, StringComparison.OrdinalIgnoreCase));
if (device is null || !device.IsOnline)
{
    Console.Error.WriteLine($"设备 {serial} 不在线。");
    return 3;
}

var details = await adb.QueryDetailsAsync(serial);
var output = Path.GetFullPath(GetOption(args, "--screenshot")
                              ?? Path.Combine("artifacts", "verify", $"android-{DateTime.Now:yyyyMMdd-HHmmss}.png"));
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
var (screenshot, width, height) = await adb.ScreenshotAsync(serial);
await File.WriteAllBytesAsync(output, screenshot);

Console.WriteLine(JsonSerializer.Serialize(new
{
    adb = adb.AdbPath,
    adbVersion = adb.VersionText,
    serial,
    model = string.IsNullOrWhiteSpace(details.Model) ? device.Model : details.Model,
    android = details.AndroidVersion,
    screen = new { width, height },
    screenshot = new { path = output, bytes = screenshot.Length },
    devices = devices.Select(d => new { d.Serial, d.State, d.ConnectionText, d.Model })
}, new JsonSerializerOptions { WriteIndented = true }));

var tapX = GetOption(args, "--x");
var tapY = GetOption(args, "--y");
if (tapX is not null && tapY is not null)
{
    if (!int.TryParse(tapX, out var x) || !int.TryParse(tapY, out var y))
    {
        Console.Error.WriteLine("--x / --y 必须是整数。");
        return 4;
    }

    var count = int.TryParse(GetOption(args, "--count"), out var c) ? c : 1;
    var interval = int.TryParse(GetOption(args, "--interval"), out var i) ? i : 100;
    var sw = System.Diagnostics.Stopwatch.StartNew();
    try
    {
        await adb.TapAsync(serial, x, y, count, interval, width, height);
        sw.Stop();
        Console.WriteLine($"TAP OK ({x},{y}) ×{count} interval={interval}ms in {sw.ElapsedMilliseconds}ms");
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("TAP FAILED: " + ex.Message);
        return 5;
    }
}

return 0;

static string? GetOption(string[] args, string name)
{
    for (var index = 0; index < args.Length - 1; index++)
    {
        if (args[index].Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            return args[index + 1];
        }
    }

    return null;
}

internal sealed class ConsoleLog : ILogSink
{
    public void Log(LogLevel level, string message)
    {
        if (level == LogLevel.Debug)
        {
            return;
        }

        Console.Error.WriteLine($"[{level}] {message}");
    }
}