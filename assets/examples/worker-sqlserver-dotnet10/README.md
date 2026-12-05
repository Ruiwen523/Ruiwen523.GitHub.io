# .NET 10 Worker Service × SQL Server 報表範例

報表 API 將工作放進 SQL Server，兩個 Worker 執行同一份 `BackgroundService` 程式。請求可以手動建立報表，Worker 也會按 UTC 時段建立排程工作。CSV 與成功狀態在同一筆資料庫交易中提交。

## 啟動

使用支援 Linux x64 容器的 Docker Engine 與 Docker Compose，並準備 PowerShell 7。SQL Server 使用 `2025-latest` 的 Developer 容器。在包含 `compose.yaml` 的目錄執行下列指令，並輸入一組符合 SQL Server 複雜度要求的演練密碼。

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host -Prompt '輸入 SQL Server 演練密碼' -MaskInput
docker compose up -d --build --wait --wait-timeout 120
docker compose ps
```

SQL Server 驗證就緒後，API 初始化工作表。API 的 `/healthz` 回 `200` 後，Compose 啟動 Worker A、B。API 對宿主機開放 `http://127.0.0.1:5101`，SQL Server 連接埠僅供 Compose 網路使用。範例的 SQL 帳號與連線憑證設定供本機演練。

## 手動匯出 CSV

```powershell
$root = 'http://127.0.0.1:5101'
$queued = Invoke-WebRequest -Uri "$root/reports" -Method Post -ContentType 'application/json' -Body '{"workSeconds":1}'
$id = ($queued.Content | ConvertFrom-Json).jobId
Invoke-RestMethod "$root/reports/$id"
```

建立工作回應 `202`。在狀態變成 `Succeeded` 後，用 `Invoke-RestMethod "$root/reports/$id/download"` 讀取 CSV，也可加上 `-OutFile sample-report.csv` 保存。

## 自動驗收

```powershell
pwsh -NoProfile -File ./Test-ReportFlow.ps1
```

腳本會驗證手動匯出、排程去重、兩個 Worker 分別領取工作、優雅關閉時釋放領取權，以及強制中止後由另一個 Worker 接手。它會停止並重新啟動這個 Compose 專案中的 Worker，請讓這兩個 Worker 專供此次演練。示範工作最多模擬 5 秒，領取租約為 10 秒。

要停止服務請執行 `docker compose down`。具名 volume 會保存 SQL Server 資料，再次啟動時請沿用初始化時的密碼。請將密碼留在目前 PowerShell 工作階段，分享畫面時使用 `docker compose ps` 或驗收腳本輸出。
