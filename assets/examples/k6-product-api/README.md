# Grafana k6 商品 API 負載測試

此範例對同一個 ASP.NET Core 10 商品查詢端點執行冒煙、固定到達率及分階段加壓，再安排一輪預期失敗的控制組，以確認門檻會影響 k6 的結束代碼。

## 使用 Docker 與 PowerShell

準備 Docker Compose、可執行 Linux 容器的 Docker，以及 PowerShell 7。從同一個父目錄解開本站的 `k6-product-api.zip` 和雙 AP 範例 `redis-output-cache-dotnet10.zip`，保留各自的資料夾。完整演練使用 `grafana/k6:2.4.0`。

```powershell
pwsh -File ./Run-K6Profiles.ps1 -ApiProject ../redis-output-cache-dotnet10
```

腳本會啟動獨立的商品 API、Redis、SQL Server，使用 5147 與 5148 的本機連接埠。k6 容器在同一個 Compose 網路向 AP A 送出請求。每輪前後，腳本讀取 A 的診斷計數，核對實際收到的請求、端點執行與 SQL 讀取增量，最後停止這個專用的 Compose 專案。

## 使用本機 k6 逐輪操作

先獨立啟動商品 API，保留預設的 AP A 連接埠 5141。從此範例目錄執行以下指令。使用其他本機連接埠時，可在每行加入 `-e LAB_BASE_URL=http://127.0.0.1:自訂連接埠`。

```powershell
k6 run -e LAB_PROFILE=smoke ./product-load.js
k6 run -e LAB_PROFILE=fixed ./product-load.js
k6 run -e LAB_PROFILE=ramp ./product-load.js
k6 run -e LAB_PROFILE=smoke -e LAB_EXPECTED_VERSION=999 ./product-load.js
$LASTEXITCODE
```

| 設定 | 流量與觀測 |
| --- | --- |
| `smoke` | 初始環境下一次查詢，驗證狀態、商品識別與版本，並建立快取。 |
| `fixed` | 每秒啟動 10 次迭代，持續 30 秒。 |
| `ramp` | 由每秒 10 次開始，分段加到 30、60 次，再降到 10 次，共 35 秒。 |
| `LAB_EXPECTED_VERSION=999` | 在種子版本為 1 的商品上，故意讓內容檢查失敗。HTTP 回應仍可能成功，k6 則因 `checks` 門檻回傳 `99`。 |

每個迭代發送一次 `GET /products/1?view=summary`。固定與分階段測試檢查 `dropped_iterations`，以確認負載產生器能啟動預定的迭代。用相同的查詢、資料與快取狀態比對不同版本的測試結果。
