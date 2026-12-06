# ASP.NET Core 10 多 AP Output Cache

兩個 ASP.NET Core 10 API 共用 Redis 回應快取與 SQL Server 商品資料。Compose 只向主機開放兩個 API，Redis 與 SQL Server 由容器網路存取。

## 啟動與驗收

安裝 Docker、Docker Compose 與 PowerShell 7。Docker Desktop 請使用 Linux 容器。從有 `compose.yaml` 的目錄執行下列指令。第一行產生本次演練的 SQL Server 密碼，留在目前 PowerShell 程序的環境變數。

```powershell
$env:MSSQL_SA_PASSWORD = 'Lab!' + [guid]::NewGuid().ToString('N')
docker compose up -d --build
pwsh -File ./Test-CacheFlow.ps1
```

腳本會等待服務就緒，從商品版本 `1` 開始驗證。它會把商品 `1` 改名並遞增版本。重跑整套驗收前先清除本示範的容器與資料卷，再重新啟動服務。

```powershell
docker compose down --volumes
```

## 操作入口

| 入口 | 用途 |
| --- | --- |
| `http://127.0.0.1:5141` | AP A |
| `http://127.0.0.1:5142` | AP B |
| `GET /healthz` | 啟動就緒狀態 |
| `GET /products/1?view=summary` | 商品摘要，可改成 `view=detail` 查詳情 |
| `PATCH /products/1` | 以 `{"name":"Mechanical Keyboard Pro"}` 更新商品並清除該商品的回應快取 |
| `GET /lab/stats` | 查目前節點收到的商品 GET、端點執行與資料庫讀取計數 |

跨 AP 查詢時使用相同的 `Host: products.demo`。下面兩個請求到達不同 AP，Output Cache 使用相同的 URL 主機名、路徑與查詢參數組合。`X-Generated-By` 和 `X-Generation-Id` 一起保存在快取回應中，可以辨識這個回應最初在哪裡生成。以各 AP 的 `/lab/stats` 確認它是否執行了產生回應的端點。

```powershell
$headers = @{ Host = 'products.demo' }
$urls = @('http://127.0.0.1:5141', 'http://127.0.0.1:5142')
foreach ($url in $urls) {
    $response = Invoke-WebRequest "$url/products/1?view=summary" -Headers $headers
    $response.Headers['X-Generated-By']
    $response.Headers['X-Generation-Id']
}
```

範例使用 SQL Server Developer 版，接受授權條款後適用於開發與測試。AP 在回應快取未命中時直接查商品資料，方便觀察 Redis 的回應快取行為。
