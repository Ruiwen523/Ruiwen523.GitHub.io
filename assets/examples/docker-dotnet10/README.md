# Docker + .NET 10 + SQL Server 2025 Todo 工作坊

範例包含 Minimal API、一次性資料庫 migrator 與同源操作頁。頁面及驗證腳本都操作實際 SQL Server 資料，待辦清單由呼叫 API 建立。這是單機教學環境，API 預設只綁定 `127.0.0.1:5098`。

## 環境與固定契約

- Docker Engine／Docker Desktop 的 Linux containers 模式，以及 `docker compose` plugin（v2 或更新；plugin 的目前主要版號不必等於 2）。先執行 `docker version`、`docker compose version`，確認不只有 CLI，daemon 也可連線。
- Dockerfile 以 `sdk:10.0-noble` 建置、`aspnet:10.0-noble` 執行；兩者為 Ubuntu 24.04 系列，與舊版預設 Debian 不同。最終映像明寫 `USER app`、HTTP 8080，不假定已安裝 shell 工具 curl／wget。
- 主機若要編譯／管理 migration，需穩定 .NET 10 SDK；`global.json` 允許 10.0 後續 feature band。只有執行容器時，不需要在主機額外安裝 .NET runtime。
- `net10.0` 使用 EF Core SQL Server provider、OpenAPI 與 `dotnet-ef` 10.0.15。
- Compose 專案 `docker-dotnet10-workshop` 包含 `db`、`migrator` 與 `api`。API 用 `Server=db,1433` 連線，資料庫埠保留在 Compose 內部網路。
- SQL Server 2025 Developer 的 `sqlserver_data` named volume 掛在 `/var/opt/mssql`。SQL Server 官方 Linux 映像需要 x64 主機和足夠的容器記憶體。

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

初始化腳本在密碼檔不存在時生成符合 SQL Server 複雜度規則的隨機密碼，並在 `.env` 不存在時從 `.env.example` 建立它。兩個檔案均被 Git 與 Docker build context 排除。Compose 由 `.env` 取得連接埠、DB 名稱與 secret 路徑。若從之前的教學範例更新，新的 SQL Server volume 會獨立初始化，原資料卷可保留供另外匯出。

DB healthcheck 使用 `sqlcmd` 透過 TCP 登入並執行 `SELECT 1`。migrator 等 DB healthy 後建立所需資料庫並套用已附的 InitialCreate migration，成功 exit 0。API 接著依 `service_completed_successfully` 啟動，並用 readiness 確認待辦資料表可查詢。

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

此腳本預設在 `docker-dotnet10-workshop` 專案建立自己的 sentinel。若啟動時用了 `docker compose -p`，請以 `-ProjectName` 指定相同的名稱。腳本依序執行這些操作。

1. `up -d --force-recreate db migrator api`，確認新容器仍讀得到 sentinel。
2. `down` 再 `up -d`，保留 named volume，再確認同一筆資料存在。
3. 只刪除自己建立的 sentinel，保存 JSON 到 `.local-results/persistence-verification.json`。

health 輪詢有期限，預設 90 秒，可用 `-ReadyTimeoutSeconds` 調整（5–300）。腳本不會執行 `down -v`。`down` 會停止這個教學專案的服務，請勿對共用正式服務直接執行此演練。

Named volume 保存 SQL Server 容器移除前的資料。資料庫升級、磁碟損毀或誤刪需要另外以 SQL Server 的 `BACKUP DATABASE` 與 `RESTORE DATABASE` 演練，並讓備份保存在獨立位置。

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

本機教學讓 migrator 與 API 共用 `sa`。正式環境應分開 schema deployment 身分與低權限 runtime 身分，分別授予必要的 DDL 與 DML 權限。

## 常見部署限制

- DB 容器啟動時讀取 secret，將它傳給 SQL Server 程序所需的 `MSSQL_SA_PASSWORD`。API 與 migrator 自行讀取 `Database__PasswordFile`，再用 `SqlConnectionStringBuilder` 組合連線字串。
- Compose file secret 是宿主檔案 bind mount。Linux 主機需以 owner 或 ACL 讓 API 的 `app` 及 SQL Server 的 `mssql` 使用者可讀，並限制其他人存取。
- `MSSQL_SA_PASSWORD` 用於初始化。既有登入密碼輪替需先安排 SQL Server 登入變更，再同步更新 secret 與應用連線，並保存復原方式。
- 連線啟用 TLS。Compose 教學允許自簽憑證，正式服務應安裝受信任的 SQL Server 憑證並開啟憑證驗證。
- `depends_on` 解決啟動順序，不代表服務之後永不故障；API 有有限次 DB transient retry，readiness 仍會依當下狀態失敗。Docker health status 本身不等於不健康時就自動重建容器。
- 變更映像不等於回退 DB schema，映像倉庫也不保存資料庫。不要以浮動 `latest` 取代版本紀錄。

## 映像倉庫與單機 Linux

`samples/ghcr-publish.yml` 是尚未啟動的 Actions 範本，需經檢查後自行複製到 `.github/workflows/` 並人工觸發。`samples/compose.single-host.yaml` 從固定 GHCR tag／digest 拉映像，沒有 `build`，仍只綁本機 API。SSH tunnel、可選的 Caddy TLS／存取閘門、secret 權限及正式化缺口見 [samples/README.md](samples/README.md)。這些範本不代表已發布到任何真實倉庫或雲端主機。

## 驗證結果的範圍

此下載包提供可重現的原始碼、既有 migration 與驗收命令。編譯、Docker build、HTTP 與持久化應分別保存結果；不能只看 `compose up` 返回成功就說 CRUD、DB 保存或正式部署都已通過。文章中的實測結果須以那一次實際執行的紀錄為準。

## 授權與官方參考

新增程式與文件採 MIT（見 LICENSE）；第三方映像及 NuGet 套件另依其授權。

[.NET 10 Ubuntu 映像變更](https://learn.microsoft.com/en-us/dotnet/core/compatibility/containers/10.0/default-images-use-ubuntu)、[Compose 啟動順序](https://docs.docker.com/compose/how-tos/startup-order/)、[SQL Server Linux 容器](https://learn.microsoft.com/en-us/sql/linux/install-upgrade/quickstart-install-docker)、[Compose secrets](https://docs.docker.com/compose/how-tos/use-secrets/)、[EF Core migration 部署](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)。
