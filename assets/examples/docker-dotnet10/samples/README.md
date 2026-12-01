# 映像發布與單機 Linux 部署範本

這些檔案沒有啟動 CI、發布映像、建立雲端主機或申請憑證。根目錄 Compose 用於本機實作；這裡示範改成拉取既有映像的單機部署。兩份 Compose 都仍是**教學配置**：Todo 沒有應用程式登入／個人資料隔離，初始化 DB 帳號也是 superuser。不要將這個配置直接當成完整正式服務。

## GHCR

在有發布權限的 GitHub repository，經檢查後才將 `ghcr-publish.yml` 複製到 `.github/workflows/`。範本只接受人工 `workflow_dispatch`，使用 `GITHUB_TOKEN` 的 packages:write 發布 linux/amd64 映像，標籤為 `sha-完整commitSHA`，沒有把 `latest` 當成唯一版本。Actions 採已存在的主要版本 tag；正式維護可審核後改固定 commit SHA。

此範本先load映像，在runner執行HTTP與持久化驗證，通過後才tag同一image ID並push，不另重建另一份。commit-based tag仍可重新指向；鎖定已發布內容應保存並使用registry digest。always cleanup只執行down，沒有-v。

此範本的 Docker build context 是本站 repository 內的 `assets/examples/docker-dotnet10`；若另建獨立 repository、把範例放在根目錄，須同時改 `context: .`、`file: Dockerfile` 及各step的 `working-directory`。映像可見性／拉取權限由 GHCR 設定決定；private image 的 Linux 主機需要自己的唯讀 package 權限。密碼用 `docker login --password-stdin`，不要放在命令列、Dockerfile、build args 或 Compose。

## 單機部署（先用私人網路／SSH tunnel）

1. 安裝受支援的 Linux、Docker Engine 與 Compose plugin，確認目標主機是 amd64。這裡不在主機安裝 .NET SDK；映像已含 runtime。
2. 將 `compose.single-host.yaml` 放到主機的專用部署目錄，命名 `compose.yaml`。這是**獨立完整檔**，不和本機 Compose 疊加，因此不會遇到 ports merge。
3. 準備 `.env`：`TODO_IMAGE=ghcr.io/自己的小寫owner/docker-dotnet10-todo:sha-完整SHA`、`DB_PASSWORD_FILE=/絕對路徑/db-password.txt`、`DB_NAME=todo`、`DB_USER=todo`、`API_PORT=5098`。`.env` 不存密碼，並限制部署目錄權限。
4. 在主機建立隨機 secret 檔，勿打印密碼；檔案須讓容器 `app` UID 1654 可以讀取，其他使用者不能任意讀取。Compose 的 file secret 是 bind mount，`uid/gid/mode` 不能替宿主檔案修權限。可由管理者採檔案 owner/ACL 明確授權 UID 1654，並確認 Docker daemon 能讀取來源。
5. `docker compose pull`，先檢視版本與備份，再 `docker compose up -d`；確認 migrator exit 0、DB/API healthy。API 仍只綁主機 127.0.0.1:5098，DB 沒有發布 5432。
6. 用 `ssh -L 15098:127.0.0.1:5098 使用者@主機`，從自己的瀏覽器開 `http://127.0.0.1:15098`，核對真實 CRUD 與健康狀態；本機端採不同埠，避免與本機作品的 5098 衝突。

HTTP 驗收可在本機執行 `Verify-Http.ps1 -BaseUrl http://127.0.0.1:15098`，不帶 `-RecreateServices`。容器重建與資料保存驗收須透過 SSH 在遠端部署目錄操作遠端 Docker Engine，並以同一筆待辦事項的 id 核對重建前後結果。本機的 `Verify-Persistence.ps1` 會切回本機範例目錄並操作目前 Docker context，不能只把 BaseUrl 改成 tunnel 位址就用來驗證遠端保存。

若改成公開域名，先完成身分／授權與正式秘密管理、獨立低權限 DB runtime 帳號及 schema deployment 帳號。可參考 `Caddyfile.example` 在主機終結 TLS；檔案中的 domain 與密碼 hash 都是需替換的佔位值。Basic Auth 只能做共用服務的外層存取閘門，不能提供每人 Todo 隔離。憑證與 Caddy 狀態也必須持久化並納入維護。

API 在容器內使用 HTTP，範例沒有開啟自動信任任何 forwarded headers，也不依來路 IP 作授權。若未來應用程式需依外部 scheme/IP 產生 URL 或驗證，應另設定受信代理（.NET 10 的 KnownProxies/KnownIPNetworks）與 forward limit；不能直接全域信任來源。

## 升級與備份

- 使用新的 commit tag／digest 拉取同一組 API/migrator；啟動 API 前執行一次 migrator。`docker compose run --rm migrator` 可以明確重跑既有 migration 檢查，但不能拿未知 migration 直接改正式 DB。
- 適用 PostgreSQL 18 的資料卷掛載點是 `/var/lib/postgresql`。資料卷不是備份；不要靠複製執行中的 DB 目錄，應使用 `pg_dump`／`pg_restore` 或 PostgreSQL 支援的一致性備份方法，並實際演練還原。
- 把 `POSTGRES_PASSWORD_FILE` 的檔案內容改掉，不會替既有 DB 帳號換密碼；初始化變數只作用於空資料卷。輪替必須協調 DB 角色密碼、secret 與應用程式重啟。
- 應用程式映像回退不會撤銷 migration。schema 變更需設計相容性及備份／還原，不能把 `down -v` 當成升級或修復指令。

官方參考：[GHCR](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-container-registry)、[Docker GitHub Actions](https://docs.docker.com/build/ci/github-actions/)、[Compose secrets](https://docs.docker.com/compose/how-tos/use-secrets/)、[PostgreSQL 官方映像](https://hub.docker.com/_/postgres)、[EF Core migration](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)。
