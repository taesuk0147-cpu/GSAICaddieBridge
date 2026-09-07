# GS 로그 Parsing Rule

이 문서는 실제 GS 세션 로그(`U1Project-backup-*.log`, Golfzon U1 / Unreal Engine 클라이언트)를
직접 분석해서 확인한 패턴만 정리한 것이다. 추측으로 작성된 필드나 이벤트는 없다.

**2026-09-04 재설계로 client_log 단일 소스로 축소됨**: interfacedll_log/sensor_log 연동
(SENSOR_IMPACT, raw-vs-아이템 보정값 비교), 클럽 카테고리 추적(CLUB_CHANGE), GameNo/
session_id 추적을 전부 제거했다 - AI Caddie Context Packet v1.0 구조 어디에도 필요하지
않기 때문(`docs/CADDIE_CONTEXT.md`, `docs/PROJECT_HANDOFF.md` 8절 참고).

**같은 날(2026-09-04) SENSOR_IMPACT만 다시 요청받아 재도입함** (raw-vs-아이템 보정값 비교/
클럽 카테고리는 재도입하지 않음 - 요청받지 않음) - 10절 참고. AI 패킷 자체(1~7절)는 여전히
client_log 단독 소스다.

## 0. 공통 줄 형식

```
[2026.08.28-09.12.06:410][828]U1: UU1Player::BallSleep(2334) Hole : 1 ...
```

- `[yyyy.MM.dd-HH.mm.ss:fff][frame]` 프리픽스 + 나머지 메시지.
- `GsLogLineParser`가 이 프리픽스를 분리한다.
- 일부 줄(클라이언트가 그대로 찍는 JSON 블록 등)은 이 프리픽스가 없다. 이런 줄은
  `HasStandardPrefix = false`로 표시되며 Raw Log 패널에는 표시되지만 이벤트 판단에는
  사용하지 않는다.

## 1. CC_START — CC 선택

```
UU1AICCSelectionData::SetSelectedCCID(529) 골프존카운티 안성H [100000436]
```

- `CcName`이 바뀔 때마다(빈 값 → 첫 CC, 혹은 CC 재선택) CC_START로 판단한다.
- 대괄호 안의 숫자가 `CcId`다 - `currentPlay.ccId`로 노출된다(`docs/CADDIE_CONTEXT.md` 참고).
- 참고로 라운드 시작 직후 한 번 더 아래 형태로 확정 정보가 출력된다(현재는 보조 확인용,
  실제 트리거로는 사용하지 않음):
  `[CC INFORMATION] | CCID : 100000436 | , | CCNAME : 골프존카운티 안성H | ...`

## 2. HOLE_START — 홀 시작

```
UU1RoundHoleStartState::Initialize(154) Hole : 1 Par : 4
```

- `Hole`, `Par`을 한 줄에서 바로 얻을 수 있는 가장 신뢰도 높은 라인.
- 18홀 라운드 전체에서 홀마다 정확히 한 번씩 등장하는 것을 확인했다.

## 3. BALL_SLEEP — 샷 결과 확정 (패킷의 eventType: SHOT_RESULT)

```
UU1Player::BallSleep(2334) Hole : 1 Player : PLAYER1, ShotCount : 1, ShotDist : 255.00,
RemainDist : 95.19, SurfaceType : Fairway, Carry : 243.98, BallFlights : Straight,
Pos : {X=36242.365 Y=20377.459 Z=824.953}
```

- 이 한 줄에서 currentPlay/position/previousShot에 필요한 필드가 모두 나온다: Hole, Player,
  ShotCount, ShotDist, RemainDist, SurfaceType, Carry, BallFlights, Pos(X/Y/Z).
- `SurfaceType`, `BallFlights`는 로그에 실제로 등장한 문자열(`Fairway`, `Green_Bunker`,
  `Rough`, `HoleCup_Green`, `Straight`, `Pull`, `Fade` 등)을 그대로 통과시킨다. 별도의
  매핑/추측 값을 만들지 않는다.
- `Player`는 `[^,]+?`로 캡처한다(`\w+`가 아님) - 실제 로그인 사용자의 표시 이름이 대괄호로
  감싸여 나오는 경우(`[송민석]`)가 있고, `\w+`는 이런 이름에 전혀 매칭되지 않아 BallSleep이
  통째로 드롭되는 버그가 있었다(실측: 80줄 중 0줄 매칭 - 발견/수정 완료).
- **`Player`가 빈 값(`Player : ,`)이면 연습장/드라이빙레인지 스윙으로 보고 건너뛴다**
  (2026-09-04 추가, `GsEventParser.Parse`에서 `BallSleepEvent`를 아예 만들지 않고 `null` 반환
  - 다른 규칙과 매칭되지 않는 줄처럼 취급). `C:\Users\owner\Downloads\log\client_log\`의
  실제 세션 7개 전부를 확인: `CC_START` **이후**에는 빈 `Player` BallSleep이 **0건**(4개
  세션 합계), `CC_START`가 아예 없는 파일(로테이션으로 잘려나간 파일)에서도 실제 라운드 샷은
  `Player`가 항상 채워져 있었다(예: `..._GN1027316550_S.log`는 CC_START가 없지만 80/80건
  전부 정상 `Player`) - 반대로 `CC_START` **이전**에 남아있던 전날 연습 데이터는 153/153건이
  전부 빈 `Player`였다. **이 검사는 CcName/round 상태를 전혀 보지 않는 내용 기반 검사**라서,
  `docs/EVENTS.md`의 "CC_START가 파일에 없어도 정상 동작해야 한다"에서 이미 한 번 되돌렸던
  "CcName이 null이면 전부 버린다" 패턴과는 다르다 - 그 회귀를 다시 일으키지 않는다(위의
  `_S` 세션이 증거: CC_START가 없어도 80건 모두 그대로 통과함). 하루 전체(7개 세션) 재생
  기준 `BALL_SLEEP` 421건 → 176건으로 감소, 나머지 7개 이벤트 타입 카운트는 전부 그대로
  (`docs/PROJECT_HANDOFF.md` 14절).

## 4. SHOT_READY — 다음 샷 준비 완료 (유일한 AI 전달 트리거)

```
AU1GolfGameMode::OnFSMStateChanged(781) [OnFSMStateChanged] Prev = U1RoundPreShotReadyState, New = U1RoundShotReadyState
```

- GS 클라이언트는 라운드 상태를 FSM으로 관리하며, 상태가 바뀔 때마다 이 한 줄이 정확히
  한 번씩 찍힌다(같은 세션에서 `Prev=PreShotReady, New=ShotReady` 전이가 69회 발생했고,
  BALL_SLEEP도 69회 발생 — 홀당 샷 수와 정확히 일치).
- `U1State::Printlog`가 찍는 한글 버전(`{... ==> ...}`)도 같은 전이를 가리키지만, 파싱은
  영문 상태 클래스명만 사용하는 `OnFSMStateChanged` 라인 하나로 통일했다.

## 5. HOLE_END — 홀 종료

```
AU1GolfGameMode::OnFSMStateChanged(781) [OnFSMStateChanged] Prev = U1RoundShotEndState, New = U1RoundHoleEndState
```

- 우리 샘플 18홀 라운드(전부 정상 홀아웃)에서는 이 `Prev=ShotEndState` 경로만 정확히 18회
  발생했다. 하지만 별도 세션 로그 분석에서 **홀을 수동으로 스킵(넘기기 버튼)한 경우
  `Prev=U1RoundShotReadyState, New=U1RoundHoleEndState`로 곧장 전이하는 다른 경로**도
  확인됐다. 그래서 파서는 `Prev` 값을 보지 않고 **`New == U1RoundHoleEndState`이면 무조건
  HOLE_END로 판단**하도록 넓혀뒀다 — 두 경로 모두 이 조건 하나로 커버된다.
- 스코어는 별도 라인에서 온다(HOLE_END 전이보다 먼저 찍히는 것을 확인), `previousShot.result`로
  노출된다:

```
UU1GolfRule::UpdateHoleOutScore(2405) Player : PLAYER1 HoleOutScore : DoubleBogey
```

- **미확보 상태**: `OnPassHoleButtonClicked`(수동 스킵 버튼) 라인의 실제 원문을 아직 한 번도
  못 봤다(우리 샘플엔 0건). end_reason(manual_skip vs holed_out) 구분은 이 라인의 정확한
  포맷을 받기 전까지는 구현하지 않는다 — 추측 금지 원칙.

## 6. SHOT_IN_PROGRESS — 스윙 시작 ("결과 계산 중" 구간의 시작, 패킷 없음)

```
AU1GolfGameMode::OnFSMStateChanged(781) [OnFSMStateChanged] Prev = U1RoundShotReadyState, New = U1RoundShotState
```

- 샷 수(69회)와 정확히 일치. 이 전이 이후 실제 결과(`BALL_SLEEP`)가 나오기까지 6~10초의
  볼 비행 시뮬레이션 지연이 있는 것으로 확인됐다 — 버그가 아니라 정상적인 지연이므로, 그
  구간을 "결과 계산 중" 상태로 화면에 명시했다.
- AI Caddie Context Packet v1.0에는 이 이벤트용 자리가 없다(스윙이 이미 시작된 시점엔 조언할
  수 없다는 원칙) - `GsPacketBuilder.Build`가 `null`을 반환하고, Timeline 표시와
  `RoundContext.IsCalculating` 갱신에만 쓰인다.

## 7. PLAYER_LOGIN — 로그인 정보

```
[UserCode] = 4176693, [UserID] = ulalasong, [NickName] = [송민석], [GameNumber] = 1027316550
```

- `U1BillingLog`가 세션당 여러 번(실 샘플 3회) 반복 출력 — 값이 실제로 바뀔 때만 이벤트로
  올린다(과거 (UserCode,UserId,NickName) 튜플과 비교).
- `UserId`가 패킷의 `user.userId`로 노출된다(`UserCode`/`NickName`은 내부 상태로만 남고
  패킷에는 노출하지 않는다 - v1.0 스펙의 `user` 블록엔 `userId` 하나만 있음).
- `NickName`은 대괄호를 포함한 원문 그대로 통과시킨다(`[송민석]`) — 실제 로그가 그렇게
  찍히므로 가공하지 않는다.

## 8. ROUND_START / ROUND_END — 라운드 시작/종료 (2026-09-04 추가)

CC_START/HOLE_START/HOLE_END와는 별개로, "라운드 전체"를 감싸는 FSM 전이가 따로 있다 - 크리스탈밸리
샘플에서 직접 확인:

```
ROUND_START (line 39756): U1: AU1GolfGameMode::OnFSMStateChanged(774) [OnFSMStateChanged] Prev = U1RoundLoadingState, New = U1RoundStartState
ROUND_END   (line 55431): U1: AU1GolfGameMode::OnFSMStateChanged(774) [OnFSMStateChanged] Prev = U1RoundShotReadyState, New = U1RoundEndState
```

- `ROUND_START`은 `New == U1RoundStartState`로 판단한다. 같은 파일에서 CC_START(line 39194,
  07:57:11) **이후**, 첫 HOLE_START(line 39952, 07:58:23) **이전**인 07:58:15에 정확히 한 번
  발생했다 - CC를 고른 다음, 첫 홀 로딩이 끝나고 실제로 라운드에 진입하는 순간이다.
- `ROUND_END`는 `New == U1RoundEndState`만 본다(`Prev`는 안 봄 - HOLE_END와 동일한 이유).
  같은 파일에서 **두 번** 나타났다:
  - line 38707 (07:56:54): `Prev = U1TrainingShotReadyState` - CC_START(39194)보다도 **먼저**
    나오는, 연습/트레이닝 모드가 끝나는 전이. `EventDetector`는 이 시점 CcName이 아직
    `null`이므로 `Unknown_ROUND_END` 키로 처리한다.
  - line 55431 (08:13:47): `Prev = U1RoundShotReadyState` - 이 세션의 실제 종료. 직전 줄
    (`U1UI: Display: UU1CustomButton::PrintClickLog(709) KeepPlayerExitButton 로그인 유지하며
    모드선택으로 이동`)로 보아 **18홀 자연 완주가 아니라 사용자가 직접 나간 경우**다.
- **미확인 상태**: 18홀을 자연스럽게 완주해서 결과 화면(`U1RoundResultState`)까지 가는 경로는
  우리 샘플에 없다(`grep "New = U1RoundResultState"` 0건). `New == U1RoundEndState`만 보는
  설계라 그 경로가 실제로 발생해도 감지는 되지만(추측이 아니라 HOLE_END와 동일하게 넓게 잡은
  설계 판단), 완주 시에만 나오는 추가 필드(최종 스코어 등)가 있는지는 아직 확인하지 못했다 -
  실제 라인을 보기 전엔 추측해서 파싱하지 않는다는 원칙을 그대로 따른다.

## 9. SENSOR_IMPACT — interfacedll_log/sensor_log 클럽 임팩트 마커 (선택 사항, 2026-09-04 재도입)

client_log가 아닌 두 보조 로그에서 온다 - `LogParser/InterfaceDllLogParser.cs`,
`LogParser/SensorLogParser.cs`. 둘 다 실제 크리스탈밸리 샘플
(`C:\Users\owner\Downloads\log\크리스탈밸리\`)로 확인:

```
interfacedll_log: [07:53:14.024][INFO] [NOTI] GZ_NOTI_CLUB_IMPACT: param1=1, param2=628546860640
sensor_log:       [2026/08/27_14:53:07.345][11932] CGzUIManager::OnPostCommand() GZ_NOTI_CLUB_IMPACT  :1
```

- interfacedll_log는 `param1=1`일 때만 임팩트로 본다(`param1=0`은 더 자주 나오는 리셋/오프
  신호로, 실측상 1보다 약 2.4배 많이 나와서 사용하지 않음). 줄에 날짜가 없고 시각만 있다 -
  `RoundStateManager`가 아니라 `BridgePipeline`이 anchor date를 붙인다(LIVE는
  `DateTime.Today`, REPLAY는 `SynchronizedReplayGroup`이 파일명의 `GSDATA_YYYY_MM_DD` 또는
  client_log 첫 줄 날짜로 계산).
- sensor_log는 `:1`일 때만 임팩트로 본다(`:0`은 리셋). 줄에 전체 날짜가 포함돼 있어 anchor가
  필요 없다.
- 실제 샘플에서 interfacedll_log의 `param1=1` 라인들은 수 초~수십 초 간격으로 나타나
  (한 샷당 한 줄) 별도 dedup이 필요 없음을 확인함.
- **재도입 시점의 한계**: 이 원본 정규식/상관관계 임계값(예: 정확한 correlation window 값)은
  이 프로젝트에 git이 없어서 삭제 시점 이전 코드로 되돌릴 수 없었다. 위 두 정규식과
  `EventDetector/CaddieEventDetector.cs`의 200ms correlation window는 실제 로그 샘플을 다시
  분석해서 새로 만든 것이다 - 재검증 결과 두 로그가 모두 있는 구간에서 실제로 매칭된 4건의
  cross-log 오차가 Δ7~10ms로 나왔다(이전에 문서화됐던 "7~9ms"와 사실상 동일 - `docs/EVENTS.md`
  참고).

## 10. 확인했지만 사용하지 않은 패턴

- `UU1GolfRule::HoleOutProcessing(...)` — concede 처리, 스코어 계산의 중간 단계.
  `UpdateHoleOutScore`만으로 충분해서 별도로 파싱하지 않았다.
- `UU1GolfRule::UpdateShotResult(...) ShotResultType : Rough` 같은 **샷 단위** 결과 라인 -
  `previousShot.result`에 쓸 수도 있어 보이지만, 명시적으로 요청받은 필드가 아니라서(스펙엔
  `HoleOutScore` 기반 결과만 언급됨) 새 파서를 추가하지 않았다 - 요청 범위를 넘는 파싱을
  피함.
- `TPCS_GMS_GameInfo` JSON 블록(라운드 시작 시 CC/파 정보를 담은 pretty-printed JSON) — CC/Par는
  이미 위의 전용 라인에서 더 안정적으로 얻을 수 있어 별도 JSON 파서를 만들지 않았다. 이 블록은
  표준 프리픽스가 없는 여러 줄로 출력되므로 애초에 일반 파서로는 걸러지지 않는다.
- `OnPassHoleButtonClicked` — 실제 라인 포맷 미확보로 보류 (5절 참고).
- 클럽 선택(`AutoSelectClub`), raw 센서값(`[ApplyItem]`의 Speed/Backspin/Sidespin),
  GameNo/session_id — v1.0 패킷 구조 어디에도 자리가 없어 파서 자체를 제거함(이전엔 파싱했었다
  - `docs/PROJECT_HANDOFF.md` 8절 참고). interfacedll_log/sensor_log의 CLUB_IMPACT만
  9절에서 다시 파싱한다 - 나머지(클럽 선택/raw 센서값)는 재요청받지 않아 그대로 미구현.

## 11. FSM 전체 상태 목록 (참고)

실제 로그에서 확인된 `U1Round*State` 전체 목록(참고용, 전부를 이벤트로 쓰지는 않음):

```
U1RoundLoadingState -> U1RoundStartState -> U1RoundMovieState -> U1RoundHoleStartState
  -> U1RoundPreShotReadyState -> U1RoundShotReadyState -> U1RoundShotState -> U1RoundShotEndState
  -> (다음 샷: U1RoundPreShotReadyState 반복, 홀 종료 시: U1RoundHoleEndState)
  -> U1RoundLoadingState (다음 홀) ... -> U1RoundResultState -> U1RoundEndState
```

## 12. TeeBallPosition — 티샷 위치 (2026-09-04 추가)

`HOLE_START` 직후, `SHOT_READY`가 뜨기 전(`U1RoundPreShotReadyState` 진입 시점) 딱 한 줄 나온다:

```
UU1Player::SetTeeBallPosition(1440) PLAYER1 Hole : 1 TeeType : Front X: 12001.388638 Y : -9929.285458 Z : -6126.169099
```

- **문제**: 한 홀의 **첫 샷**을 준비할 때(`shotNo == 1`인 `SHOT_READY`)는 아직 `BALL_SLEEP`이
  한 번도 없었으므로 `position.ball`이 계속 `null`이었다 - 사용자가 직접 지적함
  ("라운드 스타트를 하고 홀시작을 하고 샷 레디를 하면 나에 티 정보를 이용해서 위치가 있어야
  되는데 없네").
- **해결**: `SetTeeBallPosition`이 실제 GS 로그에 있는 "지금 플레이어가 서 있는 위치"(티
  박스)를 그대로 준다 - 추정이 아니라 확정된 값. 이 값을 `RoundContext.BallX/Y/Z`에 채워두면
  뒤이어 나오는 `SHOT_READY`가 그대로 이 위치를 패킷에 담는다. 실제 샷을 치고 나면
  `BALL_SLEEP`이 결과 위치로 다시 덮어쓰므로, "티 위치"는 딱 그 홀의 첫 샷 준비 구간에서만
  보이고 이후엔 자연스럽게 실제 결과 위치로 대체된다.
- 한 홀당 보통 1번 나오지만, **재티(re-tee, OB 등으로 다시 치는 경우)엔 같은 홀에서 다시
  나온다** - 크리스탈밸리 샘플에서 18홀에 24건 확인(6개 홀에서 X/Y/Z가 완전히 동일한 값으로
  2번씩 등장, 나머지 12개 홀은 1번). 매번 최신 값으로 그냥 덮어쓰면 되므로 별도 dedup이
  필요 없다(`HoleOutScoreEvent`와 같은 "상태만 갱신, 이벤트/패킷 없음" 패턴).
- `Player`는 다른 필드처럼 `.+?`로 캡처하지만(대괄호 닉네임 대응), 연습장 구간에서는 이 줄
  자체가 한 번도 나오지 않음을 확인(`CC_START` 이전 0건, 전체 client_log 7개 세션에서 빈
  `Player`는 0건) - `BALL_SLEEP`과 달리 별도 필터가 필요 없었다.
- **검증**: 하루 전체(7세션) 재생 기준, `shotNo == 1`인 `SHOT_READY` 54건 전부(100%) 이제
  `position.ball`이 채워짐(수정 전엔 0건). 나머지 이벤트 카운트는 전부 그대로(회귀 없음) -
  `docs/PROJECT_HANDOFF.md` 15절.
