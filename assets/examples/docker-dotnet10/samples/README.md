# 映像發布與單機 Linux 部署範本

這些檔案沒有啟動 CI、發布映像、建立雲端主機或申請憑證。根目錄 Compose 用於本機實作；這裡示範改成拉取既有映像的單機部署。兩份 Compose 都仍是**教學配置**：Todo 沒有應用程式登入／個人資料隔離，初始化 DB 帳號也是 superuser。不要將這個配置直接當成完整正式服務。

## GHCR

在有發布權限的 GitHub repository，經檢查後才將 `ghcr-publish.yml` 複製到 `.github/workflows/`。範本只接受人工 `workflow_dispatch`，使用 `GITHUB_TOKEN` 的 packages:write 發布 linux/amd64 映像，標籤為 `sha-完整commitSHA`，沒有把 `latest` 當成唯一版本。Actions 採已存在的主要版本 tag；正式維護可審核後改固定 commit SHA。

此範本先load映像，在runner執行HTTP與持久化驗證，通過後才tag同一image ID並push，不另重建另一份。commit-based tag仍可重新指向；鎖定已發布內容應保存並使用registry digest。always cleanup只執行down，沒有-v。

此範本的 Docker build context 是本站 repository 內的 `assets/examples/docker-dotnet10`；若另建獨立 repository、把範例放在根目錄，須同時改 `context: .`、`file: Dockerfile` 及各step的 `working-directory`。映像可見性／拉取權限由 GHCR 設定決定；private image 的 Linux 主機需要自己的唯讀 package 權限。密碼用 `docker login --password-stdin`，不要放在命令列、Dockerfile、build args 或 Compose。

## 單機部署（先用私人網路／SSH tunnel）

1. 安裝受支援的 Linux、Docker Engine 與 Compose plugin，確認目標主機是 amd64。這裡不在主機安裝 .NET SDK；映像已含 runtime。
2. 將 `compose.single-host.yaml` 放到主機的專用部署目錄，命名 `compose.yaml`。這是**獨立完整檔**，不和本機 Compose 疊加，因此不會遇到 ports merge。
3. 準備 `.env`，設定 `TODO_IMAGE=ghcr.io/自己的小寫owner/docker-dotnet10-todo:sha-完整SHA`、`DB_PASSWORD_FILE=/絕對路徑/db-password.txt`、`DB_NAME=todo`、`API_PORT=5098`。密碼值另存於 secret 檔。
4. 在主機建立符合 SQL Server 複雜度規則的隨機 secret。檔案必須可由容器內 API 的 `app` 和資料庫的 `mssql` 身分讀取。Compose 的 file secret 採 bind mount，需要依實際映像的使用者配置宿主權限。
5. `docker compose pull`，先檢視版本與備份，再 `docker compose up -d`。確認 migrator exit 0、DB 和 API 均為 healthy。API 只綁主機 `127.0.0.1:5098`，SQL Server 的 `1433` 保留在 Compose 內部網路。
6. 用 `ssh -L 15098:127.0.0.1:5098 使用者@主機`，從自己的瀏覽器開 `http://127.0.0.1:15098`，核對真實 CRUD 與健康狀態；本機端採不同埠，避免與本機作品的 5098 衝突。

HTTP 驗收可在本機執行 `Verify-Http.ps1 -BaseUrl http://127.0.0.1:15098`，不帶 `-RecreateServices`。容器重建與資料保存驗收須透過 SSH 在遠端部署目錄操作遠端 Docker Engine，並以同一筆待辦事項的 id 核對重建前後結果。本機的 `Verify-Persistence.ps1` 會切回本機範例目錄並操作目前 Docker context，不能只把 BaseUrl 改成 tunnel 位址就用來驗證遠端保存。

若改成公開域名，先完成身分／授權與正式秘密管理、獨立低權限 DB runtime 帳號及 schema deployment 帳號。可參考 `Caddyfile.example` 在主機終結 TLS；檔案中的 domain 與密碼 hash 都是需替換的佔位值。Basic Auth 只能做共用服務的外層存取閘門，不能提供每人 Todo 隔離。憑證與 Caddy 狀態也必須持久化並納入維護。

API 在容器內使用 HTTP，範例沒有開啟自動信任任何 forwarded headers，也不依來路 IP 作授權。若未來應用程式需依外部 scheme/IP 產生 URL 或驗證，應另設定受信代理（.NET 10 的 KnownProxies/KnownIPNetworks）與 forward limit；不能直接全域信任來源。

## 升級與備份

- 使用新的 commit tag／digest 拉取同一組 API/migrator；啟動 API 前執行一次 migrator。`docker compose run --rm migrator` 可以明確重跑既有 migration 檢查，但不能拿未知 migration 直接改正式 DB。
- SQL Server 的資料卷掛載點是 `/var/opt/mssql`。請用 SQL Server 的 `BACKUP DATABASE` 備份並保存至獨立位置，並以 `RESTORE DATABASE` 演練復原。
- 容器以 `MSSQL_SA_PASSWORD` 初始化新資料卷。既有登入的密碼輪替須協調 SQL Server 登入變更、secret 更新與應用程式重啟。
- 應用程式映像回退不會撤銷 migration。schema 變更需設計相容性及備份／還原，不能把 `down -v` 當成升級或修復指令。

官方參考：[GHCR](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-container-registry)、[Docker GitHub Actions](https://docs.docker.com/build/ci/github-actions/)、[Compose secrets](https://docs.docker.com/compose/how-tos/use-secrets/)、[SQL Server Linux 容器](https://learn.microsoft.com/en-us/sql/linux/install-upgrade/quickstart-install-docker)、[EF Core migration](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)。
