# Caddie Event 정의

`CaddieEventType`(Models/CaddieEvent.cs) 10가지. 각 이벤트는 `EventDetector`가 **client_log**에서
감지한 원본 GsDomainEvent **한 줄**을 근거로만 발생시킨다 — 이후에 어떤 줄이 오는지 미리
보고 판단하는 로직은 어디에도 없다(아키텍처 자체가 한 줄씩 순서대로만 처리하는 단방향
스트림이라 구조적으로 불가능하다). 발생 즉시 `RoundStateManager`의 `RoundContext`가 갱신된다.

client_log가 AI 패킷(6개 주요 이벤트 + PLAYER_LOGIN)의 유일한 소스다. interfacedll_log/
sensor_log는 **선택 사항**이고 `SENSOR_IMPACT` 하나만 만들어내며, 그마저도 내부 모니터링
전용(Timeline 표시만, 패킷 없음) - `docs/PROJECT_HANDOFF.md` 8절(2026-09-04 v1.0 재설계로
한 번 완전히 제거)과 11절(2026-09-04, 같은 날 다시 요청받아 재도입) 참고.

| Event | 발생 조건 (GS 로그 근거) | RoundContext 갱신 | 패킷 생성 (eventType) |
|---|---|---|---|
| `ROUND_START` | FSM 전이 `New == U1RoundStartState` | 없음 (RoundContext는 이미 CC_START에서 초기화됨) | `ROUND_START` |
| `CC_START` | `SetSelectedCCID` 라인에서 CcName이 이전 값과 달라짐 | CcId/CcName 설정, 홀/샷 관련 필드 초기화, ShotReady=false | `CC_START` |
| `HOLE_START` | `UU1RoundHoleStartState::Initialize` 라인 | Hole, Par 설정, 샷 번호 1로 리셋, ShotReady=false, 이전 샷 정보 초기화 | `HOLE_START` |
| `SHOT_IN_PROGRESS` | FSM 전이 `ShotReadyState -> ShotState` (스윙 시작) | IsCalculating=true, CalculatingStartedAt 설정, ShotReady=false | 없음 (내부 전용 - 아래 참고) |
| `BALL_SLEEP` | `UU1Player::BallSleep` 라인 | RemainDistance, Lie(SurfaceType), BallPosition, PreviousShotDistance, PreviousCarry, PreviousBallFlight, 다음 샷 번호(ShotCount+1), IsCalculating=false, ShotReady=false | `SHOT_RESULT` |
| `SHOT_READY` | FSM 전이 `PreShotReadyState -> ShotReadyState` | ShotReady=true | `SHOT_READY` — **유일한 실제 캐디 조언 트리거** (뒤에 실제 샷이 이어지는지는 절대 확인하지 않는다) |
| `HOLE_END` | FSM 전이 `New == HoleEndState` (Prev 값은 보지 않음 — 아래 참고) | 없음 (HoleOutScore는 그 직전 `UpdateHoleOutScore` 라인에서 이미 반영됨) | `HOLE_END` |
| `ROUND_END` | FSM 전이 `New == U1RoundEndState` (Prev 값은 보지 않음 - HOLE_END와 같은 이유, 아래 참고) | 없음 (마지막 상태 그대로가 정답) | `ROUND_END` |
| `PLAYER_LOGIN` | `U1BillingLog`의 UserCode/UserID/NickName 줄에서 값이 이전과 달라짐 | UserCode, UserId, NickName 설정 | `PLAYER_LOGIN` |
| `SENSOR_IMPACT` | interfacedll_log의 `GZ_NOTI_CLUB_IMPACT: param1=1` 또는 sensor_log의 `GZ_NOTI_CLUB_IMPACT  :1` (아래 절 참고) | 없음 (RoundContext를 건드리지 않음) | 없음 (내부 전용, SHOT_IN_PROGRESS와 동일한 이유) |

## SHOT_IN_PROGRESS는 왜 패킷이 없는가

캐디가 조언할 수 있는 유일한 타이밍은 SHOT_READY다 - 스윙이 이미 시작된 시점(SHOT_IN_PROGRESS)
엔 그 샷에 대해 할 수 있는 조언이 없다. `GsPacketBuilder.Build`가 이 이벤트 타입에 대해
`null`을 반환하도록 명시적으로 처리했다(`docs/CADDIE_CONTEXT.md`의 "eventType별 채워지는
필드" 참고). Timeline에는 여전히 "결과 계산 중" 표시로 나타나고 `RoundContext.IsCalculating`도
갱신되지만, JSON 패킷은 만들어지지 않는다.

## HOLE_END는 왜 Prev를 안 보는가

정상적으로 홀아웃하면 `ShotEndState -> HoleEndState`로 전이하지만, 홀을 스킵(수동으로
넘기기 버튼)하면 `ShotReadyState -> HoleEndState`로 곧장 전이하는 경로도 실제로 존재한다
(별도 세션 로그에서 확인됨 — 우리 샘플 18홀은 전부 정상 홀아웃이라 이 경로가 없었다). 그래서
`Prev == ShotEndState`처럼 특정 값으로 필터링하면 스킵 케이스를 놓친다. `New == HoleEndState`
하나만으로 판단하도록 넓혀서 두 경로 모두 잡는다.

end_reason(manual_skip vs holed_out) 구분은 **아직 미구현**이다. `OnPassHoleButtonClicked`
직전 발생 여부로 구분 가능하다고 확인은 됐지만, 이 함수의 실제 로그 라인 원문을 아직 한 번도
못 봤다(우리 샘플에도 0건). 실제 라인을 받기 전에는 정규식을 추측해서 만들지 않는다(프로젝트
핵심 원칙).

## ROUND_START / ROUND_END (2026-09-04 추가)

FSM에는 `U1RoundLoadingState -> U1RoundStartState -> ... -> U1RoundEndState`라는, CC_START/
HOLE_START/HOLE_END와는 별개의 "라운드 전체" 레벨 전이가 있다(`docs/PARSING_RULES.md` 12절).
실제 크리스탈밸리 샘플에서 두 전이 모두 확인됨:

- `ROUND_START`: `New == U1RoundStartState`. 이 세션에서는 CC_START(07:57:11) 이후,
  첫 HOLE_START(07:58:23, Hole 1 Par 4) 이전인 07:58:15에 정확히 한 번 발생 - 즉 CC를 고른
  다음, 첫 홀이 시작되기 직전 순간이다. 그래서 이 시점 패킷은 `currentPlay.ccId`/`ccName`은
  이미 채워져 있고 `hole`/`par`/`ball` 등은 아직 `null`이다.
- `ROUND_END`: HOLE_END와 똑같은 이유로 `Prev`를 보지 않고 `New == U1RoundEndState`만
  본다. 같은 세션에서 **두 번** 발생했다 - 한 번은 CC_START보다도 먼저(07:56:54, 연습/
  트레이닝 모드가 끝나는 시점 - `Prev = U1TrainingShotReadyState`), 한 번은 실제 라운드가
  끝날 때(08:13:47, `Prev = U1RoundShotReadyState` - 이 세션은 자연 홀아웃이 아니라 사용자가
  "로그인 유지하며 모드선택으로 이동" 버튼으로 직접 나간 경우였다). 두 경우 모두 정상적으로
  패킷을 만든다 - 연습 종료 시점 패킷은 `currentPlay`가 대부분 `null`이고(아직 CC를 고르지
  않았으므로), 실제 라운드 종료 시점 패킷은 그때까지의 마지막 상태를 그대로 반영한다.
- CC_START처럼 `_processedKeys`를 새 CC 선택 시 전부 비우므로, 연습 종료 때 쓰인
  `Unknown_ROUND_END` 키가 실제 라운드 종료의 `크리스탈밸리 CC_ROUND_END` 키와 충돌하지
  않는다.
- **알려진 한계**: 이 세션은 정상적인 18홀 완주 후 결과 화면(`U1RoundResultState`)을 거치는
  경로가 아니라 중간에 나간 경우였다 - 정상 완주 시 `ROUND_END`가 어떤 `Prev`로 오는지는
  아직 실제 샘플로 확인하지 못했다. `New`만 보는 설계이므로 정상 완주 케이스가 실제로
  발생해도 감지는 되지만(HOLE_END와 동일 논리), 완주 전용 필드(최종 스코어카드 등)가
  존재한다면 아직 파싱 대상이 아니다.

## 이벤트 순서

```
CC_START
  -> ROUND_START (CC를 고른 직후, 첫 홀이 시작되기 전 - RoundContext 갱신 없음)
  -> HOLE_START
    -> SHOT_READY (샷 1 준비 - 캐디 조언은 바로 이 시점에, ShotReady=true)
    -> SHOT_IN_PROGRESS (스윙 시작 감지, "결과 계산 중" 구간 시작, ShotReady=false)
    -> BALL_SLEEP (샷 1 결과 확정 = SHOT_RESULT 패킷, Context 갱신, "계산 중" 종료)
    -> SHOT_READY (샷 2 준비, 방금 갱신된 Context로 AI 패킷 생성)
    -> ...
  -> HOLE_END
  -> HOLE_START (다음 홀)
  ...
  -> ROUND_END (마지막 홀 이후 - 실제로는 정상 홀아웃/수동 종료 어느 쪽으로도 도달 가능)
```

`PLAYER_LOGIN`은 위 흐름과 독립적으로, `U1BillingLog` 줄이 등장하는 시점에 언제든 끼어들 수
있다(보통 라운드 시작 전, 세션당 최초 1회). `ROUND_END`도 위 흐름과 무관하게 CC_START보다
먼저 나타날 수 있다(연습/트레이닝 모드 종료 - 위 절 참고).

## ShotReady 상태 전이

`RoundContext.ShotReady`(패킷의 `currentPlay.shotReady`)는 다음과 같이 토글된다:

- `MarkShotReady()` (SHOT_READY 감지 시) → `true`
- `ApplyShotInProgress()` (스윙 시작), `ApplyHoleStart()`, `ApplyCcSelected()`, `ApplyBallSleep()`
  → `false`

즉 "SHOT_READY가 감지된 그 순간부터, 스윙이 시작되거나 새 홀/CC가 시작되기 전까지"만 `true`다.
실제 세션으로 검증: 모든 `SHOT_READY` 패킷에서 `shotReady=true`, 모든 `SHOT_RESULT` 패킷에서
`shotReady=false` (0건 예외).

## 중복 방지 (EventKey / 과거-상태 비교)

`CaddieEventDetector`는 전부 **이미 알고 있는 과거 상태와 지금이 같은지**만 비교한다. 미래
정보는 전혀 필요 없다.

- `CC_START`: `{CcName}_CC_START`
- `ROUND_START`: `{CcName}_ROUND_START`
- `HOLE_START`: `{CcName}_{Hole}_HOLE_START`
- `BALL_SLEEP`: `{CcName}_{Hole}_{ShotCount}_BALL_SLEEP`
- `SHOT_READY`: `{CcName}_{Hole}_{다음 샷 번호}_SHOT_READY`
- `SHOT_IN_PROGRESS`: `{CcName}_{Hole}_{다음 샷 번호}_SHOT_IN_PROGRESS`
- `HOLE_END`: `{CcName}_{Hole}_HOLE_END`
- `ROUND_END`: `{CcName}_ROUND_END`
- `PLAYER_LOGIN`: `LOGIN_{UserCode}_{UserId}_{Timestamp}` - 값이 실제로 바뀔 때만(과거
  (UserCode,UserId,NickName) 튜플 비교) 올린다. `U1BillingLog` 줄이 세션당 여러 번(실측 3회)
  반복 출력되기 때문.
- `SENSOR_IMPACT`: `SENSOR_IMPACT_{Source}_{Timestamp}` (interfacedll_log/sensor_log 전용,
  CC와 무관 - `EventDetector/CaddieEventDetector.cs`의 `HandleImpactMarker` 참고)

새 CC가 선택되면(=새 라운드) 캐시 전체를 초기화한다.

## CC_START가 파일에 없어도(라운드 중간 시작) 정상 동작해야 한다

한때 "CcName이 아직 null이면(=CC_START를 아직 못 봤으면) 모든 이벤트를 무조건 `null`로
버린다"는 필터가 있었다. 계기는 실제 client_log 파일에 라운드 시작 전 연습/트레이닝 스윙
활동이 섞여 있는 경우가 있고(실제 확인됨), 이런 활동이 당시 "CC_START에서 seq를 0으로
리셋"하던 구 프로토콜의 seq 번호와 충돌했기 때문이다(검토 중 발견·재현·수정함).

하지만 이 필터는 **다른 실제 세션 로그**(로그인 사용자, `SetSelectedCCID` 0건이지만 홀
1/2가 실제로 진행 중)에서 회귀를 냈다 — 그 세션은 CC_START가 로테이션되어 사라진 이전
로그 파일에서 이미 일어났고, 지금 보고 있는 파일에는 CC_START 자체가 아예 존재하지 않는다.
CcName은 이 파일 안에서 영원히 null로 남으므로, 필터가 걸리면 파일 전체의 모든 이벤트가
통째로 사라진다 — "로그 중간부터 시작해도 정상 동작해야 한다"는 원래 스펙 요구사항을 정면으로
위배한다.

앞으로 들어올 줄만으로는(look-ahead 없이는) "이건 진짜 연습 잔재라 CC_START가 나중에 온다"와
"이건 CC_START가 아예 없는 정상적인 라운드 중간 시작이다"를 구분할 수 없다 — 두 경우 모두 지금
시점에선 "CcName이 아직 null"이라는 동일한 상태로 보인다. v1.0 재설계에서 이 문제 자체가
사라졌다 - 패킷에 `seq`가 없으므로 리셋할 것도, 충돌할 것도 없다. `CaddieEventDetector.Process`는
CcName 상태와 무관하게 모든 이벤트를 그대로 통과시킨다 - `CC_START`가 그 파일에 아예 없어도
`HOLE_START`/`SHOT_READY`/`SHOT_RESULT` 등은 정상적으로 계속 발생하고(`currentPlay.ccName`만
`null`), `PLAYER_LOGIN`은 `U1BillingLog` 줄이 등장하는 즉시 발생한다.

## 실제 샘플 로그 기준 검증 결과

18홀 세션 로그(크리스탈밸리 CC) 전체를 재생했을 때: `HOLE_START` 18회, `HOLE_END` 17회,
`SHOT_READY` 35회, `SHOT_IN_PROGRESS` 20회, `BALL_SLEEP`(=SHOT_RESULT) 132회, `CC_START` 1회,
`PLAYER_LOGIN` 1회 — v1.0 재설계 전후로 이벤트 감지 카운트가 완전히 동일함을 확인(재설계는
패킷 구조/파서 범위만 바꿨을 뿐 감지 로직 자체는 건드리지 않았으므로 당연한 결과이지만,
회귀가 없음을 직접 재검증했다). `SHOT_IN_PROGRESS`는 패킷을 0건 생성함(의도한 대로).

로그인 사용자 세션(`[송민석]`, CC_START 0건, 라운드 중간 시작)도 재검증: 18홀/77샷 전부
정상 감지, `ccId`/`ccName`은 파일 전체에서 `null`(실제로 이 파일엔 CC 선택이 없으므로 맞는
동작), `PLAYER_LOGIN`은 정상 발생.

## SENSOR_IMPACT (interfacedll_log/sensor_log, 선택 사항, 2026-09-04 재도입)

두 보조 로그 각각에 클럽-임팩트 마커가 있다(둘 다 실제 크리스탈밸리 샘플로 확인):

- interfacedll_log: `[HH:mm:ss.fff][INFO] [NOTI] GZ_NOTI_CLUB_IMPACT: param1=1, param2=...`
  (날짜 없이 시각만 - `docs/PARSING_RULES.md` 참고)
- sensor_log: `[yyyy/MM/dd_HH:mm:ss.fff][pid] CGzUIManager::OnPostCommand() GZ_NOTI_CLUB_IMPACT  :1`

`CaddieEventDetector.HandleImpactMarker`는 마커가 도착한 **그 즉시** `SENSOR_IMPACT`를 올린다
(look-ahead 없음 - client_log 이벤트와 같은 원칙). 동시에 반대쪽 로그의 **직전** 마커
타임스탬프와만 비교해서(미래를 기다리지 않음) 200ms 이내면 "매칭됨(Δ...ms)", 아니면
"단일 소스"라고 `CaddieEvent.Note`에 남긴다 - 이 Note는 Timeline 표시용일 뿐 패킷에는
전혀 나타나지 않는다.

**재검증 결과** (크리스탈밸리 샘플, client_log + interfacedll_log + sensor_log 3파일 REPLAY):
`SENSOR_IMPACT` 193건 감지, 그중 4건이 두 로그 모두에서 매칭됨(Δ7~10ms - 이전에 문서화된
"7~9ms 오차"와 사실상 동일). 나머지가 단일 소스로만 표시된 것은 로직 결함이 아니라 샘플
데이터의 한계다 - 이 세션의 sensor_log는 원래 하루 동안 16개 파일로 로테이션되는데, 큐레이션된
크리스탈밸리 폴더에는 그중 첫 번째(`TVlog_20260827_0.log`, 14:49~ 구간만 커버)만 들어있어서
그 이전 시간대(07:53~14:48)의 interfacedll_log 마커들은 애초에 짝지을 sensor_log 데이터가
없다. 두 로그 모두 있는 14:49 이후 구간에서는 전부 정상적으로 매칭되었다.

`CC_START`~`PLAYER_LOGIN`(6개 AI 이벤트)의 감지 개수는 이 재도입 이후에도 완전히 동일함을
재확인함(회귀 없음) - `docs/PROJECT_HANDOFF.md` 11절 참고.

`ROUND_START`/`ROUND_END` 추가(2026-09-04, 12절 참고) 이후 재검증: 같은 크리스탈밸리 세션에서
`ROUND_START` 1건(07:58:15), `ROUND_END` 2건(연습 종료 07:56:54 + 실제 라운드 종료
08:13:47) 모두 정상적으로 패킷을 생성함. 나머지 6개 AI 이벤트 카운트는 이번에도 완전히
동일(회귀 없음).
