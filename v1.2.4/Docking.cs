using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace ClaudeUsageBar;

/// <summary>떠 있는 조각 하나 (Claude 사용량·근무 타일·버튼 막대).</summary>
internal interface IDockPiece
{
    string Key { get; }                 // "usage" | "tile" | "bar"
    IntPtr Hwnd { get; }
    bool IsVisible { get; }
    double ActualWidth { get; }
    double ActualHeight { get; }
    bool IsDragging { get; }
    Native.RECT Rect();
    void PlaceAt(int x, int y);
    /// <summary>붙을 때 크기 맞추기 (근무 타일: 위·아래면 부모 폭 / 버튼 막대: 부모 폭·높이로 늘림).</summary>
    void FitTo(IDockPiece? parent, string side);
    /// <summary>지금 자리를 "따로 있을 때 자리"로 저장.</summary>
    void SaveFree();
    /// <summary>이 조각을 잡고 끌기 (붙은 조각을 Shift+끌면 맨 아래 조각을 끔).</summary>
    void BeginGroupDrag();
}

/// <summary>
/// 결합 / 분해 — 세 조각 중 아무거나 아무것에 붙일 수 있음 (Claude 사용량이 꼭 바탕일 필요 없음).
/// 각 조각은 "어디에(to), 어느 쪽에(side)" 붙었는지만 기억하고, 자리는 여기서 계산:
/// 맨 아래(아무 데도 안 붙은) 조각을 끌면 붙은 것들이 같이 움직이고, 붙은 조각을 끌면 떨어져서(자기에게 붙은 것과 함께) 움직임.
/// 놓을 때 다른 조각 가장자리 24 DIP 안이면 붙음. 서로 붙어 고리가 되는 건 막음.
/// 조각을 끄면 거기 붙어 있던 조각은 그 자리에 따로 남음.
/// </summary>
internal static class Docking
{
    public static readonly string[] Keys = { "usage", "tile", "bar" };
    public static readonly string[] Sides = { "above", "below", "left", "right" };
    private static Settings S => Settings.Current;

    public static string Label(string key) => key switch { "usage" => "Claude 사용량", "tile" => "근무 타일", _ => "버튼 막대" };
    public static string SideLabel(string side) => side switch { "above" => "위", "below" => "아래", "left" => "왼쪽", _ => "오른쪽" };
    private static int Order(IDockPiece? p) => p is null ? 99 : Array.IndexOf(Keys, p.Key);

    public static IDockPiece? Piece(string key) => key switch
    {
        "usage" => App.FloatingWin,
        "tile" => App.TileWin,
        "bar" => App.Bar,
        _ => null,
    };

    private static bool Alive(IDockPiece? p) => p is not null && p.Hwnd != IntPtr.Zero;

    public static string To(string key) => (key switch { "usage" => S.UsageDockTo, "tile" => S.TileDockTo, _ => S.BarDockTo }) ?? "";
    public static string Side(string key) => (key switch { "usage" => S.UsageSide, "tile" => S.TileSide, _ => S.BarSide }) ?? "below";

    /// <summary>붙는 쪽과 직각 방향 맞추기: start(위·왼쪽 모서리) | end(아래·오른쪽 모서리) | fill(폭·높이 꽉 채움, 근무 타일·버튼 막대만).</summary>
    public static string Align(string key)
    {
        var a = (key switch { "usage" => S.UsageAlign, "tile" => S.TileAlign, _ => S.BarAlign }) ?? "start";
        if (a == "fill" && !CanFill(key)) a = "start";
        return a is "start" or "center" or "end" or "fill" ? a : "start";
    }
    public static bool CanFill(string key) => key != "usage";
    public static void SetAlign(string key, string align, bool save = true)
    {
        switch (key)
        {
            case "usage": S.UsageAlign = align; break;
            case "tile": S.TileAlign = align; break;
            default: S.BarAlign = align; break;
        }
        if (save) S.Save();
    }
    public static string[] Aligns(string key) => CanFill(key) ? new[] { "start", "center", "end", "fill" } : new[] { "start", "center", "end" };
    public static string AlignLabel(string a) => a switch { "start" => "위·왼쪽 모서리 맞춤", "center" => "가운데 맞춤", "end" => "아래·오른쪽 모서리 맞춤", _ => "꽉 채우기 (폭·높이 맞춤)" };

    /// <summary>붙이기 설정 (to = "" 이면 따로). 고리가 생기면 거꾸로 붙어 있던 쪽을 먼저 뗌.</summary>
    public static void Set(string key, string to, string side, bool save = true)
    {
        if (to == key) to = "";
        if (to != "" && IsAncestorKey(key, to))
        {
            // to가 key에 (직접·간접) 붙어 있으면 그 연결을 끊어 고리를 막음
            var cur = to;
            for (int i = 0; i < 3 && cur != ""; i++)
            {
                var up = To(cur);
                if (up == key) { Write(cur, "", Side(cur)); break; }
                cur = up;
            }
        }
        Write(key, to, side);
        if (save) S.Save();
    }

    private static void Write(string key, string to, string side)
    {
        switch (key)
        {
            case "usage": S.UsageDockTo = to; S.UsageSide = side; break;
            case "tile": S.TileDockTo = to; S.TileSide = side; break;
            default: S.BarDockTo = to; S.BarSide = side; break;
        }
    }

    /// <summary>key가 other의 조상인지 (other → … → key 로 붙어 있음).</summary>
    private static bool IsAncestorKey(string key, string other)
    {
        var cur = To(other);
        for (int i = 0; i < 3 && cur != ""; i++)
        {
            if (cur == key) return true;
            cur = To(cur);
        }
        return false;
    }

    /// <summary>실제로 붙어 있는 부모 (부모 창이 떠 있을 때만).</summary>
    public static IDockPiece? ParentOf(IDockPiece p)
    {
        var to = To(p.Key);
        if (to == "" || to == p.Key) return null;
        var par = Piece(to);
        return Alive(par) ? par : null;
    }

    public static IEnumerable<IDockPiece> ChildrenOf(IDockPiece p) =>
        Keys.Select(Piece).Where(c => Alive(c) && c != p && To(c!.Key) == p.Key).Select(c => c!);

    public static IDockPiece RootOf(IDockPiece p)
    {
        var cur = p;
        for (int i = 0; i < 3; i++)
        {
            var par = ParentOf(cur);
            if (par is null) break;
            cur = par;
        }
        return cur;
    }

    /// <summary>b가 a에 (직접·간접) 붙어 있는지.</summary>
    public static bool IsDescendant(IDockPiece a, IDockPiece b)
    {
        for (var cur = ParentOf(b); cur is not null; cur = ParentOf(cur))
            if (cur == a) return true;
        return false;
    }

    public static bool IsDocked(IDockPiece p) => ParentOf(p) is not null;

    private static double Scale(IDockPiece p)
    {
        var r = p.Rect();
        return p.ActualWidth > 0 ? r.Width / p.ActualWidth : 1;
    }

    /// <summary>
    /// 부모의 side 쪽에 w×h 조각을 붙일 왼쪽 위 (물리 px). 직각 방향은 모서리끼리 맞춤 (align: start = 위·왼쪽, end = 아래·오른쪽, fill = 시작 모서리).
    /// 같은 쪽에 먼저 붙은 조각(순서: 사용량 → 타일 → 막대)이 있으면 그 바깥에. 그림자 여백끼리 8 DIP 겹침.
    /// </summary>
    public static (int x, int y) Pos(IDockPiece par, string side, int w, int h, IDockPiece? self, string? align = null)
    {
        align ??= self is null ? "start" : Align(self.Key);
        var o = par.Rect();
        int join = (int)Math.Round(8 * Scale(par));
        int edge = side switch { "above" => o.Top, "left" => o.Left, "right" => o.Right, _ => o.Bottom };
        foreach (var sib in ChildrenOf(par).Where(c => c != self && Side(c.Key) == side && Order(c) < Order(self) && !c.IsDragging))
        {
            var r = sib.Rect();
            edge = side switch
            {
                "above" => Math.Min(edge, r.Top),
                "left" => Math.Min(edge, r.Left),
                "right" => Math.Max(edge, r.Right),
                _ => Math.Max(edge, r.Bottom),
            };
        }
        // 그림자 여백까지 포함한 창 모서리끼리 맞추면 카드 모서리도 나란함
        int cx = align switch { "end" => o.Right - w, "center" => o.Left + (o.Width - w) / 2, _ => o.Left };
        int cy = align switch { "end" => o.Bottom - h, "center" => o.Top + (o.Height - h) / 2, _ => o.Top };
        return side switch
        {
            "above" => (cx, edge + join - h),
            "left" => (edge + join - w, cy),
            "right" => (edge - join, cy),
            _ => (cx, edge - join),
        };
    }

    private static int _depth;

    /// <summary>parent에 붙은 조각들(과 그 조각에 붙은 것들)을 제자리로.</summary>
    public static void Layout(IDockPiece parent)
    {
        if (_depth > 6 || !Alive(parent)) return;
        _depth++;
        try
        {
            foreach (var c in ChildrenOf(parent).OrderBy(Order).ToList())
            {
                if (c.IsDragging) continue;
                c.FitTo(parent, Side(c.Key));
                var r = c.Rect();
                var (x, y) = Pos(parent, Side(c.Key), r.Width, r.Height, c);
                if (x != r.Left || y != r.Top) c.PlaceAt(x, y);
                Layout(c);
            }
        }
        finally { _depth--; }
    }

    /// <summary>p와 p에 붙은 것들 전체가 p 바깥으로 튀어나온 만큼 (왼·위·오른·아래).</summary>
    public static (int l, int t, int r, int b) Ext(IDockPiece p)
    {
        var me = p.Rect();
        int l = 0, t = 0, r = 0, b = 0;
        void Add(IDockPiece q)
        {
            foreach (var c in ChildrenOf(q))
            {
                if (!c.IsVisible || c.IsDragging) continue;
                var x = c.Rect();
                l = Math.Max(l, me.Left - x.Left); t = Math.Max(t, me.Top - x.Top);
                r = Math.Max(r, x.Right - me.Right); b = Math.Max(b, x.Bottom - me.Bottom);
                Add(c);
            }
        }
        Add(p);
        return (l, t, r, b);
    }

    /// <summary>덩어리 전체가 작업 영역 안에 들어오게 맨 아래 조각을 옮김 (옮겼으면 저장).</summary>
    public static void FitGroup(IDockPiece root)
    {
        if (!Alive(root) || !root.IsVisible || root.IsDragging) return;
        var me = root.Rect();
        var (l, t, r, b) = Ext(root);
        var (dx, dy) = Native.FitOffset(new Native.RECT { Left = me.Left - l, Top = me.Top - t, Right = me.Right + r, Bottom = me.Bottom + b });
        if (dx == 0 && dy == 0) return;
        root.PlaceAt(me.Left + dx, me.Top + dy);
        Layout(root);
        root.SaveFree();
    }

    /// <summary>크기가 바뀌었거나 붙는 곳이 바뀌었을 때: 덩어리를 다시 맞추고 화면 안으로 (레이아웃 끝난 뒤).</summary>
    public static void Resized(IDockPiece p)
    {
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!Alive(p)) return;
            var root = RootOf(p);
            Layout(root);
            FitGroup(root);
        });
    }

    /// <summary>모든 덩어리 다시 맞추기 (설정이 바뀐 뒤).</summary>
    public static void LayoutAll()
    {
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            foreach (var p in Keys.Select(Piece).Where(Alive))
                if (ParentOf(p!) is null) { Layout(p!); FitGroup(p!); }
        });
    }

    /// <summary>조각이 움직였을 때: 거기 붙은 조각들이 따라옴.</summary>
    public static void Moved(IDockPiece p)
    {
        if (_depth == 0) Layout(p);
    }

    /// <summary>끄는 조각 근처의 붙을 곳 (자기와 자기에게 붙은 것은 빼고).</summary>
    public static (IDockPiece target, string side, string align)? Near(IDockPiece moving, Native.RECT r)
    {
        (IDockPiece, string, string)? best = null;
        int bestD = int.MaxValue;
        foreach (var t in Keys.Select(Piece))
        {
            if (!Alive(t) || t == moving || !t!.IsVisible || IsDescendant(moving, t)) continue;
            var o = t.Rect();
            int th = (int)(24 * Scale(t));
            foreach (var side in Sides)
            {
                var (x, y) = Pos(t, side, r.Width, r.Height, moving, "start");
                bool vertical = side is "above" or "below";
                int d = vertical ? Math.Abs(r.Top - y) : Math.Abs(r.Left - x);
                bool overlap = vertical ? r.Right > o.Left && r.Left < o.Right : r.Bottom > o.Top && r.Top < o.Bottom;
                if (overlap && d < th && d < bestD) { bestD = d; best = (t, side, PickAlign(moving, o, r, vertical, th)); }
            }
        }
        return best;
    }

    /// <summary>
    /// 놓은 자리에서 가장 가까운 맞춤: 시작 모서리 / 가운데 / 끝 모서리.
    /// 둘 다 가까우면(이미 폭·높이가 같음 — 꽉 채운 채로 끄는 중) 꽉 채우기 유지.
    /// </summary>
    private static string PickAlign(IDockPiece moving, Native.RECT o, Native.RECT r, bool vertical, int th)
    {
        int ds = vertical ? Math.Abs(r.Left - o.Left) : Math.Abs(r.Top - o.Top);
        int de = vertical ? Math.Abs(r.Right - o.Right) : Math.Abs(r.Bottom - o.Bottom);
        if (CanFill(moving.Key) && ds <= th / 4 && de <= th / 4) return "fill";   // 폭·높이가 이미 같음
        int dc = vertical ? Math.Abs((r.Left + r.Right) / 2 - (o.Left + o.Right) / 2) : Math.Abs((r.Top + r.Bottom) / 2 - (o.Top + o.Bottom) / 2);
        if (dc < ds && dc < de) return "center";
        return de < ds ? "end" : "start";
    }

    /// <summary>
    /// WM_MOVING: 마우스 기준 자리 → 다른 조각 옆이면 붙을 자리로 착, 아니면 (붙은 것까지 한 덩어리로) 화면 가장자리 자석.
    /// </summary>
    public static void OnMoving(IDockPiece p, IntPtr lParam, DragTrack? track)
    {
        var r = Marshal.PtrToStructure<Native.RECT>(lParam);
        if (track is not null) r = track.Raw(r);
        int w = r.Width, h = r.Height;
        if (p.IsDragging && Near(p, r) is { } n)
        {
            var (x, y) = Pos(n.target, n.side, w, h, p, n.align == "fill" ? "start" : n.align);
            r.Left = x; r.Top = y;
        }
        else if (S.FloatSnap)
        {
            var (l, t, rr, b) = Ext(p);
            var g = new Native.RECT { Left = r.Left - l, Top = r.Top - t, Right = r.Right + rr, Bottom = r.Bottom + b };
            var before = g;
            MoveSnap.EdgeSnap(ref g);
            r.Left += g.Left - before.Left;
            r.Top += g.Top - before.Top;
        }
        r.Right = r.Left + w;
        r.Bottom = r.Top + h;
        Marshal.StructureToPtr(r, lParam, false);
    }

    /// <summary>끌기를 마쳤을 때: 다른 조각 가장자리 근처면 붙이고(결합), 아니면 따로(분해).</summary>
    public static void Dropped(IDockPiece p)
    {
        var near = Near(p, p.Rect());
        if (near is { } n)
        {
            if (Align(p.Key) != n.align) SetAlign(p.Key, n.align, save: false);
            if (To(p.Key) != n.target.Key || Side(p.Key) != n.side) Set(p.Key, n.target.Key, n.side);
            else S.Save();
        }
        else
        {
            p.SaveFree();
            if (To(p.Key) != "") Set(p.Key, "", Side(p.Key));
        }
        Resized(p);
    }

    /// <summary>조각을 끌 때: 거기 붙어 있던 것들은 그 자리에 따로 남김 (설정은 조용히 저장).</summary>
    public static void ReleaseChildren(string key)
    {
        bool any = false;
        foreach (var c in Keys.Where(k => k != key && To(k) == key))
        {
            if (Piece(c) is { } piece && Alive(piece)) piece.SaveFree();
            Write(c, "", Side(c));
            any = true;
        }
        if (any) S.Save(notify: false);
    }

    /// <summary>메뉴·설정용: "따로" + 다른 두 조각의 네 쪽.</summary>
    public static (string value, string label)[] Options(string key)
    {
        var list = new List<(string, string)> { ("", "따로 (혼자 이동)") };
        foreach (var other in Keys.Where(k => k != key))
            foreach (var side in Sides)
                list.Add(($"{other}:{side}", $"{Label(other)} {SideLabel(side)}"));
        return list.ToArray();
    }

    public static string Value(string key) => To(key) == "" ? "" : $"{To(key)}:{Side(key)}";

    public static void SetValue(string key, string v, bool save = true)
    {
        if (string.IsNullOrEmpty(v)) { if (Piece(key) is { } p && Alive(p)) p.SaveFree(); Set(key, "", Side(key), save); return; }
        var parts = v.Split(':');
        Set(key, parts[0], parts.Length > 1 ? parts[1] : "below", save);
    }
}
