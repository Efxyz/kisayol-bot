using System.IO;
using System.Text.Json;
using KisayolBot.Models;

namespace KisayolBot.Services;

/// <summary>
/// AppConfig nesnesini atomik biçimde JSON dosyasına kaydeder ve yükler.
/// </summary>
public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly BotLogger? _logger;

    public string FilePath { get; }

    public ConfigStore(string? filePath = null, BotLogger? logger = null)
    {
        FilePath = filePath ?? GetDefaultConfigPath();
        _logger = logger;
    }

    public static string GetDefaultConfigPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "KisayolBot",
            "config.json");

    public AppConfig Load()
    {
        if (!File.Exists(FilePath))
        {
            return new AppConfig();
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            if (config is null)
            {
                return new AppConfig();
            }

            Normalize(config);
            return config;
        }
        catch (Exception ex)
        {
            _logger?.Error("Config okunamadı, bozuk dosya yedekleniyor.", ex);
            BackupCorruptFile();
            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        Normalize(config);

        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = FilePath + ".tmp";
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, FilePath, overwrite: true);
    }

    private static void Normalize(AppConfig config)
    {
        config.Shortcuts ??= new List<ShortcutItem>();
        foreach (var item in config.Shortcuts)
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                item.Id = Guid.NewGuid().ToString("N");
            }

            item.Name ??= string.Empty;
            item.Text ??= string.Empty;
            item.Trigger ??= new TriggerBinding();
            item.RandomSentences ??= new List<string>();
            item.RepeatCooldown = Math.Clamp(item.RepeatCooldown, 0, 1000);
        }

        config.PasteDelayMs = Math.Clamp(config.PasteDelayMs, 10, 1000);
        config.EnterDelayMs = Math.Clamp(config.EnterDelayMs, 10, 1000);
        config.ClipboardRestoreDelayMs = Math.Clamp(config.ClipboardRestoreDelayMs, 50, 2000);
    }

    private void BackupCorruptFile()
    {
        try
        {
            var backupPath = $"{FilePath}.corrupt.{DateTime.Now:yyyyMMddHHmmss}";
            File.Move(FilePath, backupPath, overwrite: true);
        }
        catch
        {
            // Yedekleme başarısız olsa da varsayılan config döndürülür.
        }
    }
}
