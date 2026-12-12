using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace KeyMapADB.Core;

/// <summary>One mDNS service instance advertised by Android wireless debugging.</summary>
public sealed record MdnsServiceRecord(
    string InstanceName,
    string ServiceType,
    string HostName,
    string Host,
    int Port,
    IReadOnlyDictionary<string, string> Txt)
{
    public bool IsPairing => ServiceType.Contains("pairing", StringComparison.OrdinalIgnoreCase);

    public string? DeviceName =>
        Txt.GetValueOrDefault("given_name") ??
        Txt.GetValueOrDefault("name") ??
        Txt.GetValueOrDefault("model");

    public string? Serial => Txt.GetValueOrDefault("serial");
    public string? ApiLevel => Txt.GetValueOrDefault("api");
}

/// <summary>A wireless-debugging candidate after merging mDNS TXT/SRV and adb's own mdns list.</summary>
public sealed record LanDeviceCandidate(
    string InstanceName,
    string? DeviceName,
    string? Serial,
    string? ApiLevel,
    string Host,
    int? ConnectPort,
    int? PairingPort)
{
    private static string FormatHost(string host)
        => host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host;

    public string DisplayName => string.IsNullOrWhiteSpace(DeviceName) ? InstanceName : DeviceName!;
    public string Endpoint => ConnectPort is > 0 ? $"{FormatHost(Host)}:{ConnectPort}" : string.Empty;
    public string PairingEndpoint => PairingPort is > 0 ? $"{FormatHost(Host)}:{PairingPort}" : string.Empty;
    public bool CanConnect => ConnectPort is > 0 && !string.IsNullOrWhiteSpace(Host);
    public bool CanPair => PairingPort is > 0 && !string.IsNullOrWhiteSpace(Host);
    public string SerialText => string.IsNullOrWhiteSpace(Serial) ? "序列号未知" : $"S/N {Serial}";
    public string ApiText => string.IsNullOrWhiteSpace(ApiLevel) ? string.Empty : $"API {ApiLevel}";
    public string PairingText => PairingPort is > 0 ? $"配对端口 {PairingPort}" : "未广播配对服务";
}

/// <summary>
/// Minimal mDNS (DNS-SD) client for Android's _adb-tls-connect._tcp and
/// _adb-tls-pairing._tcp service types. It reads only service metadata; it does not
/// perform ADB pairing or connect to the device.
/// </summary>
public static class MdnsProbe
{
    public static readonly IPAddress MulticastAddress = IPAddress.Parse("224.0.0.251");
    public const int MdnsPort = 5353;

    /// <summary>Optional diagnostic sink used by the verification tool; null in normal UI use.</summary>
    public static Action<string>? Trace { get; set; }

    public static async Task<IReadOnlyList<MdnsServiceRecord>> QueryAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var addresses = GetLocalIPv4Addresses();
        Trace?.Invoke("mDNS interfaces: " + string.Join(", ", addresses));
        if (addresses.Count == 0)
        {
            return Array.Empty<MdnsServiceRecord>();
        }

        var query = BuildQuery(new[]
        {
            "_adb-tls-connect._tcp.local",
            "_adb-tls-pairing._tcp.local"
        });
        Trace?.Invoke("mDNS query hex: " + Convert.ToHexString(query));

        var records = new List<MdnsServiceRecord>();
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
            foreach (var address in addresses)
            {
                try
                {
                    socket.SetSocketOption(
                        SocketOptionLevel.IP,
                        SocketOptionName.AddMembership,
                        new MulticastOption(MulticastAddress, address));
                }
                catch (SocketException ex)
                {
                    Trace?.Invoke($"mDNS join failed on {address}: {ex.SocketErrorCode}");
                }
            }

            foreach (var address in addresses)
            {
                try
                {
                    socket.SetSocketOption(
                        SocketOptionLevel.IP,
                        SocketOptionName.MulticastInterface,
                        address.GetAddressBytes());
                }
                catch (SocketException)
                {
                    // Fall back to the default multicast interface.
                }

                await socket.SendToAsync(
                    query,
                    SocketFlags.None,
                    new IPEndPoint(MulticastAddress, MdnsPort),
                    cancellationToken).ConfigureAwait(false);
                Trace?.Invoke($"mDNS query sent via {address}");
            }

            var deadline = DateTime.UtcNow + timeout;
            var buffer = new byte[16 * 1024];
            while (!cancellationToken.IsCancellationRequested && DateTime.UtcNow < deadline)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                receiveCts.CancelAfter(remaining);
                try
                {
                    var response = await socket.ReceiveFromAsync(
                        buffer,
                        SocketFlags.None,
                        new IPEndPoint(IPAddress.Any, 0),
                        receiveCts.Token).ConfigureAwait(false);
                    var packet = buffer.AsSpan(0, response.ReceivedBytes).ToArray();
                    var parsed = ParseResponse(packet);
                    Trace?.Invoke($"mDNS response from {response.RemoteEndPoint}: {response.ReceivedBytes} bytes, {parsed.Count} services, hex={Convert.ToHexString(packet.AsSpan(0, Math.Min(packet.Length, 96)))}");
                    records.AddRange(parsed);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (SocketException ex)
        {
            Trace?.Invoke($"mDNS socket error: {ex.SocketErrorCode} {ex.Message}");
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            Trace?.Invoke($"mDNS error: {ex.Message}");
        }

        return records
            .GroupBy(r => $"{r.InstanceName}|{r.ServiceType}|{r.Host}|{r.Port}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static List<IPAddress> GetLocalIPv4Addresses()
    {
        var all = new List<IPAddress>();
        var withGateway = new List<IPAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            var properties = nic.GetIPProperties();
            var hasGateway = properties.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork &&
                !g.Address.Equals(IPAddress.Any));
            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                    IPAddress.IsLoopback(unicast.Address) ||
                    unicast.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                {
                    continue;
                }

                all.Add(unicast.Address);
                if (hasGateway)
                {
                    withGateway.Add(unicast.Address);
                }
            }
        }

        var selected = withGateway.Count > 0 ? withGateway : all;
        return selected.Distinct().Take(8).ToList();
    }

    private static byte[] BuildQuery(IReadOnlyList<string> names)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)0); // transaction id
        writer.Write((ushort)0); // flags
        writer.Write((ushort)names.Count);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)0);

        foreach (var name in names)
        {
            WriteName(writer, name);
            writer.Write((ushort)12); // PTR
            writer.Write((ushort)1);  // IN
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteName(BinaryWriter writer, string name)
    {
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }

        writer.Write((byte)0);
    }

    /// <summary>Parses one DNS response; public for unit testing with captured mDNS payloads.</summary>
    public static IReadOnlyList<MdnsServiceRecord> ParseResponse(byte[] data)
    {
        if (data.Length < 12)
        {
            return Array.Empty<MdnsServiceRecord>();
        }

        var questionCount = ReadUInt16(data, 4);
        var answerCount = ReadUInt16(data, 6);
        var authorityCount = ReadUInt16(data, 8);
        var additionalCount = ReadUInt16(data, 10);
        var offset = 12;

        for (var i = 0; i < questionCount; i++)
        {
            ReadName(data, ref offset);
            offset += 4;
        }

        var records = new List<DnsRecord>();
        var recordCount = answerCount + authorityCount + additionalCount;
        for (var i = 0; i < recordCount; i++)
        {
            if (offset >= data.Length)
            {
                break;
            }

            var record = new DnsRecord { Name = ReadName(data, ref offset) };
            if (offset + 10 > data.Length)
            {
                break;
            }

            record.Type = ReadUInt16(data, offset);
            record.Class = ReadUInt16(data, offset + 2);
            record.Ttl = ReadUInt32(data, offset + 4);
            var length = ReadUInt16(data, offset + 8);
            offset += 10;
            var dataStart = offset;
            var dataEnd = Math.Min(data.Length, dataStart + length);
            if (dataStart > data.Length || dataEnd < dataStart)
            {
                break;
            }

            try
            {
                switch (record.Type)
                {
                    case 1 when length >= 4:
                        record.Address = new IPAddress(data.AsSpan(dataStart, 4).ToArray());
                        break;
                    case 12:
                        record.Ptr = ReadName(data, ref dataStart);
                        break;
                    case 16:
                        record.Txt = ReadTxt(data, dataStart, dataEnd);
                        break;
                    case 28 when length >= 16:
                        record.Address = new IPAddress(data.AsSpan(dataStart, 16).ToArray());
                        break;
                    case 33 when length >= 7:
                        record.SrvPort = (data[dataStart + 4] << 8) | data[dataStart + 5];
                        var targetOffset = dataStart + 6;
                        record.Target = ReadName(data, ref targetOffset);
                        break;
                }
            }
            catch
            {
                // A malformed record must not discard other services in the packet.
            }

            records.Add(record);
            offset = dataEnd;
        }

        Trace?.Invoke("DNS records: " + string.Join(" | ", records.Select(r =>
            $"{r.Type}:{r.Name}" + (r.Target is null ? string.Empty : $"->{r.Target}:{r.SrvPort}"))));
        return BuildServices(records);
    }

    private static List<MdnsServiceRecord> BuildServices(IReadOnlyList<DnsRecord> records)
    {
        var txtByName = records
            .Where(r => r.Type == 16 && r.Txt.Count > 0)
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Txt, StringComparer.OrdinalIgnoreCase);
        var addressByName = records
            .Where(r => (r.Type == 1 || r.Type == 28) && r.Address is not null)
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.Where(r => r.Address!.AddressFamily == AddressFamily.InterNetwork)
                        .Select(r => r.Address!)
                        .FirstOrDefault() ?? g.First().Address!,
                StringComparer.OrdinalIgnoreCase);

        var result = new List<MdnsServiceRecord>();
        foreach (var srv in records.Where(r => r.Type == 33 && r.Target is not null))
        {
            var suffix = FindServiceSuffix(srv.Name);
            if (suffix is null)
            {
                continue;
            }

            var instance = srv.Name[..^suffix.Length].TrimEnd('.');
            var serviceType = suffix.TrimStart('.').Replace(".local", string.Empty, StringComparison.OrdinalIgnoreCase);
            var host = addressByName.TryGetValue(srv.Target!, out var address)
                ? address.ToString()
                : srv.Target!;
            var txt = txtByName.TryGetValue(srv.Name, out var values)
                ? values
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            result.Add(new MdnsServiceRecord(
                instance,
                serviceType,
                srv.Target!,
                host,
                srv.SrvPort,
                txt));
        }

        return result
            .GroupBy(r => $"{r.InstanceName}|{r.ServiceType}|{r.Host}|{r.Port}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static string? FindServiceSuffix(string name)
    {
        foreach (var suffix in new[]
                 {
                     "._adb-tls-connect._tcp.local",
                     "._adb-tls-pairing._tcp.local",
                     "._adb._tcp.local"
                 })
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return suffix;
            }
        }

        return null;
    }

    private static Dictionary<string, string> ReadTxt(byte[] data, int start, int end)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var position = start;
        while (position < end)
        {
            var length = data[position++];
            if (length == 0 || position + length > end)
            {
                break;
            }

            var text = Encoding.UTF8.GetString(data, position, length);
            position += length;
            var separator = text.IndexOf('=');
            if (separator > 0)
            {
                result[text[..separator]] = text[(separator + 1)..];
            }
            else if (text.Length > 0)
            {
                result[text] = string.Empty;
            }
        }

        return result;
    }

    private static string ReadName(byte[] data, ref int offset)
    {
        var labels = new List<string>();
        var position = offset;
        var jumped = false;
        var safety = 0;
        while (position < data.Length && safety++ < 128)
        {
            var length = data[position];
            if (length == 0)
            {
                position++;
                if (!jumped)
                {
                    offset = position;
                }

                break;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (position + 1 >= data.Length)
                {
                    break;
                }

                var pointer = ((length & 0x3F) << 8) | data[position + 1];
                if (!jumped)
                {
                    offset = position + 2;
                    jumped = true;
                }

                position = pointer;
                continue;
            }

            if (position + 1 + length > data.Length)
            {
                break;
            }

            labels.Add(Encoding.UTF8.GetString(data, position + 1, length));
            position += 1 + length;
        }

        return string.Join('.', labels);
    }

    private static ushort ReadUInt16(byte[] data, int offset)
        => (ushort)((data[offset] << 8) | data[offset + 1]);

    private static uint ReadUInt32(byte[] data, int offset)
        => ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) |
           ((uint)data[offset + 2] << 8) | data[offset + 3];

    private sealed class DnsRecord
    {
        public string Name { get; set; } = string.Empty;
        public ushort Type { get; set; }
        public ushort Class { get; set; }
        public uint Ttl { get; set; }
        public string? Target { get; set; }
        public string? Ptr { get; set; }
        public int SrvPort { get; set; }
        public IPAddress? Address { get; set; }
        public Dictionary<string, string> Txt { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}