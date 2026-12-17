using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ClaudeUsageBar;

/// <summary>
/// 사용량 브리핑: 쌓인 기록으로 계산한 요약 (AI 호출 없음 → 사용량을 쓰지 않음).
/// 지금 상태 · 주간 페이스 · 어제 요약 · 자주 쓰는 시간대 · Claude 서비스 상태.
/// </summary>
public static class BriefingBuilder
{
    public sealed record Section(string Title, List<string> Lines);

    private static readonly CultureInfo Ko = new("ko-KR");

    public static List<Section> Build(IReadOnlyList<Sample> h, UsageSnapshot? now, ClaudeStatus? status, bool includeStatus)
    {
        var list = new List<Section>();
        var t = DateTimeOffset.Now;

        // 1) 지금
        var cur = new List<string>();
        if (now is null) cur.Add("아직 사용량을 불러오지 못했어요.");
        else
        {
            if (now.FiveHour is { } f)
            {
                bool idle = f.Utilization <= 0 || f.ResetsAt is null || f.ResetsAt <= t;
                cur.Add(idle
                    ? "5시간 세션: 비어 있음 — 다음 사용부터 새 5시간이 시작돼요."
                    : $"5시간 세션: {Fmt.Pct(f.Utilization)} 사용, 리셋 {Fmt.Long(f.ResetsAt)}");
            }
            if (now.SevenDay is { } w)
                cur.Add($"7일 주간: {Fmt.Pct(w.Utilization)} 사용, 리셋 {Fmt.Long(w.ResetsAt)}");
            foreach (var o in now.Others)
                cur.Add($"{Fmt.FriendlyKey(o.Key)}: {Fmt.Pct(o.Utilization)}");
        }
        list.Add(new Section("지금", cur));

        // 2) 주간 페이스
        if (now?.SevenDay is { ResetsAt: { } r7 } wk)
        {
            var pace = new List<string>();
            double daysLeft = Math.Max(0.05, (r7 - t).TotalDays);
            double elapsed = Math.Clamp(7 - daysLeft, 0, 7);
            double left = Math.Max(0, 100 - wk.Utilization);
            pace.Add($"리셋까지 {daysLeft:0.#}일 — 하루 평균 {left / daysLeft:0}%씩 쓸 수 있어요.");
            double even = elapsed / 7 * 100;   // 고르게 썼을 때 지금쯤 사용량
            if (elapsed >= 0.5)
            {
                double diff = wk.Utilization - even;
                pace.Add(diff > 10 ? $"균등 페이스({even:0}%)보다 {diff:0}%p 빠름 — 남은 기간 조절이 필요해요."
                       : diff < -10 ? $"균등 페이스({even:0}%)보다 {-diff:0}%p 여유 있음."
                       : $"균등 페이스({even:0}%)와 비슷하게 쓰고 있어요.");
            }
            list.Add(new Section("주간 페이스", pace));
        }

        // 3) 어제 요약
        var yStart = new DateTimeOffset(DateTime.Today.AddDays(-1));
        var yEnd = new DateTimeOffset(DateTime.Today);
        var yday = h.Where(s => s.T >= yStart && s.T < yEnd).ToList();
        var ys = new List<string>();
        if (yday.Count < 3) ys.Add("어제 기록이 부족해요 (위젯이 켜져 있던 시간만 기록돼요).");
        else
        {
            var sessions = yday.Where(s => s.H5 > 0 && s.R5 is not null)
                               .GroupBy(s => s.R5!.Value.ToUnixTimeSeconds() / 60).ToList();
            double peak = yday.Max(s => s.H5 ?? 0);
            int hits = sessions.Count(g => g.Max(s => s.H5 ?? 0) >= 99.5);
            ys.Add($"세션 {sessions.Count}번 사용, 최고 {peak:0}%" + (hits > 0 ? $", 한도 도달 {hits}번" : ", 한도 도달 없음"));
            var d7 = yday.Where(s => s.D7 is not null).ToList();
            if (d7.Count >= 2)
            {
                double inc = d7[^1].D7!.Value - d7[0].D7!.Value;
                if (inc >= 0) ys.Add($"주간 사용량 +{inc:0}%p 늘어남");
            }
        }
        list.Add(new Section("어제", ys));

        // 4) 자주 쓰는 시간대 (최근 7일, 세션 사용률 증가량을 시간대별로 합산)
        var byHour = new double[24];
        for (int i = 1; i < h.Count; i++)
        {
            var a = h[i - 1]; var b = h[i];
            if (a.H5 is null || b.H5 is null || a.R5 != b.R5) continue;
            if (b.T - a.T > TimeSpan.FromMinutes(20) || b.T < t - TimeSpan.FromDays(7)) continue;
            double d = b.H5.Value - a.H5.Value;
            if (d > 0) byHour[b.T.ToLocalTime().Hour] += d;
        }
        double total = byHour.Sum();
        if (total >= 20)
        {
            var top = byHour.Select((v, hr) => (v, hr)).OrderByDescending(x => x.v).Take(3).Where(x => x.v > 0)
                            .Select(x => $"{x.hr}시").ToList();
            list.Add(new Section("자주 쓰는 시간대", new() { $"최근 7일 기준 {string.Join(", ", top)}에 가장 많이 썼어요." }));
        }

        // 5) Claude 상태
        if (includeStatus)
        {
            var sl = new List<string>();
            if (status is null) sl.Add("상태를 확인하지 못했어요.");
            else if (status.IsOk) sl.Add("status.claude.com 기준 정상 운영 중");
            else
            {
                sl.Add($"⚠ {status.Korean}");
                foreach (var (name, st) in status.Degraded.Take(4)) sl.Add($"{name}: {ClaudeStatus.ComponentKorean(st)}");
                foreach (var inc in status.Incidents.Take(2)) sl.Add($"진행 중: {inc}");
            }
            list.Add(new Section("Claude 서비스 상태", sl));
        }
        return list;
    }

    public static string Title() => DateTime.Now.ToString("M월 d일 (ddd)", Ko) + " Claude 브리핑";

    public static string AsText(List<Section> sections) =>
        Title() + Environment.NewLine + string.Join(Environment.NewLine,
            sections.Select(s => $"{Environment.NewLine}[{s.Title}]{Environment.NewLine}" + string.Join(Environment.NewLine, s.Lines.Select(l => "· " + l))));
}

/// <summary>브리핑 카드 창.</summary>
internal sealed class BriefingWindow : Window
{
    private readonly StackPanel _body = new();
    private readonly Border _card = new();
    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold };
    private List<BriefingBuilder.Section> _last = new();

    public BriefingWindow()
    {
        Title = "Claude 브리핑";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 12;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(Btn("복사", () => Clipboard.SetText(BriefingBuilder.AsText(_last))));
        buttons.Children.Add(Btn("상태 페이지", () => Process.Start(new ProcessStartInfo("https://status.claude.com") { UseShellExecute = true })));
        buttons.Children.Add(Btn("닫기", Close));

        var root = new StackPanel();
        root.Children.Add(_title);
        root.Children.Add(_body);
        root.Children.Add(buttons);
        _card.Child = root;
        _card.CornerRadius = new CornerRadius(10);
        _card.BorderThickness = new Thickness(1);
        _card.Padding = new Thickness(18, 14, 18, 14);
        _card.Margin = new Thickness(10);
        _card.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.35 };
        Content = _card;

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove(); };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }

    private Button Btn(string text, Action act)
    {
        var b = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        b.Click += (_, _) => act();
        return b;
    }

    public void Rebuild()
    {
        var t = Theme.Current();
        var svc = UsageService.Instance;
        _card.Background = t.Surface;
        _card.BorderBrush = t.Border;
        _title.Foreground = t.TextPrimary;
        _title.Text = BriefingBuilder.Title();

        _last = BriefingBuilder.Build(svc.History.Samples, svc.Last, svc.Status, Settings.Current.BriefingIncludesStatus);
        _body.Children.Clear();
        foreach (var sec in _last)
        {
            _body.Children.Add(new TextBlock
            {
                Text = sec.Title, FontWeight = FontWeights.SemiBold, Foreground = t.TextSecondary,
                Margin = new Thickness(0, 12, 0, 3), FontSize = 11,
            });
            foreach (var line in sec.Lines)
                _body.Children.Add(new TextBlock
                {
                    Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1),
                    Foreground = line.StartsWith("⚠") ? t.Critical : t.TextPrimary,
                });
        }
    }
}
