using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace ClaudeUsageBar;

/// <summary>
/// claude.ai 웹 로그인 세션으로 사용량 조회.
/// 보이지 않는 WebView2(Edge 엔진)에서 claude.ai 설정 > 사용량 페이지가 쓰는 것과 같은
/// /api/organizations/{org}/usage 를 같은 출처(fetch)로 호출함. 로그인 쿠키는
/// %APPDATA%\ClaudeUsageBar\WebView2 안에만 있고, 앱이 따로 읽거나 저장하지 않음.
/// </summary>
internal sealed class ClaudeWebSource
{
    private const string Origin = "https://claude.ai";
    private readonly IntPtr _parent;
    private CoreWebView2Environment? _env;
    private CoreWebView2Controller? _ctl;

    public ClaudeWebSource(IntPtr parentHwnd) => _parent = parentHwnd;

    public async Task<CoreWebView2Environment> EnvAsync()
    {
        if (_env is not null) return _env;
        try
        {
            _env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.Dir, "WebView2"));
        }
        catch (WebView2RuntimeNotFoundException)
        {
            throw new UsageException("WebView2 런타임이 없음 — Microsoft Edge WebView2 Runtime 설치 필요");
        }
        return _env;
    }

    private async Task<CoreWebView2> CoreAsync()
    {
        if (_ctl is null)
        {
            var env = await EnvAsync();
            _ctl = await env.CreateCoreWebView2ControllerAsync(_parent);
            _ctl.IsVisible = false;
            _ctl.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _ctl.CoreWebView2.Settings.IsScriptEnabled = true;
        }
        var core = _ctl.CoreWebView2;
        if (!core.Source.StartsWith(Origin, StringComparison.OrdinalIgnoreCase))
            await NavigateAsync(core, Origin + "/robots.txt");   // 가벼운 같은 출처 페이지
        return core;
    }

    private static Task NavigateAsync(CoreWebView2 core, string url)
    {
        var tcs = new TaskCompletionSource();
        void Done(object? s, CoreWebView2NavigationCompletedEventArgs e)
        {
            core.NavigationCompleted -= Done;
            tcs.TrySetResult();
        }
        core.NavigationCompleted += Done;
        core.Navigate(url);
        return Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(20)));
    }

    private const string Script = """
        (async () => {
          try {
            const o = await fetch('/api/organizations', { credentials: 'include' });
            if (o.status !== 200) return JSON.stringify({ err: o.status });
            const orgs = await o.json();
            if (!Array.isArray(orgs) || orgs.length === 0) return JSON.stringify({ err: 'no-org' });
            const pick = orgs.find(x => (x.capabilities || []).includes('chat')) || orgs[0];
            const u = await fetch(`/api/organizations/${pick.uuid}/usage`, { credentials: 'include' });
            if (u.status !== 200) return JSON.stringify({ err: u.status });
            return JSON.stringify({ ok: await u.text() });
          } catch (e) { return JSON.stringify({ err: 'net:' + e }); }
        })()
        """;

    public async Task<UsageSnapshot> FetchAsync()
    {
        var core = await CoreAsync();
        var args = JsonSerializer.Serialize(new { expression = Script, awaitPromise = true, returnByValue = true });
        var raw = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);

        using var outer = JsonDocument.Parse(raw);
        var value = outer.RootElement.GetProperty("result").TryGetProperty("value", out var v) ? v.GetString() : null;
        if (value is null) throw new UsageException("claude.ai 응답을 읽지 못함");

        using var doc = JsonDocument.Parse(value);
        if (doc.RootElement.TryGetProperty("ok", out var ok))
            return UsageClient.Parse(ok.GetString()!);

        var err = doc.RootElement.GetProperty("err").ToString();
        if (err is "401" or "403")
        {
            // 쿠키 만료/로그아웃 → 다음 조회 때 페이지 새로 로드 (Cloudflare 확인 갱신 포함)
            await NavigateAsync(core, Origin + "/robots.txt");
            throw new UsageException("claude.ai 로그인 필요 — 위젯을 클릭해 로그인하세요", auth: true, needsLogin: true);
        }
        if (err == "429") throw new UsageException("조회가 너무 잦음(429) — 잠시 후 다시 시도", rateLimited: true);
        if (err.StartsWith("net:")) throw new UsageException("네트워크 오류 — 연결 또는 회사 프록시를 확인하세요");
        throw new UsageException($"claude.ai 응답 오류 ({err})");
    }

    /// <summary>숨은 웹 엔진 닫기 (Edge WebView2 프로세스들이 내려가서 보통 100MB 안팎을 돌려줌). 다음 조회 때 다시 염.</summary>
    public void Release()
    {
        try { _ctl?.Close(); } catch { }
        _ctl = null;
    }

    public async Task LogoutAsync()
    {
        var core = await CoreAsync();
        core.CookieManager.DeleteAllCookies();
    }
}
