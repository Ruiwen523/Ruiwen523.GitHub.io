# ASP.NET Core 10 多 AP 快取一致性

Docker Compose 啟動 AP A、AP B、Redis 與 SQL Server。範例用兩個實驗重現清除回應快取後的舊版回填，以及熱門商品失效後的跨 AP 回源。只有兩個 API 對主機開放，測試請求使用相同的 `Host: products.demo`。

## 比較修正前後

需要能執行 Linux 容器的 Docker、Docker Compose 與 PowerShell 7。從 `compose.yaml` 所在目錄執行。以下第一行產生只用於本次練習的 SQL Server 密碼，留在目前的 PowerShell 工作階段。

```powershell
$env:MSSQL_SA_PASSWORD = 'Lab!' + [guid]::NewGuid().ToString('N')
$env:CACHE_MODE = 'baseline'
docker compose up -d --build
pwsh -File ./Test-CacheConsistency.ps1 -Mode baseline
docker compose down --volumes

$env:CACHE_MODE = 'protected'
docker compose up -d --build
pwsh -File ./Test-CacheConsistency.ps1 -Mode protected
docker compose down --volumes
```

測試腳本會等待兩台 AP 就緒。每種模式從空的 Redis 與版本 `1` 的商品開始，驗收會修改商品資料。`docker compose down --volumes` 會清除這個 Compose 例項的容器及演練資料，請在本範例目錄使用。

| 路徑 | 用途 |
| --- | --- |
| `http://127.0.0.1:5143` | AP A |
| `http://127.0.0.1:5144` | AP B |
| `GET /products/1?view=summary` | 商品摘要，可改成 `view=detail` |
| `PATCH /products/1` | 更新商品名稱，請求示例為 `{"name":"Mechanical Keyboard Pro"}` |
| `GET /lab/stats` | 查目前節點的 GET、端點執行、完整商品讀取、版本讀取與租約等待次數 |
| `/lab/gate/...` | 驗收腳本使用的同步點，精準控制讀寫順序 |

兩種模式的暖快取請求都能重用商品回應。基準模式會驗證晚到的 `v1` 回填和兩個節點各自回源。保護模式則驗證更新成功後的新請求會讀 `v2`，同商品同版本的一批冷查詢只執行一次完整商品讀取。診斷同步點供本機練習與驗收使用。
