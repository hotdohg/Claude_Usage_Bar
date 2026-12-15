# Claude Usage Bar

Windows 작업표시줄 위에 Claude 사용량(5시간 세션 / 7일 주간)을 미니 차트로 띄우는 위젯.

![작업표시줄 위젯](docs/images/widget-taskbar.png)

| 상세 차트 — 현재 세션 (예측선·경고선) | 상세 차트 — 24시간 |
|---|---|
| ![현재 세션](docs/images/detail-session.png) | ![24시간](docs/images/detail-24h.png) |

## 버전

| 폴더 | 내용 |
|---|---|
| [`v0.1/`](v0.1) | 작업표시줄 위젯 첫 버전 — Claude Code 토큰으로 조회, 미니 차트, 상세 차트(세션/24시간/7일, 예측) |
| [`v0.2/`](v0.2) | 모니터 간 이동, Claude 데스크톱 앱 사용자용 claude.ai 로그인(WebView2) |
| [`v0.3/`](v0.3) | 설정 창, 다중 모니터 표시, 테마·그래프 설정, 알림, 사용량 브리핑, Claude 서비스 상태 |

각 폴더가 독립된 프로젝트입니다. 버전별 사용법과 한계는 폴더 안 `README.md`에 있습니다.

## 빌드 · 실행

- 필요: Windows 10/11, [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64)
- 빌드: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) 설치 → 원하는 버전 폴더의 `build.bat` 실행 → `publish\ClaudeUsageBar.exe`

## 데이터

- 사용량은 claude.ai 설정 > 사용량 화면(또는 Claude Code `/usage`)이 쓰는 **비공식** 엔드포인트에서 가져옵니다. 예고 없이 바뀔 수 있습니다.
- 기록·설정: `%APPDATA%\ClaudeUsageBar`

## 문서

- [개발 기록](docs/개발-기록.md) — 버전별 요청과 결정 사항
