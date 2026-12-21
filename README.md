# Claude Usage Bar

Windows 작업표시줄 위나 바탕화면에 Claude 사용량(5시간 세션 / 7일 주간)을 차트로 띄우는 위젯.

![작업표시줄 위젯](docs/images/widget-taskbar.png)

| 떠 있는 위젯 — 보통 (v0.4) | 상세 차트 — 현재 세션 (예측선·경고선) |
|---|---|
| ![떠 있는 위젯](docs/images/floating-card.png) | ![현재 세션](docs/images/detail-session.png) |

| 상세 차트 — 24시간 |
|---|
| ![24시간](docs/images/detail-24h.png) |

## 다운로드

| 버전 | 받기 | 내용 |
|---|---|---|
| **v0.9.3 (최신)** | [⬇ ClaudeUsageBar-v0.9.zip](../../raw/main/downloads/ClaudeUsageBar-v0.9.zip) | 설정 날아가던 문제 수정(옛 버전 자동 실행·백업 복구·안전 저장) · 붙은 버튼 막대를 위젯 폭에 맞춰 똑같이 나눔 · 안 떨어지던 문제·비대칭 수정 · 결합/분해 — 근무 타일·버튼 막대를 위젯에 끌어다 붙이고 끌어내서 떼기 |
| v0.8.2 | [⬇ ClaudeUsageBar-v0.8.zip](../../raw/main/downloads/ClaudeUsageBar-v0.8.zip) | 퇴근까지 글자 크기·접었을 때 남은 시간만 크게 · 화면 가장자리로 끌면 커지던 문제 수정 · 글꼴·글자 크기, 시간 표기 방식(1H19M/1h 19m/1시간 19분/1:19)·시간만 반올림, 근무 타일을 사용량 위로, 펼칠 때 화면 밖으로 나가던 문제 수정, 버튼 막대(버튼·빠른 실행 따로 빼기) |
| v0.7 | [⬇ ClaudeUsageBar-v0.7.zip](../../raw/main/downloads/ClaudeUsageBar-v0.7.zip) | 빠른 실행, 할 일, 타이머·스톱워치, 시간 표기 선택(시/시분/시분초), 작업표시줄 표시 선택, 0900 → 09:00 입력, 기능별 켜고 끄기 |
| v0.6 | [⬇ ClaudeUsageBar-v0.6.zip](../../raw/main/downloads/ClaudeUsageBar-v0.6.zip) | 근무 타일 접기·닫기·따로 띄우기·붙는 쪽·크기·항목·버튼 설정, 요일별 근무, 휴게시간 여러 개, 공휴일 자동 휴무, 유연근무(코어타임) |
| v0.5 | [⬇ ClaudeUsageBar-v0.5.zip](../../raw/main/downloads/ClaudeUsageBar-v0.5.zip) | 퇴근시간 계산기(퇴근까지·점심까지, 반차·조퇴 조정), 근무 타일, 화면 끄기·잠금 버튼, 주간 근무시간 합계(52시간), 빠른 메모, 작게 모드 글자 잘림 수정 |
| v0.4 | [⬇ ClaudeUsageBar-v0.4.zip](../../raw/main/downloads/ClaudeUsageBar-v0.4.zip) | 바탕화면에 떠 있는 위젯(작게/보통/크게, 항상 위·바탕화면, 투명도, 고정, 클릭 통과, 자석), 트레이 아이콘, 단축키, Claude 바로 열기 |
| v0.3 | [⬇ ClaudeUsageBar-v0.3.zip](../../raw/main/downloads/ClaudeUsageBar-v0.3.zip) | 설정 창, 다중 모니터 표시, 테마·그래프 설정, 알림, 사용량 브리핑, Claude 서비스 상태 |
| v0.2 | [⬇ ClaudeUsageBar-v0.2.zip](../../raw/main/downloads/ClaudeUsageBar-v0.2.zip) | 모니터 간 이동, Claude 데스크톱 앱 사용자용 claude.ai 로그인 |
| v0.1 | [⬇ ClaudeUsageBar-v0.1.zip](../../raw/main/downloads/ClaudeUsageBar-v0.1.zip) | 첫 버전 — Claude Code 로그인 필요, 미니 차트, 상세 차트 |

zip 안에 `ClaudeUsageBar.exe`, `실행방법.txt`, `README.md`가 들어 있습니다. 처음이면 **v0.9**를 받으세요.

## 실행 방법

1. **.NET 8 Desktop Runtime 설치** (처음 한 번만) — [다운로드 페이지](https://dotnet.microsoft.com/download/dotnet/8.0)에서 ".NET Desktop Runtime 8.x"의 Windows x64 설치 파일
2. zip을 원하는 폴더에 **압축 풀기** (예: `문서\ClaudeUsageBar`)
3. **`ClaudeUsageBar.exe` 실행**
   - "Windows의 PC 보호" 창이 뜨면 **추가 정보 → 실행** (서명 없는 개인 제작 프로그램이라 뜨는 창)
4. **로그인**
   - v0.2 · v0.3: 처음 뜨는 claude.ai 로그인 창에서 Claude 데스크톱 앱과 같은 계정으로 로그인 → 자동으로 닫힘 (Google 로그인이 막히면 이메일 코드 로그인)
   - v0.1: Claude Code가 설치되어 로그인된 상태여야 함
5. 시계 왼쪽 작업표시줄 위에 위젯이 나타남 (v0.4는 트레이 아이콘도)
   - **클릭**: 상세 차트 · **드래그**: 위치/모니터 이동 · **우클릭**: 메뉴(설정, 브리핑, 시작 시 실행, 종료)
   - 부팅 때 자동 실행: 우클릭 → **Windows 시작 시 실행**
6. (v0.4) 바탕화면 위젯: 우클릭 → **떠 있는 위젯** 체크 → 원하는 곳으로 끌어 두기. 우클릭으로 크기·투명도·고정·클릭 통과 설정
   - 단축키: `Ctrl+Alt+C` 위젯 보이기/숨기기 · `Ctrl+Alt+D` 상세 차트 · `Ctrl+Alt+L` 클릭 통과 켜기/끄기
7. 퇴근시간: 우클릭 → 설정 → **근무** 탭에서 요일별 출근·근무 시간, 휴게시간, 공휴일, 유연근무 설정. 반차·조퇴인 날은 우클릭 → 근무 → **오늘 근무 조정**
11. (v0.9) 결합/분해: 근무 타일·버튼 막대를 끌어서 위젯 가장자리에 놓으면 붙고, 붙은 걸 끌어내면 떨어짐
10. (v0.8) 글꼴: 설정 → **표시·테마**. 버튼 따로 빼기: 근무 타일 우클릭 → **버튼 위치 → 따로 빼기**
9. (v0.7) 빠른 실행·할 일·타이머: 우클릭 → **업무 도구**, 빠른 실행 등록은 설정 → **빠른 실행**. 안 쓰는 기능은 설정 → **기능**에서 끄기
8. (v0.6) 근무 타일: 타일의 ▾ 접기 · × 닫기, 트레이 메뉴 → **근무 타일**에서 붙이기/따로 띄우기/끄기, 타일 우클릭으로 크기·붙는 쪽·항목·버튼

| 문제 | 해결 |
|---|---|
| 실행이 안 됨 | .NET 8 Desktop Runtime 설치 확인 |
| "로그인 필요" | 위젯 클릭 → 다시 로그인 |
| "네트워크 오류" | 회사 프록시/방화벽에서 claude.ai 접속 확인 |
| 초기화하고 싶음 | `%APPDATA%\ClaudeUsageBar` 폴더 삭제 후 다시 실행 |

## 소스

| 폴더 | 내용 |
|---|---|
| [`v0.1/`](v0.1) | 작업표시줄 위젯 첫 버전 |
| [`v0.2/`](v0.2) | 모니터 간 이동, claude.ai 로그인(WebView2) |
| [`v0.3/`](v0.3) | 설정 창, 다중 모니터, 테마·그래프, 알림, 브리핑 |
| [`v0.4/`](v0.4) | 떠 있는 위젯, 트레이 아이콘, 단축키, Claude 바로 열기 |
| [`v0.5/`](v0.5) | 퇴근시간 계산기, 근무 타일, 화면 끄기·잠금, 주간 근무시간, 빠른 메모 |
| [`v0.6/`](v0.6) | 근무 타일 켜고 끄기·따로 띄우기·타일 설정, 요일별·휴게시간·공휴일·유연근무 |
| [`v0.7/`](v0.7) | 빠른 실행, 할 일, 타이머·스톱워치, 시간 표기·작업표시줄 표시 선택, 기능별 켜고 끄기 |
| [`v0.8/`](v0.8) | 글꼴, 시간 표기 방식, 근무 타일 위로, 화면 밖 문제 수정, 버튼 막대 |
| [`v0.9/`](v0.9) | 근무 타일·버튼 막대 결합/분해 |

각 폴더가 독립된 프로젝트입니다. 직접 빌드: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) 설치 → 버전 폴더의 `build.bat` 실행 → `publish\ClaudeUsageBar.exe`

## 데이터

- 사용량은 claude.ai 설정 > 사용량 화면(또는 Claude Code `/usage`)이 쓰는 **비공식** 엔드포인트에서 가져옵니다. 예고 없이 바뀔 수 있습니다.
- 기록·설정: `%APPDATA%\ClaudeUsageBar`

## 문서

- [개발 기록](docs/개발-기록.md) — 버전별 요청과 결정 사항
