# LongTerm7 설계

- 작성일: 2026-10-18
- 대상: 한국어를 보고 영어로 쓰는(코스에 따라 그 반대로도 쓰는) 7차 복습 영어 학습 앱
- 참고: `~/projects/review-buddy` (복습 일정 규칙), https://studianreview.com/ (영작 화면 UX)

## 0. 결정 사항과 가정

사용자가 답하지 않은 질문은 추천안을 기본값으로 삼았다. 바꾸기 쉽게 경계를 나눠 두었다.

| # | 결정 | 근거 / 바꾸는 방법 |
|---|---|---|
| D1 | Course → Day → Card (2026-10-18 사용자 확인) | Course에는 Day가 기본 100개 있고, Day마다 카드를 여러 장(최대 50) 담는다. Day마다 카드 수는 달라도 된다. 카드는 문장일 수도 단어일 수도 있다 (한국어 + 영어 + 메모). CSV 한 줄 = 카드 한 장이고 `day` 열로 Day를 정한다. 처음 이름은 Section → Day → Item이었고, `CourseDayCard` 마이그레이션이 데이터를 그대로 둔 채 이름만 바꾼다. |
| D2 | 일정은 진도(N) | review-buddy와 같은 규칙. 공부한 날에만 진도가 1 오른다. |
| D3 | 마지막 Day를 지나면 2회차로 순환 | 한 회차는 카드가 있는 마지막 Day까지다 (`DayCount`). Day 수(`DayCapacity`)가 아니다. Day가 100개 다 차 있으면 진도 101 = 2회차 Day 1. |
| D4 | Course는 사용자마다 따로 가진다 | 공유 콘텐츠는 범위 밖. |
| D5 | "복습 완료" = 제출 | 자동 채점이 없다. 제출하면 추천 답안을 보여주고 스스로 비교한다 (studianreview도 같다). |
| D6 | 집 서버(항상 켜 둔 Mac) + Tailscale Funnel (2026-10-19 사용자 결정) | `compose.yaml`의 컨테이너(서버 + Postgres)를 그 Mac에서 그대로 돌리고 `compose.home.yaml`로 tailscale을 더한다. 주소는 `https://longterm7.<tailnet>.ts.net`이고, 누구나 Google 계정으로 가입할 수 있다. 사용자에게 도메인이 없어서 처음 요구의 Cloudflare 대신 Tailscale을 골랐다. 도메인이 생기면 Cloudflare Tunnel로 바꿀 수 있다 (커밋 `de05d6f`). Cloudflare D1은 Postgres로 대신한다 (D7). 2026-10-18에는 인프라를 보류하고 로컬 Podman으로만 돌렸다. |
| D7 | DB는 EF Core | SQLite(기본)와 Postgres를 `Database:Provider`로 고른다. 마이그레이션은 provider마다 따로 둔다. Cloudflare D1은 EF provider가 없어 범위에서 뺀다. |
| D8 | 인증은 서버가 처리하는 Google OIDC (BFF) | 서버의 `AddOpenIdConnect` + 쿠키. 토큰은 브라우저로 가지 않는다. Data Protection 키는 DB에 둔다. 실제 Google 계정으로 확인하는 일은 미루고, 당분간 개발용 로그인으로 쓴다 (2026-10-18 사용자 결정). |
| D9 | 출제 방향은 코스마다 사용자가 고른다 (2026-10-18 사용자 결정) | 한→영(기본)과 영→한. 카드의 `korean`, `english`는 방향과 상관없이 그대로이고, 방향은 무엇을 문제로 보여 주고 무엇을 추천 답안으로 줄지만 정한다. |
| D10 | 카드마다 스스로 채점하고, 7차를 마쳐도 애매한 카드는 보강으로 더 본다 (2026-10-18 사용자 결정) | 채점은 Anki처럼 4단계(다시, 어려움, 보통, 쉬움). 7차의 마지막 칸(15일 후)에서 다시나 어려움이면 보강에 들어간다. 7차 일정과 진도는 그대로 두고, 7차 도중의 채점은 일정에 영향을 주지 않는다. |
| D11 | 보강은 달력 날짜 기준이라 쉬면 쌓인다 (2026-10-18 사용자 결정) | 쉬는 동안에도 잊기 때문이다. 쌓인 카드는 코스마다 하루 20장까지, 간격에 비해 많이 밀린 순서로 보여 준다. 새 Day를 배우는 7차 일정은 지금처럼 진도 기준이라 쌓이지 않는다. |
| D12 | 영어 음성은 브라우저 내장 음성(Web Speech API)으로 읽는다 (2026-10-23 사용자 결정) | 서버, DB, API 키가 필요 없다. 품질은 기기마다 달라서 설정에서 음성을 고른다. 한→영은 답을 낸 뒤에만 들려준다: 먼저 써 본 뒤 듣는 순서여야 떠올리기가 받아쓰기로 바뀌지 않는다 (Kang et al. 2013). 기기 음성이 부족하면 서버 TTS로 바꿀 수 있다. 음성은 모두 `BrowserInterop`의 음성 메서드(지원 여부, 읽기, 멈추기, 설정 읽기/쓰기, iOS 첫 재생 준비)와 `js/app.js`를 거치므로, 바꿀 때는 이 묶음과 설정 화면의 음성 목록을 함께 바꾼다. |
| D13 | 오프라인 모드는 학습일 안에서만 지원한다 (2026-11-04 사용자 결정) | 휴대폰에서 잠깐 끊기거나 몇 시간 오프라인이어도 오늘 세트를 이어서 푼다. 오늘 세트는 학습일 동안 바뀌지 않으므로(오늘 제출은 진도에 세지 않고, 보강 목록은 어제까지의 채점으로 정한다) 온라인일 때 받아 둔 세트로 풀 수 있다. 오늘 세트에는 추천 답안이 함께 오고, 화면은 제출한 뒤에만 연다 (D5). 앱 파일과 `/api` GET 응답은 서비스 워커(PWA)가 캐시한다 (네트워크 우선, 실패하면 캐시). 온라인이면 오늘 화면을 열 때 오늘 세트, 그 카드들의 최근 제출, 코스 목록, 설정을 미리 받는다. 코스의 카드 전체와 편집, CSV, 설정 저장은 온라인에서만 된다. 보내지 못한 제출과 채점은 이 기기의 localStorage(`lt7.queue`)에 쌓았다가 `POST /api/sync`로 보낸다. 서버는 제출과 채점을 이 경로로만 받는다. 제출마다 클라이언트가 만든 id, 제출 시각, 7차 칸 offset을 함께 보내서, 다시 보내도 한 번만 저장된다. 학습일은 서버가 제출 시각으로 구한다. 제출은 추가만 되고 채점은 마지막 값이 이기므로 기기 사이에 충돌이 없다 (Google Docs의 낙관적 적용과 작업 대기열에서 병합(OT)을 뺀 꼴). 화면은 서버를 기다리지 않고 바로 바뀌고, 동기화는 뒤에서 돈다. 상단 막대에 대기 건수를 보인다. 스낵바는 2건 이상 쌓였던 대기열을 다 보냈을 때만 띄우고, 오프라인이 되거나 다시 연결된 것은 알리지 않는다 (2026-11-04 사용자 결정: 상태가 바뀔 때마다 띄우면 소음이다). 새 날의 세트를 받기 전에 대기열을 먼저 비운다. 기기는 학습일만 계산한다 (`LongTerm7.Domain`의 `StudyClock`). 학습일을 넘긴 오프라인(다음 날 세트를 기기에서 계산)은 범위 밖이다. 늦게 온 제출의 학습일이 기준일보다 앞서고 그날 그 코스에 다른 제출이 없으면 기준 진도를 1 올린다. 폰트(Pretendard)는 오프라인에서도 보이도록 앱 안에 둔다. 오프라인인 채로 새벽 4시를 넘기면 어제 세트를 계속 풀 수 있다. 그 제출은 실제 시각대로 오늘 학습일에 저장하고 7차 칸 offset은 비우며(보강 진입에 쓰지 않는다), 화면에 어제 세트라고 알린다. 동기화가 401이면 대기열을 둔 채 로그인을 요구하고, 다시 로그인하면 이어서 보낸다. 대기열이 남은 채 로그아웃하면 보내고 나갈지 버리고 나갈지 고르게 한다. 401을 뺀 4xx(예: 그 사이 카드가 삭제됨)는 영구 실패로 보고 그 항목을 대기열에서 빼며 스낵바로 알린다. 5xx와 네트워크 오류만 30초, 1분, 2분 간격으로 다시 보낸다. 브라우저가 다시 연결되면 기다리지 않고 바로 보내며, 그게 실패하면 2초 뒤 한 번 더 보낸다 (online 이벤트가 요청이 실제로 나가기 조금 전에 올 수 있다). 옛 앱과의 호환은 두지 않는다. 새 버전이 준비되면 스낵바로 알리고, 쓰던 답을 지키려고 사용자가 새로고침을 누를 때만 바꾼다. |

## 1. 용어

- **Course (코스)**: 큰 학습 묶음 (교재 하나). 예: "기본동사100 SmallTalk". Day를 `DayCapacity`개(기본 100, 최대 1000) 담는다.
- **Day**: 코스 안에서 하루에 새로 배우는 분량. 번호는 1..`DayCapacity`이고, Day마다 카드를 최대 50장 담는다.
  - `DayCount` = 카드가 있는 마지막 Day 번호. 한 회차의 길이다. 중간에 빈 Day가 있으면 그 슬롯은 0/0으로 나온다.
  - 오늘 할 전체 분량은 Day 하나가 아니라 **오늘 세트**다 (새 Day + 복습 Day 최대 6개, §2.2).
- **Card (카드, 세는 단위 "장")**: Day를 이루는 문장 또는 단어 하나. 한국어(`Korean`), 영어(`English`), 메모(`Note`). `Day`와 Day 안 순서 `Position`(1..n, 빈틈 없음)을 가진다.
- **출제 방향 (`Direction`)**: 코스 설정. `KoreanToEnglish`(한→영, 기본)는 한국어를 보여 주고 영어를 쓴다. `EnglishToKorean`(영→한)은 반대다. JSON에는 이름 문자열로 나간다.
- **진행 중 코스**: 사용자가 "진행"을 켠 코스. 오늘 복습 화면에 나온다.
- **멈춤 예약 (`StopAfterRound`, `StopPlan`)**: 이번 회차 끝까지 하고 멈추기 (§2.6). 즉시 멈추기와 달리 예약한 회차의 마지막 Day와 그 복습까지 마친 뒤 자동으로 멈춘다.
  - **복습만 남음 (`ReviewOnly`)**: 예약한 회차의 마지막 새 Day를 지나 새 Day 없이 복습만 나오는 기간.
- **진도 (Progress, N)**: 진행 중 코스가 지금까지 나아간 날 수. 1부터 시작하고 회차가 넘어가도 계속 커진다 (예: 101).
  - API의 `CourseDto.Progress`, `TodayCourseDto.Progress`, `SetProgressRequest.Progress`, `ActivateCourseRequest.StartProgress`가 진도다.
  - `CourseDto.Day`/`Round`, `TodayCourseDto.Day`/`Round`는 진도를 한 회차 안의 Day와 회차로 나눈 값이다. 카드가 아직 없으면 1회차 Day N으로 본다. 복습만 남았으면 예약한 회차의 마지막 Day다.
  - `SlotDto.Day`, `StudyCardDto.Day`, `CardDto.Day`도 한 회차 안의 Day(1..DayCount)다.
- **Submission (제출)**: 사용자가 카드에 제출한 답. 추천 답안을 본 뒤 매긴 **채점(Grade)**을 함께 가진다: 다시(Again), 어려움(Hard), 보통(Good), 쉬움(Easy).
- **Draft (작성 중인 문장)**: 입력창에 쓰고 있고 아직 제출하지 않은 문장. 제출해야 Submission이 된다.
  - **Clear Draft (지우기)**: Draft를 비우는 일. 이미 낸 Submission은 건드리지 않는다. 답을 닫고 새로 쓰는 "다시 쓰기"와는 다른 말이다.
- **보강 (Reinforce)**: 7차를 마쳤는데도 확실하지 않은 카드를 카드 단위로 더 보는 복습 (§2.5).
- **오프라인 모드 (Offline mode)**: 서버에 닿지 않아도 오늘 세트를 이어서 푸는 상태. 온라인일 때 받아 둔 오늘 세트로 풀고, 제출과 채점은 서버에 닿을 때까지 기기에 남는다. 배포 문서의 "로컬 모드"(tailscale 없이 띄우는 운영 방식)와는 다른 말이다.
- **동기화 (Sync)**: 오프라인 모드에서 기기에 남은 제출과 채점을 서버로 보내는 일.

## 2. 일정 규칙 (LongTerm7.Domain)

### 2.1 학습일 (StudyDate)

- 사용자 시간대(기본 `Asia/Seoul`)에서 `RolloverHour`(기본 4)시간을 뺀 날짜. 새벽 4시 전에 한 공부는 전날로 센다.
- 서버가 제출 시각(`SubmittedAt`)으로 계산해서 `Submission.StudyDate`(`YYYY-MM-DD`)에 저장한다. 그래서 오프라인에서 낸 제출이 늦게 와도 쓴 날로 센다 (D13).
- 기기 시계가 서버보다 빠르면 제출 시각을 서버의 지금으로 당긴다. 아직 오지 않은 학습일에 저장되지 않게 하려는 것이다.

### 2.2 오늘 세트 (Schedule)

- `OFFSETS = [0, 1, 2, 3, 6, 13, 28]`
- `LABELS = ["0일차", "1일차", "2일차", "3일차", "3일 후", "7일 후", "15일 후"]`
- 슬롯마다 `x = N − offset` (N은 진도).
  - `x < 1`이면 그 슬롯은 없다 (1회차 초반).
  - `day = ((x − 1) mod DayCount) + 1`, `round = floor((x − 1) / DayCount) + 1`.
- 같은 day가 두 번 나오면 (DayCount가 작을 때) 앞 슬롯만 남긴다.
- `DayCount`는 카드가 있는 마지막 Day 번호다. `DayCount = 0`이면 슬롯이 없다.
- 슬롯 간격(0, 1, 2, 3, 6, 13, 28)은 달력 날짜가 아니라 진도(공부한 날 수) 기준이다. 쉬는 날에는 진도가 오르지 않으므로 복습도 함께 밀린다.

DayCount = 100일 때 (review-buddy §3.1과 같다):

| 진도 N | day |
|---|---|
| 96 | 96, 95, 94, 93, 90, 83, 68 |
| 100 | 100, 99, 98, 97, 94, 87, 72 |
| 110 | 10, 9, 8, 7, 4, 97, 82 |
| 101 | 1, 100, 99, 98, 95, 88, 73 |
| 5 | 5, 4, 3, 2 |
| 3 | 3, 2, 1 |

### 2.3 진도 진행 (기준점)

- 진행 중 코스는 기준점 `{AnchorProgress, AnchorDate}`를 가진다.
- 오늘의 진도 = `AnchorProgress` + (`AnchorDate` ≤ d < 오늘인 학습일 d 가운데 그 코스에 제출이 있는 날의 수).
  - 오늘 제출은 세지 않는다. 그래서 오늘 공부해도 오늘의 진도는 바뀌지 않는다.
  - 쉬는 날에는 진도가 오르지 않는다.
- 계산이 끝나면 기준점을 `{진도, 오늘}`로 다시 저장한다. 그 뒤로는 오래된 제출을 다시 셀 필요가 없다.
- 진행을 켜면 기준점은 `{시작 진도(기본 1), 오늘}`이다.
- 사용자가 진도를 직접 고치면 기준점은 `{입력값, 오늘}`이다.
- 늦게 온 제출 (D13): 학습일 d가 `AnchorDate`보다 앞서고 그날 그 코스에 다른 제출이 없으면 `AnchorProgress`를 1 올린다. 기준점을 옮길 때 그날을 세지 못하고 지나갔기 때문이다. 같은 제출을 다시 보낸 것은 세지 않는다.

### 2.4 오늘 완료

- 슬롯의 Day에 속한 카드마다 오늘 학습일의 Submission이 하나 이상 있으면 그 카드는 오늘 완료다. 채점은 완료 조건이 아니다 (넘어갈 때 체크된 채점, 기본 보통이 함께 남는다).
- 슬롯의 `Done`은 완료한 카드 수, `Total`은 Day의 카드 수다.
- 진도는 그날 그 코스에 제출이 하나라도 있으면 오른다. 보강 카드만 풀어도 공부한 날이다.

### 2.5 채점과 보강 (Reinforcement)

- 제출에는 그 카드가 그날 7차 세트의 어느 칸에 있었는지(`ScheduleOffset`, 0..28)가 함께 온다. 기기가 받아 둔 오늘 세트에서 읽어 보내고(D13), 서버는 그대로 저장한다. 세트 밖(보강)이거나 어제 세트에서 냈으면 null이다.
- 채점은 제출마다 하나다. 같은 제출(`ClientId`)을 채점과 함께 다시 보내서 바꾼다. 마지막에 온 채점이 이긴다. 같은 학습일에 여러 번 채점했으면 그날의 마지막 채점만 센다.
- 보강 상태는 저장하지 않는다. 카드의 채점 기록을 처음부터 따라가서 구한다 (`Reinforcement.Replay`). 그래서 채점을 바꿔도 되돌릴 것이 없다.
- 간격(일): `[1, 3, 7, 14, 30]`.
- 들어오기: 보강 밖의 카드가 15일 후 칸(offset 28)에서
  - 다시 → 1일 간격으로 시작, 어려움 → 3일 간격으로 시작.
  - 보통, 쉬움이면 들어오지 않는다. 다른 칸의 채점도 들어오는 데 쓰지 않는다.
- 보강 중에 다시 봤을 때 (학습일 d, 마지막으로 본 날 L):
  - 다시 → 1일 간격. 어려움 → 같은 간격. 보통 → 한 칸 위. 쉬움 → 두 칸 위.
  - 늦게 봤으면 지난 날 수(d − L) 이하인 가장 긴 간격까지는 인정하고 거기서 올라간다. 예: 3일 간격인데 10일 뒤에 보통 → 7일까지 인정, 다음은 14일.
  - 30일 간격을 넘어서면 보강을 마친다. 나중에 2회차의 15일 후 칸에서 다시 들어올 수 있다.
  - 2회차 7차 세트에서 본 것도 보강 복습으로 센다.
- 오늘의 보강 목록 (학습일 T):
  - T 전날까지의 채점으로 구한 상태에서 다음 날짜가 T 이하인 카드. 그래서 오늘 채점해도 목록은 하루 동안 그대로이고, 채점한 카드는 완료로 센다.
  - 오늘 7차 세트에 이미 있는 카드는 뺀다.
  - 순서: (T − L) / 간격이 큰 것부터, 그다음 다음 날짜, Day, Position 순.
  - 코스마다 하루 `MaxReinforcePerDay`(20)장까지. 넘는 수는 `ReinforceBacklog`로 알려 주고 다음 날로 넘긴다.
- 한계: Day가 28개 이하인 코스는 같은 Day가 앞 칸과 겹쳐 15일 후 칸이 빠질 수 있다. 그런 날에는 보강에 들어오지 않는다.
- 채점과 offset이 없는 예전 제출은 보강에 쓰지 않는다.

### 2.6 멈춤 예약

- 진행을 멈추는 방법은 둘이다. **즉시 멈추기**는 바로 진행을 끄고, **이번 회차 끝까지 하고 멈추기**는 멈춤을 예약한다.
- 예약은 "몇 회차까지"(`StopAfterRound`)로 저장한다. 끝나는 진도는 저장하지 않고 늘 계산하므로, 예약한 뒤 `DayCount`가 바뀌면 끝도 따라 바뀐다.
  - 마지막 새 Day의 진도 = `StopAfterRound` × `DayCount`.
  - 마지막 복습의 진도 = 그 값 + 28 (가장 큰 offset). 마지막 Day까지 모두 "15일 후" 복습을 받는다.
  - 남은 공부일 수(`DaysLeft`) = 마지막 복습의 진도 − 진도 + 1 (오늘 포함). 쉰 날에는 진도가 오르지 않으므로 끝도 밀린다.
- 오늘 세트에서 마지막 새 Day를 넘는 칸(`x` > 마지막 새 Day의 진도)은 뺀다. 나머지 규칙과 보강은 그대로다.
- `DayCount` 100, 1회차 예약: 진도 100까지 새 Day가 나오고, 101~128은 복습만 나오며, 129가 되면 멈춘다.
- 자동 멈춤은 별도 작업 없이 오늘의 진도를 구할 때 처리한다. 마지막 복습의 진도를 넘었으면 진행을 끄고 예약을 지운다. 늦게 온 제출이 기준 진도를 올릴 수 있으므로 기준점이 이미 오늘이어도 확인한다.
- 예약은 지금 회차로 한다. 이미 예약했으면 아무것도 바꾸지 않는다. 복습만 남은 기간의 진도로 회차를 다시 구하면 다음 회차가 되기 때문이다.
- 진행 시작과 즉시 멈추기는 예약을 지운다. 진도 바꾸기는 예약을 그대로 둔다. 마지막 복습의 진도를 넘는 값으로는 바꿀 수 없고, 예약을 먼저 취소하라고 안내한다.
- 예약은 멈추기 전에 언제든 취소할 수 있다.
  - 마지막 새 Day까지는 예약만 지운다. 진도는 그대로이고, 마지막 Day 뒤에 다음 회차 Day 1이 나온다.
  - 복습만 남은 기간에는 기준점도 다음 회차 Day 1(마지막 새 Day의 진도 + 1, 오늘)로 옮긴다. 그대로 두면 복습만 한 날만큼 다음 회차의 앞쪽 Day를 건너뛴다. 진도가 뒤로 가므로 일부 복습이 한 번 더 나오는 것은 받아들인다.
  - 예약이 없거나 이미 멈춘 코스면 아무것도 바꾸지 않는다.
- 카드를 모두 지워 `DayCount`가 0이면 끝을 알 수 없으므로 멈추지 않는다.

## 3. 데이터 모델 (EF Core)

| 테이블 | 열 |
|---|---|
| Users | Id, Subject (unique, `google:{sub}` 또는 개발용 `dev:{email}`), Email, Name, PictureUrl, TimeZone, RolloverHour, CreatedAt |
| Courses | Id, UserId → Users, Name, DayCapacity, Direction (int, 0 = 한→영), IsActive, AnchorProgress?, AnchorDate?, StopAfterRound? (멈춤 예약, 없으면 null), SortOrder, CreatedAt, UpdatedAt |
| Cards | Id, CourseId → Courses (cascade), Day, Position (Day 안 순서), Korean, English, Note?, CreatedAt, UpdatedAt. index (CourseId, Day, Position). 순서를 다시 매기는 동안 잠깐 겹칠 수 있어서 unique로 두지 않는다 |
| Submissions | Id, ClientId (기기가 만든 Guid), UserId, CardId → Cards (cascade), CourseId, Text, SubmittedAt, StudyDate, Grade? (1 다시..4 쉬움), ScheduleOffset? (제출한 날의 7차 칸). index (CardId, Id), (CourseId, StudyDate), unique (UserId, ClientId) |
| DataProtectionKeys | EF Core Data Protection 기본 테이블 |

- id는 `long`, 날짜는 `string`(YYYY-MM-DD), 시각은 UTC `DateTime`이다. Postgres로 옮겨도 그대로 쓰기 위해서다.
- 코스 이름은 사용자 안에서 unique다. 여러 코스를 한 번에 import할 때 이름으로 찾는다.

## 4. CSV

- 인코딩은 UTF-8이다. export하면 BOM을 붙여서 Excel에서도 열린다. 줄바꿈은 CRLF이고 RFC 4180 따옴표 규칙을 따른다.
- 첫 줄은 헤더다. 열 이름은 대소문자를 가리지 않고, 순서는 자유다.
- 열은 출제 방향과 상관없이 늘 `korean`, `english`다.
- **코스 하나**: `day,korean,english,note`
  - `korean`과 `english`는 필수다.
  - `day`는 카드가 들어갈 Day 번호다. 같은 Day 안의 순서는 파일에 나온 순서다.
  - `day`가 빈 행은 한 행이 Day 하나가 되어 마지막 Day 뒤에 차례로 붙는다. 마지막 Day는 파일의 가장 큰 `day`이고, append면 기존 카드의 마지막 Day도 함께 본다.
- **여러 코스**: `course,day,korean,english,note`
  - `course`는 필수다. 같은 이름의 코스가 없으면 새로 만든다. 새 코스의 Day 수는 100과 파일의 마지막 Day 가운데 큰 값이다.
  - 예전 헤더 `section`도 `course`로 읽는다 (둘 다 있으면 `course`).
- import 모드 (Day마다 따로 적용한다):
  - `append`(기본): 그 Day의 기존 카드 뒤에 붙인다.
  - `replace`: Day d의 i번째 행이 Day d의 기존 i번째 카드를 고친다. 그래서 그 카드의 제출 기록이 남는다. 남는 기존 카드는 지우고, 모자라면 새로 만든다. 파일에 없는 Day의 카드는 지운다.
- `day`가 Day 수(`DayCapacity`)를 넘거나 한 Day의 카드가 50장을 넘으면, 아무것도 바꾸지 않고 400을 돌려준다. 행 번호가 붙은 오류 목록도 같은 방식으로 돌려준다.
- 예전 형식(`position` 열)은 읽지 않는다. `position` 열은 무시되어 한 행이 Day 하나가 된다.

## 5. API 계약 (`/api`, JSON camelCase)

DTO는 `LongTerm7.Shared`에 있다. 로그인하지 않았으면 401을 돌려주고, 클라이언트는 로그인 화면을 보여준다.

### 인증

| Method | Path | 설명 |
|---|---|---|
| GET | `/api/auth/login?returnUrl=/` | Google로 리디렉트 (브라우저 이동) |
| GET | `/signin-oidc` | OIDC 콜백 (미들웨어가 처리) |
| POST | `/api/auth/logout` | 쿠키 삭제, 204 |
| GET | `/api/auth/me` | `MeDto` 또는 401 |
| POST | `/api/auth/dev-login` | **Development 환경 전용**. `DevLoginRequest` → 쿠키 발급, 204 |
| GET | `/api/auth/providers` | `AuthProvidersDto` (`google`, `dev` 사용 가능 여부) |
| PUT | `/api/me/settings` | `UpdateSettingsRequest` → `MeDto` |

### Course

| Method | Path | 요청 → 응답 |
|---|---|---|
| GET | `/api/courses` | → `CourseDto[]` (SortOrder, Id 순) |
| POST | `/api/courses` | `UpsertCourseRequest` → 201 `CourseDto`. `direction`을 빼면 한→영 |
| GET | `/api/courses/{id}` | → `CourseDto` |
| PUT | `/api/courses/{id}` | `UpsertCourseRequest` → `CourseDto` |
| DELETE | `/api/courses/{id}` | → 204 |
| POST | `/api/courses/{id}/activate` | `ActivateCourseRequest` → `CourseDto` |
| POST | `/api/courses/{id}/deactivate` | → `CourseDto`. 즉시 멈추기. 멈춤 예약도 지운다 |
| POST | `/api/courses/{id}/stop-after-round` | → `CourseDto`. 이번 회차 끝까지 하고 멈추기 (§2.6). 이미 예약했으면 그대로 둔다. 진행 중이 아니거나 카드가 없으면 400 |
| DELETE | `/api/courses/{id}/stop-after-round` | → `CourseDto`. 멈춤 예약 취소 (§2.6). 복습만 남았으면 진도를 다음 회차 Day 1로 옮긴다. 예약이 없으면 그대로 둔다 |
| PUT | `/api/courses/{id}/progress` | `SetProgressRequest` → `CourseDto` (오늘의 진도를 바꾼다). 예약한 끝을 넘는 진도면 400 |

- `CourseDto.StopPlan`과 `TodayCourseDto.StopPlan`은 멈춤 예약이다: `afterRound`(예약한 회차), `reviewOnly`(복습만 남았는지), `daysLeft`(오늘을 포함해 남은 공부일 수). 예약이 없으면 null이고, 이 값이 없는 예전 캐시 응답도 null로 읽는다.

### Card

| Method | Path | 요청 → 응답 |
|---|---|---|
| GET | `/api/courses/{id}/cards` | → `CardDto[]` (Day, Position 순) |
| POST | `/api/courses/{id}/cards` | `UpsertCardRequest` → 201 `CardDto`. `day`가 없으면 마지막 Day 다음에 새 Day를 만든다. Day 수를 넘거나 그 Day가 가득 차면 400 |
| GET | `/api/cards/{id}` | → `CardDto` |
| PUT | `/api/cards/{id}` | `UpsertCardRequest` → `CardDto`. `day`를 바꾸면 그 Day의 맨 뒤로 옮긴다 |
| DELETE | `/api/cards/{id}` | → 204 |

### 오늘 복습과 제출

| Method | Path | 요청 → 응답 |
|---|---|---|
| GET | `/api/today` | → `TodayDto` (진행 중 코스 전부. 멈춤 예약이 끝나 방금 멈춘 코스는 빠진다) |
| GET | `/api/courses/{id}/today` | → `TodayCourseDto` (오늘 세트 카드 포함. `prompt`는 출제 방향에 따른 문제 쪽, `answer`는 추천 답안). 진행 중이 아니면 400 |
| POST | `/api/sync` | `SyncRequest` → `SubmissionDto`. 제출 하나와 그 채점 (D13). 제출과 채점은 이 경로로만 받는다 |
| GET | `/api/cards/{id}/submissions?before={id}&limit=10` | → `SubmissionPageDto`. 최신순. `nextBefore`가 null이면 끝이다 |

- `SyncRequest`는 `clientId`(기기가 만든 Guid), `cardId`, `text`, `submittedAt`, `scheduleOffset`(7차 칸, 없으면 null), `grade`(`Again`, `Hard`, `Good`, `Easy`, 없으면 null)다.
  - 같은 `clientId`가 이미 있으면 제출은 그대로 두고 `grade`만 바꾼다. `grade`가 null이면 아무것도 바꾸지 않는다. 그래서 몇 번을 다시 보내도 한 번만 저장된다.
  - 학습일은 `submittedAt`으로 구한다 (§2.1). 늦게 온 제출은 기준 진도를 고칠 수 있다 (§2.3).
  - 카드가 없거나 남의 카드면 404, 내용이 비었거나 2000자를 넘거나 값이 틀리면 400이다. 클라이언트는 401을 뺀 4xx를 다시 보내도 안 되는 영구 실패로 본다.
- `SubmissionDto.clientId`는 그 제출을 만든 기기가 붙인 id다. 지난 제출의 채점을 바꿀 때 이 id로 다시 보낸다.

- `TodayCourseDto.Done`/`Total`은 7차 세트만 센다. 보강은 `ReinforceDone`/`ReinforceTotal`/`ReinforceBacklog`로 따로 준다.
- `TodayCourseDto.Cards`는 7차 카드 다음에 보강 카드(`reinforce: true`, `slotLabel: "보강"`)가 온다.
- `TodayCourseDto.Today`는 그 세트의 학습일이다. 기기는 지금 학습일과 비교해서 어제 세트인지 안다 (D13).
- `StudyCardDto.Answer`는 추천 답안이다. 오프라인에서도 풀 수 있게 미리 오지만, 화면은 제출한 뒤에만 보여 준다 (D5).
- `StudyCardDto.Offset`은 그 카드가 들어 있는 7차 칸의 offset이다. 제출할 때 `SyncRequest.ScheduleOffset`으로 그대로 보낸다. 보강 카드는 null이다.

### CSV

| Method | Path | 요청 → 응답 |
|---|---|---|
| GET | `/api/courses/{id}/export` | → `text/csv` 파일 |
| POST | `/api/courses/{id}/import?mode=append\|replace` | 본문 `text/csv` → `ImportResultDto` |
| GET | `/api/export?courseIds=1,2` | → `text/csv` (`course` 열 포함). `courseIds`가 없으면 전부 |
| POST | `/api/import?mode=append\|replace` | 본문 `text/csv` (`course` 열 필수) → `ImportResultDto` |

오류는 `ProblemDetails`(400/404)로 돌려준다. CSV 오류는 `ImportResultDto.Errors`에 담아 400으로 돌려준다.

## 6. 화면 (LongTerm7.Client, Blazor WebAssembly)

studianreview의 영작 흐름을 따른다.

- **로그인**: "Google로 로그인" 버튼. Development 환경이면 "개발용 로그인"도 보인다.
- **오늘 (`/`)**: 맨 위에 오늘 전체 진행(모든 코스의 7차 + 보강 합계)이 있고, 그 아래 진행 중 코스마다 카드 하나.
  - 카드에는 이름, `DAY 096`(회차가 2 이상이면 "2회차" 배지), 슬롯 칩 7개(라벨, Day, done/total), 진행률이 나온다. 영→한 코스에는 "영→한" 표시가 붙는다.
  - "시작" 버튼은 그 코스의 남은 카드부터 시작한다. 맨 위 "다음 ▶" 버튼은 전체에서 남은 첫 카드로 간다.
- **영작 (`/study/{courseId}`)**
  - 안내문("아래 예문을 영어로 작성해보세요." 또는 영→한이면 "아래 문장을 한국어로 작성해보세요."), 문제, 진행도("3 / 7"), 입력창(Enter 제출, Shift+Enter 줄바꿈)이 나온다.
    - 조합 중(한글, 모바일 키보드의 단어 입력)에 누른 Enter도 줄바꿈을 넣지 않고 제출한다.
    - Clear Draft: 답을 내기 전에 입력창에서 Esc를 누르거나 "제출 문장" 옆 ✕ 버튼을 누르면 쓰던 문장을 지운다 (2026-11-11 사용자 결정).
      - 확인 없이 바로 지우고, Ctrl/Cmd+Z로 되살린다. 포커스는 입력창에 남는다. "내용을 입력해 주세요." 같은 입력 안내도 같이 사라진다.
      - ✕ 버튼은 쓴 글자가 있을 때만 보인다. Esc는 입력창 안에서만 듣고, 조합 중의 Esc는 조합 취소로 둔다.
      - 답이 열린 뒤에는 없다. 그때 새로 쓰려면 "다시 쓰기"를 쓴다.
  - 제출하면 "추천 답안", "제출 문장", "지난 제출 문장"이 나온다. 지난 제출 문장은 최근 10개부터 보여주고, 스크롤을 내리면 10개씩 더 불러온다.
  - 답을 본 뒤 채점 버튼 4개(다시 1, 어려움 2, 보통 3, 쉬움 4)로 채점한다. 잘못 눌러도 바로 넘어가지 않게 두 단계다 (2026-10-20 사용자 결정).
    - 버튼이나 숫자 키를 한 번 누르면 체크만 한다. 같은 것을 연달아 한 번 더 누르면 그 채점으로 넘어간다.
    - Enter, →, "다음 문제" 버튼은 체크된 채점으로 넘어간다. 답이 열리면 보통이 체크되어 있다.
    - 돌아온 카드에서는 매겼던 채점이 체크되어 있다. 그대로 넘어가면 저장하지 않고, 다른 채점으로 넘어가면 바뀐다.
  - 오늘 카드 목록(칸별, 보강 포함, 완료 표시)에서 아무 카드나 바로 고를 수 있다. 다음 문제는 목록 순서를 따르므로, 앞 카드로 돌아가 차례로 다시 풀 수 있다. 다 끝나면 완료 화면을 보여준다.
  - 문제마다 주소가 다르다: `/study/{courseId}?card={cardId}`, 완료 화면은 `?done=1`. 그래서 뒤로 가기, 앞으로 가기, 새로고침이 된다.
    - `?card` 없이 들어오면 남은 첫 문제로 주소를 바꾼다 (history를 쌓지 않는다).
    - 이미 답한 문제로 돌아가면 마지막 제출 문장, 추천 답안, 지난 제출 문장을 보여준다. "다시 쓰기"로 새로 쓸 수 있다.
    - 완료 화면의 "처음부터 다시"는 목록의 첫 카드부터 차례로 다시 본다 (`&review=1`이 붙는다).
  - 영어 문장 듣기 (D12): 영어 쪽 문장의 복사 아이콘 옆에 스피커 아이콘이 있다. 입력창 밖에서 누른 R 키도 같다.
    - 한→영은 답이 열린 뒤 추천 답안에만 있다. 답을 쓰기 전에는 영어 답을 들려주지 않는다. 영→한은 문제가 영어이므로 문제에 있다.
    - 설정에서 자동 재생을 켜면 답을 낼 때 영어 추천 답안을 바로 읽는다. 다른 카드로 넘어가거나 "다시 쓰기"를 누르면 읽던 문장을 끊는다.
    - 한→영 코스의 새 Day(0일차 칸) 카드는 추천 답안 아래에 "들은 뒤 한 번 소리 내어 따라 말해 보세요 (선택)."가 나온다.
    - 음성을 지원하지 않는 브라우저에서는 스피커 아이콘, R 안내, 따라 말하기 안내가 나오지 않는다.
    - 자동으로 고르는 음성은 Apple의 장난 음성(Albert 등)을 뺀다. 시스템 음성이 영어가 아닌 Mac의 Chrome에서는 영어 음성이 이름순으로 와서 그런 음성이 맨 앞에 온다.
- **코스 목록 (`/courses`)**: 추가(이름, Day 수, 출제 방향), 진행 켜기/끄기, 여러 코스 CSV 내보내기/가져오기.
  - "진행 멈추기"를 누르면 그 자리에서 "즉시 멈추기 / 이번 회차 끝까지 하고 멈추기 / 닫기"가 설명과 함께 펼쳐진다 (§2.6, `StopPicker`). 코스 상세도 같은 것을 쓴다. 예약한 뒤에는 "즉시 멈추기 / 예약 취소 / 닫기"다.
  - 예약한 코스는 `진행 중, 오늘 DAY 093 (2회차) · 이번 회차까지만`, 새 Day가 끝나면 `복습만 남음 · 28일`로 나온다.
- **코스 상세 (`/courses/{id}`)**: 설정(이름, Day 수, 출제 방향, 오늘 진도), Day별로 묶은 카드 목록(추가/수정/삭제, Day 사이 옮기기), CSV 내보내기/가져오기(append/replace).
- **카드 기록 (`/cards/{id}`)**: 카드 내용과 제출 기록 (무한 스크롤). 제출마다 채점이 표시된다.
- **설정 (`/settings`)**: 학습일 기준(시간대, 하루가 바뀌는 시각)은 서버에 저장한다. 영어 음성(음성, 속도 보통/느리게, 자동 재생, 들어 보기)은 이 기기의 localStorage(`lt7.tts.voice`, `lt7.tts.rate`, `lt7.tts.auto`)에 저장하고 바꾸면 바로 적용한다. 자동 재생은 기본으로 꺼져 있다.
- **공통**
  - 상단 막대와 로그인 화면에 테마 아이콘 3개(시스템, 라이트, 다크)가 있다.
    - 기본은 시스템 설정을 따른다. 고른 값은 이 기기의 localStorage(`lt7.theme`)에 저장한다.
    - `js/theme.js`가 첫 화면을 그리기 전에 적용하므로 깜빡이지 않는다. 색은 `app.css`의 `light-dark()` 토큰 하나로 정의한다.
  - 오프라인 모드 (D13): 제출과 채점은 이 기기의 대기열(`lt7.queue`)에 넣고 바로 다음으로 넘어간다. 동기화는 뒤에서 돈다 (`SyncQueue`).
    - 상단 막대에 보내지 못한 건수("대기 N")가 보인다. 스낵바는 2건 이상 쌓였던 대기열을 다 보냈을 때, 로그인이 끊겼을 때, 저장하지 못한 항목을 뺄 때만 뜬다. 온라인에서 내고 채점한 것이나 한 건만 기다렸던 것은 알리지 않는다.
    - 받아 둔 응답(오늘 세트, 지난 제출 문장) 위에 이 기기의 제출을 겹쳐 보여 준다. 아직 보내지 못한 제출에는 "대기"가 붙는다.
    - 오프라인인 채로 학습일이 바뀌면 오늘 화면과 영작 화면에 어제 세트라고 알린다.
    - 대기열이 남은 채 로그아웃하면 "보내고 로그아웃", "버리고 로그아웃", "취소"를 고른다. 로그아웃하면 이 기기에 남은 보낸 기록도 지운다.
  - 문제, 제출 문장, 추천 답안, 지난 제출 문장마다 복사 아이콘이 있다.
    - 마우스로 눌러도 포커스를 가져가지 않는다. 그래서 복사한 뒤에도 Enter로 다음 문제로 넘어간다. 스피커 아이콘도 같다.

## 7. 배포

`docs/deploy.md`를 본다. 운영은 집 서버(Mac)에서 Tailscale Funnel로 공개한다 (D6). 설정은 `scripts/home-server-wizard.sh`가 안내한다.
