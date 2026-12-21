using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ClaudeUsageBar;

/// <summary>
/// 떠 있는 위젯의 카드 모양 (보통/크게).
/// 보통: 큰 숫자 + 막대 + 리셋 시간 + 미니 차트.  크게: + 기간 선택 차트 + 예측.
/// </summary>
internal sealed class CardView : UserControl
{
    private readonly UsageService _svc = UsageService.Instance;
    private readonly bool _large;
    private Theme _t = Theme.Current();

    private readonly TextBlock _title = new() { Text = "Claude 사용량", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { Text = "⚠", FontSize = 11, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Button _bClaude, _bRefresh;
    private readonly Row _session, _weekly;
    private readonly Sparkline _spark = new() { Margin = new Thickness(0, 8, 0, 0), MinHeight = 24 };
    private readonly HistoryChart _chart = new() { Margin = new Thickness(0, 6, 0, 0), MinHeight = 90 };
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _proj = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _updated = new() { FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };

    /// <summary>세션/주간 한 줄: 이름 · 리셋, 큰 % · 막대.</summary>
    private sealed class Row
    {
        public readonly TextBlock Name = new() { FontSize = 11 };
        public readonly TextBlock Reset = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
        public readonly TextBlock Pct = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        public readonly TextBlock Warn = new() { Text = "⚠", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), Visibility = Visibility.Collapsed };
        public readonly Border Track = new() { Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        public readonly Border Fill = new() { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        public readonly Grid Root = new() { Margin = new Thickness(0, 8, 0, 0) };
        public double Value = -1;

        public Row(double pctSize)
        {
            Pct.FontSize = pctSize;
            Track.Child = Fill;
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumnSpan(Name, 2);
            Grid.SetColumn(Reset, 2);
            Grid.SetRow(Pct, 1);
            Grid.SetRow(Warn, 1); Grid.SetColumn(Warn, 1);
            Grid.SetRow(Track, 1); Grid.SetColumn(Track, 2);
            foreach (var e in new UIElement[] { Name, Reset, Pct, Warn, Track }) Root.Children.Add(e);
            Track.SizeChanged += (_, _) => Layout();
        }

        public void Layout() =>
            Fill.Width = Value < 0 ? 0 : Math.Max(Value > 0 ? 4 : 0, Math.Clamp(Value, 0, 100) / 100 * Track.ActualWidth);
    }

    public CardView(bool large)
    {
        _large = large;
        _session = new Row(large ? 26 : 22);
        _weekly = new Row(large ? 26 : 22);

        _bClaude = Chip("Claude ↗", "Claude 열기", App.OpenClaude);
        _bRefresh = Chip("⟳", "새로고침", () => _ = _svc.RefreshAsync());

        var header = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(_title, Dock.Left);
        DockPanel.SetDock(_status, Dock.Left);
        DockPanel.SetDock(_bRefresh, Dock.Right);
        DockPanel.SetDock(_bClaude, Dock.Right);
        DockPanel.SetDock(_updated, Dock.Right);
        header.Children.Add(_title);
        header.Children.Add(_status);
        header.Children.Add(_bRefresh);
        header.Children.Add(_bClaude);
        header.Children.Add(_updated);

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 헤더
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 세션
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 주간
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // (크게) 기간 칩
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });   // 차트
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // (크게) 예측
        void Add(UIElement e, int row) { Grid.SetRow(e, row); grid.Children.Add(e); }
        Add(header, 0);
        Add(_session.Root, 1);
        Add(_weekly.Root, 2);
        if (large)
        {
            foreach (var (label, key) in new[] { ("현재 세션", "Session"), ("24시간", "Day"), ("7일", "Week") })
            {
                var b = Chip(label, null, () => { Settings.Current.FloatRange = key; Settings.Current.Save(notify: false); RenderValues(); });
                b.Tag = key;
                b.Margin = new Thickness(0, 0, 6, 0);
                _chips.Children.Add(b);
            }
            Add(_chips, 3);
            Add(_chart, 4);
            Add(_proj, 5);
        }
        else Add(_spark, 4);
        Content = grid;
        ApplySettings();
    }

    private static Button Chip(string text, string? tip, Action act)
    {
        var b = new Button
        {
            Content = text, ToolTip = tip, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0),
            Cursor = Cursors.Hand, FontSize = 11, Focusable = false,
            Template = ChipTemplate,
        };
        b.Click += (_, _) => act();
        return b;
    }

    internal static readonly ControlTemplate ChipTemplate = BuildChipTemplate();
    private static ControlTemplate BuildChipTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(cp);
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    public void ApplySettings()
    {
        _t = Theme.Current();
        var remaining = Settings.Current.ValueMode == "remaining";
        _session.Name.Text = remaining ? "5시간 세션 남음" : "5시간 세션";
        _weekly.Name.Text = remaining ? "7일 주간 남음" : "7일 주간";
        _title.Foreground = _t.TextPrimary;
        _updated.Foreground = _t.TextSecondary;
        _proj.Foreground = _t.TextSecondary;
        foreach (var r in new[] { _session, _weekly })
        {
            r.Name.Foreground = r.Reset.Foreground = _t.TextSecondary;
            r.Pct.Foreground = _t.TextPrimary;
            r.Track.Background = _t.Track;
        }
        _session.Fill.Background = _t.SessionBrush;
        _weekly.Fill.Background = _t.WeeklyBrush;
        _weekly.Root.Visibility = Settings.Current.ShowWeeklyRow ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new[] { _bClaude, _bRefresh }) StyleChip(b, false);
        _spark.Theme = _t;
        _chart.Theme = _t;

        // 글꼴·글자 크기 (설정 → 표시·테마 → 글꼴)
        double f = UiFont.K;
        FontFamily = UiFont.Family;
        _title.FontSize = 12 * f;
        _status.FontSize = _proj.FontSize = 11 * f;
        _updated.FontSize = 10 * f;
        foreach (var r in new[] { _session, _weekly })
        {
            r.Name.FontSize = r.Reset.FontSize = r.Warn.FontSize = 11 * f;
            r.Pct.FontSize = (_large ? 26 : 22) * f;
        }
        foreach (var b in new[] { _bClaude, _bRefresh }) b.FontSize = 11 * f;
        foreach (var b in _chips.Children.OfType<Button>()) b.FontSize = 11 * f;
        RenderValues();
    }

    private void StyleChip(Button b, bool on)
    {
        b.Background = on ? _t.TextPrimary : Brushes.Transparent;
        b.Foreground = on ? _t.Surface : _t.TextSecondary;
        b.BorderBrush = on ? _t.TextPrimary : _t.Border;
    }

    public void RenderValues()
    {
        var snap = _svc.Last;
        var st = Settings.Current;
        Fill(_session, snap?.FiveHour);
        Fill(_weekly, snap?.SevenDay);
        _updated.Text = snap is null ? "" : $"{snap.FetchedAt:HH:mm}";

        if (_svc.Status is { IsOk: false } cs)
        {
            _status.Visibility = Visibility.Visible;
            _status.Foreground = cs.Indicator is "major" or "critical" ? _t.Critical : _t.Warning;
            _status.ToolTip = $"Claude {cs.Korean}";
        }
        else _status.Visibility = Visibility.Collapsed;

        if (_large)
        {
            var range = Enum.TryParse<ChartRange>(st.FloatRange, out var r) ? r : ChartRange.Session;
            foreach (Button b in _chips.Children) StyleChip(b, (string)b.Tag == st.FloatRange);
            var proj = Projection.ForSession(_svc.History.Samples, snap?.FiveHour?.ResetsAt);
            _chart.Samples = _svc.History.Samples;
            _chart.Range = range;
            _chart.SessionReset = snap?.FiveHour?.ResetsAt;
            _chart.ProjectedAtReset = range == ChartRange.Session && st.ShowProjection ? proj?.ProjectedAtReset : null;
            _chart.ThresholdLine = st.ShowThresholdLine ? st.WarnAt : null;
            _chart.InvalidateVisual();
            _proj.Text = proj is null ? (_svc.LastError is { } e ? "⚠ " + e : "")
                : proj.HitsLimitAt is { } hit ? $"⚠ 지금 속도면 {hit.ToLocalTime():HH:mm}에 세션 한도 도달"
                : proj.PerHour < 0.5 ? "최근 1시간 사용 거의 없음"
                : $"지금 속도면 리셋 때 약 {proj.ProjectedAtReset:0}%";
            _proj.Foreground = _proj.Text.StartsWith("⚠") ? _t.Warning : _t.TextSecondary;
        }
        else
        {
            _spark.Samples = _svc.History.Samples;
            _spark.Mode = st.MiniChart == "none" ? "area" : st.MiniChart;
            _spark.Weekly = st.MiniSeries == "weekly";
            _spark.WindowEnd = snap?.FiveHour?.ResetsAt;
            _spark.HasError = _svc.LastError is not null && snap is null;
            _spark.InvalidateVisual();
        }
    }

    private void Fill(Row row, UsageWindow? w)
    {
        var st = Settings.Current;
        if (w is null)
        {
            row.Pct.Text = "--";
            row.Reset.Text = "";
            row.Value = -1;
        }
        else
        {
            row.Pct.Text = Fmt.Shown(w.Utilization);
            row.Reset.Text = w.ResetsAt is null ? "" : "리셋 " + Fmt.Short(w.ResetsAt);
            row.Value = st.Shown(w.Utilization);
        }
        if (w is not null && w.Utilization >= st.WarnAt)
        {
            row.Warn.Visibility = Visibility.Visible;
            row.Warn.Foreground = _t.StatusFor(w.Utilization);
        }
        else row.Warn.Visibility = Visibility.Collapsed;
        row.Layout();
    }
}
