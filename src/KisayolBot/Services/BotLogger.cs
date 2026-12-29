using System.IO;
using System.Text;

namespace KisayolBot.Services;

/// <summary>
/// Uygulama hatalarını ve önemli olayları boyut sınırlı bir log dosyasına yazar.
/// </summary>
public sealed class BotLogger
{
    private const long MaxLogBytes = 256 * 1024;
    private readonly object _sync = new();
    private readonly string _logPath;

    public BotLogger(string? logPath = null)
    {
        _logPath = logPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "KisayolBot",
            "bot.log");
    }

    public void Info(string message) => Write("INFO", message, null);

    public void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (_sync)
            {
                var dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                TrimIfNeeded();

                var line = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                    .Append(" [").Append(level).Append("] ")
                    .Append(message);

                if (ex is not null)
                {
                    line.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
                }

                line.AppendLine();
                File.AppendAllText(_logPath, line.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Log yazımı asla ana akışı bozmamalıdır.
        }
    }

    private void TrimIfNeeded()
    {
        if (!File.Exists(_logPath))
        {
            return;
        }

        var info = new FileInfo(_logPath);
        if (info.Length <= MaxLogBytes)
        {
            return;
        }

        var content = File.ReadAllText(_logPath, Encoding.UTF8);
        var halfIndex = content.Length / 2;
        var nextNewLine = content.IndexOf('\n', halfIndex);
        var trimmed = nextNewLine >= 0 && nextNewLine + 1 < content.Length
            ? content[(nextNewLine + 1)..]
            : content[halfIndex..];

        File.WriteAllText(_logPath, trimmed, Encoding.UTF8);
    }
}
