# LongTerm7

한국어를 보고 영어로 쓰는 **7차 복습** 영어 학습 앱이다. 코스마다 오늘 할 Day를 망각곡선 간격(당일, 1일, 2일, 3일, 3일 후, 7일 후, 15일 후)으로 골라 준다.

- **코스**(교재 하나)에는 **Day**가 기본 100개 있고, Day마다 **카드**(문장 또는 단어: 한국어 + 영어)를 여러 장 담는다.
- 출제 방향은 코스마다 고른다. 기본은 한→영이고, 영→한으로 바꾸면 영어를 보고 한국어로 쓴다.
- 코스 하나씩, 또는 여러 코스를 한 번에 CSV로 가져오고 내보낸다.
- 진행할 코스를 여러 개 켜 두면, 오늘 복습할 내용을 코스별로 보여 준다.
- 답을 제출하면 추천 답안과 지난 제출 문장을 보여 준다. 지난 제출 문장은 최근 10개부터 나오고, 스크롤하면 더 나온다.
- 추천 답안을 본 뒤 카드마다 다시 / 어려움 / 보통 / 쉬움으로 스스로 채점한다. 7차를 마쳤는데도 다시나 어려움인 카드는 **보강**으로 따로 더 나온다 (달력 날짜 기준, 코스마다 하루 20장까지).
- 오늘 카드는 차례로 풀 수도 있고, 목록에서 아무 카드나 골라 다시 풀 수도 있다.
- 영어 문장은 이 기기의 음성으로 들을 수 있다 (스피커 아이콘이나 R 키). 한→영은 답을 낸 뒤에만 들린다. 음성, 속도, 자동 재생은 설정에서 고른다.
- 로그인은 Google OIDC로 한다. 실제 Google 계정 연결은 아직 확인하지 않았고, 지금은 개발용 로그인으로 쓴다.

설계와 규칙은 [docs/design.md](docs/design.md), 배포는 [docs/deploy.md](docs/deploy.md)에 있다.

## 구조

```
src/
  LongTerm7.Domain   복습 일정, 학습일, 진도 진행, CSV (순수 C#, 테스트 대상)
  LongTerm7.Shared   API DTO (서버와 클라이언트가 같이 씀)
  LongTerm7.Server   ASP.NET Core (.NET 10) minimal API, EF Core, Google OIDC(BFF), 클라이언트 호스팅
  LongTerm7.Client   Blazor WebAssembly (.NET 10)
tests/
  LongTerm7.Domain.Tests   일정 규칙, CSV
  LongTerm7.Server.Tests   API 통합 테스트 (WebApplicationFactory + SQLite)
  e2e                      브라우저 E2E (헤드리스 Chrome, Node)
samples/sample-courses.csv    여러 코스 가져오기 예제
scripts/home-server-wizard.sh 집 서버(Mac) + Tailscale Funnel 설정 안내. 처음에 한 번 실행한다
scripts/home.sh               집 서버 운영 명령 (시작, 백업, 데이터 옮기기, 자동 실행)
```

## 빠르게 써 보기 (Google 설정 없이)

```bash
dotnet run --project src/LongTerm7.Server
```

1. http://localhost:5153 에 접속한다.
2. Development 환경에서는 로그인 화면에 **개발용 로그인**이 있다. 이메일만 넣으면 된다.
3. 코스 화면에서 `samples/sample-courses.csv`를 가져온다.
4. 코스의 진행을 켜면 오늘 화면에 복습할 내용이 나온다.

DB는 `src/LongTerm7.Server/longterm7.db`(SQLite)에 생긴다. 시작할 때 마이그레이션이 적용된다.

## Podman으로 실행 (서버 + Postgres 컨테이너)

```bash
podman machine start             # macOS: Podman VM이 꺼져 있으면
podman compose up -d --build     # http://localhost:8080
```

127.0.0.1에만 열리고 개발용 로그인이 켜져 있다. 자세한 내용은 [docs/deploy.md](docs/deploy.md)에 있다.

## 집 서버로 공개 (Mac + Tailscale Funnel)

```bash
./scripts/home-server-wizard.sh
```

항상 켜 둔 Mac에서 같은 컨테이너를 돌리고 Tailscale Funnel로 `https://longterm7.<tailnet>.ts.net`에 공개한다. 도메인이 필요 없고 공유기 포트도 열지 않는다. wizard가 Tailscale 설정, Google 로그인 주소 등록, 기존 데이터 옮기기, 자동 시작과 매일 백업까지 단계별로 안내한다. 자세한 내용은 [docs/deploy.md](docs/deploy.md)의 "운영" 절에 있다.

## Google 로그인

집 서버 wizard가 설정한다. 로컬 개발은 개발용 로그인으로 충분하다. 로컬에서 Google 로그인을 시험하려면 OAuth 클라이언트의 redirect URI에 `https://localhost:7174/signin-oidc`를 추가하고 다음처럼 실행한다.

```bash
dotnet user-secrets set "Auth:Google:ClientId" "<Client ID>" --project src/LongTerm7.Server
dotnet user-secrets set "Auth:Google:ClientSecret" "<Client secret>" --project src/LongTerm7.Server
dotnet run --project src/LongTerm7.Server --launch-profile https   # https://localhost:7174
```

## CSV

- 형식은 `course,day,korean,english,note`이다. 코스 하나만 가져올 때는 `course` 열을 뺀다. 예전 헤더 `section`도 읽는다.
- 출제 방향이 영→한이어도 열은 그대로 `korean`, `english`다.
- `day`가 빈 행은 한 행이 Day 하나가 되어 마지막 Day 뒤에 붙는다. 자세한 규칙은 docs/design.md §4에 있다.
- 파일은 **UTF-8**로 저장한다. 한국어 Excel은 기본으로 CP949로 저장해서 한글이 깨진다. "CSV UTF-8" 형식을 고른다.
- 내보낸 파일에는 BOM이 붙어 있어서 Excel에서 바로 열린다.

## 테스트

```bash
dotnet test
```

브라우저 E2E는 `tests/e2e`에 있다. 개발 서버를 띄우고 `node tests/e2e/run.mjs`로 돌린다. 자세한 것은 [tests/e2e/README.md](tests/e2e/README.md).

## 복습 일정 요약

- 카드마다 Day 번호가 있다. Day마다 카드 수는 달라도 된다 (최대 50장).
- 오늘 진도가 N이면 오늘 세트는 Day N, N−1, N−2, N−3, N−6, N−13, N−28이다.
  - Day가 1보다 작은 칸은 없다.
  - 카드가 있는 마지막 Day를 지나면 Day 1로 돌아간다 (2회차). 진도는 계속 커진다 (예: 진도 101 = 2회차 Day 1).
- 진도는 공부한 날의 다음 날에만 1 오른다. 쉬는 날에는 그대로다.
- 하루는 새벽 4시에 바뀐다. 시간대와 바뀌는 시각은 설정에서 고친다.
- 오늘 진도는 코스 화면에서 직접 고칠 수 있다.
- 보강: 15일 후 칸에서 다시면 1일, 어려움이면 3일 뒤부터 1 → 3 → 7 → 14 → 30일 간격으로 다시 나온다. 다시는 처음으로, 어려움은 그대로, 보통은 한 칸, 쉬움은 두 칸 올라가고, 30일 간격을 넘으면 끝난다. 쉬는 동안에도 날짜가 흐르므로 밀린 카드는 쌓이고, 많이 밀린 것부터 나온다.
