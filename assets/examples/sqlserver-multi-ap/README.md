# ASP.NET Core 10 與 SQL Server 多 AP 共用登入

兩個 API 共用 SQL Server 的登入票證和 Data Protection 金鑰。`dbo.AccountTickets` 以帳號雜湊為主鍵，每個帳號只保留一份有效票證。新登入更新同一資料列。續期與登出都同時比對帳號和該次登入的識別碼。

## 啟動練習環境

需要支援 Linux x64 容器的 Docker Engine、Docker Compose 與 PowerShell 7.2 以上。在範例根目錄執行。

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host -Prompt '輸入符合 SQL Server 複雜度要求的演練密碼' -MaskInput
$env:DEMO_PASSWORD = Read-Host -Prompt '輸入示範登入密碼' -MaskInput
$env:SESSION_TTL_SECONDS = '30'
docker compose up -d --build --wait --wait-timeout 120
docker compose ps
```

| 服務 | 位址 | 用途 |
| --- | --- | --- |
| AP A | `http://127.0.0.1:5081` | 初始化資料庫，提供登入、查詢與登出。 |
| AP B | `http://127.0.0.1:5082` | 使用同一份票證和金鑰。 |
| SQL Server | `sqlserver,1433` | 在 Compose 網路內提供資料庫。 |

如果主機埠已有人使用，可先設定 `AP_A_PORT` 與 `AP_B_PORT`，驗收腳本也會讀這兩個變數。`GET /healthz` 檢查 AP 是否回應，`GET /readyz` 會再檢查 SQL Server 與兩張資料表是否存在。等待 A、B 都就緒再開始。

## 驗證登入生命週期

在啟動 Compose 的同一個 PowerShell 工作階段執行。

```powershell
pwsh -NoProfile -File ./Test-LoginFlow.ps1
```

腳本會重啟 `ap-a`，驗證跨 AP 查詢、重啟後仍登入、跨 AP 登出、同一份 Cookie 到期後被拒絕，以及兩個 AP 併發登入後只有一份有效票證。`SESSION_TTL_SECONDS` 預設為 300 秒，可設定 1 至 3600 秒。若延長 TTL，請以 `-ExpiryTimeoutSeconds` 將測試等待時間設得比 TTL 長。

手動操作可用兩個獨立的 Cookie 容器。兩個 POST 都需帶 `X-Demo-Request: 1`，登入另需 `Content-Type: application/json`。

1. 匿名呼叫 `GET /me`，會回 `401`。
2. 在 A 發出 `POST /login`，送出 `username` 為 `demo` 及 `password` 為 `DEMO_PASSWORD` 的 JSON。成功時回 `204` 並設定 `SqlServerMultiAp.Auth`。
3. 以同一份 Cookie 呼叫 B 的 `GET /me`。成功回 `200`，`instance` 為 `B`。連兩個 AP 時都使用 `127.0.0.1`。
4. 從 B 登出，再以登出前保留的 Cookie 呼叫 A，應回 `401`。
5. 於 A 登入後，改用另一個沒有 Cookie 的客戶端在 B 登入。兩個 AP 都只接受第二次登入的 Cookie。

## 關閉服務與儲存設定

```powershell
docker compose down
Remove-Item Env:MSSQL_SA_PASSWORD -ErrorAction SilentlyContinue
Remove-Item Env:DEMO_PASSWORD -ErrorAction SilentlyContinue
Remove-Item Env:SESSION_TTL_SECONDS -ErrorAction SilentlyContinue
```

`down` 會保留具名的 `sqlserver-data` volume，內含資料庫、票證與金鑰環。重啟同一個 volume 時沿用原 SQL Server 密碼。到期資料列會因查詢條件而失效。若長期運行，可依 `ExpiresUtc` 排程清理，並另外規劃金鑰備份及退役。

範例使用 loopback HTTP、SQL Server Developer 映像與本機的 `sa` 啟動帳號。共用環境需配置正式身分來源、HTTPS、具有適當權限的資料庫帳號、受信任的資料庫憑證及金鑰靜態加密。這個版本的 Cookie 與金鑰環由 SQL Server 版專案重新建立，升級既有練習時請重新登入。

[Microsoft Learn：Data Protection 金鑰儲存提供者](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-10.0#entity-framework-core) · [Microsoft Learn：Cookie 票證儲存介面](https://learn.microsoft.com/dotnet/api/microsoft.aspnetcore.authentication.cookies.iticketstore?view=aspnetcore-10.0)
