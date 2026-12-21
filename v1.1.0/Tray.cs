using System.Windows;
using SD = System.Drawing;
using SD2 = System.Drawing.Drawing2D;
using WF = System.Windows.Forms;

namespace ClaudeUsageBar;

/// <summary>
/// 알림 영역(시계 옆) 아이콘. 아이콘 자체가 세션(위)·주간(아래) 막대로 사용량을 보여줌.
/// 왼쪽 클릭: 상세 차트 · 오른쪽 클릭: 메뉴.
/// </summary>
internal sealed class Tray : IDisposable
{
    private readonly WF.NotifyIcon _icon = new();
    private IntPtr _hIcon;
    private readonly WF.ToolStripMenuItem _toggle, _taskbar, _float, _clickThrough, _startup, _update;
    private readonly WF.ToolStripMenuItem _tileAttached, _tileSolo, _tileOff, _tileFold;
    private readonly WF.ToolStripMenuItem _adjust, _todo, _timer, _memo, _launch, _off, _lock;

    public Tray()
    {
        var menu = new WF.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        WF.ToolStripMenuItem Item(string text, Action act)
        {
            var i = new WF.ToolStripMenuItem(text);
            i.Click += (_, _) => Application.Current.Dispatcher.BeginInvoke(act);
            menu.Items.Add(i);
            return i;
        }

        Item("상세 차트", App.ShowDetailAtCursor).Font = new SD.Font(menu.Font, SD.FontStyle.Bold);
        Item("Claude 열기", App.OpenClaude);
        Item("지금 새로고침", () => _ = UsageService.Instance.RefreshAsync());
        Item("오늘의 브리핑", App.ShowBriefing);
        menu.Items.Add(new WF.ToolStripSeparator());
        _adjust = Item("오늘 근무 조정…", App.ShowTodayAdjust);
        _todo = Item("할 일", App.ShowTodo);
        _timer = Item("타이머 · 스톱워치", App.ShowTimer);
        var tile = new WF.ToolStripMenuItem("근무 타일");
        WF.ToolStripMenuItem TileItem(string text, string mode)
        {
            var i = new WF.ToolStripMenuItem(text);
            i.Click += (_, _) => Application.Current.Dispatcher.BeginInvoke(() => App.SetTileMode(mode));
            tile.DropDownItems.Add(i);
            return i;
        }
        _tileAttached = TileItem("떠 있는 위젯에 붙이기", "attached");
        _tileSolo = TileItem("따로 띄우기", "standalone");
        _tileOff = TileItem("끄기", "off");
        tile.DropDownItems.Add(new WF.ToolStripSeparator());
        _tileFold = new WF.ToolStripMenuItem("접기 (한 줄만)");
        _tileFold.Click += (_, _) => Application.Current.Dispatcher.BeginInvoke(() =>
        {
            var s = Settings.Current; s.TileCollapsed = !s.TileCollapsed; s.Save();
        });
        tile.DropDownItems.Add(_tileFold);
        menu.Items.Add(tile);
        _memo = Item("빠른 메모", App.ShowMemo);
        _launch = new WF.ToolStripMenuItem("빠른 실행");
        menu.Items.Add(_launch);
        _off = Item("화면 끄기", App.MonitorsOff);
        _lock = Item("잠금 + 화면 끄기", App.LockAndMonitorsOff);
        menu.Items.Add(new WF.ToolStripSeparator());
        _toggle = Item("위젯 숨기기", App.ToggleWidgetsHidden);
        _taskbar = Item("작업표시줄 위젯", () => { var s = Settings.Current; s.TaskbarEnabled = !s.TaskbarEnabled; s.Save(); });
        _float = Item("떠 있는 위젯", () => { var s = Settings.Current; s.FloatEnabled = !s.FloatEnabled; s.Save(); });
        _clickThrough = Item("떠 있는 위젯 클릭 통과", App.ToggleClickThrough);
        menu.Items.Add(new WF.ToolStripSeparator());
        Item("설정…", App.ShowSettings);
        _startup = Item("Windows 시작 시 실행", () => Startup.Set(!Startup.IsEnabled));
        _update = Item("업데이트 확인", () =>
        {
            if (ClaudeUsageBar.Update.Available is { } a) ClaudeUsageBar.Update.Ask(a);
            else _ = ClaudeUsageBar.Update.CheckAsync(manual: true);
        });
        Item("종료", () => Application.Current.Shutdown());

        menu.Opening += (_, _) =>
        {
            _update.Text = ClaudeUsageBar.Update.Available is { } up ? $"⬆ v{up.Version}로 업데이트" : "업데이트 확인";
            var s = Settings.Current;
            _toggle.Text = App.WidgetsHidden ? "위젯 보이기" : "위젯 숨기기";
            _toggle.ShortcutKeyDisplayString = s.HotkeyToggle;
            _taskbar.Checked = s.TaskbarEnabled;
            _float.Checked = s.FloatEnabled;
            _clickThrough.Checked = s.FloatClickThrough;
            _clickThrough.Enabled = s.FloatEnabled;
            _clickThrough.ShortcutKeyDisplayString = s.HotkeyClickThrough;
            _startup.Checked = Startup.IsEnabled;
            _tileAttached.Checked = s.TileMode == "attached";
            _tileSolo.Checked = s.TileMode == "standalone";
            _tileOff.Checked = s.TileMode == "off";
            _tileFold.Checked = s.TileCollapsed;
            _tileFold.Enabled = s.TileMode != "off";
            _adjust.Visible = s.FeatWork;
            _todo.Visible = s.FeatTodo;
            _todo.Text = TodoStore.Instance.Remaining > 0 ? $"할 일 ({TodoStore.Instance.Remaining})" : "할 일";
            _timer.Visible = s.FeatTimer;
            _timer.Text = TimerService.Instance.Line() ?? "타이머 · 스톱워치";
            _memo.Visible = s.FeatMemo;
            _off.Visible = _lock.Visible = s.FeatScreen;
            _launch.Visible = s.FeatLaunch && s.Launchers.Count > 0;
            _launch.DropDownItems.Clear();
            foreach (var l in s.Launchers.Where(l => !string.IsNullOrWhiteSpace(l.Target)))
            {
                var li = l;
                var mi = new WF.ToolStripMenuItem(string.IsNullOrWhiteSpace(l.Name) ? Launch.DefaultName(l.Target) : l.Name) { ToolTipText = l.Target };
                mi.Click += (_, _) => Application.Current.Dispatcher.BeginInvoke(() => Launch.Open(li));
                _launch.DropDownItems.Add(mi);
            }
        };

        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WF.MouseButtons.Left) Application.Current.Dispatcher.BeginInvoke(App.ShowDetailAtCursor);
        };
        Update();
        _icon.Visible = Settings.Current.TrayIcon;
    }

    private Action? _balloonClick;
    private bool _balloonHooked;

    /// <summary>
    /// Windows 알림 (알림 센터에 남음). 트레이 아이콘 알림을 쓰므로 트레이 아이콘이 켜져 있어야 함.
    /// </summary>
    public bool Balloon(string title, string body, Action? onClick)
    {
        if (!_icon.Visible) return false;
        if (!_balloonHooked)
        {
            _balloonHooked = true;
            _icon.BalloonTipClicked += (_, _) => _balloonClick?.Invoke();
        }
        _balloonClick = onClick;
        _icon.BalloonTipTitle = title.Length > 60 ? title[..60] : title;
        _icon.BalloonTipText = body.Length > 250 ? body[..250] : body;
        _icon.BalloonTipIcon = WF.ToolTipIcon.Info;
        _icon.ShowBalloonTip(10000);
        return true;
    }

    public void ApplySettings()
    {
        _icon.Visible = Settings.Current.TrayIcon;
        Update();
    }

    /// <summary>아이콘 그림과 툴팁을 현재 사용량으로 갱신.</summary>
    public void Update()
    {
        var svc = UsageService.Instance;
        var snap = svc.Last;
        double? s = snap?.FiveHour?.Utilization, w = snap?.SevenDay?.Utilization;

        string tip = snap is null
            ? "Claude 사용량 — " + (svc.LastError ?? "불러오는 중")
            : $"Claude · 세션 {Fmt.Pct(s)} · 주간 {Fmt.Pct(w)}";
        if (svc.Status is { IsOk: false } st) tip += $" · ⚠ {st.Korean}";
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;

        var t = Theme.Current();
        var session = ((System.Windows.Media.SolidColorBrush)t.SessionBrush).Color;
        var weekly = ((System.Windows.Media.SolidColorBrush)t.WeeklyBrush).Color;

        using var bmp = new SD.Bitmap(32, 32);
        using (var g = SD.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SD2.SmoothingMode.AntiAlias;
            g.Clear(SD.Color.Transparent);
            using (var bg = new SD.SolidBrush(SD.Color.FromArgb(255, 28, 28, 28)))
            using (var path = Rounded(new SD.RectangleF(1, 1, 30, 30), 7))
                g.FillPath(bg, path);

            void BarRow(float y, double? v, System.Windows.Media.Color c)
            {
                using var track = new SD.SolidBrush(SD.Color.FromArgb(255, 70, 70, 70));
                using var fill = new SD.SolidBrush(SD.Color.FromArgb(255, c.R, c.G, c.B));
                using (var p = Rounded(new SD.RectangleF(5, y, 22, 7), 3.5f)) g.FillPath(track, p);
                if (v is { } val && val > 0)
                {
                    float wpx = Math.Max(5, (float)(Math.Clamp(val, 0, 100) / 100 * 22));
                    using var p = Rounded(new SD.RectangleF(5, y, wpx, 7), 3.5f);
                    g.FillPath(fill, p);
                }
            }
            BarRow(8, s, session);
            BarRow(17, w, weekly);

            // 경고/오류는 오른쪽 위 점 (툴팁에 이유가 같이 나옴)
            bool error = svc.LastError is not null && snap is null;
            bool warn = s >= Settings.Current.WarnAt || w >= Settings.Current.WarnAt;
            if (error || warn)
            {
                var c = error || s >= Settings.Current.CriticalAt || w >= Settings.Current.CriticalAt
                    ? SD.Color.FromArgb(255, 220, 60, 61) : SD.Color.FromArgb(255, 251, 179, 21);
                using var dot = new SD.SolidBrush(c);
                using var ring = new SD.Pen(SD.Color.FromArgb(255, 28, 28, 28), 2);
                g.FillEllipse(dot, 21, 0, 10, 10);
                g.DrawEllipse(ring, 21, 0, 10, 10);
            }
        }

        var old = _hIcon;
        _hIcon = bmp.GetHicon();
        _icon.Icon = SD.Icon.FromHandle(_hIcon);
        if (old != IntPtr.Zero) Native.DestroyIcon(old);
    }

    private static SD2.GraphicsPath Rounded(SD.RectangleF r, float rad)
    {
        var p = new SD2.GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_hIcon != IntPtr.Zero) Native.DestroyIcon(_hIcon);
    }
}
