using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ScrapTune.Core;

/// <summary>cfg/client.cfg: one console variable per line, <c>name "value"</c>. Order and unknown lines are kept.</summary>
public sealed class ClientCfg
{
    static readonly Regex Line = new(@"^\s*(?<k>[^\s""]+)\s+(?:""(?<v>[^""]*)""|(?<v>\S*))\s*$", RegexOptions.Compiled);

    readonly List<string?> _keys = new();       // null for lines we don't understand
    readonly List<string> _raw = new();
    readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public static ClientCfg Parse(string text)
    {
        var cfg = new ClientCfg();
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            if (line.Length == 0) continue;
            var m = Line.Match(line);
            if (m.Success && !cfg._values.ContainsKey(m.Groups["k"].Value))
            {
                cfg._keys.Add(m.Groups["k"].Value);
                cfg._raw.Add(line);
                cfg._values[m.Groups["k"].Value] = m.Groups["v"].Value;
            }
            else
            {
                cfg._keys.Add(null);
                cfg._raw.Add(line);
            }
        }
        return cfg;
    }

    public static ClientCfg Load(string path) => Parse(File.ReadAllText(path));

    public IReadOnlyDictionary<string, string> Values => _values;

    public string? Get(string key) => _values.TryGetValue(key, out var v) ? v : null;

    public bool Has(string key) => _values.ContainsKey(key);

    public void Set(string key, string value)
    {
        if (!_values.ContainsKey(key))
        {
            _keys.Add(key);
            _raw.Add("");
        }
        _values[key] = value;
    }

    public string Serialize()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < _keys.Count; i++)
        {
            var key = _keys[i];
            sb.Append(key == null ? _raw[i] : $"{key} \"{_values[key]}\"").Append('\n');
        }
        return sb.ToString();
    }

    public static bool Same(string? a, string? b)
    {
        if (a == null || b == null) return a == b;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        return double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
            && double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
            && Math.Abs(x - y) < 1e-6;
    }
}

public sealed class Bind
{
    public string Key { get; set; } = "";
    public string Command { get; set; } = "";
}

/// <summary>cfg/keys.cfg: <c>bind key command;command</c>, combos look like <c>[leftctrl+1]</c>.</summary>
public static class KeysCfg
{
    public static List<Bind> Parse(string text)
    {
        var result = new List<Bind>();
        foreach (var rawLine in text.Replace("\r", "").Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("bind ", StringComparison.OrdinalIgnoreCase)) continue;
            var rest = line[5..].TrimStart();
            string key;
            if (rest.StartsWith('['))
            {
                var end = rest.IndexOf(']');
                if (end < 0) continue;
                key = rest[..(end + 1)];
                rest = rest[(end + 1)..];
            }
            else
            {
                var space = rest.IndexOf(' ');
                if (space < 0) continue;
                key = rest[..space];
                rest = rest[space..];
            }
            var command = rest.Trim();
            if (command.Length >= 2 && command[0] == '"' && command[^1] == '"') command = command[1..^1];
            result.Add(new Bind { Key = key, Command = command });
        }
        return result;
    }

    public static string Serialize(IEnumerable<Bind> binds)
    {
        var sb = new StringBuilder();
        foreach (var b in binds)
        {
            if (string.IsNullOrWhiteSpace(b.Key) || string.IsNullOrWhiteSpace(b.Command)) continue;
            sb.Append("bind ").Append(b.Key.Trim()).Append(' ').Append(b.Command.Trim()).Append('\n');
        }
        return sb.ToString();
    }
}

public enum RustFolderProblem { None, NotSelected, DirNotFound, ExeNotFound, ClientCfgNotFound, KeysCfgNotFound }

public static class RustGame
{
    public static string? Folder
    {
        get
        {
            var saved = Settings.Current.RustPath;
            if (!string.IsNullOrEmpty(saved)) return saved;
            var found = SteamLocator.FindRust();
            if (found != null)
            {
                Settings.Current.RustPath = found;
                Settings.Save();
            }
            return found;
        }
    }

    public static string? ClientCfgPath => Folder is { } f ? Path.Combine(f, "cfg", "client.cfg") : null;
    public static string? KeysCfgPath => Folder is { } f ? Path.Combine(f, "cfg", "keys.cfg") : null;
    public static string? ClientExe => Folder is { } f ? Path.Combine(f, "RustClient.exe") : null;

    public static RustFolderProblem Check(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return RustFolderProblem.NotSelected;
        if (!Directory.Exists(folder)) return RustFolderProblem.DirNotFound;
        if (!File.Exists(Path.Combine(folder, "RustClient.exe")) && !File.Exists(Path.Combine(folder, "Rust.exe"))) return RustFolderProblem.ExeNotFound;
        if (!File.Exists(Path.Combine(folder, "cfg", "client.cfg"))) return RustFolderProblem.ClientCfgNotFound;
        if (!File.Exists(Path.Combine(folder, "cfg", "keys.cfg"))) return RustFolderProblem.KeysCfgNotFound;
        return RustFolderProblem.None;
    }

    public static string Describe(RustFolderProblem p) => p switch
    {
        RustFolderProblem.NotSelected => Loc.T("Папка с Rust не выбрана. Укажите её в настройках.", "The Rust folder is not selected. Set it in Settings."),
        RustFolderProblem.DirNotFound => Loc.T("Папка с Rust не найдена. Проверьте путь в настройках.", "The Rust folder was not found. Check the path in Settings."),
        RustFolderProblem.ExeNotFound => Loc.T("В папке нет Rust.exe или RustClient.exe.", "The folder has no Rust.exe or RustClient.exe."),
        RustFolderProblem.ClientCfgNotFound => Loc.T("Не найден cfg/client.cfg. Запустите игру хотя бы один раз.", "cfg/client.cfg not found. Start the game at least once."),
        RustFolderProblem.KeysCfgNotFound => Loc.T("Не найден cfg/keys.cfg. Запустите игру хотя бы один раз.", "cfg/keys.cfg not found. Start the game at least once."),
        _ => "",
    };

    public static bool IsRunning => Process.GetProcessesByName("RustClient").Length > 0;

    public static bool Close(TimeSpan timeout)
    {
        foreach (var p in Process.GetProcessesByName("RustClient"))
        {
            try
            {
                p.CloseMainWindow();
                if (!p.WaitForExit((int)timeout.TotalMilliseconds)) p.Kill();
            }
            catch (Exception e)
            {
                Log.Error("RustGame.Close", e);
            }
        }
        return !IsRunning;
    }

    public static ClientCfg LoadClientCfg()
    {
        var path = ClientCfgPath ?? throw new InvalidOperationException(Describe(RustFolderProblem.NotSelected));
        return ClientCfg.Load(path);
    }

    public static void SaveClientCfg(ClientCfg cfg)
    {
        var path = ClientCfgPath!;
        BackupStore.SaveCopy(path, "client");
        File.WriteAllText(path, cfg.Serialize());
        Log.Write("client.cfg saved");
    }

    public static List<Bind> LoadBinds() => KeysCfg.Parse(File.ReadAllText(KeysCfgPath!));

    public static void SaveBinds(IEnumerable<Bind> binds)
    {
        var path = KeysCfgPath!;
        BackupStore.SaveCopy(path, "keys");
        File.WriteAllText(path, KeysCfg.Serialize(binds));
        Log.Write("keys.cfg saved");
    }
}

/// <summary>Timestamped copies of files taken before we overwrite them.</summary>
public static class BackupStore
{
    const int KeepPerKind = 60;

    public sealed record Entry(string Kind, string File, DateTime Time)
    {
        public string Title => Time.ToString("G");
    }

    public static void SaveCopy(string source, string kind)
    {
        if (!File.Exists(source)) return;
        var dir = AppPaths.Ensure(Path.Combine(AppPaths.Backups, kind));
        File.Copy(source, Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}{Path.GetExtension(source)}"), overwrite: true);
        foreach (var old in Directory.GetFiles(dir).OrderByDescending(f => f).Skip(KeepPerKind))
            File.Delete(old);
    }

    public static List<Entry> List(string kind)
    {
        var dir = Path.Combine(AppPaths.Backups, kind);
        if (!Directory.Exists(dir)) return new();
        return Directory.GetFiles(dir)
            .OrderByDescending(f => f)
            .Select(f => new Entry(kind, f, File.GetLastWriteTime(f)))
            .ToList();
    }
}

/// <summary>Named snapshots of the game's settings (client.cfg) or binds (keys.cfg).</summary>
public static class ProfileStore
{
    public const string SettingsKind = "settings";
    public const string BindsKind = "binds";

    static string Dir(string kind) => AppPaths.Ensure(Path.Combine(AppPaths.Profiles, kind));

    public static List<string> List(string kind) =>
        Directory.GetFiles(Dir(kind), "*.cfg").Select(Path.GetFileNameWithoutExtension).OfType<string>().OrderBy(n => n).ToList();

    public static string PathOf(string kind, string name) => Path.Combine(Dir(kind), Sanitize(name) + ".cfg");

    static string GameFile(string kind) => (kind == SettingsKind ? RustGame.ClientCfgPath : RustGame.KeysCfgPath)!;

    public static void SaveFromGame(string kind, string name) => File.Copy(GameFile(kind), PathOf(kind, name), overwrite: true);

    public static void ApplyToGame(string kind, string name)
    {
        var target = GameFile(kind);
        BackupStore.SaveCopy(target, kind == SettingsKind ? "client" : "keys");
        File.Copy(PathOf(kind, name), target, overwrite: true);
        Log.Write($"profile {kind}/{name} applied");
    }

    public static void Duplicate(string kind, string name, string newName) => File.Copy(PathOf(kind, name), PathOf(kind, newName), overwrite: false);

    public static void Rename(string kind, string name, string newName) => File.Move(PathOf(kind, name), PathOf(kind, newName));

    public static void Delete(string kind, string name) => File.Delete(PathOf(kind, name));

    public static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }
}
