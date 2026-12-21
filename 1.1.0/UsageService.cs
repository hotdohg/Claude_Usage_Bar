using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>
/// 데이터 담당(위젯이 여러 개여도 하나): 사용량 조회, 기록, Claude 상태, 알림, 브리핑 일정.
/// </summary>
public sealed class UsageService
{
    public static UsageService Instance { get; } = new();

    private readonly DispatcherTimer _poll = new();
    private readonly DispatcherTimer _minute = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly HwndSource _host;          // WebView2(보이지 않음)의 부모 창
    private ClaudeWebSource? _web;
    private LoginWindow? _login;
    private bool _fetching, _autoLoginShown;
    private DateTimeOffset _lastStatusCheck;

    // 알림 상태
    private int _lvlSession, _lvlWeekly;
    private UsageSnapshot? _prev;

    public HistoryStore History { get; } = new();
    public UsageSnapshot? Last { get; private set; }
    public string? LastError { get; private set; }
    public bool NeedsLogin { get; private set; }
    public string SourceLabel { get; private set; } = "";
    public ClaudeStatus? Status { get; private set; }

    /// <summary>값이 바뀌면(조회 성공/실패, 상태 변경) 위젯·상세창이 다시 그림.</summary>
    public event Action? Updated;
    /// <summary>알림 팝업 요청 (제목, 본문, 종류: info/warn/critical/good).</summary>
    public event Action<string, string, string>? Notify;
    /// <summary>브리핑 표시 요청.</summary>
    public event Action? BriefingDue;

    private UsageService()
    {
        History.Load();
        _host = new HwndSource(new HwndSourceParameters("ClaudeUsageBarHost") { Width = 1, Height = 1, WindowStyle = 0 });
        _poll.Tick += async (_, _) => await RefreshAsync();
        _minute.Tick += async (_, _) => await MinuteTickAsync();
    }

    public void Start()
    {
        _scheduledMinutes = Settings.Current.PollMinutes;
        _minute.Start();
        _ = RefreshAsync();
    }

    private ClaudeWebSource Web => _web ??= new ClaudeWebSource(_host.Handle);

    // ───────────────────────── 사용량 ─────────────────────────

    private async Task<UsageSnapshot> FetchAnyAsync()
    {
        string mode = Settings.Current.Source;
        bool hasCode = File.Exists(UsageClient.CredentialsPath);
        if (mode == "code" || (mode == "auto" && hasCode))
        {
            try
            {
                var s = await UsageClient.FetchAsync();
                SourceLabel = "Claude Code 로그인";
                return s;
            }
            catch (UsageException e) when (mode == "auto" && e.IsAuth) { /* claude.ai 로그인으로 */ }
        }
        try
        {
            var w = await Web.FetchAsync();
            SourceLabel = "claude.ai 로그인";
            return w;
        }
        finally
        {
            // 조회가 끝나면 숨은 웹 엔진을 닫아 메모리를 돌려줌 (로그인 쿠키는 디스크에 남아서 다음 조회 때 그대로)
            if (Settings.Current.WebRelease) Web.Release();
        }
    }

    public async Task RefreshAsync()
    {
        if (_fetching) return;
        _fetching = true;
        _poll.Stop();
        var next = TimeSpan.FromMinutes(Settings.Current.PollMinutes);
        try
        {
            var snap = await FetchAnyAsync();
            _prev = Last;
            Last = snap;
            LastError = null;
            NeedsLogin = false;
            History.Add(new Sample(snap.FetchedAt, snap.FiveHour?.Utilization, snap.SevenDay?.Utilization,
                snap.FiveHour?.ResetsAt, snap.SevenDay?.ResetsAt));
            CheckUsageAlerts(snap);
        }
        catch (UsageException e)
        {
            LastError = e.Message;
            NeedsLogin = e.NeedsLogin;
            if (e.IsRateLimited) next = TimeSpan.FromMinutes(Math.Max(10, Settings.Current.PollMinutes));
        }
        catch (Exception e) { LastError = "알 수 없는 오류: " + e.Message; AppLog.Error("사용량 조회", e); }
        finally { _fetching = false; }

        Updated?.Invoke();
        _poll.Interval = next;
        _poll.Start();

        if (NeedsLogin && !_autoLoginShown && Last is null)
        {
            _autoLoginShown = true;
            await ShowLoginAsync();
        }
        await MaybeStatusAsync();
        MaybeBriefing();
    }

    /// <summary>설정에서 조회 주기를 바꾸면 바로 반영.</summary>
    private int _scheduledMinutes = -1;

    /// <summary>
    /// 조회 주기가 바뀌었을 때만 다시 맞춤. (예전엔 설정이 바뀔 때마다 타이머를 처음부터 다시 시작해서,
    /// 설정을 자주 만지면 조회가 계속 미뤄졌음)
    /// </summary>
    public void Reschedule()
    {
        if (_fetching || Settings.Current.PollMinutes == _scheduledMinutes) return;
        _scheduledMinutes = Settings.Current.PollMinutes;
        _poll.Stop();
        _poll.Interval = TimeSpan.FromMinutes(Settings.Current.PollMinutes);
        _poll.Start();
    }

    public async Task ShowLoginAsync()
    {
        if (_login is not null) { _login.Activate(); return; }
        try
        {
            var env = await Web.EnvAsync();
            _login = new LoginWindow(env);
            _login.Closed += async (_, _) =>
            {
                bool ok = _login!.LoggedIn;
                _login = null;
                if (ok) await RefreshAsync();
            };
            _login.Show();
        }
        catch (UsageException e) { LastError = e.Message; Updated?.Invoke(); }
    }

    public async Task LogoutAsync()
    {
        try { await Web.LogoutAsync(); } catch { }
        finally { if (Settings.Current.WebRelease) Web.Release(); }
        await RefreshAsync();
    }

    public void ClearHistory()
    {
        History.Clear();
        Updated?.Invoke();
    }

    // ───────────────────────── 알림 ─────────────────────────

    private static int Level(double v) =>
        v >= Settings.Current.CriticalAt ? 2 : v >= Settings.Current.WarnAt ? 1 : 0;

    private void CheckUsageAlerts(UsageSnapshot s)
    {
        var st = Settings.Current;
        int ls = s.FiveHour is { } f ? Level(f.Utilization) : 0;
        int lw = s.SevenDay is { } w ? Level(w.Utilization) : 0;
        if (_prev is null)
        {
            // 앱을 켠 직후엔 현재 수준만 기억 (켤 때마다 알림이 뜨지 않게)
            _lvlSession = ls; _lvlWeekly = lw;
            return;
        }

        // 세션 리셋: 리셋 시각이 바뀌었고 이전 세션을 경고선 이상 썼던 경우
        if (st.NotifyReset && _prev?.FiveHour is { } p && s.FiveHour is { } c &&
            p.ResetsAt != c.ResetsAt && p.Utilization >= st.WarnAt && c.Utilization < p.Utilization)
            Notify?.Invoke("세션 리셋됨", $"5시간 세션이 새로 시작됐어요. 지금 {Fmt.Pct(c.Utilization)} 사용.", "good");

        if (st.NotifyThreshold)
        {
            if (ls > _lvlSession && s.FiveHour is { } f2)
                Notify?.Invoke(ls == 2 ? "세션 한도 임박" : "세션 사용량 경고",
                    $"5시간 세션 {Fmt.Pct(f2.Utilization)} 사용 · 리셋 {Fmt.Long(f2.ResetsAt)}", ls == 2 ? "critical" : "warn");
            if (lw > _lvlWeekly && s.SevenDay is { } w2)
                Notify?.Invoke(lw == 2 ? "주간 한도 임박" : "주간 사용량 경고",
                    $"7일 주간 {Fmt.Pct(w2.Utilization)} 사용 · 리셋 {Fmt.Long(w2.ResetsAt)}", lw == 2 ? "critical" : "warn");
        }
        _lvlSession = ls;
        _lvlWeekly = lw;
    }

    private async Task MaybeStatusAsync(bool force = false)
    {
        if (!Settings.Current.CheckStatus) { Status = null; return; }
        if (!force && DateTimeOffset.Now - _lastStatusCheck < TimeSpan.FromMinutes(5)) return;
        _lastStatusCheck = DateTimeOffset.Now;
        var prev = Status;
        var now = await StatusClient.FetchAsync();
        if (now is null) return;
        Status = now;
        if (Settings.Current.NotifyStatus && prev is not null && prev.Indicator != now.Indicator)
        {
            if (now.IsOk) Notify?.Invoke("Claude 정상화", "status.claude.com 기준 모든 서비스가 정상이에요.", "good");
            else Notify?.Invoke($"Claude {now.Korean}",
                now.Incidents.FirstOrDefault() ?? string.Join(", ", now.Degraded.Select(d => d.Name)), "warn");
        }
        Updated?.Invoke();
    }

    public Task RefreshStatusAsync() => MaybeStatusAsync(force: true);

    // ───────────────────────── 브리핑 일정 ─────────────────────────

    private async Task MinuteTickAsync()
    {
        await MaybeStatusAsync();
        MaybeBriefing();
    }

    private void MaybeBriefing()
    {
        var st = Settings.Current;
        if (!st.BriefingEnabled || Last is null) return;
        if (!TimeSpan.TryParse(st.BriefingTime, out var at)) at = TimeSpan.FromHours(9);
        if (DateTime.Now.TimeOfDay < at) return;
        if (st.LastBriefingDate?.Date == DateTime.Today) return;
        st.LastBriefingDate = DateTime.Today;
        st.Save(notify: false);
        BriefingDue?.Invoke();
    }
}
