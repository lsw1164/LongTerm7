# 브라우저 E2E

헤드리스 Chrome을 DevTools Protocol로 직접 움직여서 화면을 확인한다. 의존 패키지는 없고 Node 22 이상과 Chrome만 있으면 된다.

- `cdp.mjs`: 최소한의 CDP 드라이버. 프로필은 임시 폴더에 만들고 끝나면 지운다.
- `run.mjs`: 시나리오. 개발용 로그인, CSV 가져오기, 코스 시작, 영어 음성 설정, 오늘 복습, 채점, 영어 문장 듣기, 카드 바로 가기, 제출 기록, 내보내기, 영→한 코스, 다크 모드, 모바일과 데스크톱 레이아웃을 확인한다.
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

스크린숏은 `tests/e2e/shots/`에 남는다(git에는 올리지 않는다). 실패하면 `99-failure.png`를 본다. 끝나면 통과한 항목 수를 찍고, 하나라도 실패하면 종료 코드 1로 끝난다.

헤드리스 Chrome은 소리를 내지 않으므로 `run.mjs`는 페이지마다 `speechSynthesis.speak`를 바꿔 읽으려던 문장을 `window.__spoken`에 모은다. 실제 소리와 음성 품질은 브라우저에서 직접 확인한다.
