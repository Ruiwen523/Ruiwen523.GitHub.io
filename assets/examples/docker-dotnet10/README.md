# Docker + .NET 10 + PostgreSQL 18 Todo 工作坊

新寫的 Minimal API、一次性資料庫 migrator 與同源操作頁。沒有預置待辦事項；頁面及驗證腳本都操作實際 PostgreSQL 資料。此專案沒有應用程式登入、使用者隔離或完整正式環境設定，預設只綁定自己電腦的 `127.0.0.1:5098`。

## 環境與固定契約

- Docker Engine／Docker Desktop 的 Linux containers 模式，以及 `docker compose` plugin（v2 或更新；plugin 的目前主要版號不必等於 2）。先執行 `docker version`、`docker compose version`，確認不只有 CLI，daemon 也可連線。
- Dockerfile 以 `sdk:10.0-noble` 建置、`aspnet:10.0-noble` 執行；兩者為 Ubuntu 24.04 系列，與舊版預設 Debian 不同。最終映像明寫 `USER app`、HTTP 8080，不假定已安裝 shell 工具 curl／wget。
- 主機若要編譯／管理 migration，需穩定 .NET 10 SDK；`global.json` 允許 10.0 後續 feature band。只有執行容器時，不需要在主機額外安裝 .NET runtime。
- net10.0；EF Core／Design／Relational／OpenAPI／dotnet-ef 固定 10.0.15，Npgsql provider 固定 10.0.2。
- Compose project：`docker-dotnet10-workshop`；services：`db`、`migrator`、`api`。DB 不 publish 5432，API 經 Compose 服務名稱 `db:5432` 連線，不使用容器自己的 localhost 代替 DB。
- PostgreSQL 18 named volume 掛在 `/var/lib/postgresql`，不是舊版常見的 `/var/lib/postgresql/data`；本例不設定其他 PGDATA。

所有命令在包含 `compose.yaml` 的解壓後專案根目錄執行。

### Windows 的 WSL 與 Engine 檢查

先用 `wsl --version` 檢查後端。缺少 WSL 時，在管理員 PowerShell 執行 `wsl --install --no-distribution`；已安裝但版本過舊時執行 `wsl --update`，依提示重新開機。Docker Desktop 可管理自己的 Linux 環境，不必另外安裝 Ubuntu。正常開啟 Docker Desktop 後，`docker version` 應同時出現 Client 與 Server，`docker info --format '{{.OSType}}'` 應回傳 `linux`，這時才進行 Compose 演練。

若 CLI 找不到，先新開終端並確認既有安裝位置。常見的每使用者路徑是 `%LOCALAPPDATA%\Programs\DockerDesktop\resources\bin\docker.exe`；全機路徑是 `C:\Program Files\Docker\Docker\resources\bin\docker.exe`。可以用真實路徑執行版本檢查；CLI 可執行與 Engine 已啟動須分開判讀。詳見 [Docker WSL 後端](https://docs.docker.com/desktop/features/wsl/) 與 [Microsoft WSL 安裝](https://learn.microsoft.com/en-us/windows/wsl/install)。

Windows 執行政策若是 `AllSigned` 等設定，可能阻擋未簽署的 `.ps1`。請先檢查並遵守自己的管理政策，在允許執行已審閱腳本的 PowerShell 環境中操作，或由管理者簽署／核准；不要為了本教學盲目更改全機 `Set-ExecutionPolicy`。換成 PowerShell 7 也不保證繞過 Windows 執行政策。下列標準腳本命令以「已獲允許執行」為前提；Linux CI 的 pwsh 不等同這台 Windows 的政策條件。PowerShell 腳本以 ASCII 原碼與 UTF-8 JSON 通訊，適用 Windows PowerShell 5.1／PowerShell 7。

## 第一次啟動

```powershell
.\scripts\Initialize-Local.ps1
docker compose config --quiet
docker compose up -d --build
docker compose ps -a
docker compose logs migrator
```

初始化腳本只在檔案不存在時生成 `.local-secrets/db-password.txt` 的隨機密碼，並複製 `.env.example` 為 `.env`；不印出密碼，也不覆寫既有 secret。這些檔案都被 Git 與 Docker build context 排除。`.env` 只保存連接埠、DB 名稱／使用者及 secret **檔案路徑**，沒有密碼值。

DB healthcheck 用 `pg_isready -h 127.0.0.1` 確認正式 TCP server 已就緒，避免把初始化階段的 Unix-socket-only temporary server 當成可連線 DB。migrator 等 DB healthy 後套用已附的 InitialCreate migration，成功 exit 0；API 再依 `service_completed_successfully` 啟動。**API startup 沒有 `EnsureCreated`／`Migrate`**。

瀏覽 `http://127.0.0.1:5098/`，用畫面建立、更新與刪除待辦；`/info` 提供 JSON 入口資訊。health 顯示實際 API／DB 回應，沒有假資料。若更改 `.env` 的 API_PORT，驗證腳本也要帶相同 BaseUrl。

## HTTP 驗收與保存回應

新空資料庫第一次可要求空清單；若已有自己的資料，省略 `-RequireEmpty`，腳本會保留既有資料，只修改並刪除自己建立的那一筆。

```powershell
.\scripts\Verify-Http.ps1 -BaseUrl http://127.0.0.1:5098 -RequireEmpty
```

腳本驗收 live／ready、Production OpenAPI 404、POST 201 + trim + Location、GET 200、PUT 204、空白／過長標題與 malformed JSON 400，以及 DELETE 204 和其後的 GET／PUT／DELETE 404。回應 status、body、預期值、HTTP 通過數與整體結果存入 `.local-results/http-verification.json`；可用 `-OutputFile` 指定另一個本機證據路徑。

`-RecreateServices` 是可選的容器重建檢查；更完整的持久化演練使用下節獨立腳本。

## 以實際資料驗證 named volume

```powershell
.\scripts\Verify-Persistence.ps1 -BaseUrl http://127.0.0.1:5098
```

此腳本會在固定 `docker-dotnet10-workshop` 專案建立自己的 sentinel，依序執行：

1. `up -d --force-recreate db migrator api`，確認新容器仍讀得到 sentinel。
2. `down` 再 `up -d`，保留 named volume，再確認同一筆資料存在。
3. 只刪除自己建立的 sentinel，保存 JSON 到 `.local-results/persistence-verification.json`。

health 輪詢有期限，預設 90 秒，可用 `-ReadyTimeoutSeconds` 調整（5–300）。腳本不會執行 `down -v`。`down` 會停止這個教學專案的服務，請勿對共用正式服務直接執行此演練。

named volume 提供容器移除後的保存，**不是備份**。資料庫更新、磁碟損毀或誤刪仍可能失去資料，需另以 PostgreSQL 的一致性備份／還原方法演練。不要在執行中的 DB 上直接複製其資料目錄冒充完整備份。

## API 契約

| 方法與路徑 | 成功 | 說明 |
|---|---|---|
| GET `/health/live` | 200 | 程序可回應，不要求 DB |
| GET `/health/ready` | 200 / 503 | DB 連線、migration 狀態與 Todo table 查詢 |
| GET `/todos` | 200 | 真實清單，依 id 排序 |
| POST `/todos` | 201 | JSON `{ "title": "task", "isCompleted": false }`，回傳 Location |
| GET `/todos/{id}` | 200 / 404 | 查詢單筆 |
| PUT `/todos/{id}` | 204 / 400 / 404 | 完整更新 title、isCompleted |
| DELETE `/todos/{id}` | 204 / 404 | 刪除單筆 |

標題 trim 後須 1–120 個 UTF-16 code units，並非所有 Unicode 字形都等於一個單位。輸出欄位是 `id`、`title`、`isCompleted`、`createdAtUtc`。Development 才提供 `/openapi/v1.json`，不包含 Swagger UI；Compose 預設 Production，該路徑為 404。沒有為了 Docker 內部 HTTP 強制做 HTTPS redirect；正式邊界 TLS 與可信代理需另外設定。

API 容器 healthcheck 執行 `dotnet /app/TodoApi.dll --healthcheck`，由同一 .NET app 的輕量子命令讀取 localhost:8080/health/ready，成功 exit 0、失敗 exit 1；不啟動第二個 Web server，也不需要 curl。

## 編譯、檢視 migration 與更新

```powershell
dotnet tool restore
dotnet restore DockerTodo.slnx
dotnet build DockerTodo.slnx -c Release --no-restore
dotnet ef migrations script --project src/TodoData --startup-project src/TodoMigrator --configuration Release --no-build --idempotent --output artifacts/migrations.sql
```

附帶 InitialCreate migration，不必再新增同名 migration。`DesignTimeFactory` 只供模型／SQL 生成，不需要真密碼或連到資料庫。修改 Entity 後可用 `dotnet ef migrations add 名稱 --project src/TodoData --startup-project src/TodoMigrator`，審閱差異、驗證備份與相容性，再重新建置及執行一次性 migrator。

正式環境應把 schema deployment 身份與低權限 runtime 身份分開。本機示例為了容易理解，使用同一 `POSTGRES_USER`；**PostgreSQL 官方映像建立的這個角色是 superuser**，不能把它宣稱為正式環境最小權限配置。

## 常見部署限制

- API／migrator 自行讀取 `Database__PasswordFile`，使用 connection-string builder 組合密碼；不是 .NET 自動理解 `POSTGRES_PASSWORD_FILE`。secret 不寫入映像、不記錄連線字串。
- Compose file secret 是宿主檔案 bind mount，不會替來源檔加密。Linux 主機需以 owner／ACL 讓 `app` UID 1654 可讀，並限制其他人讀取；不要以為 `uid/gid/mode` 會替 file secret 改宿主權限。
- `POSTGRES_*` 初始化變數只對空資料卷生效。更換 secret 檔不會自動替既有 DB 密碼輪替；不要透過刪 volume「修復」已有資料。
- 此單機私有 Compose network 內 DB 連線未開 TLS；跨主機／外部 DB 必須另外設定驗證憑證的 TLS，不要直接照搬 `SslMode.Disable`。
- `depends_on` 解決啟動順序，不代表服務之後永不故障；API 有有限次 DB transient retry，readiness 仍會依當下狀態失敗。Docker health status 本身不等於不健康時就自動重建容器。
- 變更映像不等於回退 DB schema，映像倉庫也不保存資料庫。不要以浮動 `latest` 取代版本紀錄。

## 映像倉庫與單機 Linux

`samples/ghcr-publish.yml` 是尚未啟動的 Actions 範本，需經檢查後自行複製到 `.github/workflows/` 並人工觸發。`samples/compose.single-host.yaml` 從固定 GHCR tag／digest 拉映像，沒有 `build`，仍只綁本機 API。SSH tunnel、可選的 Caddy TLS／存取閘門、secret 權限及正式化缺口見 [samples/README.md](samples/README.md)。這些範本不代表已發布到任何真實倉庫或雲端主機。

## 驗證結果的範圍

此下載包提供可重現的原始碼、既有 migration 與驗收命令。編譯、Docker build、HTTP 與持久化應分別保存結果；不能只看 `compose up` 返回成功就說 CRUD、DB 保存或正式部署都已通過。文章中的實測結果須以那一次實際執行的紀錄為準。

## 授權與官方參考

新增程式與文件採 MIT（見 LICENSE）；第三方映像及 NuGet 套件另依其授權。

[.NET 10 Ubuntu 映像變更](https://learn.microsoft.com/en-us/dotnet/core/compatibility/containers/10.0/default-images-use-ubuntu)、[Compose 啟動順序](https://docs.docker.com/compose/how-tos/startup-order/)、[PostgreSQL 官方映像](https://hub.docker.com/_/postgres)、[Compose secrets](https://docs.docker.com/compose/how-tos/use-secrets/)、[EF Core migration 部署](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)。
