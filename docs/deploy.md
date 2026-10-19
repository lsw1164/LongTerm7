# 배포

인프라는 보류했다 (2026-10-18 결정, docs/design.md D6). 당분간은 Podman으로 서버와 DB를 로컬 컨테이너로 돌리고, 인프라가 정해지면 같은 이미지를 그곳에 올린다. 앱은 다음 두 가지만 있으면 어디서나 돈다.

- Docker 이미지 하나: 루트의 `Dockerfile`. ASP.NET Core 서버가 Blazor 클라이언트와 `/api`를 같은 origin에서 서빙한다.
- DB 연결: SQLite 파일 또는 Postgres.

## 설정 값

ASP.NET Core 설정이다. 환경 변수로 줄 때는 `:` 대신 `__`를 쓴다.

| 키 | 기본값 | 설명 |
|---|---|---|
| `Database__Provider` | `Sqlite` | `Sqlite` 또는 `Postgres` |
| `ConnectionStrings__Default` | `Data Source=/data/longterm7.db` (이미지) | Postgres는 `Host=…;Database=…;Username=…;Password=…;SSL Mode=Require;GSS Encryption Mode=Disable` |
| `Database__MigrateOnStartup` | `true` | 시작할 때 EF 마이그레이션을 적용한다 |
| `Auth__Google__ClientId` | (없음) | 비어 있으면 Google 로그인이 꺼진다 |
| `Auth__Google__ClientSecret` | (없음) | 비밀값 |
| `Auth__DevLogin` | `false` | 운영에서는 켜지 않는다 |
| `PORT` | (없음) | 있으면 그 포트로 듣는다 (Cloud Run). 없으면 8080 |

Google OAuth 클라이언트의 Authorized redirect URIs에 `https://<배포 주소>/signin-oidc`를 추가한다.

- 서버는 프록시가 보낸 `X-Forwarded-Proto`와 `X-Forwarded-Host`를 믿는다. 그래서 TLS를 앞단에서 끝내도 redirect URI가 https로 만들어진다.
- 로그인 쿠키를 암호화하는 Data Protection 키는 DB의 `DataProtectionKeys` 테이블에 저장한다. 그래서 컨테이너가 다시 뜨거나 여러 개로 늘어도 로그인이 유지된다.
  - 키는 암호화하지 않은 상태로 저장된다. DB 접근 권한을 관리해야 한다.

## 지금: Podman으로 로컬 실행 (서버 + Postgres)

루트의 `compose.yaml`이 Postgres 컨테이너와 앱 컨테이너를 같이 띄운다. 이미지는 루트 `Dockerfile`로 빌드한다.

```bash
brew install podman            # 처음 한 번
podman machine init            # 처음 한 번 (Linux VM을 만든다)
podman machine start
podman compose up -d --build   # http://localhost:8080
podman compose logs -f app     # 로그
podman compose down            # 멈춤. 데이터는 pgdata 볼륨에 남는다
podman compose down -v         # 데이터까지 지움
```

- `podman compose`는 설치된 compose 도구(docker-compose 또는 podman-compose)를 호출한다.
- 앱은 127.0.0.1:8080에만 열린다. 그래서 개발용 로그인을 켜 둔다 (`LT7_DEV_LOGIN=false`로 끈다).
- Google 로그인을 쓰려면 `scripts/setup-wizard.sh`로 `.env`를 만든다. compose가 같은 폴더의 `.env`에서 `Auth__Google__ClientId`와 `Auth__Google__ClientSecret`을 읽는다. Google 클라이언트의 redirect URI에 `http://localhost:8080/signin-oidc`를 추가한다.
- DB 비밀번호는 `LT7_DB_PASSWORD`로 바꾼다 (기본 `longterm7`, 로컬 전용).
- 백업: `podman compose exec db pg_dump -U longterm7 longterm7 > backup.sql`

## 나중: 방법 A: Cloud Run + 무료 Postgres (Neon / Supabase)

Cloud Run은 디스크가 휘발성이라서 SQLite 파일을 둘 수 없다. 외부 Postgres를 쓴다.

```bash
# 1. Postgres를 만들고 연결 문자열을 받는다 (Neon 또는 Supabase 대시보드).
# 2. 이미지를 빌드해서 올린다 (Artifact Registry).
gcloud builds submit --tag REGION-docker.pkg.dev/PROJECT/longterm7/app
# 3. 배포한다.
gcloud run deploy longterm7 \
  --image REGION-docker.pkg.dev/PROJECT/longterm7/app \
  --region REGION --allow-unauthenticated \
  --set-env-vars Database__Provider=Postgres,Auth__Google__ClientId=... \
  --set-secrets ConnectionStrings__Default=lt7-db:latest,Auth__Google__ClientSecret=lt7-google-secret:latest
```

- 컨테이너가 0개로 줄었다가 다시 뜨면 첫 요청이 몇 초 걸린다 (cold start).
- 무료 등급의 범위와 수치는 배포 전에 각 서비스 문서에서 확인한다.

## 나중: 방법 B: VM 하나 + SQLite (가장 단순)

Oracle Cloud Always Free, 집 서버, 작은 VPS처럼 디스크가 남는 곳이면 된다.

```bash
docker build --platform linux/amd64 -t longterm7 .
docker run -d --name longterm7 -p 8080:8080 \
  -v longterm7-data:/data \
  -e Auth__Google__ClientId=... -e Auth__Google__ClientSecret=... \
  longterm7
```

앞단에 HTTPS를 붙인다 (Caddy, Cloudflare Tunnel 등). 백업은 볼륨 안의 `longterm7.db` 파일을 복사하면 된다.

## 나중: 방법 C: Cloudflare Containers

Workers Paid 플랜이 필요하다. 이 경우 Worker 하나가 요청을 컨테이너로 넘긴다. DB는 외부 Postgres를 쓴다. D1은 EF Core provider가 없어서 지원하지 않는다.

## Postgres 마이그레이션

SQLite와 Postgres는 마이그레이션을 따로 둔다 (`Data/Migrations/Sqlite`, `Data/Migrations/Postgres`). 모델을 바꾸면 둘 다 만든다.

```bash
dotnet ef migrations add <이름> -p src/LongTerm7.Server --context SqliteAppDbContext -o Data/Migrations/Sqlite
dotnet ef migrations add <이름> -p src/LongTerm7.Server --context PostgresAppDbContext -o Data/Migrations/Postgres
```

Postgres 경로는 `compose.yaml`의 Postgres 17 컨테이너로 확인했다. 확인한 것은 다음과 같다.

- 시작할 때 마이그레이션이 적용된다.
- 브라우저 E2E(`tests/e2e/run.mjs`, `E2E_EMAIL`로 새 사용자)가 모두 통과한다.
- 앱 컨테이너를 재시작하거나 `down`/`up`으로 다시 만들어도 데이터와 로그인이 남는다.
- 이름을 바꾸는 `CourseDayCard` 마이그레이션을 기존 데이터(코스 6개, 카드 41장, 제출 68개)에 적용해도 행 수와 연결이 그대로다. 적용한 DB의 스키마는 새 DB와 같다(`pg_dump -s` 비교). Down으로 되돌렸다가 다시 올려도 된다.

새 DB에 처음 뜰 때 `__EFMigrationsHistory` 조회 실패 로그가 한 번 나온다. 테이블이 아직 없어서 나는 EF Core의 정상 동작이다.
