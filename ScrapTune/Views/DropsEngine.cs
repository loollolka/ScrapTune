using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ScrapTune.Core;

namespace ScrapTune.Views;

public sealed record DropProgress(string Name, double Percent);

/// <summary>
/// Collects Twitch Drops by playing a Rust stream in a hidden browser (muted, lowest quality) and claiming
/// finished drops on the inventory page. The Twitch session stays inside the app's own WebView2 profile.
/// </summary>
public sealed class DropsEngine
{
    public static DropsEngine Instance { get; } = new();

    static Task<CoreWebView2Environment>? _env;
    public static Task<CoreWebView2Environment> Environment => _env ??= CoreWebView2Environment.CreateAsync(null, AppPaths.WebView);

    Window? _host;
    WebView2? _player, _helper;
    CancellationTokenSource? _cts;
    readonly Dictionary<string, DateTime> _offline = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string>? Status;
    public event Action<string>? LogLine;
    public event Action<List<DropProgress>>? Progress;

    public bool Running => _cts != null;
    public string? Channel { get; private set; }

    async Task EnsureHostAsync()
    {
        if (_host != null) return;
        _player = new WebView2();
        _helper = new WebView2();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_helper, 1);
        grid.Children.Add(_player);
        grid.Children.Add(_helper);
        // Off-screen but "visible": Twitch only counts watch time while the page is visible.
        _host = new Window
        {
            Width = 1280, Height = 400, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, ShowActivated = false, Content = grid, Title = "ScrapTune Drops",
        };
        _host.Show();
        var env = await Environment;
        await _player.EnsureCoreWebView2Async(env);
        await _helper.EnsureCoreWebView2Async(env);
        foreach (var wv in new[] { _player, _helper })
        {
            wv.CoreWebView2.IsMuted = true;
            await wv.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                "try{localStorage.setItem('video-quality','{\"default\":\"160p30\"}');localStorage.setItem('mature','true');}catch(e){}");
        }
    }

    /// <summary>Twitch user name if the app's browser profile is signed in to Twitch.</summary>
    public async Task<string?> GetLoginAsync()
    {
        await EnsureHostAsync();
        var cookies = await _helper!.CoreWebView2.CookieManager.GetCookiesAsync("https://www.twitch.tv");
        if (!cookies.Any(c => c.Name == "auth-token")) return null;
        return cookies.FirstOrDefault(c => c.Name == "login")?.Value ?? Loc.T("аккаунт Twitch", "Twitch account");
    }

    public async Task SignOutAsync()
    {
        await EnsureHostAsync();
        _helper!.CoreWebView2.CookieManager.DeleteCookiesWithDomainAndPath("auth-token", ".twitch.tv", "/");
        _helper.CoreWebView2.CookieManager.DeleteCookiesWithDomainAndPath("login", ".twitch.tv", "/");
    }

    public void Start(bool useFacepunchList, List<string> channels)
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _ = RunAsync(useFacepunchList, channels, _cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        Channel = null;
        try { _player?.CoreWebView2?.Navigate("about:blank"); } catch { }
        Status?.Invoke(Loc.T("Сбор остановлен.", "Collecting stopped."));
    }

    async Task RunAsync(bool useFacepunchList, List<string> channels, CancellationToken ct)
    {
        try
        {
            await EnsureHostAsync();
            if (await GetLoginAsync() == null)
            {
                Status?.Invoke(Loc.T("Сначала войдите в Twitch.", "Sign in to Twitch first."));
                Stop();
                return;
            }

            while (!ct.IsCancellationRequested)
            {
                Status?.Invoke(Loc.T("Ищем стрим с дропами…", "Looking for a stream with drops…"));
                var channel = await PickChannelAsync(useFacepunchList, channels, ct);
                if (channel == null)
                {
                    Status?.Invoke(Loc.T("Сейчас нет подходящих стримов. Повторим через 5 минут.", "No suitable streams right now. Trying again in 5 minutes."));
                    await Task.Delay(TimeSpan.FromMinutes(5), ct);
                    continue;
                }

                _player!.CoreWebView2.Navigate($"https://www.twitch.tv/{channel}");
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
                if (!await IsLiveAsync(ct))
                {
                    _offline[channel] = DateTime.Now;
                    LogLine?.Invoke(Loc.T($"{channel}: не в эфире, пропускаем", $"{channel}: not live, skipping"));
                    continue;
                }

                Channel = channel;
                LogLine?.Invoke(Loc.T($"Смотрим {channel}", $"Watching {channel}"));
                var watchStart = DateTime.Now;
                var nextInventory = DateTime.Now.AddMinutes(2);
                while (!ct.IsCancellationRequested)
                {
                    Status?.Invoke(Loc.T($"Смотрим {channel} · {(DateTime.Now - watchStart):hh\\:mm}", $"Watching {channel} · {(DateTime.Now - watchStart):hh\\:mm}"));
                    if (DateTime.Now >= nextInventory)
                    {
                        await CheckInventoryAsync(ct);
                        nextInventory = DateTime.Now.AddMinutes(10);
                    }
                    await Task.Delay(TimeSpan.FromSeconds(60), ct);
                    if (!await IsLiveAsync(ct))
                    {
                        LogLine?.Invoke(Loc.T($"{channel}: стрим закончился", $"{channel}: stream ended"));
                        _offline[channel] = DateTime.Now;
                        break;
                    }
                }
                Channel = null;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Log.Error("drops", e);
            Status?.Invoke(Loc.T("Ошибка: ", "Error: ") + e.Message);
            Stop();
        }
    }

    async Task<JsonElement> EvalAsync(WebView2 wv, string script)
    {
        var json = await wv.CoreWebView2.ExecuteScriptAsync(script);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    async Task<bool> IsLiveAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        const string script = @"(() => {
            document.querySelectorAll('[data-a-target=""content-classification-gate-overlay-start-watching-button""],[data-a-target=""player-overlay-mature-accept""]').forEach(b => b.click());
            const v = document.querySelector('video');
            if (v && v.paused) { v.muted = true; v.play().catch(() => {}); }
            const live = !!document.querySelector('.live-indicator-container, [data-a-target=""animated-channel-viewers-count""], .tw-channel-status-text-indicator');
            return { live: live, playing: !!v && v.readyState >= 2 };
        })()";
        var r = await EvalAsync(_player!, script);
        return r.ValueKind == JsonValueKind.Object && r.GetProperty("live").GetBoolean() && r.GetProperty("playing").GetBoolean();
    }

    async Task<string?> PickChannelAsync(bool useFacepunchList, List<string> custom, CancellationToken ct)
    {
        bool Fresh(string c) => !_offline.TryGetValue(c, out var t) || DateTime.Now - t > TimeSpan.FromMinutes(20);

        var candidates = new List<string>(custom.Where(c => c.Length > 0));
        if (useFacepunchList)
        {
            candidates.AddRange(await CollectChannelsAsync("https://twitch.facepunch.com/",
                @"Array.from(document.querySelectorAll('a[href*=""twitch.tv/""]')).map(a => a.href)", ct));
            candidates.AddRange(await CollectChannelsAsync("https://www.twitch.tv/directory/category/rust?sort=VIEWER_COUNT",
                @"Array.from(document.querySelectorAll('article')).filter(a => /drops/i.test(a.innerText))
                    .map(a => (a.querySelector('a[data-a-target=""preview-card-image-link""]') || {}).href).filter(Boolean)", ct));
        }
        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(Fresh);
    }

    async Task<List<string>> CollectChannelsAsync(string url, string linksScript, CancellationToken ct)
    {
        try
        {
            _helper!.CoreWebView2.Navigate(url);
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            var links = await EvalAsync(_helper, linksScript);
            if (links.ValueKind != JsonValueKind.Array) return new();
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "directory", "drops", "settings", "videos", "p", "search", "downloads", "jobs", "turbo" };
            return links.EnumerateArray()
                .Select(l => l.GetString() ?? "")
                .Select(href => Uri.TryCreate(href, UriKind.Absolute, out var u) && u.Host.EndsWith("twitch.tv") ? u.AbsolutePath.Trim('/').Split('/')[0] : "")
                .Where(c => c.Length > 2 && !reserved.Contains(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            Log.Error($"drops collect {url}", e);
            return new();
        }
    }

    public async Task CheckInventoryAsync(CancellationToken ct)
    {
        await EnsureHostAsync();
        _helper!.CoreWebView2.Navigate("https://www.twitch.tv/drops/inventory");
        await Task.Delay(TimeSpan.FromSeconds(12), ct);
        const string script = @"(() => {
            let claimed = 0;
            document.querySelectorAll('button').forEach(b => {
                const t = (b.innerText || '').trim().toLowerCase();
                if (/^(claim now|claim|получить|забрать)/.test(t)) { b.click(); claimed++; }
            });
            const items = [];
            document.querySelectorAll('[role=""progressbar""]').forEach(p => {
                let el = p, name = '';
                for (let i = 0; i < 6 && el && !name; i++) { el = el.parentElement; const t = el && el.querySelector('p'); if (t) name = t.innerText; }
                items.push({ name: name, percent: Number(p.getAttribute('aria-valuenow') || 0) });
            });
            return { claimed: claimed, items: items };
        })()";
        var r = await EvalAsync(_helper, script);
        if (r.ValueKind != JsonValueKind.Object) return;
        var claimed = r.GetProperty("claimed").GetInt32();
        if (claimed > 0) LogLine?.Invoke(Loc.T($"Забрано наград: {claimed}", $"Rewards claimed: {claimed}"));
        Progress?.Invoke(r.GetProperty("items").EnumerateArray()
            .Select(i => new DropProgress(i.GetProperty("name").GetString() is { Length: > 0 } name ? name : Loc.T("Дроп", "Drop"), i.GetProperty("percent").GetDouble()))
            .ToList());
    }

    public void Shutdown()
    {
        _cts?.Cancel();
        _host?.Close();
        _host = null;
    }
}
