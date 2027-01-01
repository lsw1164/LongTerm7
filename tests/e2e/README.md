# 브라우저 E2E

헤드리스 Chrome을 DevTools Protocol로 직접 움직여서 화면을 확인한다. 의존 패키지는 없고 Node 22 이상과 Chrome만 있으면 된다.

- `cdp.mjs`: 최소한의 CDP 드라이버. 프로필은 임시 폴더에 만들고 끝나면 지운다.
- `run.mjs`: 시나리오. 개발용 로그인, CSV 가져오기, 코스 시작, 멈추는 방법 고르기(닫기, 이번 회차까지만 예약, 복습만 남음, 예약 취소, 예약한 끝을 넘는 진도 거절, 즉시 멈추기), 복습만 남은 기간의 오늘과 영작 화면(빈 날, 보강만 있는 날, 마지막 날), 영어 음성 설정, 쓰던 문장 지우기(Esc, ✕ 버튼, 되돌리기), 오늘 복습, 채점, 영어 문장 듣기, 카드 바로 가기, 제출 기록, 내보내기, 영→한 코스, 다크 모드, 모바일과 데스크톱 레이아웃을 확인한다.
- `offline.mjs`: 오프라인 모드 시나리오 (docs/design.md D13). 서비스 워커가 켜진 publish 빌드에서 CDP로 페이지와 서비스 워커의 네트워크를 함께 끊었다 이으며, 캐시로 다시 열기, 대기열에 쌓인 제출과 채점, 상단 대기 건수, 다시 연결되면 보내기, 스낵바는 2건 이상 쌓였던 것을 다 보냈을 때만 뜨는지(온라인 제출, 오프라인 전환, 한 건 동기화에는 없음), 그 사이 삭제된 카드(영구 실패), 새벽 4시를 넘긴 어제 세트(`Date.now`를 하루 뒤로), 401 뒤 다시 로그인, 대기열이 남은 로그아웃을 확인한다. 새 버전 스낵바는 다루지 않는다.
- `reinforce-smoke.mjs`: 보강 카드 화면을 눈으로 보는 수동 스크립트. 판정은 하지 않고 값과 스크린숏만 남긴다. `run.mjs`를 돌린 DB에서, `기본동사 get` 코스의 오늘 세트에 없는 카드 하나에 어제 날짜(`StudyDate`)로 `Grade = 1`(다시), `ScheduleOffset = 28`(15일 후 칸), 새 `ClientId`(Guid)인 제출을 DB에 직접 넣은 뒤 실행한다.

## 실행

개발용 로그인이 켜진 서버(Development)가 있어야 한다. 빈 SQLite DB로 띄우는 것이 가장 간단하다.

```bash
ConnectionStrings__Default="Data Source=${TMPDIR:-/tmp}/lt7-e2e.db" \
  dotnet run --project src/LongTerm7.Server --launch-profile http   # http://localhost:5153

node tests/e2e/run.mjs
```

환경 변수:

| 이름 | 기본값 | 뜻 |
| --- | --- | --- |
| `BASE` | `http://localhost:5153` | 서버 주소 |
| `E2E_EMAIL` | (없음, 로그인 화면의 `dev@example.com`) | 개발용 로그인에 쓸 이메일 |
| `CHROME` | macOS의 Google Chrome 경로 | Chrome 실행 파일 |

시나리오는 로그인한 사용자 앞으로 코스를 만들고 제출을 남긴다. 이미 데이터가 있는 DB(예: Podman의 Postgres)에서 돌릴 때는 `E2E_EMAIL`로 새 사용자를 정한다.

```bash
BASE=http://localhost:8080 E2E_EMAIL=e2e-$(date +%s)@test.dev node tests/e2e/run.mjs
```

`offline.mjs`는 서비스 워커가 publish 빌드에만 있으므로 publish한 서버에 돌린다. 개발용 로그인은 환경 변수로 켠다. 사용자는 실행마다 새로 만든다(`offline-<시각>@test.dev`).

```bash
dotnet publish src/LongTerm7.Server -c Release -o "${TMPDIR:-/tmp}/lt7-pub"
cd "${TMPDIR:-/tmp}/lt7-pub" && Auth__DevLogin=true \
  ConnectionStrings__Default="Data Source=${TMPDIR:-/tmp}/lt7-pub.db" \
  dotnet LongTerm7.Server.dll --urls http://localhost:5154

BASE=http://localhost:5154 node tests/e2e/offline.mjs   # BASE의 기본값도 5154
```

스크린숏은 `tests/e2e/shots/`에 남는다(git에는 올리지 않는다). 실패하면 `99-failure.png`를 본다. 끝나면 통과한 항목 수를 찍고, 하나라도 실패하면 종료 코드 1로 끝난다.

헤드리스 Chrome은 소리를 내지 않으므로 `run.mjs`는 페이지마다 `speechSynthesis.speak`를 바꿔 읽으려던 문장을 `window.__spoken`에 모은다. 실제 소리와 음성 품질은 브라우저에서 직접 확인한다.
