using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClaudeUsageBar;

/// <summary>모든 사용자 설정. 설정 창에서 바꾸면 즉시 저장되고 Changed 이벤트로 모든 위젯에 반영.</summary>
public sealed class Settings
{
    // ── 작업표시줄 위젯 ──
    public bool TaskbarEnabled { get; set; } = true;

    // ── 떠 있는 위젯 (바탕화면 어디든) ──
    public bool FloatEnabled { get; set; } = false;
    public string FloatSize { get; set; } = "medium";       // small(바 모양) | medium(카드) | large(카드+기간 선택)
    public string FloatLayer { get; set; } = "top";         // top(항상 위) | desktop(바탕화면에만, 다른 창 아래)
    public int FloatOpacity { get; set; } = 100;            // 20~100 %
    public bool FloatLocked { get; set; } = false;          // 위치 고정 (끌어도 안 움직임)
    public bool FloatClickThrough { get; set; } = false;    // 클릭 통과 (트레이/단축키로 해제)
    public bool FloatSnap { get; set; } = true;             // 화면 가장자리 자석
    public string? FloatDevice { get; set; }                // 놓인 모니터
    public int? FloatX { get; set; }                        // 모니터 작업 영역 왼쪽 위 기준 (물리 px)
    public int? FloatY { get; set; }
    public double? FloatWidth { get; set; }                 // 카드 크기를 직접 조절한 경우 (DIP)
    public double? FloatHeight { get; set; }
    public string FloatRange { get; set; } = "Session";     // 크게: 카드 차트 기간

    // ── 트레이 · 단축키 · Claude 열기 ──
    public bool TrayIcon { get; set; } = true;
    public string HotkeyToggle { get; set; } = "Ctrl+Alt+C";       // 위젯 보이기/숨기기
    public string HotkeyDetail { get; set; } = "Ctrl+Alt+D";       // 상세 창
    public string HotkeyClickThrough { get; set; } = "Ctrl+Alt+L"; // 떠 있는 위젯 클릭 통과 켜기/끄기
    public string HotkeyOpenClaude { get; set; } = "";             // Claude 열기 (기본 없음)
    public string ClaudeOpenTarget { get; set; } = "app";          // app(데스크톱 앱, 없으면 웹) | web

    // ── 근무 (퇴근·휴게 계산, 주간 합계) ──
    public string WorkMode { get; set; } = "hours";        // hours(출근+근무시간+휴게) | fixed(요일별 고정 퇴근 시각)
    /// <summary>요일별 근무 (0=월 … 6=일). 비어 있으면 v0.5 설정에서 만들어 줌.</summary>
    public List<DayRule> Week { get; set; } = new();
    /// <summary>휴게시간 여러 개 (점심·오후 휴식·저녁 등). null이면 v0.5의 점심 설정에서 만들어 줌.</summary>
    public List<BreakRule>? Breaks { get; set; }
    public bool HolidayAutoOff { get; set; } = true;       // 한국 공휴일 자동 휴무
    public List<CustomHoliday> CustomHolidays { get; set; } = new();   // 회사 휴무일 등
    // 유연근무: 출근 = 오늘 PC 첫 사용 시각 (가능 시간 안으로), 퇴근 = 출근 + 근무시간 (코어타임 끝 이후)
    public bool FlexEnabled { get; set; } = false;
    public string FlexEarliest { get; set; } = "07:00";
    public string FlexLatest { get; set; } = "10:00";
    public string CoreStart { get; set; } = "10:00";
    public string CoreEnd { get; set; } = "16:00";

    // v0.5 설정 (옮겨 오기용으로만 읽음)
    public string WorkStart { get; set; } = "09:00";
    public int WorkMinutes { get; set; } = 480;
    public string LunchStart { get; set; } = "12:00";
    public string LunchEnd { get; set; } = "13:00";
    public string FixedLeave { get; set; } = "18:00";
    public bool WorkOnTaskbar { get; set; } = true;        // 작업표시줄 위젯에 최대 2줄
    public string WorkLine1 { get; set; } = "leave";       // leave | lunch | week | none
    public string WorkLine2 { get; set; } = "lunch";
    public bool WorkTile { get; set; } = true;             // (v0.5) → TileMode로 옮김

    // ── 시간 표기 · 기능 켜고 끄기 ──
    public string DurationFormat { get; set; } = "hm";     // h(시간만) | hm(시·분) | hms(시·분·초)
    public string DurationStyle { get; set; } = "HM";      // HM(1H19M) | hm(1h 19m) | ko(1시간 19분) | colon(1:19)
    public string HourRound { get; set; } = "floor";       // 시간만 표기: floor(1H19M→1H) | round(→1H, 1H30M→2H) | ceil(→2H) | decimal(→1.3H)

    // ── 글꼴 (v0.8) ──
    public string FontName { get; set; } = "";             // 비어 있으면 기본 (Segoe UI)
    public int FontScale { get; set; } = 100;              // 떠 있는 위젯·근무 타일·버튼 막대 글자 크기 % (80~150)

    // ── 버튼 막대 (v0.8): 근무 타일의 버튼·빠른 실행을 따로 빼서 띄우기 ──
    public string ButtonsMode { get; set; } = "tile";      // tile(타일 안) | separate(버튼 막대로)
    public string LaunchMode { get; set; } = "tile";       // tile(타일 안) | separate(버튼 막대로)
    public bool BarVertical { get; set; } = false;         // 세로로 세우기
    public int AwayMinutes { get; set; } = 15;            // 입력 없이 이만큼 지나면 자리 비움 (0=끄기, v1.0)
    public bool WebRelease { get; set; } = true;           // claude.ai 방식: 조회 끝나면 웹 엔진 닫기 (메모리 절약, v1.0)
    public bool UpdateCheck { get; set; } = true;          // 새 버전 확인 (v1.0)
    public string? UpdateSkip { get; set; }                // "이 버전 건너뛰기"
    public DateTime? UpdateLastCheck { get; set; }
    public string BarDock { get; set; } = "free";          // (v0.9~1.1) → BarDockTo·BarSide로 옮김
    // ── v1.2: 결합 — 세 조각 모두 아무것에나 붙음 (to: "" 따로 | usage | tile | bar) ──
    public string UsageDockTo { get; set; } = "";
    public string UsageSide { get; set; } = "below";
    public string TileDockTo { get; set; } = "usage";
    public string BarDockTo { get; set; } = "";
    public string BarSide { get; set; } = "below";
    public string UsageAlign { get; set; } = "start";      // 붙을 때 직각 방향: start | center | end | fill (v1.2.1, 모서리끼리 나란히)
    public string TileAlign { get; set; } = "fill";
    public string BarAlign { get; set; } = "fill";

    // ── v1.1 ──
    public int LeaveAlertMinutes { get; set; } = 10;       // 퇴근 N분 전 알림 (0=끄기)
    public bool LeaveAlertAt { get; set; } = true;         // 퇴근 시각 알림
    public int OvertimeAlertMinutes { get; set; } = 30;    // 퇴근 후 N분 넘게 쓰면 알림, 그 뒤 1시간마다 (0=끄기)
    public bool TodoMorningAlert { get; set; } = true;     // 아침에 오늘·지난 마감 할 일 알림
    public string? TodoAlertDay { get; set; }              // 아침 알림 보낸 날 (하루 한 번)
    public bool NotifyCenterAway { get; set; } = true;     // 자리 비웠을 때 온 알림은 Windows 알림 센터에도
    public string HotkeyMemo { get; set; } = "";
    public string HotkeyTodo { get; set; } = "";
    public string HotkeyTimer { get; set; } = "";
    public string HotkeyMonitorOff { get; set; } = "";
    public string HotkeyLaunch1 { get; set; } = "";
    public string HotkeyLaunch2 { get; set; } = "";
    public string HotkeyLaunch3 { get; set; } = "";
    public string HotkeyLaunch4 { get; set; } = "";
    public string HotkeyLaunch5 { get; set; } = "";
    public string? TeamFileHash { get; set; }              // 마지막으로 가져온 팀설정.json         // free(따로) | above | below | left | right (떠 있는 위젯에 붙임, v0.9)
    public string? BarDevice { get; set; }
    public int? BarX { get; set; }
    public int? BarY { get; set; }
    public string SavedBy { get; set; } = "";             // 마지막으로 저장한 버전 (v0.9.3)

    /// <summary>이 버전이 모르는 항목(더 새 버전에서 생긴 것)도 지우지 않고 그대로 들고 있다가 다시 저장.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public int SettingsRev { get; set; }                   // 옮겨 담기 한 번만 하려고 (예전 파일엔 없어서 0)
    public bool TaskbarShowUsage { get; set; } = true;     // 작업표시줄 위젯에 사용량(미니 차트·막대) 표시
    public bool FeatWork { get; set; } = true;             // 퇴근 계산·근무 타일·근무 줄
    public bool FeatLaunch { get; set; } = true;           // 빠른 실행
    public bool FeatTodo { get; set; } = true;             // 할 일
    public bool FeatTimer { get; set; } = true;            // 타이머·스톱워치
    public bool FeatMemo { get; set; } = true;             // 빠른 메모
    public bool FeatScreen { get; set; } = true;           // 화면 끄기·잠금

    // ── 빠른 실행 · 할 일 · 타이머 ──
    public List<LaunchItem> Launchers { get; set; } = new();
    public bool LaunchShowNames { get; set; } = true;      // 타일 버튼에 이름도 (끄면 아이콘만)
    public bool TodoHideDone { get; set; } = false;
    public List<int> TimerPresets { get; set; } = new() { 5, 10, 15, 30, 60 };
    public bool TimerSound { get; set; } = true;
    public string MemoTab { get; set; } = "memo";          // 메모 창에서 마지막으로 연 탭: memo | todo

    // ── 근무 타일 ──
    public string? TileMode { get; set; }                  // on | off (v1.2부터 붙이기는 TileDockTo·TileSide)
    public string TileSide { get; set; } = "above";        // above | below | left | right (붙일 때, v0.8부터 기본 위)
    public string TileSize { get; set; } = "medium";       // small | medium | large
    public bool TileCollapsed { get; set; } = false;       // 접기: 퇴근까지 한 줄만
    public int TileLeaveSize { get; set; } = 22;           // 펼쳤을 때 "퇴근까지" 남은 시간 글자 크기 (v0.8.2)
    public string TileFoldStyle { get; set; } = "line";    // 접었을 때: line("퇴근까지 1H19M" 한 줄) | time(남은 시간만)
    public int TileFoldSize { get; set; } = 13;            // 접었을 때 글자 크기
    public bool TileShowLeave { get; set; } = true;
    public bool TileShowBreak { get; set; } = true;
    public bool TileShowProgress { get; set; } = true;
    public bool TileShowWeek { get; set; } = true;
    public bool TileShowCore { get; set; } = true;         // 유연근무 코어타임 (켜져 있을 때만)
    public bool TileShowTodo { get; set; } = true;         // 할 일 남은 개수·맨 위 몇 개
    public bool TileShowTimer { get; set; } = true;        // 돌아가는 타이머·스톱워치
    public bool TileShowLaunch { get; set; } = true;       // 빠른 실행 버튼
    public bool TileBtnMonitor { get; set; } = true;
    public bool TileBtnLock { get; set; } = true;
    public bool TileBtnMemo { get; set; } = true;
    public bool TileBtnAdjust { get; set; } = true;
    public bool TileBtnTimer { get; set; } = true;
    public bool TileBtnTodo { get; set; } = true;
    public string? TileDevice { get; set; }                // 따로 띄울 때 위치
    public int? TileX { get; set; }
    public int? TileY { get; set; }
    public int WeeklyLimitHours { get; set; } = 52;

    // ── 빠른 메모 창 ──
    public double MemoWidth { get; set; } = 340;
    public double MemoHeight { get; set; } = 360;
    public double? MemoLeft { get; set; }
    public double? MemoTop { get; set; }
    public bool MemoTopmost { get; set; } = true;

    // ── 모니터 ──
    /// <summary>위젯을 띄울 모니터들(\\.\DISPLAY1 …). 비어 있으면 주 모니터 하나.</summary>
    public List<string> Displays { get; set; } = new();
    /// <summary>모니터별 위치: 작업표시줄 오른쪽 끝에서 위젯 오른쪽 끝까지(물리 px). 없으면 시계 왼쪽.</summary>
    public Dictionary<string, int> Offsets { get; set; } = new();
    public bool HideOnFullscreen { get; set; } = true;

    // ── 표시 / 테마 ──
    public string ThemeMode { get; set; } = "auto";        // auto(작업표시줄 따라감) | light | dark
    public string Background { get; set; } = "none";       // none | subtle(반투명 판) | solid
    public string Size { get; set; } = "normal";           // compact | normal | wide
    public string ValueMode { get; set; } = "used";        // used(사용%) | remaining(남은%)
    public bool ShowResetTime { get; set; } = true;
    public bool ShowWeeklyRow { get; set; } = true;
    public string SessionColor { get; set; } = "blue";     // blue | aqua | violet (검증된 팔레트 내에서만)

    // ── 그래프 ──
    public string MiniChart { get; set; } = "area";        // area | line | bars | none
    public string MiniSeries { get; set; } = "session";    // session(현재 5시간) | weekly(최근 7일)
    public string DetailRange { get; set; } = "Session";   // Session | Day | Week
    public bool ShowProjection { get; set; } = true;
    public bool ShowThresholdLine { get; set; } = true;

    // ── 경고 / 알림 ──
    public int WarnAt { get; set; } = 80;
    public int CriticalAt { get; set; } = 95;
    public bool NotifyThreshold { get; set; } = true;      // 경고/위험 선을 넘을 때 팝업
    public bool NotifyReset { get; set; } = true;          // 세션이 리셋됐을 때 (한도 근처까지 썼던 경우)
    public bool NotifyStatus { get; set; } = true;         // Claude 장애 발생/해소
    public int NotifySeconds { get; set; } = 8;

    // ── 브리핑 ──
    public bool BriefingEnabled { get; set; } = true;
    public string BriefingTime { get; set; } = "09:00";    // 매일 이 시각 이후 첫 실행/깨어날 때 한 번
    public DateTime? LastBriefingDate { get; set; }
    public bool BriefingIncludesStatus { get; set; } = true;

    // ── 데이터 ──
    public string Source { get; set; } = "auto";           // auto | web | code
    public int PollMinutes { get; set; } = 3;
    public bool CheckStatus { get; set; } = true;          // status.claude.com 확인

    // ─────────────────────────────────────────────

    public static Settings Current { get; private set; } = Load();
    public static event Action? Changed;

    /// <summary>켤 때 설정을 되살렸으면 알림으로 알려 줄 내용 (App이 시작 후 띄움).</summary>
    public static string? LoadNotice { get; private set; }

    private static JsonObject? ReadObj(string path, out bool broken)
    {
        broken = false;
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text)) { broken = true; return null; }
            return JsonNode.Parse(text) as JsonObject ?? throw new JsonException();
        }
        catch { broken = true; return null; }
    }

    /// <summary>
    /// settings.json을 읽고, 같은 내용으로 저장해 둔 settings.backup.json과 맞춰 봄.
    /// - settings.json이 깨졌거나 비었으면 → 백업에서 되살림 (깨진 파일은 .broken-날짜 로 남김)
    /// - 옛 버전 exe가 실행되면서 새 항목을 빼고 저장했으면 → 빠진 항목만 백업에서 채움
    /// </summary>
    /// <summary>이 PC에서 처음 켰는지 (설정 파일이 아직 없었음) — 팀 설정 자동 적용·설치 안내용.</summary>
    public static bool FirstRun { get; private set; }

    private static Settings Load()
    {
        FirstRun = !File.Exists(AppPaths.Settings) && !File.Exists(AppPaths.SettingsBackup);
        var main = ReadObj(AppPaths.Settings, out bool mainBroken);
        var bak = ReadObj(AppPaths.SettingsBackup, out _);
        if (main is null && bak is not null)
        {
            if (mainBroken) { SafeFile.KeepBroken(AppPaths.Settings); LoadNotice = "설정 파일이 깨져 있어서 백업에서 되살렸어요."; AppLog.Info("설정", LoadNotice); }
            main = bak;
        }
        else if (main is not null && bak is not null)
        {
            var missing = bak.Select(kv => kv.Key).Where(k => !main.ContainsKey(k)).ToList();
            if (missing.Count > 0)
            {
                var by = main["SavedBy"]?.GetValue<string>();   // 옛 버전은 이 항목이 없음 → 채우기 전에 봄
                foreach (var k in missing) main[k] = bak[k]?.DeepClone();
                LoadNotice = $"이전 버전{(string.IsNullOrEmpty(by) ? "" : $"({by})")}이 실행되면서 지워진 설정 {missing.Count}개를 백업에서 되살렸어요.";
                AppLog.Info("설정", LoadNotice + " — " + string.Join(", ", missing));
            }
        }
        else if (mainBroken) SafeFile.KeepBroken(AppPaths.Settings);

        try
        {
            if (main is not null && main.Deserialize<Settings>() is { } s)
            {
                s.Clamp();
                if (LoadNotice is not null) s.Save(notify: false);   // 되살린 걸 바로 저장
                return s;
            }
        }
        catch (Exception e) { SafeFile.KeepBroken(AppPaths.Settings); AppLog.Error("설정 읽기", e); }
        var fresh = new Settings();
        fresh.Clamp();
        return fresh;
    }

    private void Clamp()
    {
        PollMinutes = Math.Clamp(PollMinutes, 1, 30);
        WarnAt = Math.Clamp(WarnAt, 10, 99);
        CriticalAt = Math.Clamp(CriticalAt, WarnAt + 1, 100);
        NotifySeconds = Math.Clamp(NotifySeconds, 3, 60);
        FloatOpacity = Math.Clamp(FloatOpacity, 20, 100);
        WorkMinutes = Math.Clamp(WorkMinutes, 30, 24 * 60);

        // v0.5 → v0.6: 요일별·휴게시간·타일 모드로 옮김
        if (Week is null || Week.Count != 7)
            Week = Enumerable.Range(0, 7).Select(i => new DayRule
            {
                Workday = i < 5, Start = WorkStart, Minutes = WorkMinutes, Leave = FixedLeave,
            }).ToList();
        foreach (var d in Week) d.Minutes = Math.Clamp(d.Minutes, 0, 24 * 60);
        Breaks ??= new() { new BreakRule { Name = "점심", Start = LunchStart, End = LunchEnd } };
        CustomHolidays ??= new();
        Launchers ??= new();
        TimerPresets ??= new() { 5, 10, 15, 30, 60 };
        if (DurationFormat is not ("h" or "hm" or "hms")) DurationFormat = "hm";
        TileMode ??= WorkTile ? "attached" : "off";
        if (SettingsRev < 12)
        {
            // v1.2: 근무 타일 "붙이기/따로"와 버튼 막대 "위젯에 붙이기"를 일반 결합으로
            if (TileMode is "attached" or null) { TileDockTo = "usage"; if (TileMode is not null) TileMode = "on"; }
            else if (TileMode == "standalone") { TileDockTo = ""; TileMode = "on"; }
            if (BarDock is "above" or "below" or "left" or "right") { BarDockTo = "usage"; BarSide = BarDock; }
            else BarDockTo = "";
        }
        if (SettingsRev < 8)
        {
            // v0.8: 근무 타일 기본 위치를 Claude 사용량 위로
            if (TileSide == "below") TileSide = "above";
        }
        if (SettingsRev < 12) SettingsRev = 12;
        if (TileMode is "attached" or "standalone") TileMode = "on";   // 혹시 남은 옛 값
        foreach (var (k, v) in new[] { ("usage", UsageDockTo), ("tile", TileDockTo), ("bar", BarDockTo) })
            if (v is not ("" or "usage" or "tile" or "bar") || v == k)
                switch (k) { case "usage": UsageDockTo = ""; break; case "tile": TileDockTo = ""; break; default: BarDockTo = ""; break; }
        if (UsageSide is not ("above" or "below" or "left" or "right")) UsageSide = "below";
        if (TileSide is not ("above" or "below" or "left" or "right")) TileSide = "above";
        if (BarSide is not ("above" or "below" or "left" or "right")) BarSide = "below";
        if (DurationStyle is not ("HM" or "hm" or "ko" or "colon")) DurationStyle = "HM";
        if (HourRound is not ("floor" or "round" or "ceil" or "decimal")) HourRound = "floor";
        FontName ??= "";
        TileLeaveSize = Math.Clamp(TileLeaveSize, 10, 72);
        TileFoldSize = Math.Clamp(TileFoldSize, 10, 72);
        if (TileFoldStyle is not ("line" or "time")) TileFoldStyle = "line";
        // v0.8.1: 화면 가장자리로 끌 때 창 맞춤으로 커진 채 저장된 크기 되돌리기
        if (FloatWidth > 900 || FloatHeight > 800) FloatWidth = FloatHeight = null;
        FontScale = Math.Clamp(FontScale, 80, 150);
        if (ButtonsMode is not ("tile" or "separate")) ButtonsMode = "tile";
        if (LaunchMode is not ("tile" or "separate")) LaunchMode = "tile";
        if (BarDock is not ("free" or "above" or "below" or "left" or "right")) BarDock = "free";
        AwayMinutes = Math.Clamp(AwayMinutes, 0, 120);
        LeaveAlertMinutes = Math.Clamp(LeaveAlertMinutes, 0, 120);
        OvertimeAlertMinutes = Math.Clamp(OvertimeAlertMinutes, 0, 240);
        HotkeyMemo ??= ""; HotkeyTodo ??= ""; HotkeyTimer ??= ""; HotkeyMonitorOff ??= "";
        HotkeyLaunch1 ??= ""; HotkeyLaunch2 ??= ""; HotkeyLaunch3 ??= ""; HotkeyLaunch4 ??= ""; HotkeyLaunch5 ??= "";
        WeeklyLimitHours = Math.Clamp(WeeklyLimitHours, 1, 168);
        if (!TaskbarEnabled && !FloatEnabled) TrayIcon = true;   // 위젯이 하나도 없으면 트레이는 꼭 남김
        Displays ??= new();
        Offsets ??= new();
    }

    /// <summary>저장 + 모든 화면에 반영. 위치처럼 화면 갱신이 필요 없는 저장은 notify=false.</summary>
    public void Save(bool notify = true)
    {
        Clamp();
        // 디스크엔 마지막 변경 0.5초 뒤 한 번만 씀 (슬라이더를 끌거나 창 크기를 바꾸는 동안 매번 쓰지 않게)
        _pending = this;
        var ui = System.Windows.Application.Current?.Dispatcher;
        if (ui is null || !ui.CheckAccess()) Flush();
        else
        {
            if (_flushTimer is null)
            {
                _flushTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, ui)
                    { Interval = TimeSpan.FromMilliseconds(500) };
                _flushTimer.Tick += (_, _) => Flush();
            }
            _flushTimer.Stop();
            _flushTimer.Start();
        }
        if (notify) Changed?.Invoke();
    }

    private static Settings? _pending;
    private static System.Windows.Threading.DispatcherTimer? _flushTimer;

    /// <summary>미뤄 둔 저장을 지금 디스크에 (앱 끌 때·업데이트 전·PC 종료 시).</summary>
    public static void Flush()
    {
        _flushTimer?.Stop();
        var s = _pending;
        if (s is null) return;
        _pending = null;
        try
        {
            s.SavedBy = SafeFile.AppVersion;
            var json = JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true });
            SafeFile.Write(AppPaths.Settings, json);
            SafeFile.Write(AppPaths.SettingsBackup, json);   // 옛 버전이 덮어써도 여기서 되살림
        }
        catch (Exception e) { AppLog.Error("설정 저장", e); }
    }

    /// <summary>저장 없이 화면만 다시 (빠른 실행 경로 확인이 끝났을 때 등).</summary>
    public static void RaiseChanged() => Changed?.Invoke();

    /// <summary>설정 가져오기: 통째로 바꾸고 저장 (이 PC 전용 값은 이미 들어 있음).</summary>
    public static void Replace(Settings next)
    {
        next.Clamp();
        Current = next;
        next.Save();
    }

    public void ResetToDefaults()
    {
        var d = new Settings { Displays = Displays, Offsets = Offsets, LastBriefingDate = LastBriefingDate };
        Current = d;
        d.Save();
    }

    public double Shown(double used) => ValueMode == "remaining" ? 100 - used : used;
}

public sealed class DayRule
{
    public bool Workday { get; set; } = true;
    public string Start { get; set; } = "09:00";
    public int Minutes { get; set; } = 480;        // 휴게 제외 근무 분
    public string Leave { get; set; } = "18:00";   // 고정 퇴근 시각 방식일 때
}

public sealed class BreakRule
{
    public string Name { get; set; } = "휴게";
    public string Start { get; set; } = "15:00";
    public string End { get; set; } = "15:10";
    public bool Enabled { get; set; } = true;
}

public sealed class CustomHoliday
{
    public string Date { get; set; } = "";         // yyyy-MM-dd
    public string Name { get; set; } = "휴무";
}

/// <summary>빠른 실행 항목: 폴더·파일·프로그램·웹 주소.</summary>
public sealed class LaunchItem
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";       // 경로 또는 https://…
    public string? Args { get; set; }              // 프로그램 실행 인자 (선택)
    public bool OnTile { get; set; } = true;       // 근무 타일 버튼으로 보이기
}
