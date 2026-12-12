using KeyMapADB.Core;
using Xunit;

namespace KeyMapADB.Core.Tests;

public class AdbParsingTests
{
    [Fact]
    public void ParsesMdnsServicesAndPairingPort()
    {
        const string output = """
                              List of discovered mdns services
                              adb-10AF5A06B400729-oTMWnH	_adb-tls-connect._tcp	192.168.1.23:45671
                              adb-10AF5A06B400729-oTMWnH	_adb-tls-pairing._tcp	192.168.1.23:34235
                              """;

        var records = AdbDeviceParser.ParseMdnsServices(output);

        Assert.Equal(2, records.Count);
        Assert.Equal("adb-10AF5A06B400729-oTMWnH", records[0].InstanceName);
        Assert.Equal("192.168.1.23", records[0].Host);
        Assert.Equal(45671, records[0].Port);
        Assert.False(records[0].IsPairing);
        Assert.True(records[1].IsPairing);
        Assert.Equal(34235, records[1].Port);
    }

    [Fact]
    public void ParsesMdnsTxtForDeviceNameAndSerial()
    {
        // Captured from Android 16 (V2408A) _adb-tls-connect._tcp: PTR + SRV + TXT + A.
        const string hex =
            "000084000000000100000003105f6164622d746c732d636f6e6e656374045f746370056c6f63616c00000c00010000007800381a6164622d3130414635413036423430303732392d6f544d576e48105f6164622d746c732d636f6e6e656374045f746370056c6f63616c001a6164622d3130414635413036423430303732392d6f544d576e48105f6164622d746c732d636f6e6e656374045f746370056c6f63616c000021000100000078001500000000b26707416e64726f6964056c6f63616c001a6164622d3130414635413036423430303732392d6f544d576e48105f6164622d746c732d636f6e6e656374045f746370056c6f63616c000010000100000078003e11676976656e5f6e616d653d5632343038411673657269616c3d313041463541303642343030373239086170693d33372e300b6e616d653d56323430384107416e64726f6964056c6f63616c0000010001000000780004c0a80117";
        var records = MdnsProbe.ParseResponse(Convert.FromHexString(hex));

        var service = Assert.Single(records);
        Assert.Equal("V2408A", service.DeviceName);
        Assert.Equal("10AF5A06B400729", service.Serial);
        Assert.Equal("37.0", service.ApiLevel);
        Assert.Equal("192.168.1.23", service.Host);
        Assert.Equal(45671, service.Port);
        Assert.Equal("_adb-tls-connect._tcp", service.ServiceType);
    }

    [Fact]
    public void ParsesUsbUnauthorizedAndWirelessDevices()
    {
        const string output = """
                              List of devices attached
                              R58M12345           device product:beyond1q model:SM_G973F device:beyond1 transport_id:1
                              ABCDEF              unauthorized usb:1-2 transport_id:2
                              192.168.1.50:5555   device product:raven model:Pixel_6_Pro device:raven transport_id:3
                              emulator-5554       device product:sdk_gphone64_x86_64 model:sdk_gphone64_x86_64 device:emu64xa transport_id:4
                              """;

        var devices = AdbDeviceParser.ParseDevices(output);

        Assert.Equal(4, devices.Count);
        Assert.Equal(DeviceState.Online, devices[0].State);
        Assert.Equal(ConnectionKind.Usb, devices[0].ConnectionKind);
        Assert.Equal("SM G973F", devices[0].Model);
        Assert.Equal(DeviceState.Unauthorized, devices[1].State);
        Assert.Equal(ConnectionKind.Wireless, devices[2].ConnectionKind);
        Assert.Equal(ConnectionKind.Emulator, devices[3].ConnectionKind);
    }

    [Fact]
    public void RecognizesMdnsAutoConnectedSerialAsWireless()
    {
        var devices = AdbDeviceParser.ParseDevices(
            "List of devices attached\nadb-10AF5A06B400729-oTMWnH._adb-tls-connect._tcp device product:PD2408 model:V2408A device:PD2408 transport_id:6\n");
        Assert.Single(devices);
        Assert.Equal(ConnectionKind.Wireless, devices[0].ConnectionKind);
    }

    [Fact]
    public void ParsesNoPermissionsState()
    {
        var devices = AdbDeviceParser.ParseDevices(
            "List of devices attached\r\nABC no permissions (user in plugdev group; are your udev rules wrong?); see [http://developer.android.com/tools/device.html]\r\n");
        Assert.Single(devices);
        Assert.Equal(DeviceState.NoPermissions, devices[0].State);
    }

    [Fact]
    public void ParsesCurrentDisplaySizeAfterRotation()
    {
        var (width, height) = AdbDeviceParser.ParseCurrentDisplaySize(
            "    mCurrentDisplayRect=Rect(0, 0 - 2400, 1080)\n");
        Assert.Equal(2400, width);
        Assert.Equal(1080, height);
    }

    [Fact]
    public void UsesOverrideSizeWhenPresent()
    {
        var (width, height) = AdbDeviceParser.ParseWmSize("Physical size: 1080x2400\nOverride size: 720x1600\n");
        Assert.Equal(720, width);
        Assert.Equal(1600, height);
    }

    [Fact]
    public void ExtractsWlanAddress()
    {
        const string output = "default via 192.168.1.1 dev wlan0 proto static\n192.168.1.50/24 dev wlan0 proto kernel scope link src 192.168.1.50\n";
        Assert.Equal("192.168.1.50", AdbDeviceParser.ParseWlanIp(output));
    }
}

public class TapScriptTests
{
    [Fact]
    public void BuildsSingleTap()
    {
        Assert.Equal("input tap 10 20", TapScriptBuilder.Build(10, 20, 1, 0));
    }

    [Fact]
    public void BuildsRepeatedTapsWithDeviceSideSleep()
    {
        var script = TapScriptBuilder.Build(10, 20, 3, 150);
        Assert.Equal("input tap 10 20; sleep 0.15; input tap 10 20; sleep 0.15; input tap 10 20", script);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(101, 0)]
    public void RejectsOutOfRangeCount(int count, int interval)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TapScriptBuilder.Build(0, 0, count, interval));
    }
}

public class KeyNameTests
{
    [Fact]
    public void MapsCommonKeys()
    {
        Assert.Equal("F1", KeyNames.Get(0x70));
        Assert.Equal("Space", KeyNames.Get(0x20));
        Assert.Equal("A", KeyNames.Get(0x41));
        Assert.True(KeyNames.IsBindable(0x70));
        Assert.False(KeyNames.IsBindable(0x11));
        Assert.False(KeyNames.IsBindable(0x1B));
    }
}

public class ConfigServiceTests
{
    private static string NewDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "adbkeymap-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void RoundTripsConfigurationAndDoesNotSerializeActiveProfileAlias()
    {
        var dir = NewDirectory();
        try
        {
            var service = new ConfigService(dir);
            var config = AppConfig.CreateDefault();
            config.Profiles[0].Name = "游戏";
            config.Profiles[0].ReferenceWidth = 1080;
            config.Profiles[0].ReferenceHeight = 2400;
            config.Profiles[0].Mappings.Add(new MappingItem
            {
                Name = "攻击",
                VirtualKey = 0x70,
                X = 500,
                Y = 1500,
                Count = 5,
                IntervalMs = 120
            });

            service.Save(config);
            var json = File.ReadAllText(service.ConfigPath);
            Assert.DoesNotContain("\"activeProfile\"", json);
            Assert.Contains("游戏", json);

            var loaded = service.Load();
            Assert.Single(loaded.Profiles);
            Assert.Equal("游戏", loaded.Profiles[0].Name);
            Assert.Equal(5, loaded.Profiles[0].Mappings[0].Count);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void NormalizeDisablesDuplicateEnabledKeys()
    {
        var config = AppConfig.CreateDefault();
        config.Profiles[0].Mappings.Add(new MappingItem { Name = "一", VirtualKey = 0x70, Enabled = true });
        config.Profiles[0].Mappings.Add(new MappingItem { Name = "二", VirtualKey = 0x70, Enabled = true });

        config.Normalize();

        Assert.True(config.Profiles[0].Mappings[0].Enabled);
        Assert.False(config.Profiles[0].Mappings[1].Enabled);
    }

    [Fact]
    public void ImportMergesProfilesWithUniqueNames()
    {
        var dir = NewDirectory();
        try
        {
            var service = new ConfigService(dir);
            var target = AppConfig.CreateDefault();
            var imported = AppConfig.CreateDefault();
            imported.Profiles[0].Name = target.Profiles[0].Name;
            imported.Profiles[0].Mappings.Add(new MappingItem { Name = "x", VirtualKey = 0x71 });

            ConfigService.MergeProfiles(target, imported);

            Assert.Equal(2, target.Profiles.Count);
            Assert.NotEqual(target.Profiles[0].Name, target.Profiles[1].Name);
            Assert.Single(target.Profiles[1].Mappings);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public class PngInfoTests
{
    [Fact]
    public void ReadsPngDimensions()
    {
        var header = new byte[24];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(header, 0);
        header[16] = 0;
        header[17] = 0;
        header[18] = 0x04;
        header[19] = 0x38; // 1080
        header[20] = 0;
        header[21] = 0;
        header[22] = 0x09;
        header[23] = 0x60; // 2400

        Assert.True(PngInfo.HasSignature(header));
        var (width, height) = PngInfo.ReadSize(header);
        Assert.Equal(1080, width);
        Assert.Equal(2400, height);
    }
}