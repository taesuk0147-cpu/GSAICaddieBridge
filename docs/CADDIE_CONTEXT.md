# AI 전달 패킷 구조 - AI Caddie Context Packet v1.0 (고정)

**이 문서는 2026-09-04 대규모 패킷 재설계 이후의 최종 구조를 설명한다.** 이전 버전(스네이크
케이스 envelope, `msg_type`/`scope`/`seq`/`session_id` 기반)은 완전히 대체되었고, git 이력이
없는 프로젝트라 이전 구조는 이 문서에 더 이상 남아있지 않다 - 필요하면 `docs/PROJECT_HANDOFF.md`
10절의 재설계 기록을 참고.

이 프로젝트가 AI 캐디 엔진에 실제로 전달할 데이터는, 아래 8개 이벤트가 발생할 때마다 만들어지는
**패킷 하나**다(2026-09-04: `ROUND_START`/`ROUND_END` 추가 - `docs/PROJECT_HANDOFF.md` 12절).
모든 이벤트가 **동일한 고정 구조**(camelCase, 7개 블록)를 쓴다 - 이전 버전처럼
이벤트 종류별로 다른 `payload` 모양을 쓰지 않는다. `JsonExporter/GsPacketBuilder.cs`가 유일하게
이 패킷을 만드는 곳이다(v0.1에서는 실제 전송은 하지 않고 화면에만 표시한다).

내부 모니터링 전용 이벤트(`SHOT_IN_PROGRESS`, `SENSOR_IMPACT`)는 패킷을 만들지 않는다 - 아래
"eventType별 채워지는 필드" 절 참고.

```json
{
  "header": {
    "version": "1.0",
    "eventType": "SHOT_READY",
    "timestamp": "2026-09-04T11:30:20.125+09:00",
    "source": "GS"
  },
  "user": {
    "userId": "PLAYER1",
    "loginState": null,
    "loginType": null,
    "playerNo": null
  },
  "currentPlay": {
    "ccId": "100001047",
    "ccName": "골프존카운티 안성H",
    "hole": 5,
    "par": 4,
    "shotNo": 2,
    "shotReady": true,
    "remainingDistance": 156.31,
    "lie": "Fairway"
  },
  "position": {
    "ball": { "x": 907.587, "y": 9020.446, "z": 1812.308 },
    "pin": { "x": null, "y": null, "z": null }
  },
  "courseContext": { "hazards": [], "ob": [], "elevation": null, "heading": null },
  "playerContext": { "clubDistance": null, "missPattern": null, "shotShape": null, "condition": null },
  "previousShot": { "distance": 187.24, "carry": 182.87, "ballFlight": "Straight", "result": null }
}
```

위 예시는 실제 세션 로그(크리스탈밸리 CC, `ccId: "100001047"`)를 재생해서 나온 진짜 출력과
필드 하나하나까지 일치한다(직접 검증 완료 - `docs/PROJECT_HANDOFF.md` 10절).

## header

| 필드 | 설명 |
|---|---|
| `version` | 항상 `"1.0"` |
| `eventType` | 아래 "eventType별 채워지는 필드" 참고. `ROUND_START`/`CC_START`/`HOLE_START`/`SHOT_READY`/`SHOT_RESULT`(=client_log의 BallSleep)/`HOLE_END`/`ROUND_END`/`PLAYER_LOGIN` 8가지 - **실제 캐디 조언 트리거는 `SHOT_READY`뿐**이다 |
| `timestamp` | GS 로그 타임스탬프를 `yyyy-MM-ddTHH:mm:ss.fff+09:00` 모양으로 표현. client_log는 밀리초까지만 기록하고 자체 타임존 정보가 없다 - `+09:00`은 이 Bridge가 한국 GS 설치 환경만 다룬다는 전제로 고정한 값이지, 계산되거나 추측된 오프셋이 아니다 |
| `source` | 항상 `"GS"` |

## user

| 필드 | 설명 |
|---|---|
| `userId` | `U1BillingLog`의 로그인 정보(`UserId`)가 있으면 그 값, 없으면 BallSleep의 in-round 닉네임(`PlayerId`, 예: `"PLAYER1"`)으로 대체. 어느 쪽도 없으면 `null` - 실제 로그인 여부를 추정하지 않는다 |
| `loginState`, `loginType`, `playerNo` | GS 로그에 대응하는 필드가 없어 항상 `null` - 향후 로그에서 발견되면 채울 자리만 유지 |

민감한 인증 정보(비밀번호, 토큰, 인증키)는 어디에도 포함하지 않는다 - GS 로그 자체에 그런
필드가 없기도 하다.

## currentPlay - AI 캐디 판단의 핵심 블록

| 필드 | 설명 |
|---|---|
| `ccId` | `SetSelectedCCID(...) <CcName> [<CcId>]` 라인의 대괄호 안 숫자. 예전엔 파싱만 하고 어디에도 노출하지 않았는데, 이번 재설계에서 실제로 필요해져서 `RoundContext.CcId`에 저장·노출하기 시작함 |
| `ccName` | 같은 라인의 코스 이름 |
| `hole`, `par` | `HoleStartState::Initialize` 라인 |
| `shotNo` | 1-based, `CurrentHole`이 아직 없으면(=아직 홀 시작 전) `null` |
| `shotReady` | `RoundContext.ShotReady` - SHOT_READY FSM 전이가 감지된 순간 `true`, 스윙이 시작되거나(SHOT_IN_PROGRESS) 새 홀/CC가 시작되면 다시 `false` |
| `remainingDistance`, `lie` | 가장 최근 BallSleep 결과 (`SurfaceType`이 `lie`) |

## position

`ball`은 그 홀의 첫 샷까지는 `SetTeeBallPosition`(실제 티박스 위치, 2026-09-04 추가 -
`docs/PARSING_RULES.md` 12절)이 채우고, 첫 `BALL_SLEEP` 이후로는 그 결과 위치로 대체된다 -
둘 다 GS 로그가 준 확정 값이지 추정값이 아니다. `pin`은 **현재 GS 로그에 소스가 전혀 없어
항상 `null`이다** - 추정하지 않는다(요청사항 명시).

## courseContext / playerContext

향후 코스 DB, 개인화 캐디 연동을 위한 확장 자리. v0.1엔 대응하는 GS 로그 필드가 전혀 없어
`hazards`/`ob`는 항상 빈 배열, 나머지는 전부 `null`이다 - 억지로 채우지 않는다.

## previousShot - Optional

| 필드 | 설명 |
|---|---|
| `distance`, `carry`, `ballFlight` | 직전 BallSleep의 ShotDist/Carry/BallFlights |
| `result` | `HoleOutScore`(홀 단위 스코어, 예: `"DoubleBogey"`) - 홀이 끝나야 채워지므로 대부분의 샷에서는 `null`이다. 실제로는 `UpdateShotResult(...) ShotResultType : Rough` 같은 **샷 단위** 결과 라인도 로그에서 확인했지만, 이 필드는 명시적으로 요청받은 적이 없어 새로 파싱하지 않았다(요청 범위를 넘는 파서 추가를 피함) |

이 블록 전체가 없어도(전 필드 `null`이어도) `SHOT_READY` 패킷 생성 자체는 절대 실패하지 않는다
- 라운드 첫 샷이 정확히 이 경우다.

## eventType별 채워지는 필드

7개 블록은 **모든 이벤트에서 항상 다 나온다** - 다만 그 이벤트 시점까지 확인된 값만 채워지고
나머지는 `null`이다(look-ahead 없이, 지금까지의 상태만 스냅샷).

| eventType | 원래 CaddieEventType | 특이사항 |
|---|---|---|
| `ROUND_START` | ROUND_START | CC_START 이후, 첫 HOLE_START 이전에 한 번 - `ccId`/`ccName`은 채워져 있지만 `hole`/`par`/`ball`은 아직 `null` (`docs/PARSING_RULES.md` 8절) |
| `CC_START` | CC_START | 이 시점엔 `hole`/`par`/`ball` 등이 전부 아직 `null` |
| `HOLE_START` | HOLE_START | `shotNo`는 1이지만, 아직 BallSleep도 SetTeeBallPosition도 없으니 `ball`/`remainingDistance`는 이전 홀 값 초기화로 `null` (티 위치는 이 직후, `SHOT_READY` 전에 채워짐) |
| `SHOT_READY` | SHOT_READY | **유일한 실제 조언 트리거**. 화면의 "AI 전달 예정 데이터" 패널이 이 이벤트에만 반응한다. `shotNo == 1`(그 홀의 첫 샷)이면 `ball`은 `SetTeeBallPosition`의 티 위치, 이후 샷이면 직전 `BALL_SLEEP` 결과 위치 |
| `SHOT_RESULT` | BALL_SLEEP (GS 내부 이벤트명 - 코드에서는 그대로 씀) | `shotReady`는 이 시점에 `false`(다음 SHOT_READY까지 대기) |
| `HOLE_END` | HOLE_END | `previousShot.result`가 이 직전 `UpdateHoleOutScore` 라인으로 채워져 있음 |
| `ROUND_END` | ROUND_END | 라운드가 어떻게 끝났든(정상 홀아웃/수동 종료) 발생 - 그 시점까지의 마지막 상태를 그대로 반영, 별도로 초기화되는 필드 없음. CC_START보다 먼저(연습 모드 종료) 나타날 수도 있음 - `docs/PARSING_RULES.md` 8절 |
| `PLAYER_LOGIN` | PLAYER_LOGIN | `user.userId`만 의미 있고, 라운드 정보(`currentPlay` 등)는 로그인 시점에 확인된 것만 반영(라운드 시작 전이면 대부분 `null`) |

`SHOT_IN_PROGRESS`(스윙 시작 감지)와 `SENSOR_IMPACT`(interfacedll_log/sensor_log 클럽 임팩트
마커, 선택 사항)는 패킷을 만들지 않는다 - 전자는 스윙이 이미 시작된 시점엔 그 샷에 대해 조언할
수 없다는 원칙(캐디 조언은 SHOT_READY 시점에만 의미 있음), 후자는 애초에 AI 판단에 필요한
정보가 아닌 내부 모니터링 신호이기 때문(`docs/EVENTS.md`의 SENSOR_IMPACT 절 참고). 둘 다
Timeline 표시에만 쓰인다.

## 화면에서 확인하는 방법

- **AI 전달 예정 데이터** 패널: 가장 최근 `SHOT_READY` 패킷을 사람이 보기 쉬운 요약(EVENT/USER/
  CC/HOLE/PAR/SHOT/READY/DISTANCE/LIE + BALL X/Y/Z) + Raw JSON으로 보여준다(복사 버튼 제공).
- **Real-time Event Timeline**: 어떤 이벤트든 선택하면 그 이벤트가 만든 패킷 JSON을 화면 하단
  "Packet JSON" 패널에서 바로 확인할 수 있다(SHOT_IN_PROGRESS는 패킷이 없으므로 이 패널이
  비어 있다).
- **전체 패킷 로그 (All Packets)** (하단 접기/펼치기 패널): Timeline은 최근 300개로 캡되어
  있지만, 이 패널은 세션 동안 만들어진 **모든** 패킷을 빠짐없이 순서대로 보여준다(최대
  5,000개). 하나를 클릭하면 전체 JSON을 오른쪽에서 확인할 수 있고, "전체 복사" 버튼으로 세션
  전체를 클립보드로 복사할 수도 있다.

## 설계 원칙

- **GS 분석 로직과 AI 데이터 구조는 분리되어 있다.** `RoundContext`(GS 세션의 내부 상태)와
  `GsPacket`(AI에게 보여줄 고정 스키마) 사이에는 `GsPacketBuilder` 한 곳만 존재한다.
- **로그 원문 전체를 넘기지 않는다.** 패킷에는 캐디에게 필요한 필드만 들어간다 - 클럽 선택,
  raw 센서값(스피드/백스핀/사이드스핀), interfacedll_log/sensor_log 임팩트 신호는 모두 이번
  재설계에서 패킷/파서 대상에서 완전히 제외됨(`docs/PROJECT_HANDOFF.md` 10절).
- **필드 이름은 전부 camelCase.** `System.Text.Json`의 `JsonNamingPolicy.CamelCase`로
  일괄 적용 - 필드마다 개별 `[JsonPropertyName]`을 붙이지 않는다.
- **7개 블록은 항상 다 나온다.** 값이 없으면 `null`/빈 배열일 뿐, 블록 자체가 빠지는 일은 없다
  - 소비하는 쪽(AI 엔진)이 매번 같은 모양을 기대할 수 있게.
