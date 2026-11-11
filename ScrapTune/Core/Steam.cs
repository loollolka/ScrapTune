using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace ScrapTune.Core;

/// <summary>Node of Valve's text KeyValues format (.vdf / .acf).</summary>
public sealed class VdfNode
{
    public VdfNode(string key, string? value = null)
    {
        Key = key;
        Value = value;
    }

    public string Key { get; set; }
    public string? Value { get; set; }
    public List<VdfNode> Children { get; } = new();

    public VdfNode? Get(string key) =>
        Children.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

    public VdfNode GetOrAddObject(string key)
    {
        var node = Get(key);
        if (node == null)
        {
            node = new VdfNode(key);
            Children.Add(node);
        }
        return node;
    }

    public string? GetValue(string key) => Get(key)?.Value;

    public void SetValue(string key, string value)
    {
        var node = Get(key);
        if (node == null) Children.Add(new VdfNode(key, value));
        else node.Value = value;
    }
}

public static class Vdf
{
    public static VdfNode Parse(string text)
    {
        var root = new VdfNode("");
        var stack = new Stack<VdfNode>();
        stack.Push(root);
        string? pendingKey = null;
        int i = 0;

        while (true)
        {
            var token = NextToken(text, ref i, out bool quoted);
            if (token == null) break;

            if (!quoted && token == "{")
            {
                var node = new VdfNode(pendingKey ?? "");
                stack.Peek().Children.Add(node);
                stack.Push(node);
                pendingKey = null;
            }
            else if (!quoted && token == "}")
            {
                if (stack.Count > 1) stack.Pop();
                pendingKey = null;
            }
            else if (!quoted && token.StartsWith('['))
            {
                // platform conditional like [$WIN32] — ignored
            }
            else if (pendingKey == null)
            {
                pendingKey = token;
            }
            else
            {
                stack.Peek().Children.Add(new VdfNode(pendingKey, token));
                pendingKey = null;
            }
        }
        return root;
    }

    static string? NextToken(string s, ref int i, out bool quoted)
    {
        quoted = false;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            break;
        }
        if (i >= s.Length) return null;

        if (s[i] == '{' || s[i] == '}') return s[i++].ToString();

        var sb = new StringBuilder();
        if (s[i] == '"')
        {
            quoted = true;
            i++;
            while (i < s.Length && s[i] != '"')
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    i++;
                    sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', _ => s[i] });
                }
                else sb.Append(s[i]);
                i++;
            }
            i++; // closing quote
            return sb.ToString();
        }

        while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '{' && s[i] != '}' && s[i] != '"')
            sb.Append(s[i++]);
        return sb.ToString();
    }

    public static string Serialize(VdfNode root)
    {
        var sb = new StringBuilder();
        foreach (var child in root.Children) Write(sb, child, 0);
        return sb.ToString();
    }

    static void Write(StringBuilder sb, VdfNode node, int depth)
    {
        var indent = new string('\t', depth);
        if (node.Value != null)
        {
            sb.Append(indent).Append('"').Append(Escape(node.Key)).Append("\"\t\t\"").Append(Escape(node.Value)).Append("\"\n");
            return;
        }
        sb.Append(indent).Append('"').Append(Escape(node.Key)).Append("\"\n");
        sb.Append(indent).Append("{\n");
        foreach (var child in node.Children) Write(sb, child, depth + 1);
        sb.Append(indent).Append("}\n");
    }

    static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}

public static class SteamLocator
{
    public const string RustAppId = "252490";

    public static string? SteamPath
    {
        get
        {
            var path = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (string.IsNullOrEmpty(path)) return null;
            path = path.Replace('/', '\\');
            return Directory.Exists(path) ? path : null;
        }
    }

    public static bool IsSteamRunning => Process.GetProcessesByName("steam").Length > 0;

    /// <summary>Finds the Rust folder through Steam's library list.</summary>
    public static string? FindRust()
    {
        var steam = SteamPath;
        if (steam == null) return null;
        var libraries = new List<string> { steam };
        var libFile = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(libFile))
        {
            var root = Vdf.Parse(File.ReadAllText(libFile));
            var folders = root.Get("libraryfolders");
            if (folders != null)
            {
                foreach (var lib in folders.Children)
                {
                    var p = lib.Value ?? lib.GetValue("path");
                    if (!string.IsNullOrEmpty(p)) libraries.Add(p);
                }
            }
        }

        foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var manifest = Path.Combine(lib, "steamapps", $"appmanifest_{RustAppId}.acf");
            var dir = "Rust";
            if (File.Exists(manifest))
            {
                var acf = Vdf.Parse(File.ReadAllText(manifest));
                dir = acf.Get("AppState")?.GetValue("installdir") ?? dir;
            }
            var candidate = Path.Combine(lib, "steamapps", "common", dir);
            if (File.Exists(Path.Combine(candidate, "RustClient.exe"))) return candidate;
        }
        return null;
    }

    static IEnumerable<string> LocalConfigFiles()
    {
        var steam = SteamPath;
        if (steam == null) yield break;
        var userdata = Path.Combine(steam, "userdata");
        if (!Directory.Exists(userdata)) yield break;
        foreach (var user in Directory.GetDirectories(userdata))
        {
            var file = Path.Combine(user, "config", "localconfig.vdf");
            if (File.Exists(file)) yield return file;
        }
    }

    static VdfNode? RustAppNode(VdfNode root, bool create)
    {
        var store = root.Get("UserLocalConfigStore");
        if (store == null) return null;
        var steam = create
            ? store.GetOrAddObject("Software").GetOrAddObject("Valve").GetOrAddObject("Steam")
            : store.Get("Software")?.Get("Valve")?.Get("Steam");
        if (steam == null) return null;
        var apps = create ? steam.GetOrAddObject("apps") : steam.Get("apps");
        if (apps == null) return null;
        return create ? apps.GetOrAddObject(RustAppId) : apps.Get(RustAppId);
    }

    /// <summary>Rust launch options of the most recently used Steam account.</summary>
    public static string GetLaunchOptions()
    {
        var file = LocalConfigFiles().OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (file == null) return "";
        var app = RustAppNode(Vdf.Parse(File.ReadAllText(file)), create: false);
        return app?.GetValue("LaunchOptions") ?? "";
    }

    /// <summary>Writes Rust launch options for every Steam account on this PC. Steam must be closed.</summary>
    public static void SetLaunchOptions(string options)
    {
        if (IsSteamRunning) throw new InvalidOperationException(Loc.T("Steam запущен — закройте его, иначе он перезапишет параметры запуска.", "Steam is running. Close it, or it will overwrite the launch options."));
        foreach (var file in LocalConfigFiles())
        {
            BackupStore.SaveCopy(file, "steam-localconfig");
            var root = Vdf.Parse(File.ReadAllText(file));
            var app = RustAppNode(root, create: true);
            if (app == null) continue;
            app.SetValue("LaunchOptions", options.Trim());
            File.WriteAllText(file, Vdf.Serialize(root));
        }
    }

    public static bool ShutdownSteam(TimeSpan timeout)
    {
        if (!IsSteamRunning) return true;
        Shell.Open("steam://exit");
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (!IsSteamRunning) return true;
            Thread.Sleep(500);
        }
        return !IsSteamRunning;
    }

    public static void LaunchRust() => Shell.Open($"steam://rungameid/{RustAppId}");
}

/// <summary>Helpers for editing a space-separated launch option string.</summary>
public static class LaunchArgs
{
    public static List<string> Split(string options) =>
        options.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>Removes "-name value" (and "+name value") pairs from the option string.</summary>
    public static string Remove(string options, string name)
    {
        var parts = Split(options);
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i].TrimStart('-', '+');
            if (!string.Equals(p, name, StringComparison.OrdinalIgnoreCase)) continue;
            int count = i + 1 < parts.Count && !parts[i + 1].StartsWith('-') && !parts[i + 1].StartsWith('+') ? 2 : 1;
            parts.RemoveRange(i, count);
            i--;
        }
        return string.Join(' ', parts);
    }

    public static string? Get(string options, string name)
    {
        var parts = Split(options);
        for (int i = 0; i < parts.Count; i++)
        {
            if (string.Equals(parts[i].TrimStart('-', '+'), name, StringComparison.OrdinalIgnoreCase))
                return i + 1 < parts.Count ? parts[i + 1] : "";
        }
        return null;
    }
}
