# .NET 10、Redis 與多個 ASP.NET Core 執行個體

這個練習用兩個相同的 API 容器展示登入狀態共享。每個帳號在 Redis 只保留一份有效登入票證，同帳號的新登入會取代舊登入。Cookie authentication handler 將帳號索引與每次登入產生的隨機識別碼一併保護後交給客戶端。完整的 authentication ticket 由 `RedisTicketStore` 加密後寫入 Redis，兩個容器也從 Redis 讀取同一組 Data Protection 金鑰。

## 啟動練習環境

需要支援 Linux 容器的 Docker Engine 與 Docker Compose。下列指令使用 PowerShell 7，在 `compose.yaml` 所在的目錄執行。

```powershell
$env:DEMO_PASSWORD = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
$env:SESSION_TTL_SECONDS = '30'
docker compose up -d --build --wait
docker compose ps
```

`SESSION_TTL_SECONDS` 預設為 `300`，範圍為 `1` 至 `3600` 秒。上面的 `30` 秒方便演練過期，手動操作時可用更長的時間。登入密碼從目前終端環境傳給容器。請避免將密碼寫入 Dockerfile、版本控制或截圖，也避免輸出會包含展開環境變數的完整 `docker compose config` 和 `docker inspect` 結果。

| 服務 | 位址 | 說明 |
| --- | --- | --- |
| AP-A | `http://127.0.0.1:5081` | `X-Demo-Instance` 回傳 `A` |
| AP-B | `http://127.0.0.1:5082` | `X-Demo-Instance` 回傳 `B` |
| Redis | `redis:6379` | 容器之間使用，未發布主機連接埠 |

請以兩個執行個體的 `/readyz` 都回傳 `200` 作為開始演練的條件。`/healthz` 可用於沒有 Cookie 的存活探測，`/readyz` 額外檢查 Redis `PING`。

## 驗證登入生命週期

在啟動 Compose 的同一個 PowerShell 工作階段執行驗收腳本。

```powershell
pwsh -NoProfile -File ./Test-LoginFlow.ps1
```

腳本會重啟 `ap-a`，驗證跨 AP 登入、重啟後存續、登出撤銷與服務端到期，也會使用獨立客戶端測試同帳號的新登入取代舊登入，以及並行登入後只留一份有效票證。若設定較長的票證時效，請用 `-ExpiryTimeoutSeconds` 指定比 TTL 更長的等待時間。

手動驗證時，先測試匿名請求，再依序登入、查詢、登出和確認到期。

1. 先呼叫 `GET /me`，確認匿名請求為 `401`。
2. 對 AP-A 送出 `POST /login`，JSON 為 `{"username":"demo","password":"<本次環境變數的值>"}`。成功為 `204` 並設定 `RedisMultiAp.Auth` Cookie。
3. 使用同一個 Cookie 容器呼叫 AP-B 的 `GET /me`，預期 `200` 且 `instance` 為 `B`。同一主機的 Cookie 可跨連接埠，因此網址兩處都使用 `127.0.0.1`。
4. 使用同一個 Cookie 容器呼叫 AP-B 的 `POST /logout`，預期 `204`，再呼叫 AP-A 的 `GET /me`，預期 `401`。另可用測試客戶端保留本次的同一個舊 Cookie，確認服務端已拒絕已登出的票證。測試時不要顯示 Cookie 值。
5. 重新登入後等待超過設定的 TTL，再用同一個 Cookie 容器呼叫 `/me`，預期 `401`。先前的查詢不會延長有效期。
6. 用第一個 Cookie 容器在 AP-A 登入，再用全新的第二個 Cookie 容器以同一帳號在 AP-B 登入。第一份 Cookie 跨 AP 查詢及登出皆回 `401`，第二份 Cookie 查詢回 `200`。
7. 用另外兩個獨立客戶端並行向 A、B 登入，等兩個請求完成後分別以回傳的 Cookie 查詢 `GET /me`。兩個登入都可回 `204`，只有留在 Redis 的那份票證查詢會回 `200`，另一份回 `401`。

兩個 `POST` 都需要 `X-Demo-Request: 1`。登入請加 `Content-Type: application/json`。範例未開放跨來源 CORS，因此跨來源瀏覽器無法直接附上這個自訂標頭送出請求。同一客戶端帶著仍有效的 Cookie 再呼叫登入會回 `409`。要驗證新裝置取代舊裝置，請分別保留兩份 Cookie。

Redis 可能有三種結果。找不到有效票證時回傳 `401`，Redis 連線或逾時故障時保護的路由回傳 `503`，正常讀取票證時回傳 `200`。`GET /readyz` 在 Redis 故障時也會回傳 `503`。

## 關閉與保留資料

```powershell
docker compose down
Remove-Item Env:DEMO_PASSWORD -ErrorAction SilentlyContinue
Remove-Item Env:SESSION_TTL_SECONDS -ErrorAction SilentlyContinue
```

`down` 會保留範例的 `redis-data` volume。僅在要重置這個練習環境時使用 `docker compose down -v`，移除其中的 AOF、尚未過期的票證及 Data Protection 金鑰。Compose 需要 `DEMO_PASSWORD` 來解析配置，請在執行 `down` 後再清除該環境變數。

## 連線與金鑰配置

Compose 將兩個 API 綁在主機 loopback，僅供本機 HTTP 練習。Development 的 Cookie Secure 屬性依請求協定，其他環境要求 `Secure` Cookie 並需提供 HTTPS。Cookie 的 `Path` 為 `/`，另設 `HttpOnly` 與 `SameSite=Strict`。Redis 中的 `redis-multi-ap:development:dp-keys` 是持久化金鑰環，`redis-multi-ap:development:account-ticket:<帳號 ID 雜湊>` 則保存該帳號當前的票證及 TTL。API 與 Redis 之間需要正確的時間同步。

每次登入以一個 Redis `SET` 同時更新票證和 TTL，最後完成 Redis 寫入的登入保有有效票證。續期及登出透過 Lua 比對當前的登入識別碼後才更新或刪除。即使舊登出請求在新登入前已通過驗證，也無法刪除後寫入的票證。`lock` 與 `SemaphoreSlim` 可協調同一程序內的操作，共用 Redis 則讓這項規則適用到兩個 AP。舊版只含獨立票證索引的 Cookie 在升級後需要重新登入。

正式環境需換成可管理的身分驗證流程，並按環境設定獨立的 Cookie 配置、Redis 存取權、網路隔離、TLS、金鑰靜態加密與備援。把金鑰環和受其保護的票證放在同一個未做存取隔離的 Redis，只適合這個本機練習。容器有 AOF 與 volume，服務仍依賴單一 Redis。

- [ASP.NET Core 的 Data Protection 金鑰儲存提供者](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-10.0)
- [ASP.NET Core Cookie authentication 的 ITicketStore](https://learn.microsoft.com/dotnet/api/microsoft.aspnetcore.authentication.cookies.iticketstore?view=aspnetcore-10.0)
- [Redis SET 與 TTL](https://redis.io/docs/latest/commands/set/)
- [Redis Lua 腳本](https://redis.io/docs/latest/develop/programmability/eval-intro/)
