# Claude Usage Bar (프로토타입 v0.1)

Windows 작업표시줄 위에 Claude 사용량(5시간 세션 / 7일 주간)을 미니 차트로 띄우는 위젯.

```
[ ▁▂▄▆ ]  5h ▬▬▬──  43%   2h14m
          7d ▬───── 18%   2d19h
```

- 왼쪽 미니 차트: 현재 5시간 세션의 사용률 추이 (점선 = 100%)
- 막대: 파랑 = 5시간 세션, 주황 = 7일 주간. 80% 이상이면 ⚠ 표시 (95% 이상은 빨강)
- **클릭** → 상세 차트 (현재 세션 / 24시간 / 7일, 마우스 올리면 시점별 값, 리셋 전 한도 도달 예측)
- **좌우 드래그** → 작업표시줄 위에서 위치 이동 (기억됨)
- **우클릭** → 새로고침 / 위치 초기화 / Windows 시작 시 실행 / 종료
- 전체화면 앱(게임, 영상, 발표)이 켜지면 자동으로 숨음
- 작업표시줄 라이트/다크 테마를 따라감

## 실행

1. [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64)이 없으면 설치
2. `ClaudeUsageBar.exe` 실행 → 기본 위치는 시계/트레이 바로 왼쪽

직접 빌드하려면 .NET 8 SDK 설치 후 `build.bat` 실행 → `publish\ClaudeUsageBar.exe`

## 데이터는 어디서 오나

- `%USERPROFILE%\.claude\.credentials.json` (또는 `CLAUDE_CONFIG_DIR`)에 있는 Claude Code 로그인 토큰을 **읽기만** 함
- `GET https://api.anthropic.com/api/oauth/usage` 를 3분마다 호출 (429 응답이면 10분 대기)
- 이 엔드포인트는 Claude Code `/usage`가 쓰는 **비공식** 엔드포인트라 예고 없이 바뀌거나 막힐 수 있음
- 토큰은 api.anthropic.com 외 어디에도 보내지 않고, 앱이 따로 저장하지도 않음
- 차트용 기록: `%APPDATA%\ClaudeUsageBar\history.jsonl` (8일 보관), 위치 설정: `settings.json`

## 알려진 한계

- **토큰 만료**: 토큰은 Claude Code가 실행될 때 갱신됨. 오래 Claude Code를 안 쓰면 "토큰 만료"가 뜨는데, 터미널에서 `claude`를 한 번 열면 해결됨
- **Win11 작업표시줄**: 작업표시줄을 클릭하면 Windows가 순간적으로 작업표시줄을 위로 올려서 위젯이 0.3초쯤 가려질 수 있음 (300ms마다 다시 위로 올림)
- 작업표시줄 자동 숨기기를 쓰면 숨겨진 상태에서도 위젯이 떠 있음
- 주 모니터 작업표시줄만 지원 (보조 모니터 작업표시줄 X)
- 차트는 앱이 켜져 있던 시간만 기록됨 (PC 꺼진 구간은 선이 끊김)

## 파일 구조

| 파일 | 역할 |
|---|---|
| `UsageClient.cs` | 토큰 읽기, 사용량 API 호출·파싱 |
| `Storage.cs` | 기록(history.jsonl), 설정, 시작프로그램 등록 |
| `Native.cs` | 작업표시줄 위치, 최상위 유지, 전체화면 감지 (Win32) |
| `TaskbarWindow.*` | 작업표시줄 위젯 본체 |
| `DetailWindow.*` | 클릭 시 뜨는 상세 차트 창 |
| `Charts.cs` | 미니 차트(Sparkline), 상세 선 그래프(HistoryChart) |
| `Projection.cs` | 최근 1시간 속도로 리셋 전 한도 도달 예측 |
| `Theme.cs` | 라이트/다크 색, 시간·% 표기 |

조회 주기는 `TaskbarWindow.xaml.cs`의 `PollInterval`, 위젯 폭은 `WidthDip`에서 바꿀 수 있음.
