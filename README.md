# Claude Usage Bar (프로토타입 v0.3)

Windows 작업표시줄 위에 Claude 사용량(5시간 세션 / 7일 주간)을 미니 차트로 띄우는 위젯.

```
[ ▁▂▄▆ ]  5h ▬▬▬──  43%   2h14m
          7d ▬───── 18%   2d19h
```

## 스크린샷

작업표시줄 위 위젯 (왼쪽 미니 차트, 5시간 세션·7일 주간 사용률, 리셋까지 남은 시간)

![작업표시줄 위젯](docs/images/widget-taskbar.png)

| 상세 차트 — 현재 세션 (예측선·경고선) | 상세 차트 — 24시간 |
|---|---|
| ![현재 세션](docs/images/detail-session.png) | ![24시간](docs/images/detail-24h.png) |

## 사용법

- **클릭** → 상세 차트 (현재 세션 / 24시간 / 7일, 마우스 올리면 시점별 값, 예측선, 경고선, Claude 상태)
- **드래그** → 작업표시줄 위에서 좌우 이동, 다른 모니터 작업표시줄로 끌면 그 모니터로 이동
- **우클릭** → 새로고침 / 오늘의 브리핑 / 표시할 모니터 / 위치 초기화 / 설정 / 시작 시 실행 / 종료
- 상세 차트의 **⚙** 또는 우클릭 > **설정…** → 설정 창

## 설정 창

| 탭 | 내용 |
|---|---|
| 모니터 | 위젯을 띄울 모니터 여러 개 선택(모니터마다 하나씩), 모니터 번호 확인, 위치 초기화, 전체화면 앱일 때 숨기기 |
| 표시·테마 | 자동/라이트/다크, 배경(없음/반투명/불투명), 세션 색(파랑/청록/보라), 크기(작게/보통/넓게), 사용%·남은% 표시, 리셋 시간·주간 줄 표시 |
| 그래프 | 미니 차트 형태(영역/선/막대/숨기기), 미니 차트 데이터(현재 세션/최근 7일), 상세 차트 기본 기간, 예측선, 경고선 |
| 알림·브리핑 | 경고·위험 기준(%), 알림 팝업(기준 넘음 / 세션 리셋 / Claude 장애), 표시 시간, 매일 브리핑 시각 |
| 데이터 | 데이터 소스, claude.ai 로그인·로그아웃, 조회 주기, 상태 확인, 기록 지우기, 시작 시 실행, 기본값 복원 |

모든 설정은 바꾸는 즉시 저장되고 모든 위젯에 바로 반영됨.

## 브리핑

매일 정한 시각(기본 09:00) 이후 처음 PC가 켜져 있을 때 한 번 뜸. 우클릭 > 오늘의 브리핑으로 언제든 볼 수 있음.

- **지금**: 세션·주간 사용량과 리셋 시각
- **주간 페이스**: 리셋까지 하루 평균 몇 %씩 쓸 수 있는지, 균등하게 쓴 경우보다 빠른지/여유 있는지
- **어제**: 세션 사용 횟수, 최고 사용률, 한도 도달 횟수, 주간 증가량
- **자주 쓰는 시간대**: 최근 7일 중 사용량이 많이 늘어난 시간
- **Claude 서비스 상태**: status.claude.com 기준 장애·성능 저하
- "복사" 버튼으로 텍스트 복사

브리핑은 위젯이 쌓은 기록으로 계산함 — AI를 호출하지 않으므로 Claude 사용량을 쓰지 않음.

## 실행

1. [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64)이 없으면 설치
2. `ClaudeUsageBar.exe` 실행 → 기본 위치는 주 모니터 시계 바로 왼쪽
3. **처음 한 번 claude.ai 로그인 창이 뜸** → Claude 데스크톱 앱과 같은 계정으로 로그인하면 자동으로 닫힘

직접 빌드: .NET 8 SDK 설치 후 `build.bat` → `publish\ClaudeUsageBar.exe`

## 데이터는 어디서 오나

- **claude.ai 로그인(기본)**: 위젯 전용 브라우저(WebView2)가 claude.ai 설정 > 사용량 화면이 쓰는 `/api/organizations/{org}/usage`를 조회. 쿠키는 `%APPDATA%\ClaudeUsageBar\WebView2` 안에만 있음
- **Claude Code 토큰**: `%USERPROFILE%\.claude\.credentials.json`이 있으면 "자동" 모드에서 먼저 사용
- **Claude 상태**: `https://status.claude.com/api/v2/summary.json` (공개, 인증 없음)
- 사용량 엔드포인트는 **비공식**이라 예고 없이 바뀌거나 막힐 수 있음
- 기록: `%APPDATA%\ClaudeUsageBar\history.jsonl` (8일 보관), 설정: `settings.json`

## 알려진 한계

- Google 계정 로그인이 내장 브라우저를 막는 경우 → 이메일(코드) 로그인 사용
- Win11에서 작업표시줄을 클릭하면 위젯이 0.3초쯤 가려질 수 있음
- 작업표시줄 자동 숨기기를 쓰면 숨겨진 상태에서도 위젯이 떠 있음
- 차트·브리핑은 앱이 켜져 있던 시간의 기록만 사용

## 파일 구조

| 파일 | 역할 |
|---|---|
| `App.xaml.cs` | 시작, 모니터별 위젯 관리(WidgetManager), 공용 창 열기 |
| `UsageService.cs` | 조회·기록·상태 확인·알림·브리핑 일정 (위젯 여러 개가 공유) |
| `Settings.cs` | 모든 설정 (저장 즉시 반영) |
| `SettingsWindow.cs` | 설정 창, 모니터 번호 확인 |
| `TaskbarWindow.*` | 작업표시줄 위젯 (모니터 하나당 하나), 우클릭 메뉴 |
| `DetailWindow.*` | 클릭 시 상세 차트 창 |
| `Charts.cs` | 미니 차트, 상세 선 그래프 |
| `Briefing.cs` | 브리핑 계산과 창 |
| `Toast.cs` | 알림 팝업 |
| `StatusClient.cs` | status.claude.com 상태 |
| `UsageClient.cs` / `ClaudeWebSource.cs` / `LoginWindow.cs` | Claude Code 토큰 / claude.ai 로그인 조회 |
| `Projection.cs` | 리셋 전 한도 도달 예측 |
| `Native.cs` | 모니터·작업표시줄·DPI·전체화면 (Win32) |
| `Theme.cs` | 색, 시간·% 표기 |
