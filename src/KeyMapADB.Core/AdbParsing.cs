using System.Globalization;
using System.Text.RegularExpressions;

namespace KeyMapADB.Core;

public sealed record AdbDeviceSnapshot(
    string Serial,
    string RawState,
    DeviceState State,
    ConnectionKind ConnectionKind,
    string Model,
    string Product,
    string Device,
    string TransportId);

public static class AdbDeviceParser
{
    /// <summary>
    /// Parses <c>adb devices -l</c>. Lines may be "serial state key:value ..."; state can be
    /// multi-word for the "no permissions" case, so we do not rely on a fixed column count.
    /// </summary>
    public static IReadOnlyList<AdbDeviceSnapshot> ParseDevices(string output)
    {
        var results = new List<AdbDeviceSnapshot>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return results;
        }

        foreach (var rawLine in output.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 ||
                line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("* daemon", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("adb server", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var firstSpace = line.IndexOf(' ');
            if (firstSpace <= 0)
            {
                continue;
            }

            var serial = line[..firstSpace];
            var rest = line[(firstSpace + 1)..].Trim();
            var stateText = rest;
            var extras = string.Empty;

            // Device list extras begin with tokens such as "product:", "model:", "usb:".
            var extraMatch = Regex.Match(rest, @"\s(?=(product|model|device|transport_id|usb|features):)", RegexOptions.IgnoreCase);
            if (extraMatch.Success)
            {
                stateText = rest[..extraMatch.Index].Trim();
                extras = rest[extraMatch.Index..].Trim();
            }

            var state = stateText.ToLowerInvariant() switch
            {
                "device" => DeviceState.Online,
                "unauthorized" => DeviceState.Unauthorized,
                "offline" => DeviceState.Offline,
                _ when stateText.Contains("no permissions", StringComparison.OrdinalIgnoreCase) => DeviceState.NoPermissions,
                _ => DeviceState.Unknown
            };

            var fields = extras.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split(':', 2))
                .Where(p => p.Length == 2)
                .ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);

            var connection = serial.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase)
                ? ConnectionKind.Emulator
                : serial.Contains(':') ||
                  serial.Contains("_adb-tls-", StringComparison.OrdinalIgnoreCase)
                    ? ConnectionKind.Wireless
                    : ConnectionKind.Usb;

            results.Add(new AdbDeviceSnapshot(
                serial,
                stateText,
                state,
                connection,
                fields.GetValueOrDefault("model", string.Empty).Replace('_', ' '),
                fields.GetValueOrDefault("product", string.Empty),
                fields.GetValueOrDefault("device", string.Empty),
                fields.GetValueOrDefault("transport_id", string.Empty)));
        }

        return results;
    }

    /// <summary>
    /// Parses the tabular output of <c>adb mdns services</c>. Example:
    /// <c>adb-...-XYZ  _adb-tls-connect._tcp  192.168.1.23:45671</c>
    /// </summary>
    public static IReadOnlyList<MdnsServiceRecord> ParseMdnsServices(string output)
    {
        var result = new List<MdnsServiceRecord>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return result;
        }

        foreach (var rawLine in output.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 ||
                line.StartsWith("List of discovered", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var match = Regex.Match(line,
                @"^(?<name>\S+)\s+(?<type>_adb[A-Za-z0-9._-]*)\s+(?<host>\[[^\]]+\]|[^\s:]+):(?<port>\d+)\s*$",
                RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                continue;
            }

            var host = match.Groups["host"].Value.Trim('[', ']');
            var port = int.Parse(match.Groups["port"].Value, CultureInfo.InvariantCulture);
            var serviceType = match.Groups["type"].Value;
            result.Add(new MdnsServiceRecord(
                match.Groups["name"].Value,
                serviceType,
                string.Empty,
                host,
                port,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)));
        }

        return result;
    }

    /// <summary>Parses the current display rectangle, which follows rotation (unlike wm size).</summary>
    public static (int? Width, int? Height) ParseCurrentDisplaySize(string output)
    {
        var match = Regex.Match(
            output ?? string.Empty,
            @"mCurrentDisplayRect=Rect\(\s*0,\s*0\s*-\s*(\d+),\s*(\d+)\s*\)",
            RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return (null, null);
        }

        return (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>Returns the override size when present, otherwise the physical size.</summary>
    public static (int? Width, int? Height) ParseWmSize(string output)    {
        var matches = Regex.Matches(output ?? string.Empty, @"(?:Physical|Override) size:\s*(\d+)\s*x\s*(\d+)", RegexOptions.IgnoreCase);
        if (matches.Count == 0)
        {
            return (null, null);
        }

        var selected = matches.Cast<Match>().LastOrDefault(m => m.Value.Contains("Override", StringComparison.OrdinalIgnoreCase))
                       ?? matches[^1];
        return (int.Parse(selected.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(selected.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    public static int? ParseDensity(string output)
    {
        var match = Regex.Match(output ?? string.Empty, @"(?:Physical|Override) density:\s*(\d+)", RegexOptions.IgnoreCase);
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Extracts a private IPv4 address, preferring a wlan interface.</summary>
    public static string? ParseWlanIp(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var addresses = Regex.Matches(output, @"\b(?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}\b")
            .Select(m => m.Value)
            .Where(ip => !ip.StartsWith("127.") && ip != "0.0.0.0")
            .Distinct()
            .ToList();

        if (addresses.Count == 0)
        {
            return null;
        }

        // "ip route" lists the gateway on a wlan line; "ip addr" marks the local address with src.
        var srcMatch = Regex.Match(output, @"\bsrc\s+((?:25[0-5]|2[0-4]\d|1?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3})\b");
        if (srcMatch.Success && addresses.Contains(srcMatch.Groups[1].Value))
        {
            return srcMatch.Groups[1].Value;
        }

        foreach (var line in output.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Contains("wlan", StringComparison.OrdinalIgnoreCase) &&
                !line.TrimStart().StartsWith("default", StringComparison.OrdinalIgnoreCase))
            {
                var ip = addresses.FirstOrDefault(line.Contains);
                if (ip is not null)
                {
                    return ip;
                }
            }
        }

        return addresses[0];
    }
}

public static class PngInfo
{
    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public static bool HasSignature(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 24 && bytes[..8].SequenceEqual(Signature);

    public static (int Width, int Height) ReadSize(ReadOnlySpan<byte> bytes)
    {
        if (!HasSignature(bytes))
        {
            throw new InvalidDataException("不是有效的 PNG 数据。");
        }

        var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        if (width <= 0 || height <= 0 || width > 30_000 || height > 30_000)
        {
            throw new InvalidDataException($"PNG 尺寸异常：{width}×{height}");
        }

        return (width, height);
    }
}

public static class TapScriptBuilder
{
    public const int MaxTapCount = 100;

    public static string Build(int x, int y, int count, int intervalMs)
    {
        if (x < 0 || y < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(x), "坐标必须为非负整数。");
        }

        if (count is < 1 or > MaxTapCount)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"触发次数必须在 1–{MaxTapCount} 之间。");
        }

        if (intervalMs is < 0 or > 60_000)
        {
            throw new ArgumentOutOfRangeException(nameof(intervalMs), "触发间隔必须在 0–60000 ms 之间。");
        }

        var commands = new List<string>(count * 2);
        for (var i = 0; i < count; i++)
        {
            commands.Add($"input tap {x} {y}");
            if (i < count - 1 && intervalMs > 0)
            {
                commands.Add($"sleep {intervalMs / 1000d:0.###}");
            }
        }

        return string.Join("; ", commands);
    }
}
