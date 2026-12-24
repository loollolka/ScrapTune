using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScrapTune.Core;

public static class AppPaths
{
    /// <summary>For tests: keeps every file ScrapTune writes inside this folder instead of the user's AppData.</summary>
    public static string? TestRoot { get; set; }

    public static string Roaming => Ensure(TestRoot is { } t ? Path.Combine(t, "Roaming") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScrapTune"));
    public static string Local => Ensure(TestRoot is { } t ? Path.Combine(t, "Local") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScrapTune"));
    public static string Backups => Ensure(Path.Combine(Roaming, "backups"));
    public static string Profiles => Ensure(Path.Combine(Roaming, "profiles"));
    public static string Tools => Ensure(Path.Combine(Local, "tools"));
    public static string Logs => Ensure(Path.Combine(Local, "logs"));
    public static string WebView => Ensure(Path.Combine(Local, "WebView2"));

    public static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }
}

public static class Log
{
    static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            var file = Path.Combine(AppPaths.Logs, $"{DateTime.Now:yyyy-MM-dd}.log");
            lock (Gate) File.AppendAllText(file, $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never break the app.
        }
    }

    public static void Error(string where, Exception e) => Write($"ERROR {where}: {e}");
}

public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
        }
        catch (Exception e)
        {
            Log.Error($"JsonStore.Load {path}", e);
        }
        return new T();
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, path, overwrite: true);
    }
}

public sealed class AppSettings
{
    public string? RustPath { get; set; }
    public string? SteamApiKeyProtected { get; set; }
    public double Gamma { get; set; } = 1.4;
    public List<string> DropChannels { get; set; } = new();
    public bool DropsUseFacepunchList { get; set; } = true;
    public List<CameraCode> CustomCameraCodes { get; set; } = new();
    public List<string> StatsHistory { get; set; } = new();
    public bool WindowsNotifications { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool TrayHintShown { get; set; }
    public List<string> FavoriteServers { get; set; } = new();
    /// <summary>Interface language: "ru", "en", or "auto" to follow the Windows display language. Null means English.</summary>
    public string? Language { get; set; }

    [JsonIgnore]
    public string? SteamApiKey
    {
        get => Secret.Unprotect(SteamApiKeyProtected);
        set => SteamApiKeyProtected = Secret.Protect(value);
    }
}

public sealed class CameraCode
{
    public string Monument { get; set; } = "";
    public string Code { get; set; } = "";
}

public static class Settings
{
    static string FilePath => Path.Combine(AppPaths.Roaming, "settings.json");
    public static AppSettings Current { get; } = JsonStore.Load<AppSettings>(FilePath);
    public static void Save() => JsonStore.Save(FilePath, Current);
}

/// <summary>Stores secrets (the Steam API key) encrypted for the current Windows user.</summary>
public static class Secret
{
    public static string? Protect(string? plain)
    {
        if (string.IsNullOrWhiteSpace(plain)) return null;
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain.Trim()), null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(data);
    }

    public static string? Unprotect(string? encoded)
    {
        if (string.IsNullOrEmpty(encoded)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(encoded), null, DataProtectionScope.CurrentUser));
        }
        catch
        {
            return null;
        }
    }
}

public static class Elevation
{
    public static bool IsAdmin
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static bool RestartAsAdmin()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Environment.ProcessPath!,
                UseShellExecute = true,
                Verb = "runas",
            });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // user declined the UAC prompt
        }
    }
}

public static class Shell
{
    public sealed record Result(int ExitCode, string Output);

    public static Result Run(string file, string args, int timeoutMs = 60_000)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(true); } catch { }
            return new Result(-1, "timeout");
        }
        var output = stdout.Result + stderr.Result;
        Log.Write($"run {file} {args} -> {p.ExitCode}");
        return new Result(p.ExitCode, output);
    }

    public static Result PowerShell(string script, int timeoutMs = 60_000)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(
            "[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script));
        return Run("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", timeoutMs);
    }

    public static void Open(string target)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            Log.Error("Shell.Open", e);
        }
    }
}
