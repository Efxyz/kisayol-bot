using System.Diagnostics;
using Microsoft.Win32;

namespace KisayolBot.Services;

public interface IStartupManager
{
    bool IsEnabled();
    void SetEnabled(bool enabled);
    string BuildStartupCommand(string exePath);
}

/// <summary>
/// Windows HKCU Run kayıt defteri üzerinden otomatik başlangıcı yönetir.
/// </summary>
public sealed class RegistryStartupManager : IStartupManager
{
    public const string DefaultRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "KisayolBot";

    private readonly string _runSubKey;
    private readonly string _valueName;
    private readonly Func<string?> _exePathResolver;

    public RegistryStartupManager(
        string runSubKey = DefaultRunSubKey,
        string valueName = DefaultValueName,
        Func<string?>? exePathResolver = null)
    {
        _runSubKey = runSubKey;
        _valueName = valueName;
        _exePathResolver = exePathResolver ?? (() => Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName);
    }

    public string BuildStartupCommand(string exePath)
    {
        var trimmed = exePath.Trim().Trim('"');
        return $"\"{trimmed}\" --minimized";
    }

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_runSubKey, writable: false);
        var value = key?.GetValue(_valueName) as string;
        return !string.IsNullOrWhiteSpace(value);
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_runSubKey, writable: true)
            ?? throw new InvalidOperationException("Windows başlangıç kayıt defteri anahtarı açılamadı.");

        if (!enabled)
        {
            if (key.GetValue(_valueName) is not null)
            {
                key.DeleteValue(_valueName, throwOnMissingValue: false);
            }
            return;
        }

        var exePath = _exePathResolver();
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new InvalidOperationException("Uygulama çalıştırılabilir dosya yolu belirlenemedi.");
        }

        key.SetValue(_valueName, BuildStartupCommand(exePath), RegistryValueKind.String);
    }
}
