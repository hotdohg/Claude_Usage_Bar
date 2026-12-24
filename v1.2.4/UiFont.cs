using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace ClaudeUsageBar;

/// <summary>
/// 위젯 글꼴 (설정 → 표시·테마 → 글꼴). 비어 있으면 기본 Segoe UI.
/// 글자 크기(%)는 떠 있는 위젯(카드)·근무 타일·버튼 막대에만 — 작업표시줄은 높이가 정해져 있어 글꼴만 바뀜.
/// </summary>
internal static class UiFont
{
    public const string DefaultName = "Segoe UI Variable Text, Segoe UI";
    private static string _cachedName = "\0";
    private static FontFamily _family = new(DefaultName);
    private static Typeface _face = null!, _bold = null!;

    /// <summary>한글이 없는 글꼴이면 한글은 맑은 고딕으로 (글자가 네모로 안 나오게).</summary>
    public static FontFamily Family
    {
        get
        {
            var name = Settings.Current.FontName;
            if (name != _cachedName)
            {
                _cachedName = name;
                _family = new FontFamily(string.IsNullOrWhiteSpace(name) ? DefaultName : $"{name}, Malgun Gothic, Segoe UI");
                _face = new Typeface(_family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                _bold = new Typeface(_family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            }
            return _family;
        }
    }

    public static Typeface Face { get { _ = Family; return _face; } }
    public static Typeface FaceBold { get { _ = Family; return _bold; } }

    /// <summary>떠 있는 위젯·타일·버튼 막대 글자 크기 배율.</summary>
    public static double K => Settings.Current.FontScale / 100.0;

    /// <summary>글자 폭(DIP). 작업표시줄 칸 폭을 글꼴·표기에 맞게 잡을 때.</summary>
    public static double Measure(string text, double size, bool bold = false) =>
        new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? FaceBold : Face, size, Brushes.Black, 1.0)
            .WidthIncludingTrailingWhitespace;

    /// <summary>설정 화면 목록: (저장 이름, 보이는 이름). 한글 이름이 있으면 한글로.</summary>
    public static List<(string key, string label)> Installed()
    {
        var ko = System.Windows.Markup.XmlLanguage.GetLanguage("ko-kr");
        var list = new List<(string, string)>();
        foreach (var f in Fonts.SystemFontFamilies)
        {
            var src = f.Source;
            if (string.IsNullOrWhiteSpace(src) || src.StartsWith("Global ")) continue;
            var label = f.FamilyNames.TryGetValue(ko, out var k) && k != src ? $"{k} ({src})" : src;
            list.Add((src, label));
        }
        return list.DistinctBy(x => x.Item1).OrderBy(x => x.Item2, StringComparer.CurrentCulture).ToList();
    }
}
