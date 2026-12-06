# ASP.NET Core 10 雙 AP Redis 快取降級

Docker Compose 啟動 AP A、AP B、Redis 與 SQL Server。範例依序驗證 Redis 逾時與連線中斷、有限時間的本機副本、SQL 回源額度，以及 Redis 恢復後重新產生與共用商品回應。

## 啟動與驗收

需要能執行 Linux 容器的 Docker、Docker Compose 與 PowerShell 7。從有 `compose.yaml` 的目錄執行下列指令。第一行會在目前的 PowerShell 工作階段產生本次練習專用的 SQL Server 密碼。

```powershell
$env:MSSQL_SA_PASSWORD = 'Lab!' + [guid]::NewGuid().ToString('N')
docker compose up -d --build
pwsh -File ./Test-RedisDegradation.ps1
```

驗收會刻意暫停、停止及重新啟動本示範的 Redis，也會修改商品資料。驗收前請使用全新啟動的示範環境，勿指向其他系統。執行完畢可清除本專案產生的容器與資料卷。

```powershell
docker compose down --volumes
```

## 操作入口

| 路徑 | 用途 |
| --- | --- |
| `http://127.0.0.1:5145` | AP A |
| `http://127.0.0.1:5146` | AP B |
| `GET /products/1?view=summary` | 商品摘要，可改用 `view=detail` 查詳情。跨 AP 比對時維持 `Host: products.demo`。 |
| `PATCH /products/1` | 以 `{"name":"Mechanical Keyboard Pro"}` 更新名稱與版本。Redis 暫時無法同步時，可由 `202` 與 `cacheSync: pending` 確認 SQL 已提交。 |
| `GET /lab/stats` | 查目前節點的 Redis 故障、降級與 SQL 額度計數。 |
| `/lab/sql-gate` | 控制驗收中的 SQL 工作順序，供本地演練使用。 |

只有 AP 的 HTTP 入口對主機迴路位址開放。Redis 與 SQL Server 由這個 Compose 網路內的容器連線。負載驗收固定各 AP 兩個 SQL 併發額度，超額請求可收到 `503` 及 `Retry-After`。
