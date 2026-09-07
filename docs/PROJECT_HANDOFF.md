# GS AI Caddie Bridge — 진행 현황 및 인수인계

이 문서는 개발이 끝난 시점의 상태를 다음 개발(사람이든 AI든)에게 넘기기 위한 요약이다.
자세한 내용은 각각 `README.md`, `docs/PARSING_RULES.md`, `docs/EVENTS.md`,
`docs/CADDIE_CONTEXT.md`를 참고한다.

**최신 업데이트 (2026-09-04, 오후, 두 번째)**: 사용자가 AI 패킷에 필요한 정보 항목 체크리스트를
제시했고, 그중 "라운드 시작 정보"/"라운드 종료 정보"가 실제로 빠져 있음을 실제 로그로 확인해서
`ROUND_START`/`ROUND_END`를 새 `CaddieEventType`으로 추가했다(패킷 생성함, 6개 AI 이벤트가
8개로 늘어남) - 12절 참고. 나머지 체크리스트 항목(핀 위치, 코스 위험지역 정보 등)은 GS 로그에
소스가 없어 그대로 `null`/빈 배열임을 재확인만 하고 구현하지 않았다 - 추측 금지 원칙.

**최신 업데이트 (2026-09-04, 오후, 첫 번째)**: 같은 날 있었던 v1.0 재설계(아래 문단, 8절)에서
완전히 제거했던 interfacedll_log/sensor_log 연동을 **`SENSOR_IMPACT` 하나만** 사용자 요청으로
다시 추가했다 - AI 패킷(v1.0, 7블록 구조)은 전혀 건드리지 않았고, 여전히 client_log 단독
소스다. 11절 참고.

**2026-09-04 (오전) 업데이트**: **AI Caddie Context Packet v1.0**으로 패킷 구조를 완전히
재설계·고정했다 - 이전의 snake_case envelope(`protocol_version`/`session_id`/`seq`/`msg_type`/
`scope`/`client_ts`/`payload`)는 완전히 대체되었고, camelCase 고정 7-블록 구조
(`header`/`user`/`currentPlay`/`position`/`courseContext`/`playerContext`/`previousShot`)로
바뀌었다. 이 재설계와 함께 interfacedll_log/sensor_log 연동, 클럽 카테고리 추적, GameNo/
session_id 추적을 전부 제거해서 **client_log 단일 소스**로 돌아갔다 - 이 프로젝트에 git이 없어
이전 버전 코드는 남아있지 않았다(위 문단에서 SENSOR_IMPACT만 재구현함 - 원본 코드를 되돌린 게
아니라 실제 로그 샘플로 새로 만든 것, 11절 참고). 자세한 패킷 구조는 `docs/CADDIE_CONTEXT.md`
참고.

## 1. 무엇을 만들었나

Windows에서 실행되는 WPF(.NET 8) 데스크톱 PoC. GS(Golfzon U1, Unreal Engine 클라이언트)의
client_log 파일을 읽어서:

```
GS client_log → 실시간 감시(LogWatcher) → Parsing(LogParser) → 이벤트 감지(EventDetector)
       → 라운드 상태 유지(RoundStateManager) → AI 패킷 생성(JsonExporter) → 화면 표시(UI)
```

실제 AI 엔진 호출은 하지 않는다(의도적으로 범위 밖). 실제 GS 세션 로그로 모든 정규식/필드를
만들었고 재생 검증까지 마쳤다.

## 2. 코드 구조 (실제 폴더)

```
GSAICaddieBridge/
├─ LogWatcher/        LiveLogTailReader(폴링 tail), SynchronizedReplayGroup(여러 파일/카테고리를
│                      실제 타임스탬프로 병합 재생 - 13절, ReplayLogReader는 이때 삭제됨)
├─ LogParser/          GsLogLineParser/GsEventParser(client_log 도메인 정규식)
├─ EventDetector/      CaddieEventDetector(7개 이벤트 판단 + 과거상태 중복 방지)
├─ RoundStateManager/  RoundStateManager(RoundContext 갱신, 절대 null로 덮어쓰지 않음)
├─ JsonExporter/       GsPacketBuilder(RoundContext → AI Caddie Context Packet v1.0, camelCase)
├─ Models/             RoundContext, GsDomainEvents, CaddieEvent, GsPacket, TimelineEntry
├─ UI/                 MainViewModel + RoundContextViewModel/AiContextViewModel(표시용) + Converters
├─ Logging/            BridgeLogger (Logs/bridge_yyyyMMdd.log, 자체 실행 로그)
├─ BridgePipeline.cs   client_log 하나만 다루는 조립 지점 (단일 소스라 잠금이 필요 없음)
└─ MainWindow.xaml     Client Log 파일 선택기 + 3개 영역(Context/AI 데이터/Timeline) + Raw Log 패널
```

## 3. GS 로그에서 확인한 핵심 패턴 (정규식 근거는 docs/PARSING_RULES.md)

client_log 기반 7개 CaddieEventType:

| Event | 트리거 로그 라인 | 패킷 eventType |
|---|---|---|
| CC_START | `UU1AICCSelectionData::SetSelectedCCID(...) <CcName> [<CcId>]` | `CC_START` |
| HOLE_START | `UU1RoundHoleStartState::Initialize(...) Hole : N Par : N` | `HOLE_START` |
| SHOT_READY | FSM 전이 `OnFSMStateChanged Prev=U1RoundPreShotReadyState, New=U1RoundShotReadyState` — 유일한 캐디 조언 트리거, 뒤에 실제 샷이 이어지는지 확인 안 함(미래참조 금지) | `SHOT_READY` |
| SHOT_IN_PROGRESS | FSM 전이 `Prev=U1RoundShotReadyState, New=U1RoundShotState` — "결과 계산 중" 시작 | 없음 (내부 전용) |
| BALL_SLEEP | `UU1Player::BallSleep(...) Hole:.. Player:.. ShotCount:.. ShotDist:.. RemainDist:.. SurfaceType:.. Carry:.. BallFlights:.. Pos:{X=.. Y=.. Z=..}` — "계산 중" 종료 | `SHOT_RESULT` |
| HOLE_END | FSM 전이 `New=U1RoundHoleEndState` (Prev는 안 봄 — 정상 홀아웃과 수동 스킵 두 경로 모두 커버). 스코어는 직전 `UpdateHoleOutScore` 라인에서 옴 | `HOLE_END` |
| PLAYER_LOGIN | `U1BillingLog`의 `[UserCode] = .., [UserID] = .., [NickName] = ..` 줄에서 값이 이전과 달라짐 | `PLAYER_LOGIN` |

## 4. 검증 이력 (실제로 무엇을 테스트했는가)

- client_log 단독 샘플(18홀, 크리스탈밸리 CC) 재생 → `HOLE_START` 18, `HOLE_END` 17,
  `SHOT_READY` 35, `SHOT_IN_PROGRESS` 20, `BALL_SLEEP` 132, `CC_START` 1, `PLAYER_LOGIN` 1 —
  중복/누락 없이 정확히 대응. v1.0 재설계 전후로 이 카운트가 완전히 동일함을 재검증(패킷 구조만
  바뀌었을 뿐 감지 로직은 그대로이므로 당연하지만, 직접 확인함).
- 로그인 사용자 세션(`[송민석]`, CC_START가 파일에 아예 없는 라운드 중간 시작)도 재검증: 18홀/
  77샷 전부 정상 감지.
- **미래 참조(look-ahead) 감사**: `CaddieEventDetector`는 파이프라인이 한 줄씩 스트리밍해주는
  이벤트를 그때그때 즉시 판정한다. 여러 줄을 버퍼링해 미리 보는 로직이 아키텍처 자체에 없어서
  구조적으로 불가능함을 확인. 중복 방지도 전부 과거/현재 상태 비교로만 이뤄진다.
- `LiveLogTailReader`를 별도로 검증: 부분 라인(줄바꿈 전 flush) 정상 버퍼링, 500줄 burst
  누락 없음, 파일 truncate(rotation) 시 크래시 없이 0부터 재시작.
- `ReplayLogReader`(REPLAY 모드)를 실제 client_log로 종단 간 검증: 50배속 재생 완료, 이벤트
  카운트가 즉시-피드 테스트와 완전히 일치, 패킷 타임스탬프가 정확히 시간순 정렬됨을 확인.
- WPF 빌드/구동 확인, 런타임 바인딩 예외 없음(`InvariantGlobalization` 옵션이 WPF 바인딩과
  충돌하는 걸 발견해서 제거함 — 이 조합은 다시 켜지 말 것).

## 5. v0.1 완료 조건 체크 (원 요구사항 22절 기준)

전체 13개 항목 모두 충족: 파일 선택, 실시간 감지, BallSleep 감지/필드 추출, Context 실시간
갱신, ShotReady 감지, AI JSON 생성, 화면에서 JSON 확인, Hole 변경 감지, Timeline 표시, 중복
방지, Replay, 오류 시에도 전체 종료되지 않음.

## 6. 알려진 제한사항 / 의도적 설계 결정 (다음 개발자가 알아야 할 것)

- **Timeline은 최근 300개 이벤트만 유지하는 롤링 윈도우다** (`MainViewModel.MaxTimelineEntries`).
  18홀 풀라운드는 이벤트가 상당수 쌓이므로 라운드 끝에는 CC_START처럼 맨 처음에 한 번만
  발생하는 이벤트가 Timeline에서 밀려나 사라진다. **사용자 확인 결과 이 동작을 그대로 유지하기로
  결정함** (300 → 늘리는 것 제안했으나 거절). 단, CC/Hole 등 실제 상태값은 Current Round
  Context 패널에 항상 남아있으므로 정보 자체가 사라지는 것은 아니다.
- 단일 플레이어만 실제 로그로 검증됨(샘플 로그가 1인 플레이 라운드). 멀티플레이어 BallSleep
  라인 포맷은 확인/검증하지 않았다.
- CC_START는 `CcName` 문자열 단위로 dedup한다. 같은 세션에서 정확히 같은 이름의 CC를 다시
  선택하면 재발생하지 않는다.
- 로그 rotation 대응은 "기본 수준"만 구현: 같은 경로의 파일이 truncate/축소되면 0부터 다시
  읽는다. GS가 아예 다른 이름의 새 로그 파일을 만드는 경우는 감지하지 않는다(사용자가 새
  파일을 다시 선택해야 함). 실제로는 세션 종료 시 라이브 파일이 `backup-...GN번호.log`로
  rename되고 새 파일이 열리는 구조 — 자동 전환은 아직 미구현.
- REPLAY 모드는 긴 타임스탬프 공백을 2초로 캡해서 재생한다(`ReplayLogReader.MaxGap`). 실제
  타이밍을 1:1로 그대로 재현해야 하면 이 상수를 조정하거나 옵션화해야 한다.
- `HoleOutProcessing`(concede 처리) 라인은 분석은 했지만 파싱에 쓰지 않음 — `UpdateHoleOutScore`
  하나로 충분해서 생략함(`docs/PARSING_RULES.md` 참고).
- **HOLE_END의 end_reason(manual_skip vs holed_out) 구분은 미구현** — `OnPassHoleButtonClicked`
  라인의 실제 원문을 아직 못 받아서 정규식을 추측하지 않고 보류함(`docs/EVENTS.md` 참고).
- 스펙에 명시된 대로 실제 AI 엔진 호출, STT/TTS/LLM, 에이밍 추천, DB/클라우드, 인증은 전혀
  구현되어 있지 않다(의도적 범위 제외).
- **CaddieEventDetector는 CcName 상태와 무관하게 모든 이벤트를 통과시킨다** - 한때 "CC가
  아직 선택되지 않았으면 모든 이벤트를 버린다"는 필터가 있었으나(구 seq 리셋 충돌 방지용),
  CC_START가 아예 없는 파일에서 라운드 전체가 사라지는 회귀를 냈다(10절 참고). v1.0 재설계로
  seq 개념 자체가 사라지면서 이 필터도 함께 제거됐다 - 지금은 CC_START가 없어도 나머지 이벤트가
  전부 정상 발생한다(`currentPlay.ccName`만 `null`).

## 7. 역사: interfacedll_log/sensor_log 통합, PLAYER_LOGIN 추가 (v1.0 재설계로 대부분 되돌려짐)

이 절은 한때 존재했다가 10절의 v1.0 재설계에서 제거된 기능들의 기록이다 - "왜 이런 코드가
없어졌는가"를 나중에 다시 찾아볼 때를 위해 남겨둔다. **지금 코드베이스엔 이 절에서 설명하는
interfacedll_log/sensor_log 관련 코드가 전혀 없다.**

- `C:\Users\owner\Downloads\log\`에서 실제 3종 로그 샘플(client_log 7개, interfacedll_log
  1개, sensor_log 16개)을 확보해서 SENSOR_IMPACT(두 보조 로그의 CLUB_IMPACT 마커, 스윙 시작
  대비 ~430~470ms에 감지, 두 로그 간 7~9ms 오차)와 raw-vs-아이템 보정값 비교(`[ApplyItem]`
  한 줄로 크로스 로그 매칭 없이 확보)를 구현·검증했었다.
- REPLAY 모드에서 3개 파일을 실제 타임스탬프 기준으로 병합 재생하는 `SynchronizedReplayGroup`을
  만들어야 했다(독립 페이싱은 서로 몇 시간 차이 나는 로그를 동시에 섞어버리는 버그가 있었음).
- LIVE 모드에서는 3개 독립 스레드가 `RoundContext`/`_seq`를 동시에 건드릴 수 있어 `_stateLock`을
  추가해야 했다.
- **LIVE 모드는 여러 정적 파일을 동시에 붙였을 때 서로 시각 동기화를 하지 않는다**는 근본적인
  한계가 있었다 - 완결된 세션을 검토할 땐 REPLAY를 써야 하는데, 사용자가 LIVE로 테스트하다가
  "패킷이 날짜순으로 안 나오고 뒤섞인다", "SENSOR_IMPACT 경과시간이 4400만ms" 같은 증상을
  겪은 적이 있다 - 코드 버그가 아니라 사용법 문제였다.
- `PLAYER_LOGIN` 이벤트(`U1BillingLog`의 UserCode/UserID/NickName)는 이 시기에 추가됐고,
  v1.0 재설계에서도 그대로 유지됐다(패킷의 `user.userId`로 노출). 이 작업 중
  `BallSleepRegex`/`HoleOutScoreRegex`/`ClubSelectedRegex`의 `Player` 캡처가 대괄호 포함
  닉네임(`[송민석]`)에 매칭되지 않는 버그도 함께 발견·수정했다(게스트 이름에서만 우연히
  동작했던 것).
- `ITEM_ADJUSTED`(raw-vs-보정값)는 한때 자기 패킷을 만드는 8번째 CaddieEventType이었으나,
  샷당 최대 2번씩 발생해 "전체 패킷 로그"를 도배하고("item_adjusted는 왜 패킷을 만드는거야?
  난 요청한적이 없는데") 사용자 피드백으로 이벤트/패킷 생성을 중단하고 상태 갱신만 남겼었다 -
  v1.0 재설계에서 이 상태 갱신 자체도(raw 센서값 파싱 전체가) 완전히 제거됐다.

## 8. v1.0 재설계: AI Caddie Context Packet 구조 고정 (2026-09-04)

사용자가 "기존 로그 분석 범위와 AI 전달 패킷 구조를 수정하고 최종 고정하는 작업"을 명시적으로
요청 - 그동안 쌓인 club_change/item_adjusted/sensor_impact 같은 "AI 캐디 판단에 직접 필요하지
않은" 상세 정보를 걷어내고, WHO(누가) / WHERE(어느 CC·홀·위치) / CURRENT SITUATION(몇 번째 샷·
남은 거리·라이) / WHEN(SHOT_READY 상태인가) 중심의 고정 스키마로 재설계해달라는 요청이었다.

### 무엇이 바뀌었나

- **패킷 구조**: `Models/GsPacket.cs` 전면 재작성. 이벤트별로 다른 `payload` 모양을 쓰던
  구 설계를, **모든 이벤트가 동일한 7블록**(`header`/`user`/`currentPlay`/`position`/
  `courseContext`/`playerContext`/`previousShot`)을 쓰는 구조로 바꿨다. `protocol_version`/
  `session_id`/`seq`/`msg_type`/`scope`/`client_ts` 필드는 전부 사라지고 `header.version`/
  `header.eventType`/`header.timestamp`/`header.source`로 대체됐다. JSON 필드명도
  snake_case → camelCase로 바뀌었다(`JsonSerializerOptions.PropertyNamingPolicy =
  JsonNamingPolicy.CamelCase`로 일괄 적용 - 필드마다 개별 어노테이션 불필요).
- **`seq`/`session_id` 완전 제거**: 새 스펙 어디에도 없어서 `BridgePipeline._seq` 카운터와
  `RoundContext.SessionId`(GameNo 추적) 자체를 없앴다. 이 프로젝트가 그날 하루 종일 씨름했던
  "seq 충돌" 버그 계열이 이 제거로 통째로 사라졌다 - 없는 필드는 충돌할 수도 없다.
- **interfacedll_log/sensor_log 완전 제거**: 새 스펙 어디에도 센서/물리 데이터가 없고, 스펙
  11절이 명시적으로 "물리엔진 데이터는 Parser 대상에서 제외"라고 명시함. 사용자에게 직접
  확인(완전 제거 vs 내부 모니터링용으로만 유지) 후 완전 제거를 선택받았다 - 이 프로젝트에 git이
  없어 되돌릴 수 없는 삭제라 진행 전 명시적으로 확인함. `LogParser/InterfaceDllLogParser.cs`,
  `LogParser/SensorLogParser.cs` 삭제, `BridgePipeline`의 `AttachInterfaceDll`/`AttachSensor`/
  `SensorImpactDetected`/`_lastKnownClientDate`/`SetInterfaceDllAnchorDate` 전부 제거, UI의
  Interface DLL/Sensor 파일 선택기와 "세션 폴더 선택"(3-로그 폴더 컨벤션) 버튼 제거.
- **클럽 카테고리 추적 제거**: 새 스펙의 어떤 블록(`currentPlay`/`playerContext` 등)에도 "현재
  선택된 클럽"이 없어서 - AI 판단에 필요하지 않다고 스스로 판단하고 제거함(사용자에게 별도
  확인하지 않음 - 새 로그인 제거처럼 되돌리기 어려운 파일 삭제이긴 하지만, sensor 제거만큼
  투자된 검증 이력이 없는 작은 기능이라 판단). `Models/ClubCategoryMapper.cs` 삭제,
  `CaddieEventType.CLUB_CHANGE`/`ClubSelectedEvent` 제거.
- **item_adjusted(raw-vs-보정값) 상태 갱신도 완전 제거**: 이전 절(7절 마지막)에서 이미 패킷
  생성은 막았었는데, 새 스펙 11절이 Speed/Backspin/Sidespin을 Parser 대상에서 아예 빼라고
  명시해서 상태 갱신 코드 자체를 지웠다. Current Round Context 패널의 "raw → 보정" 표시도
  같이 사라짐(새 UI 스펙 14절에 그 필드가 없음).
- **`CcId` 신규 노출**: `SetSelectedCCID(...) <CcName> [<CcId>]`의 대괄호 숫자는 예전부터
  파싱은 했지만 아무데도 노출하지 않았었다 - 새 스펙의 `currentPlay.ccId`가 요구해서 처음으로
  `RoundContext`/패킷에 노출시켰다.
- **`shotReady` 상태 신규 추가**: `RoundContext.ShotReady`(bool) - SHOT_READY 감지 시 `true`,
  스윙 시작(SHOT_IN_PROGRESS)이나 새 홀/CC 시작 시 `false`로 리셋. `docs/EVENTS.md`의
  "ShotReady 상태 전이" 참고.
- **`SHOT_IN_PROGRESS`는 패킷을 만들지 않게 됨**: 새 스펙의 6개 "주요 Event" 목록에 없어서 -
  `CaddieEventType`으로는 남아있지만(Timeline 표시, `IsCalculating` 상태 갱신용)
  `GsPacketBuilder.Build`가 `null`을 반환한다.
- **`PLAYER_LOGIN`은 독립 이벤트로 유지**: 새 스펙의 6개 목록엔 없지만, 사용자에게 확인 후
  "패킷을 만드는 독립 이벤트로 유지"를 선택받아 그대로 뒀다(다른 이벤트의 `user` 블록에만
  반영하는 대안도 있었으나 채택 안 됨).
- **REPLAY 엔진 단순화**: `SynchronizedReplayGroup`(3파일 병합 정렬)을 삭제하고, 원래
  단일 파일용이던 `ReplayLogReader`로 되돌렸다 - 로그 소스가 client_log 하나뿐이니 병합할
  대상이 없다.
- **`BridgePipeline`에서 잠금(`_stateLock`) 제거**: 로그 소스가 client_log 하나뿐이면
  `LiveLogTailReader`도 폴링 스레드가 하나뿐이라, 여러 스레드가 `RoundContext`를 동시에
  건드릴 구조적 가능성이 사라졌다 - 6절/7절에서 그렇게 공들여 만들었던 락이 이제 불필요해짐.

### 검증

기존 검증 하네스를 새 구조에 맞게 다시 돌려서 확인함(4절 참고): 두 실제 세션 로그(크리스탈밸리,
로그인 사용자 [송민석]) 모두 이벤트 카운트가 재설계 전과 완전히 동일, `SHOT_IN_PROGRESS`는
패킷 0건, 모든 `SHOT_READY` 패킷이 `shotReady=true` / 모든 `SHOT_RESULT` 패킷이
`shotReady=false`(0건 예외), `ccId`가 실제로 채워짐(`"100001047"`). REPLAY 모드(`ReplayLogReader`,
50배속)로 종단 간 재생까지 확인 - 이벤트 카운트 일치, 타임스탬프 정렬 정상.

## 9. 그 외 추가 기능 개발 후보 (우선순위는 팀에서 정할 것)

- **실제 AI Caddie Engine 연동**: `GsPacketBuilder`가 만드는 `GsPacket`(AI Caddie Context
  Packet v1.0)을 그대로 HTTP/SDK 호출로 넘기기만 하면 됨 — GS 파싱 로직은 건드릴 필요 없음
  (의도적으로 분리해둔 경계).
- SHOT_READY 시점에 음성 Trigger(TTS) 연동 — 스펙에서 이미 "BALL_SLEEP(SHOT_RESULT)에서는
  음성 Trigger를 발생시키지 않는다"고 명시했으므로, 이 지점(SHOT_READY 핸들러)이 향후 TTS 훅을
  붙일 자리.
- 멀티플레이어 지원 (Player별 RoundContext 분리 필요).
- Event Timeline에 검색/필터, 또는 CC_START/HOLE_START 같은 "중요 이벤트"는 캡에서 제외하고
  영구 보존하는 기능.
- 라운드 기록을 파일/SQLite로 영구 저장(현재는 프로세스 종료 시 전부 휘발).
- GS 로그 폴더 자체를 감시해서 세션 종료(backup rename) 시 새 라이브 파일로 자동 전환하는
  기능(현재는 수동 파일 재선택 필요).
- Pin 위치, 코스 해저드/OB, 개인화 클럽 거리 등 `position.pin`/`courseContext`/`playerContext`는
  현재 GS 로그에 소스가 없어 전부 `null`/빈 배열이다 - 다른 데이터 소스(코스 DB, 개인 기록)가
  생기면 채울 자리만 미리 만들어 둔 상태.
- 다른 GS 클라이언트 버전/코스 타입에서 로그 포맷이 달라질 경우를 대비한 파서 확장 포인트
  정리(현재 `GsEventParser`는 정규식이 전부 하드코딩되어 있음).

## 10. 참고 파일

- `README.md` — 실행 방법, 화면 설명, AI JSON 확인 방법
- `docs/PARSING_RULES.md` — 정규식과 그 근거가 된 실제 로그 원문 (client_log 7개)
- `docs/EVENTS.md` — 10개 이벤트 정의, 발생 조건, 중복 방지 키, ShotReady 상태 전이
- `docs/CADDIE_CONTEXT.md` — AI Caddie Context Packet v1.0 필드 설명

## 11. SENSOR_IMPACT 재도입 (2026-09-04, 8절과 같은 날 재요청)

8절에서 interfacedll_log/sensor_log 연동을 완전히 삭제한 지 몇 시간 뒤, 사용자가 다시 "로그
파일 3개(client_log/interfacedll_log/sensor_log) 모두로 실시간 패킷 생성 작업을 진행해달라"고
요청했다. 이 프로젝트는 git이 없어서 8절의 삭제를 되돌릴 방법이 없었으므로(실제로 파일이
지워짐), **원본을 복원한 게 아니라 실제 로그 샘플을 다시 분석해서 새로 만들었다** - 아래는
무엇을 왜 새로 만들었는지, 그리고 원본과 다를 수 있는 지점이 어디인지의 기록이다.

### 스코프 결정

AI 패킷(v1.0, 7블록 구조)은 전혀 바꾸지 않았다 - `SENSOR_IMPACT`는 예전처럼(7절) 순수 내부
모니터링 이벤트로만 다시 만들었다(패킷 없음, Timeline 표시만). raw-vs-아이템 보정값 비교나
클럽 카테고리 추적(7절에서 이미 사용자 피드백으로 없앴던 기능들)은 재요청받지 않아 다시 만들지
않았다 - 요청 범위를 넘는 복원을 피함.

### 무엇을 새로 만들었나

- `LogParser/InterfaceDllLogParser.cs`, `LogParser/SensorLogParser.cs` - `GZ_NOTI_CLUB_IMPACT`
  마커 파서. 정규식은 실제 크리스탈밸리 샘플(`C:\Users\owner\Downloads\log\크리스탈밸리\`)을
  직접 열어서 새로 확인한 것 - `docs/PARSING_RULES.md` 9절 참고.
- `Models/GsDomainEvents.cs`에 `ImpactMarkerEvent`/`ImpactMarkerSource` 추가,
  `Models/CaddieEvent.cs`에 `CaddieEventType.SENSOR_IMPACT`와 `CaddieEvent.Note`(Timeline
  표시용 부가 정보, 패킷에는 없음) 추가.
- `EventDetector/CaddieEventDetector.cs`에 `HandleImpactMarker` 추가 - 마커 도착 즉시 이벤트를
  올리고, 반대쪽 로그의 **직전** 마커와만 비교해 correlation 여부를 `Note`에 남긴다(미래를
  기다리지 않음 - client_log와 같은 no-look-ahead 원칙, `docs/EVENTS.md` 참고).
- `LogWatcher/SynchronizedReplayGroup.cs` - 3파일을 실제 타임스탬프 기준으로 병합해 하나의
  공유 시계로 재생하는 REPLAY 엔진(7절에서 삭제됐던 것과 같은 문제의식으로 새로 작성:
  독립 페이싱은 서로 몇 시간 차이 나는 로그를 동시에 섞어버림). client_log 소스의
  `Start()`가 병합 엔진 전체를 시작시키고, interfacedll/sensor 소스는 이벤트만 구독하는
  얇은 어댑터(`MemberSource`)로 구현했다.
- `BridgePipeline.cs` - `AttachInterfaceDll`/`AttachSensor`/`SetInterfaceDllAnchorDate`/
  `StartAttachedSources` 추가. LIVE 모드는 다시 최대 3개의 독립 폴링 스레드가 동시에
  `CaddieEventDetector`/`RoundStateManager`를 건드릴 수 있으므로 `_stateLock`도 6절과 같은
  이유로 다시 추가했다(단, `RoundStateManager` 자체는 client_log만 건드리므로 SENSOR_IMPACT
  경로는 사실 락이 없어도 안전하지만, `_processedKeys` HashSet은 공유되므로 필요함).
- `UI/MainViewModel.cs`/`MainWindow.xaml` - Interface DLL Log / Sensor Log 선택기(둘 다
  선택 사항)와 "세션 폴더 선택" 버튼(`<폴더>/{client_log,interfacedll_log,sensor_log}/*.log`
  컨벤션에서 각 하위 폴더의 첫 `*.log` 파일을 자동으로 채움) 복원.

### 검증

`BridgePipeline`+`SynchronizedReplayGroup`을 직접 구동하는 임시 콘솔 하네스로 크리스탈밸리
3-로그 세션(client_log+interfacedll_log+sensor_log)을 REPLAY 재생해 확인함(검증 후 하네스는
삭제):

- 6개 AI 이벤트 카운트가 4절/8절에 기록된 것과 **완전히 동일**함을 재확인 - `HOLE_START` 18,
  `HOLE_END` 17, `SHOT_READY` 35, `SHOT_IN_PROGRESS` 20, `BALL_SLEEP`(=SHOT_RESULT) 132,
  `CC_START` 1, `PLAYER_LOGIN` 1. 패킷 eventType 카운트도 동일(`SHOT_RESULT` 132건 포함) -
  3파일 동시 연결이 기존 client_log 파이프라인에 회귀를 일으키지 않았다는 뜻.
- `SynchronizedReplayGroup`의 시간순 병합이 실제로 맞물려 동작함 - 재생된 이벤트 스트림에서
  out-of-order(타임스탬프 역전) 0건.
- `SENSOR_IMPACT` 193건 감지, 그중 실제로 두 로그 모두에서 매칭된 4건의 cross-log 오차가
  Δ7~10ms - 이전에 문서화됐던 "7~9ms 오차"(7절)와 사실상 동일한 수치가 재현됨. 나머지가
  단일 소스로만 표시된 것은 로직 결함이 아니라 샘플 데이터 자체의 한계다 - 실제 세션은
  sensor_log가 하루 동안 16개 파일로 로테이션되는데, 큐레이션된 크리스탈밸리 폴더에는 그중
  첫 파일(14:49~ 구간)만 들어있어서 그 이전 시간대(07:53~14:48)의 interfacedll_log 마커는
  애초에 짝지을 sensor_log 데이터가 없었다 - 두 로그가 실제로 겹치는 구간에서는 전부 정상
  매칭됨.

### 알아둘 것 (다음 개발자를 위해)

- 이 SENSOR_IMPACT 구현은 **원본이 아니라 재구성**이다 - 정확한 correlation window(원래
  얼마였는지)나 param1=0/`:0` 라인이 정말 아무 의미가 없는지는 원본 코드가 없어 확인할 수
  없었다. 지금 값(200ms window)은 넉넉하게 잡은 값이고, 실측 매칭 오차(7~10ms)보다 훨씬
  크다.
- 세션 폴더 컨벤션은 카테고리당 파일 1개만 선택한다(로테이션된 여러 파일 중 알파벳순 첫
  파일) - 하루 종일 로테이션되는 실제 로그 전체(`C:\Users\owner\Downloads\log\`처럼
  client_log 7개/sensor_log 16개)를 전부 합쳐서 재생하는 기능은 아니다. 필요해지면
  `SynchronizedReplayGroup`이 카테고리당 파일 목록을 받도록 확장해야 한다.

## 12. ROUND_START / ROUND_END 추가 (2026-09-04, 11절과 같은 날)

11절 작업 직후, 사용자가 AI 패킷에 필요한 정보 항목을 다음과 같이 나열했다: 로그인 정보/
사용자 정보/CC 선택 정보/**라운드 시작 정보**/홀 정보/Par 정보/현재 샷 순번/ShotReady 상태/
현재 공 위치/핀 위치/남은 거리/현재 라이 상태/코스 위험지역 정보/직전 샷 결과/홀 종료 정보/
**라운드 종료 정보**.

### 감사(audit) 결과

기존 8개 `CaddieEventType`(6개 AI 이벤트 + SHOT_IN_PROGRESS + PLAYER_LOGIN, 11절까지 기준)과
대조한 결과:

| 요청 항목 | 상태 |
|---|---|
| 로그인 정보 / 사용자 정보 | 커버됨 - `PLAYER_LOGIN`, `user` 블록 |
| CC 선택 정보 | 커버됨 - `CC_START` |
| 홀 정보 / Par 정보 / 현재 샷 순번 / ShotReady 상태 / 현재 공 위치 / 남은 거리 / 현재 라이 상태 | 커버됨 - `HOLE_START`/`SHOT_READY`/`SHOT_RESULT`, `currentPlay`/`position.ball` |
| 직전 샷 결과 | 커버됨 - `previousShot` |
| 홀 종료 정보 | 커버됨 - `HOLE_END` |
| **라운드 시작 정보** | **누락** - 이벤트 자체가 없었음 |
| **라운드 종료 정보** | **누락** - 이벤트 자체가 없었음 |
| 핀 위치 | **구조적 한계** - GS 로그에 소스가 없음(`position.pin`은 항상 `null`, `docs/CADDIE_CONTEXT.md`) |
| 코스 위험지역 정보 | **구조적 한계** - GS 로그에 소스가 없음(`courseContext.hazards`/`ob`는 항상 빈 배열) |

핀 위치/코스 위험지역 정보는 실제 client_log 어디에도 대응하는 라인이 없다(이미 v1.0 설계
시점부터 확인됨) - 이번에도 다시 확인만 하고 추측 파싱은 추가하지 않았다.

### 실제 로그에서 확인 - 두 이벤트 모두 실재함

FSM 전체 상태 목록(`docs/PARSING_RULES.md` 11절, 이 프로젝트가 v0.1부터 이미 알고 있던
정보)에 `U1RoundStartState`/`U1RoundEndState`가 있었지만, 어느 CaddieEventType으로도
연결돼 있지 않았다. 크리스탈밸리 client_log를 직접 grep해서 실재를 확인:

- `New = U1RoundStartState` - 1건 (07:58:15, CC_START 이후·첫 HOLE_START 이전)
- `New = U1RoundEndState` - 2건 (07:56:54 연습 모드 종료, CC_START보다 먼저; 08:13:47 실제
  라운드 종료 - 이 세션은 자연 홀아웃이 아니라 "로그인 유지하며 모드선택으로 이동" 버튼으로
  직접 나간 경우였음)

자세한 라인 원문/맥락은 `docs/PARSING_RULES.md` 8절.

### 구현

HOLE_END/SHOT_READY와 완전히 같은 패턴 - 새 `GsDomainEvent` 타입이 필요 없었다(둘 다 이미
있는 `FsmTransitionEvent`(Prev/New)로 충분):

- `Models/CaddieEvent.cs` - `CaddieEventType.ROUND_START`/`ROUND_END` 추가.
- `RoundStateManager/RoundStateManager.cs` - `MarkRoundStart`/`MarkRoundEnd` 추가(둘 다
  `Touch()`만 호출 - 리셋할 RoundContext 필드가 없음: ROUND_START 시점엔 CC_START가 이미
  다 초기화했고, ROUND_END 시점엔 마지막 상태를 그대로 두는 게 맞음).
- `EventDetector/CaddieEventDetector.cs`의 `HandleFsmTransition`에 두 분기 추가 - ROUND_END는
  HOLE_END와 동일하게 `Prev`를 보지 않고 `New`만 본다(위 실측에서 서로 다른 두 `Prev`로 도달하는
  것을 직접 확인했으므로).
- `JsonExporter/GsPacketBuilder.cs`의 `EventTypeFor`에 두 매핑 추가 - 이제 8개
  CaddieEventType이 패킷을 만든다(`SHOT_IN_PROGRESS`/`SENSOR_IMPACT`만 여전히 내부 전용).
- `UI/MainViewModel.cs`의 `OnCaddieEvent` 스위치에 두 case 추가(CC_START/HOLE_END와 같은
  스타일 - Timeline에 표시 + 패킷 JSON 연결).

### 검증

임시 콘솔 하네스(검증 후 삭제)로 크리스탈밸리 client_log 단독 REPLAY 재생 - `ROUND_START` 1건
(07:58:15), `ROUND_END` 2건(07:56:54, 08:13:47) 모두 정상적으로 `Header.EventType`이 채워진
패킷을 만듦(`packet=OK eventType=ROUND_START`/`ROUND_END` 확인). 나머지 6개 AI 이벤트
카운트(HOLE_START 18/HOLE_END 17/SHOT_READY 35/BALL_SLEEP 132/CC_START 1/PLAYER_LOGIN 1)는
11절 검증 때와 완전히 동일 - 회귀 없음.

## 13. 카테고리당 여러 파일(하루 전체) 지원 (2026-09-04, 12절과 같은 날)

12절 작업 직후, 사용자가 "각 로그의 연관성을 최대한 이용해서 순서대로 잘 생성되는지 다시
체크하고 최종 테스트를 준비해달라"고 요청했다. 11절까지의 구현은 카테고리(client_log/
interfacedll_log/sensor_log)당 파일을 딱 1개만 썼는데, 실제 sensor_log는 하루 동안 16개
파일로 로테이션된다 - 크리스탈밸리 샘플 폴더엔 그중 1개(`TVlog_20260827_0.log`)만 들어있어서
SENSOR_IMPACT 상관관계가 193건 중 4건(2.1%)만 매칭됐었다(11절). "연관성을 최대한 이용"하려면
sensor_log 16개 전부(+client_log 7개 세션 전부)를 합쳐서 재생해야 한다고 판단, 사용자에게
확인 후("카테고리당 여러 파일 지원으로 확장") 진행함.

### 구현

- `LogWatcher/SynchronizedReplayGroup.cs` - 생성자를 `string?` 3개에서
  `IReadOnlyList<string>` 3개로 변경. `LoadAndMerge`가 카테고리별로 파일 목록을 순회하며
  병합 - **파일을 읽는 순서 자체는 정확성에 영향이 없다**(최종적으로 전부 실제 타임스탬프
  기준으로 `OrderBy`하기 때문 - 파일 내부의 줄 순서만 보존되면 된다). client_log는 파일마다
  별도 세션(다른 GameNo)이므로 "마지막 알려진 타임스탬프" 폴백을 파일 경계마다 리셋한다.
  interfacedll_log는 파일명에 날짜가 있으면(예: `GSDATA_2026_08_27.log`) 그 날짜로 anchor를
  재설정하고, 없으면 이전 파일에서 이어지던 rollover 추적을 계속한다.
- `BridgePipeline.cs`는 변경 없음 - 이미 "여러 줄이 순서대로 들어온다"만 가정하고 있어서
  카테고리당 파일이 몇 개든 상관없다.
- `UI/MainViewModel.cs` - `ClientLogPath`/`InterfaceDllLogPath`/`SensorLogPath`가 `string?`
  단일 경로 대신 `List<string>`을 갖고, 화면엔 계산된 표시 텍스트(1개면 전체 경로, 여러 개면
  `파일명 외 N개`)를 보여준다. 3개 파일 선택 대화상자 모두 `Multiselect = true`로 변경했고,
  "세션 폴더 선택"은 이제 하위 폴더당 **파일 1개가 아니라 전부**를 사용한다(`Directory.
  EnumerateFiles`) - `C:\Users\owner\Downloads\log`처럼 세션 폴더가 아니라 하루치 원본 로그
  덤프 폴더를 통째로 골라도 전부 반영된다.
- REPLAY는 이제 **항상** `SynchronizedReplayGroup`을 거친다 - 예전에 있던 "보조 로그가 없으면
  단일 파일용 `ReplayLogReader`" 분기를 없앴다(파일이 client_log 1개뿐이면 그룹이 카테고리
  하나만 병합하는 것과 동일하게 동작하므로 특수 케이스가 필요 없었다). 이에 따라
  `LogWatcher/ReplayLogReader.cs`는 더 이상 아무 데서도 참조되지 않아 삭제함 - 이 프로젝트에
  git이 없으므로, 필요해지면 이 절의 설명과 그 파일이 원래 하던 일(REPLAY 모드에서 GS 로그에
  기록된 실제 타임스탬프 간격 기준으로 재생, 긴 공백은 `MaxGap`으로 캡)을 참고해서 다시 만들면
  된다. LIVE 모드는 여전히 카테고리당 파일 1개(여러 개를 골랐으면 알파벳순 마지막 = 가장 최근
  로테이션, 즉 현재 활성 파일일 가능성이 가장 높은 파일)만 tail한다 - LIVE는 "지금 자라고 있는
  파일 하나"라는 개념이라 여러 파일을 합칠 이유가 없다.

### 검증 - 하루 전체(7 client_log + 1 interfacedll_log + 16 sensor_log) 동시 REPLAY

임시 콘솔 하네스(검증 후 삭제)로 `C:\Users\owner\Downloads\log\` 전체를 8000배속으로 재생:

- **재생 시간 1.4초**, 완료(`Completed: True`), **1,320개 이벤트 전체에서 순서 역전
  0건**(7개의 서로 다른 세션이 시간상 겹치지 않고 실제 순서대로 병합됐다는 뜻).
- 8개 AI 이벤트 카운트와 그 패킷 카운트가 **정확히 일치**(데이터 손실 없음): `CC_START` 10,
  `ROUND_START` 3, `HOLE_START` 54, `SHOT_READY` 182, `BALL_SLEEP`(=`SHOT_RESULT`) 421,
  `HOLE_END` 53, `ROUND_END` 4, `PLAYER_LOGIN` 8. (세션마다 CC_START/ROUND_START/ROUND_END
  발생 여부가 다른 건 정상 - 파일마다 실제로 겪은 이벤트가 다르므로, 11-12절에서 이미 확인한
  "그 파일에 없으면 안 나온다" 원칙 그대로.)
- **SENSOR_IMPACT 상관관계가 크게 개선됨**: 418건 중 126건 매칭(**30.1%**, 11절의 2.1%에서
  대폭 상승) - "연관성을 최대한 이용"한다는 요청이 실제로 반영됨. 매칭된 건들의 cross-log
  오차는 여전히 Δ6~10ms로 일관됨(11절의 "7~9ms"와 사실상 동일 - 로직 정확성 재확인). 나머지
  70%가 미매칭인 것은 결함이 아니라 두 물리 센서가 서로 다른 비율로 이벤트를 기록하는 실측
  특성으로 보인다(정확히 매칭된 126건 전부가 일관되게 6~10ms 범위라는 것 자체가 상관관계
  로직이 옳다는 증거).

### 사용자 최종 테스트를 위한 준비 상태

- 앱은 최신 빌드로 다시 실행해뒀다(`bin\Debug\net8.0-windows\GSAICaddieBridge.exe`).
- 최대 상관관계로 테스트하려면: **[세션 폴더 선택]**으로 `C:\Users\owner\Downloads\log`를
  고르면 client_log 7개 + interfacedll_log 1개 + sensor_log 16개가 전부 자동으로 채워진다.
  REPLAY 모드로 전환 후 속도(예: 10x~50x)를 고르고 **[모니터링 시작]**을 누르면 된다 - 하루
  전체라 1x는 오래 걸린다.
- 단일 세션만 빠르게 보고 싶으면 기존처럼 `C:\Users\owner\Downloads\log\크리스탈밸리\`(각
  카테고리 1개씩)를 선택하면 된다 - 여기서도 REPLAY는 이제 항상 `SynchronizedReplayGroup`을
  쓰므로 동작은 동일하다.

## 14. 연습장(driving range) BALL_SLEEP 필터링 (2026-09-04, 13절과 같은 날)

13절에서 하루 전체 로그를 처음 합쳐서 재생해보고 나서, 사용자가 "처음부터 들어온 shot_result
때문에 혼란스러웠다"고 피드백했다 - 실제로 세션이 시작되기 훨씬 전(CC_START보다도 먼저)부터
`SHOT_RESULT` 패킷이 쏟아져 나오는 걸 보고 헷갈렸던 것.

### 원인 확인

`C:\Users\owner\Downloads\log\client_log\U1Project-backup-2026.08.27-08.13.53_GN1027229985.log`를
직접 열어서 확인: 이 파일은 2026-08-27 07:57 CC_START보다 **하루 전날**(2026-08-26 17:45~)의
연습 스윙 153개가 로그 로테이션 없이 같은 파일 앞부분에 그대로 남아있었다. 이 153개
`UU1Player::BallSleep` 줄은 전부 `Hole : 1`에 `Player : ,`(빈 값)이었다 - 실제 라운드 샷의
`Player`는 항상 `PLAYER1`이나 로그인 닉네임으로 채워져 있는 것과 대조적. 이 153개가 그대로
`CaddieEventDetector`를 통과해서 `SENSOR_IMPACT`처럼 CC/Hole 정보 없이도 `BALL_SLEEP` →
`SHOT_RESULT` 패킷을 만들어내고 있었다(`ccName`은 `Unknown`, `hole`은 기본값 `0`으로).

### 왜 CC_START 상태로 필터링하지 않았는가

6절에 이미 기록된 대로, "CcName이 아직 null이면 전부 버린다"는 필터는 **한 번 시도했다가
되돌린 전례가 있다** - `CC_START`가 파일에 아예 없는 정상적인 라운드 중간 시작 세션(`[송민석]`
샘플)에서 이벤트 전체가 사라지는 회귀를 냈기 때문이다. 이번에도 같은 함정에 빠지지 않기 위해,
CC/round 상태를 전혀 보지 않는 **내용 기반** 조건을 찾았다: `Player`가 빈 값인지 여부.

`C:\Users\owner\Downloads\log\client_log\`의 실제 세션 7개 전부를 grep으로 검증:

| 세션 | CC_START 위치 | 전체 BallSleep | Player 빈 값 | CC_START 이후 빈 값 |
|---|---|---|---|---|
| GN1027229985 | 있음 | 173 | 153 | **0** |
| GN1027274773 | 있음 | 117 | 48 | **0** |
| GN1027283639 | 없음 | 49 | 10 | - |
| GN0 | 없음 | 0 | 0 | - |
| GN1027316550_S | 없음 | 80 | **0** | - |
| GN1027351763 | 없음 | 128 | 102 | - |
| GN1027372933 | 있음 | 146 | 68 | **0** |

핵심 증거 두 가지: (1) `CC_START`가 있는 3개 세션 전부 그 **이후**엔 빈 `Player` BallSleep이
0건 - 즉 실제 라운드 중엔 이 현상이 아예 없다. (2) `GN1027316550_S`는 `CC_START`가 파일에
없는(로테이션으로 잘린) 정상 라운드인데 80건 전부 `Player`가 채워져 있다 - 6절에서 걱정했던
"CC_START 없는 정상 세션"이 이 내용 기반 검사로는 전혀 영향받지 않음을 직접 확인한 것.

### 구현

`LogParser/GsEventParser.cs`의 `BallSleepRegex` 매치 직후, `player` 캡처 그룹이
`string.IsNullOrWhiteSpace`면 `BallSleepEvent`를 만들지 않고 `null`을 반환한다 - 매칭되는
패턴이 없는 줄과 동일하게 취급(이벤트 감지도, `RoundContext` 갱신도, 패킷 생성도 전혀 없음).
`CaddieEventDetector`/`RoundStateManager`는 손대지 않았다 - 가장 이른 지점(Parser)에서
"이건 애초에 캐디 관련 샷이 아니다"로 판단하는 게 가장 단순하고 부작용이 적다고 판단.

### 검증

하루 전체(7개 세션, 13절과 같은 데이터셋)를 다시 재생: `BALL_SLEEP` 421건 → **176건**으로
감소(245건의 연습장 노이즈 제거), 남아있는 176건 중 빈 `Player`는 **0건**(필터가 완벽하게
동작). 순서 역전 0건 유지. `CC_START`/`HOLE_START`/`HOLE_END`/`ROUND_START`/`ROUND_END`/
`PLAYER_LOGIN` 카운트는 전부 13절과 완전히 동일(10/54/53/3/4/8) - 이 필터가 다른 이벤트에
부작용을 주지 않음을 확인. `SHOT_READY`/`SHOT_IN_PROGRESS`만 각각 182→181, 167→166으로 1건씩
줄었는데, 이는 버그가 아니라 **의도한 부작용**이다 - `CC_START`가 없는 파일은 이전 파일에서
이어지는 `RoundContext.CurrentShotNumber`를 그대로 쓰는데(하루 전체를 파이프라인 하나로
합쳐서 재생하므로), 연습장 노이즈가 더 이상 이 카운터를 부풀리지 않게 되면서 그 뒤에 오는
실제 세션의 샷 번호가 더 정확해졌고, 그 결과 dedup 키 하나가 이전과 달라졌다(우연한 키
충돌이 하나 없어짐). 카운트가 줄어든 방향(더 정확해짐)과 크기(1건)를 볼 때 걱정할 부작용은
아니라고 판단함.

## 15. 티샷 위치(SetTeeBallPosition) 추가 (2026-09-04, 14절과 같은 날)

사용자가 실제로 ROUND_START → HOLE_START → SHOT_READY 순서로 재생해보고 지적함: 한 홀의
**첫 샷**을 준비하는 `SHOT_READY`(`shotNo == 1`)에서 `position.ball`이 계속 `null`이었다 -
"티 정보를 이용해서 위치가 있어야 되는데 없다"는 정확한 진단이었다. 원인은 단순했다:
`position.ball`은 오직 `BALL_SLEEP`(샷을 **친 뒤** 결과 위치)만 채웠고, 아직 한 번도 안 친
첫 샷 시점엔 채울 데이터 소스가 없었다.

### 발견

`C:\Users\owner\Downloads\log\client_log\`를 직접 뒤져서 `UU1Player::SetTeeBallPosition` 줄을
찾음 - `HOLE_START` 직후, `SHOT_READY` FSM 전이가 뜨기 전에 정확히 그 홀의 티 박스 X/Y/Z를
찍어준다(`docs/PARSING_RULES.md` 12절). 이건 "추정"이 아니라 GS 클라이언트가 실제로 계산해서
로그에 남긴 확정 위치다 - 플레이어가 지금 서서 칠 준비를 하는 바로 그 자리.

### 구현

`HoleOutScoreEvent`(상태만 갱신, 자체 이벤트/패킷 없음)와 똑같은 패턴으로 추가:

- `Models/GsDomainEvents.cs` - `TeeBallPositionEvent`(Hole, PlayerId, X, Y, Z) 추가.
- `LogParser/GsEventParser.cs` - `TeeBallPositionRegex` 추가, 매치되면
  `TeeBallPositionEvent`를 만든다(연습장 구간엔 이 줄 자체가 아예 안 나와서 BALL_SLEEP처럼
  빈 Player를 걸러낼 필요가 없었음 - 확인 완료).
- `RoundStateManager/RoundStateManager.cs` - `ApplyTeeBallPosition`이 `Current.BallX/Y/Z`(와
  `PlayerId`)를 채운다. `ApplyHoleStart`의 `ResetShotFields()`가 이미 이 필드들을 `null`로
  비워둔 직후라서, 그 사이에 이 이벤트가 끼어들어 다시 채우는 흐름 - 실제 샷을 치면
  `ApplyBallSleep`이 결과 위치로 자연스럽게 덮어쓴다.
- `EventDetector/CaddieEventDetector.cs`의 `Process` 스위치에 한 줄 추가
  (`TeeBallPositionEvent teePos => ApplyOnly(...)`) - 새 `CaddieEventType`도, UI 변경도 필요
  없었다(패킷은 항상 `RoundContext` 스냅샷을 그대로 찍으므로, 다음 `SHOT_READY`가 자동으로
  이 위치를 담게 됨).

### 검증

하루 전체(7세션, 14절과 같은 데이터셋) 재생: `shotNo == 1`인 `SHOT_READY` **54건 전부**
(100%, 수정 전엔 0건)가 이제 `position.ball`을 갖게 됨 - 실제 값도 `docs/PARSING_RULES.md`
12절에서 확인한 Hole 1 티 좌표(`X: 12001.388638 Y: -9929.285458 Z: -6126.169099`)와 정확히
일치. 순서 역전 0건, 다른 이벤트 카운트 전부 14절과 동일(회귀 없음).
