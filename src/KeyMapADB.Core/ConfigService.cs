using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyMapADB.Core;

/// <summary>Owns the on-disk configuration, including atomic saves and corrupt-file recovery.</summary>
public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ILogSink _log;
    private readonly object _saveLock = new();

    public ConfigService(string? baseDirectory = null, ILogSink? log = null)
    {
        BaseDirectory = baseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADBKeyMap");
        ConfigPath = Path.Combine(BaseDirectory, "config.json");
        BackupPath = Path.Combine(BaseDirectory, "config.backup.json");
        _log = log ?? NullLogSink.Instance;
    }

    public string BaseDirectory { get; }
    public string ConfigPath { get; }
    public string BackupPath { get; }

    public AppConfig Load()
    {
        Directory.CreateDirectory(BaseDirectory);

        var config = TryLoad(ConfigPath);
        if (config is not null)
        {
            config.Normalize();
            return config;
        }

        if (File.Exists(ConfigPath))
        {
            var corruptPath = Path.Combine(BaseDirectory, $"config.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try
            {
                File.Copy(ConfigPath, corruptPath, overwrite: false);
                _log.Log(LogLevel.Warning, $"配置文件无法解析，已备份为 {Path.GetFileName(corruptPath)}");
            }
            catch (Exception ex)
            {
                _log.Log(LogLevel.Warning, $"配置文件无法解析，备份失败：{ex.Message}");
            }
        }

        var backup = TryLoad(BackupPath);
        if (backup is not null)
        {
            backup.Normalize();
            _log.Log(LogLevel.Warning, "已从备份配置恢复。");
            return backup;
        }

        _log.Log(LogLevel.Info, "未找到现有配置，已创建默认方案。");
        return AppConfig.CreateDefault();
    }

    private AppConfig? TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            return JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Warning, $"读取配置失败（{Path.GetFileName(path)}）：{ex.Message}");
            return null;
        }
    }

    public void Save(AppConfig config)
    {
        lock (_saveLock)
        {
            config.Normalize();
            Directory.CreateDirectory(BaseDirectory);
            var tempPath = ConfigPath + ".tmp";
            var json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(tempPath, json);

            if (File.Exists(ConfigPath))
            {
                try
                {
                    File.Copy(ConfigPath, BackupPath, overwrite: true);
                }
                catch
                {
                    // A backup failure must not prevent the new configuration from being written.
                }
            }

            File.Move(tempPath, ConfigPath, overwrite: true);
        }
    }

    public void Export(AppConfig config, string path)
    {
        config.Normalize();
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(path, json);
    }

    public AppConfig Import(string path)
    {
        var json = File.ReadAllText(path);
        var imported = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
                       ?? throw new InvalidDataException("文件内容不是有效的映射配置。");
        imported.Normalize();
        return imported;
    }

    /// <summary>Merges imported profiles into the current config, giving duplicate names a suffix.</summary>
    public static void MergeProfiles(AppConfig target, AppConfig imported)
    {
        foreach (var profile in imported.Profiles)
        {
            var copy = new MappingProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = profile.Name,
                ReferenceWidth = profile.ReferenceWidth,
                ReferenceHeight = profile.ReferenceHeight,
                LastDeviceSerial = profile.LastDeviceSerial
            };

            foreach (var mapping in profile.Mappings)
            {
                copy.Mappings.Add(mapping.Clone());
            }

            target.Profiles.Add(copy);
        }

        target.Normalize();
    }
}
