# GS AI Caddie Bridge

GS(골프 시뮬레이터) 클라이언트의 client_log를 실시간으로 읽어서, AI 캐디 엔진에 필요한
라운드 정보(누가/어느 CC·홀/현재 위치/남은 거리/라이/샷 준비 상태)만 정확히 추출하고, 고정된
**AI Caddie Context Packet v1.0** 구조로 화면에서 바로 확인할 수 있게 해주는 Windows 데스크톱
PoC 프로그램이다.

실제 AI 엔진과 연결하지 않는다. GS 로그 → Event 감지 → Context 추출 → AI 전달용 JSON 생성
→ 화면 표시까지만 구현한다.

## 1. 실행 방법

1. .NET 8 이상의 Desktop Runtime이 설치되어 있어야 한다(개발 시 .NET 8/10 SDK로 빌드
   확인함).
2. 이 폴더(`GSAICaddieBridge`)에서 빌드한다.

   ```
   dotnet build
   ```

3. 빌드 결과 실행 파일을 실행한다.

   ```
   dotnet run
   ```

   또는 `bin\Debug\net8.0-windows\GSAICaddieBridge.exe`를 직접 더블클릭해도 된다.

## 2. GS 로그 파일 선택

**[선택]** 버튼으로 `client_log`(`U1Project-backup-*.log`) 파일을 고르면 된다 - AI 캐디
패킷(8개 주요 이벤트 + PLAYER_LOGIN)을 판단하는 유일한 로그다. **여러 개(하루치 로테이션
전체 등)를 한 번에 선택할 수 있다** - 각 파일은 독립된 세션(GameNo)으로 처리된다.

**Interface DLL Log / Sensor Log(둘 다 선택 사항, 여러 개 선택 가능)**: 각각 `[선택]`으로
고를 수 있다. 둘 다 `SENSOR_IMPACT`라는 내부 모니터링 전용 이벤트만 만들어낸다 - Real-time
Event Timeline에는 표시되지만 AI로 전달되는 JSON 패킷에는 전혀 나타나지 않는다
(`docs/EVENTS.md`, `docs/PROJECT_HANDOFF.md` 11절 참고). client_log만 골라도 앱은 정상
동작한다. **두 로그 모두 최대한 많이(로테이션 파일 전부) 선택할수록 SENSOR_IMPACT의 cross-log
상관관계 매칭률이 올라간다** - 크리스탈밸리 샘플(각 1개)에서는 2.1%였지만, 하루치 전체
(sensor_log 16개)를 다 쓰면 30.1%까지 올라감을 확인함(`docs/PROJECT_HANDOFF.md` 13절).

**[세션 폴더 선택]**: `<폴더>/client_log/*.log`, `<폴더>/interfacedll_log/*.log`,
`<폴더>/sensor_log/*.log` 컨벤션을 따르는 폴더를 고르면 세 경로를 한 번에 채워준다 - **각
하위 폴더에 있는 `*.log` 파일을 전부** 가져온다(1개만 고르지 않음). 세션 폴더가 아니라
`C:\Users\owner\Downloads\log\`처럼 하루치 원본 로그 덤프 폴더를 통째로 골라도 그대로
동작한다.

## 3. LIVE Monitoring 시작 방법

1. 상단에서 **LIVE**가 선택되어 있는지 확인한다(기본값).
2. **[모니터링 시작]**을 누르면 즉시 시작된다.
   - GS가 이미 한참 로그를 기록한 상태에서 프로그램을 나중에 켰더라도, 시작하는 순간
     기존에 쌓인 내용을 빠르게 한 번 훑어서 현재 상태(코스/홀/파/직전 샷 정보 등)를
     따라잡은 뒤, 이후로는 새로 추가되는 줄만 실시간으로 반영한다.
   - GS 로그 파일은 읽기 전용으로만 열기 때문에 GS가 계속 로그를 쓰는 데 지장을 주지
     않는다.
3. **[모니터링 중지]**로 언제든 멈출 수 있다.
4. **주의**: LIVE 모드는 "지금 실제로 쓰이고 있는" 로그를 위한 것이다. 이미 끝난(완결된)
   세션 로그를 검토하고 싶다면 아래 REPLAY를 쓴다 - LIVE로 완결된 파일을 붙이면 파일 전체를
   순식간에 다 읽어버려서 Timeline이 최근 300개 캡에 밀려 초반 이벤트가 안 보이게 된다.

## 4. REPLAY 방법

1. 상단에서 **REPLAY**를 선택한다(모니터링 중에는 모드를 바꿀 수 없다).
2. 속도 버튼(`1x` / `2x` / `5x` / `10x`)으로 재생 속도를 고를 수 있다. 로그에 기록된 실제
   타임스탬프 간격을 기준으로 재생하며(코스 로딩처럼 아주 긴 공백은 테스트가 늘어지지
   않도록 자동으로 짧게 줄여서 재생한다), **Pause/Resume** 버튼으로 일시정지·재개가
   가능하다.
3. **[모니터링 시작]**을 누르면 선택한 로그 파일을 처음부터 재생한다. 끝까지 재생되면
   자동으로 모니터링이 종료된다.
4. GS를 직접 플레이하지 않고도 Parser/Event 로직을 검증하거나, 완결된 과거 세션을 다시
   훑어보는 용도로 사용한다.

## 5. 화면 구성

| 영역 | 내용 |
|---|---|
| 상단 상태 바 | 모니터링 상태(● Monitoring/Idle), 로그 파일 경로, 모드/속도 선택, 시작·중지 버튼, 마지막 로그 수신 시각 |
| Current Round Context (좌측) | **Core**: User, CC ID, CC Name, Hole, Par, Shot No, Shot Ready, Remaining Distance, Lie, Ball Position, Pin Position(항상 `-` - GS 로그에 소스 없음). **Optional**: Previous Shot Distance/Carry/Ball Flight/Result. **Future**: Hazard/OB/Elevation/Heading/Club Distance/Miss Pattern(항상 `-` - 확장 예정 자리). 값이 바뀌면 잠깐 노란색으로 강조된다. 아직 확인되지 않은 값은 `-`로 표시된다. 스윙 시작 후 결과가 나오기 전까지는 "⏳ 결과 계산 중..." 배너가 뜬다(볼 비행 시뮬레이션으로 6~10초 정도 걸리는 게 정상) |
| Real-time Event Timeline (우측 상단) | ROUND_START/CC_START/HOLE_START/SHOT_READY/SHOT_IN_PROGRESS(=계산 시작)/SHOT_RESULT(=계산 종료)/HOLE_END/ROUND_END/PLAYER_LOGIN을 시간순으로 표시한다(원시 로그 한 줄 한 줄을 전부 띄우면 정보가 너무 많아지므로, 상태에 영향을 주는 이벤트만 골라 보여준다). Interface DLL/Sensor Log를 선택했다면 SENSOR_IMPACT도 함께 표시된다(내부 모니터링 전용 - AI 패킷 없음, 2절 참고). 카테고리 색상: 회색=일반 안내, 파랑=Context 관련, 초록=SHOT_READY/AI 데이터, 빨강=오류 |
| Source Log / Packet JSON (우측 중간~하단) | Timeline에서 이벤트를 하나 선택하면, 그 이벤트를 만들어낸 원본 GS 로그 줄들과 실제로 생성된 패킷(JSON)을 함께 보여준다 — 이벤트를 순서대로 클릭하면서 전체 메시지 흐름을 검증할 수 있다. SHOT_IN_PROGRESS는 패킷이 없어 아래 패널이 비어 있다 |
| AI 전달 예정 데이터 (중앙) | 가장 최근 SHOT_READY 패킷 시점에 AI 엔진으로 전달될 정보. 사람이 보기 쉬운 요약(EVENT/USER/CC/HOLE/PAR/SHOT/READY/DISTANCE/LIE + BALL X/Y/Z) + 그대로 복사 가능한 Raw JSON(복사 버튼 제공) |
| 전체 패킷 로그 (하단, 접기/펼치기) | 세션 동안 생성된 모든 패킷을 순서대로(최대 5,000개) - Timeline의 300개 캡과 별개로 전부 확인 가능 |
| Raw GS Log (하단, 접기/펼치기) | 최근 원본 로그 줄을 그대로 보여주는 디버깅용 패널 |

## 6. AI 전달 JSON 확인 방법

1. LIVE 또는 REPLAY로 모니터링을 진행하면, GS 로그에서 `ShotReady`에 해당하는 상태 전이가
   감지될 때마다 중앙의 **AI 전달 예정 데이터** 패널이 갱신된다.
2. 하단의 **Raw JSON** 박스에 실제로 AI 엔진에 전달될 JSON 전체가 그대로 표시된다.
3. **[복사]** 버튼을 누르면 클립보드로 복사되어 다른 도구에 붙여넣어 확인할 수 있다.
4. JSON 구조에 대한 자세한 필드 설명은 `docs/CADDIE_CONTEXT.md`를 참고한다(AI Caddie
   Context Packet v1.0 - 고정 구조).

## 7. 프로젝트 구조

```
GSAICaddieBridge/
├─ LogWatcher/            GS client_log 실시간 감시 (Live tail / Replay)
├─ LogParser/              로그 한 줄 → 구조화된 GS 이벤트로 Parsing
├─ EventDetector/          Parsing 결과 → 캐디 관련 Event 판단, 중복 방지
├─ RoundStateManager/      현재 라운드 상태(RoundContext) 유지
├─ JsonExporter/           RoundContext → AI Caddie Context Packet v1.0 (camelCase)
├─ Models/                 RoundContext, GsPacket 등 데이터 모델
├─ UI/                     WPF 화면 (MVVM ViewModel, Converter)
├─ Logging/                Bridge 자체 실행 로그 (Logs/bridge_yyyyMMdd.log)
├─ BridgePipeline.cs       위 모듈들을 하나로 엮는 조립 지점
├─ docs/                   Parsing Rule / Event 정의 / Caddie Context 문서
└─ Logs/                   실행 시 자동 생성되는 Bridge 자체 로그 폴더
```

## 8. 문서

- `docs/PARSING_RULES.md` — 실제 GS 로그에서 확인한 패턴과 정규식 근거
- `docs/EVENTS.md` — 7가지 Caddie Event 정의, 발생 조건, 중복 방지 방식
- `docs/CADDIE_CONTEXT.md` — AI Caddie Context Packet v1.0 구조 필드 설명
- `docs/PROJECT_HANDOFF.md` — 다음 개발자를 위한 인수인계 요약(v1.0 재설계 기록 포함)

## 9. 범위 밖

실제 AI 엔진 호출, STT/TTS/LLM, 클럽/에이밍 추천, Course/Player DB 연동, 날씨 API, 클라우드/DB
서버, 사용자 인증, raw-vs-아이템 보정값 비교, 클럽 카테고리 추적은 이 버전에 포함하지 않는다
(뒤 두 가지는 v1.0 패킷 재설계에서 의도적으로 제거된 채 남아있음 - `docs/PROJECT_HANDOFF.md`
8절 참고). interfacedll_log/sensor_log 연동은 8절에서 한 번 제거됐다가 `SENSOR_IMPACT`
하나만 11절에서 다시 추가됐다 - 2절 참고.
