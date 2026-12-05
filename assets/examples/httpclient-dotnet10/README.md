# ASP.NET Core 10 HttpClient 實戰

訂單 API 透過 `IHttpClientFactory` 與 `InventoryClient` 呼叫庫存 API。範例使用可重複觸發的故障，讓重試、斷路與取消都能由庫存端記錄的請求次數驗證。

## 啟動與驗收

在 `compose.yaml` 所在的目錄開啟 PowerShell 7，確認 Docker Engine 已啟動後執行下面三個指令。

```powershell
docker compose up -d --build --wait
docker compose ps
pwsh -NoProfile -File ./Test-HttpClientFlow.ps1
```

| 服務 | 本機位址 | 用途 |
| --- | --- | --- |
| 訂單 API | `http://127.0.0.1:5091` | 透過 Typed Client 查詢庫存、送出保留請求。 |
| 庫存 API | `http://127.0.0.1:5092` | 模擬下游回應，統計請求、取消與保留次數。 |

每次測試以 `X-Lab-Run` 傳入一個測試用 GUID。同一個 GUID 讓庫存 API 把一次呼叫的重試歸在一起。以下查詢成功後，可到庫存 API 核對訂單 API 實際發出的請求次數。

```powershell
$run = [guid]::NewGuid().ToString('D')
Invoke-RestMethod 'http://127.0.0.1:5091/orders/stock/available' -Headers @{'X-Lab-Run' = $run}
Invoke-RestMethod "http://127.0.0.1:5092/lab/attempts/$run"
```

驗收腳本另會檢查 `404`、暫時性 `503`、慢回應、呼叫端取消、斷路器和 `POST`。斷路器驗收會等候前一個取樣區間結束，再送出持續失敗的請求；執行驗收時，請保留這兩個容器給同一次測試。

庫存 API 的測試記錄存於記憶體。保留庫存的 `POST` 會先記錄一次模擬寫入，再刻意回傳 `503`，用來重現「服務端可能已經執行，但呼叫端拿到失敗」的情況。實際系統若允許重送寫入，應在下游持久化冪等鍵與執行結果。

完成後可用 `docker compose down` 關閉演練服務。
