using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ClaudeUsageBar;

internal static class Draw
{
    public static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"),
        FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface FaceBold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public static FormattedText Text(Visual v, string s, double size, Brush b, bool bold = false) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? FaceBold : Face, size, b,
            VisualTreeHelper.GetDpi(v).PixelsPerDip);

    public static Pen Pen(Brush b, double w, bool dashed = false)
    {
        var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (dashed) p.DashStyle = new DashStyle(new double[] { 2, 3 }, 0);
        p.Freeze();
        return p;
    }

    public static Brush Alpha(Color c, byte a)
    {
        var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    /// <summary>시간 간격이 크게 벌어진 곳(PC 꺼짐 등)은 선을 끊음.</summary>
    public static IEnumerable<List<(DateTimeOffset t, double v)>> Segments(
        IEnumerable<(DateTimeOffset t, double v)> pts, TimeSpan maxGap)
    {
        var cur = new List<(DateTimeOffset, double)>();
        DateTimeOffset? prev = null;
        foreach (var p in pts)
        {
            if (prev is not null && p.t - prev.Value > maxGap && cur.Count > 0)
            {
                yield return cur;
                cur = new();
            }
            cur.Add(p);
            prev = p.t;
        }
        if (cur.Count > 0) yield return cur;
    }
}

/// <summary>작업표시줄 위젯 왼쪽의 미니 영역 차트: 현재 5시간 세션 사용률 추이.</summary>
public sealed class Sparkline : FrameworkElement
{
    public Theme? Theme { get; set; }
    public IReadOnlyList<Sample>? Samples { get; set; }
    public DateTimeOffset? WindowEnd { get; set; }   // 현재 세션 리셋 시각
    public bool HasError { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        if (Theme is null) return;
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // 히트 영역

        // 바닥선 + 100% 천장선(점선)
        dc.DrawLine(Draw.Pen(Theme.Track, 1), new Point(0, h - 0.5), new Point(w, h - 0.5));
        dc.DrawLine(Draw.Pen(Theme.Track, 1, dashed: true), new Point(0, 0.5), new Point(w, 0.5));

        if (HasError)
        {
            var ft = Draw.Text(this, "!", 14, Theme.Critical, bold: true);
            dc.DrawText(ft, new Point((w - ft.Width) / 2, (h - ft.Height) / 2));
            return;
        }
        if (Samples is null) return;

        // x축 = 현재 세션 창 [리셋-5h, 리셋]. 리셋 정보가 없으면 최근 5시간.
        var end = WindowEnd ?? DateTimeOffset.Now;
        var start = end - TimeSpan.FromHours(5);
        var pts = Samples.Where(s => s.H5 is not null && s.T >= start && s.T <= end)
                         .Select(s => (s.T, s.H5!.Value)).ToList();
        if (pts.Count == 0) return;

        double X(DateTimeOffset t) => (t - start).TotalSeconds / (end - start).TotalSeconds * w;
        double Y(double v) => h - Math.Clamp(v, 0, 100) / 100.0 * (h - 1);

        var fill = Draw.Alpha(Theme.Session, 0x40);
        var line = Draw.Pen(Theme.SessionBrush, 1.5);
        foreach (var seg in Draw.Segments(pts, TimeSpan.FromMinutes(20)))
        {
            if (seg.Count == 1)
            {
                dc.DrawEllipse(Theme.SessionBrush, null, new Point(X(seg[0].t), Y(seg[0].v)), 1.5, 1.5);
                continue;
            }
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(X(seg[0].t), h), true, true);
                foreach (var p in seg) g.LineTo(new Point(X(p.t), Y(p.v)), true, false);
                g.LineTo(new Point(X(seg[^1].t), h), true, false);
            }
            area.Freeze();
            dc.DrawGeometry(fill, null, area);

            var ln = new StreamGeometry();
            using (var g = ln.Open())
            {
                g.BeginFigure(new Point(X(seg[0].t), Y(seg[0].v)), false, false);
                foreach (var p in seg.Skip(1)) g.LineTo(new Point(X(p.t), Y(p.v)), true, true);
            }
            ln.Freeze();
            dc.DrawGeometry(null, line, ln);
        }
        // 현재 시점 표시점
        var last = pts[^1];
        dc.DrawEllipse(Theme.SessionBrush, Draw.Pen(Theme.Surface, 1), new Point(X(last.Item1), Y(last.Item2)), 2.5, 2.5);
    }
}

public enum ChartRange { Session, Day, Week }

/// <summary>상세창 선 그래프: 세션(파랑)·주간(주황) 사용률, 크로스헤어 + 툴팁, 세션 보기에선 예측 점선.</summary>
public sealed class HistoryChart : FrameworkElement
{
    public Theme? Theme { get; set; }
    public IReadOnlyList<Sample>? Samples { get; set; }
    public ChartRange Range { get; set; } = ChartRange.Session;
    public DateTimeOffset? SessionReset { get; set; }
    public double? ProjectedAtReset { get; set; }   // 세션 보기 예측선 끝값

    private Point? _mouse;

    public HistoryChart()
    {
        Cursor = Cursors.Cross;
        MouseMove += (_, e) => { _mouse = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _mouse = null; InvalidateVisual(); };
    }

    private (DateTimeOffset start, DateTimeOffset end) Domain()
    {
        var now = DateTimeOffset.Now;
        return Range switch
        {
            ChartRange.Session when SessionReset is { } r && r > now => (r - TimeSpan.FromHours(5), r),
            ChartRange.Session => (now - TimeSpan.FromHours(5), now),
            ChartRange.Day => (now - TimeSpan.FromHours(24), now),
            _ => (now - TimeSpan.FromDays(7), now),
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Theme is null) return;
        const double L = 34, R = 10, T = 8, B = 20;
        double w = ActualWidth, h = ActualHeight;
        var plot = new Rect(L, T, Math.Max(1, w - L - R), Math.Max(1, h - T - B));
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        var (start, end) = Domain();
        double span = (end - start).TotalSeconds;
        double X(DateTimeOffset t) => plot.Left + (t - start).TotalSeconds / span * plot.Width;
        double Y(double v) => plot.Bottom - Math.Clamp(v, 0, 100) / 100.0 * plot.Height;

        // 그리드 (0 / 50 / 100%) — 흐리게
        foreach (var g in new[] { 0, 50, 100 })
        {
            double y = Math.Round(Y(g)) + 0.5;
            dc.DrawLine(Draw.Pen(g == 0 ? Theme.Track : Theme.Grid, 1), new Point(plot.Left, y), new Point(plot.Right, y));
            var ft = Draw.Text(this, $"{g}%", 10, Theme.TextSecondary);
            dc.DrawText(ft, new Point(L - 6 - ft.Width, y - ft.Height / 2));
        }

        // x축 라벨 4개
        for (int i = 0; i <= 3; i++)
        {
            var t = start + TimeSpan.FromSeconds(span * i / 3);
            string s = Range == ChartRange.Week ? t.ToLocalTime().ToString("M/d") : t.ToLocalTime().ToString("HH:mm");
            var ft = Draw.Text(this, s, 10, Theme.TextSecondary);
            double x = X(t) - ft.Width / 2;
            x = Math.Clamp(x, plot.Left - 4, plot.Right - ft.Width + 4);
            dc.DrawText(ft, new Point(x, plot.Bottom + 4));
        }

        if (Samples is null || Samples.Count == 0)
        {
            var ft = Draw.Text(this, "아직 기록이 없어요 — 몇 분 뒤에 차트가 채워집니다", 11, Theme.TextSecondary);
            dc.DrawText(ft, new Point(plot.Left + (plot.Width - ft.Width) / 2, plot.Top + plot.Height / 2 - ft.Height));
            return;
        }

        var inRange = Samples.Where(s => s.T >= start && s.T <= end).ToList();
        var gap = Range == ChartRange.Week ? TimeSpan.FromHours(2) : TimeSpan.FromMinutes(20);

        // 주간 먼저, 세션을 위에 (세션이 주 관심사)
        DrawSeries(dc, inRange.Where(s => s.D7 is not null).Select(s => (s.T, s.D7!.Value)), Theme.WeeklyBrush, X, Y, gap);
        DrawSeries(dc, inRange.Where(s => s.H5 is not null).Select(s => (s.T, s.H5!.Value)), Theme.SessionBrush, X, Y, gap);

        // 세션 예측 점선: 마지막 점 → 리셋 시각
        if (Range == ChartRange.Session && ProjectedAtReset is { } proj && SessionReset is { } reset)
        {
            var lastS = inRange.LastOrDefault(s => s.H5 is not null);
            if (lastS is not null)
                dc.DrawLine(Draw.Pen(Theme.SessionBrush, 1.5, dashed: true),
                    new Point(X(lastS.T), Y(lastS.H5!.Value)), new Point(X(reset), Y(proj)));
        }

        // 크로스헤어 + 툴팁
        if (_mouse is { } m && plot.Contains(new Point(m.X, plot.Top + 1)) && inRange.Count > 0)
        {
            var t = start + TimeSpan.FromSeconds((m.X - plot.Left) / plot.Width * span);
            var near = inRange.MinBy(s => Math.Abs((s.T - t).TotalSeconds))!;
            double x = Math.Round(X(near.T)) + 0.5;
            dc.DrawLine(Draw.Pen(Theme.TextSecondary, 1), new Point(x, plot.Top), new Point(x, plot.Bottom));

            var ring = Draw.Pen(Theme.Surface, 2);
            if (near.D7 is { } d7) dc.DrawEllipse(Theme.WeeklyBrush, ring, new Point(x, Y(d7)), 4, 4);
            if (near.H5 is { } h5) dc.DrawEllipse(Theme.SessionBrush, ring, new Point(x, Y(h5)), 4, 4);

            var lines = new List<(string text, Brush? swatch)>
            {
                (near.T.ToLocalTime().ToString(Range == ChartRange.Week ? "M/d HH:mm" : "HH:mm"), null),
                ($"세션 {Fmt.Pct(near.H5)}", Theme.SessionBrush),
                ($"주간 {Fmt.Pct(near.D7)}", Theme.WeeklyBrush),
            };
            var fts = lines.Select((l, i) => Draw.Text(this, l.text, 11, Theme.TextPrimary, bold: i == 0)).ToList();
            double bw = fts.Max(f => f.Width) + 16 + 12, bh = fts.Sum(f => f.Height) + 12;
            double bx = x + 10 + bw > plot.Right ? x - 10 - bw : x + 10;
            double by = plot.Top + 2;
            dc.DrawRoundedRectangle(Theme.Surface, Draw.Pen(Theme.Border, 1), new Rect(bx, by, bw, bh), 6, 6);
            double ty = by + 6;
            for (int i = 0; i < fts.Count; i++)
            {
                double tx = bx + 8;
                if (lines[i].swatch is { } sw)
                {
                    dc.DrawRoundedRectangle(sw, null, new Rect(tx, ty + fts[i].Height / 2 - 4, 8, 8), 2, 2);
                    tx += 12;
                }
                dc.DrawText(fts[i], new Point(tx, ty));
                ty += fts[i].Height;
            }
        }
    }

    private static void DrawSeries(DrawingContext dc, IEnumerable<(DateTimeOffset t, double v)> pts, Brush brush,
        Func<DateTimeOffset, double> X, Func<double, double> Y, TimeSpan gap)
    {
        var pen = Draw.Pen(brush, 2);
        foreach (var seg in Draw.Segments(pts, gap))
        {
            if (seg.Count == 1) { dc.DrawEllipse(brush, null, new Point(X(seg[0].t), Y(seg[0].v)), 2, 2); continue; }
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(X(seg[0].t), Y(seg[0].v)), false, false);
                foreach (var p in seg.Skip(1)) c.LineTo(new Point(X(p.t), Y(p.v)), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
        }
    }
}
