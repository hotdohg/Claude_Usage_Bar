# Claude Usage Bar (프로토타입 v0.2)

Windows 작업표시줄 위에 Claude 사용량(5시간 세션 / 7일 주간)을 미니 차트로 띄우는 위젯.

```
[ ▁▂▄▆ ]  5h ▬▬▬──  43%   2h14m
          7d ▬───── 18%   2d19h
```

- 왼쪽 미니 차트: 현재 5시간 세션의 사용률 추이 (점선 = 100%)
- 막대: 파랑 = 5시간 세션, 주황 = 7일 주간. 80% 이상이면 ⚠ 표시 (95% 이상은 빨강)
- **클릭** → 상세 차트 (현재 세션 / 24시간 / 7일, 마우스 올리면 시점별 값, 리셋 전 한도 도달 예측)
- **드래그** → 작업표시줄 위에서 좌우 이동, 다른 모니터 작업표시줄로 끌어가면 그 모니터로 이동 (기억됨)
- **우클릭** → 새로고침 / 모니터 이동(모니터 1·2 선택) / 위치 초기화 / 데이터 소스 / claude.ai 로그인·로그아웃 / 시작 시 실행 / 종료
- 전체화면 앱(게임, 영상, 발표)이 켜지면 자동으로 숨음
- 작업표시줄 라이트/다크 테마를 따라감

## 실행

1. [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64)이 없으면 설치
2. `ClaudeUsageBar.exe` 실행 → 기본 위치는 주 모니터 시계 바로 왼쪽
3. **처음 한 번 claude.ai 로그인 창이 뜸** → Claude 데스크톱 앱과 같은 계정으로 로그인하면 창이 자동으로 닫히고 값이 표시됨

직접 빌드하려면 .NET 8 SDK 설치 후 `build.bat` 실행 → `publish\ClaudeUsageBar.exe`

## 데이터는 어디서 오나

Claude 데스크톱 앱의 로그인은 다른 프로그램이 같이 쓸 수 없어서, 위젯이 자기 전용 브라우저(WebView2, Edge 엔진)로 claude.ai에 **한 번** 따로 로그인함.

- 보이지 않는 WebView2가 claude.ai 설정 > 사용량 화면이 쓰는 `/api/organizations/{org}/usage`를 3분마다 호출 (429면 10분 대기)
- 로그인 쿠키는 `%APPDATA%\ClaudeUsageBar\WebView2` 안에만 있음. 앱이 쿠키를 꺼내 읽거나 다른 곳에 보내지 않음
- 데이터 소스 "자동"이면: Claude Code 토큰(`%USERPROFILE%\.claude\.credentials.json`)이 있으면 그걸 쓰고, 없거나 만료면 claude.ai 로그인 사용
- 두 엔드포인트 모두 **비공식**이라 예고 없이 바뀌거나 막힐 수 있음
- 차트용 기록: `%APPDATA%\ClaudeUsageBar\history.jsonl` (8일 보관), 위치·모니터·소스 설정: `settings.json`

## 모니터 이동

- 위젯을 잡고 다른 모니터 작업표시줄로 끌어가면 이동, 또는 우클릭 > 모니터 이동 > 모니터 2
- 모니터 1 = 주 모니터, 나머지는 왼쪽부터 순서
- 모니터마다 DPI(배율)가 달라도 크기를 맞춤
- 보조 모니터에 작업표시줄이 없으면 그 화면 맨 아래 띠에 놓임 → 설정 > 개인 설정 > 작업 표시줄 > 작업 표시줄 동작 > "모든 디스플레이에 작업 표시줄 표시"를 켜는 것을 권장

## 알려진 한계

- **로그인**: Google 계정 로그인이 내장 브라우저를 막는 경우가 있음 → 그때는 이메일(코드) 로그인 사용. 세션이 만료되면 위젯에 "로그인 필요"가 뜨고, 클릭하면 로그인 창이 다시 열림
- **Win11 작업표시줄**: 작업표시줄을 클릭하면 Windows가 순간적으로 작업표시줄을 위로 올려서 위젯이 0.3초쯤 가려질 수 있음 (300ms마다 다시 위로 올림)
- 작업표시줄 자동 숨기기를 쓰면 숨겨진 상태에서도 위젯이 떠 있음
- 차트는 앱이 켜져 있던 시간만 기록됨 (PC 꺼진 구간은 선이 끊김)

## 파일 구조

| 파일 | 역할 |
|---|---|
| `UsageClient.cs` | Claude Code 토큰 방식 조회, 응답 파싱(공용) |
| `ClaudeWebSource.cs` | claude.ai 로그인 세션(WebView2)으로 조회 |
| `LoginWindow.cs` | claude.ai 로그인 창 |
| `Storage.cs` | 기록(history.jsonl), 설정, 시작프로그램 등록 |
| `Native.cs` | 모니터·작업표시줄 목록, DPI, 최상위 유지, 전체화면 감지 (Win32) |
| `TaskbarWindow.*` | 작업표시줄 위젯 본체 |
| `DetailWindow.*` | 클릭 시 뜨는 상세 차트 창 |
| `Charts.cs` | 미니 차트(Sparkline), 상세 선 그래프(HistoryChart) |
| `Projection.cs` | 최근 1시간 속도로 리셋 전 한도 도달 예측 |
| `Theme.cs` | 라이트/다크 색, 시간·% 표기 |

조회 주기는 `TaskbarWindow.xaml.cs`의 `PollInterval`, 위젯 폭은 `WidthDip`에서 바꿀 수 있음.
