# Grafana k6 雙 AP 快取效能對照

使用相同商品查詢與固定到達率，比較暖快取、冷快取與 Redis 中斷降級。每秒安排 40 次迭代，持續 30 秒。每輪限送 1,200 筆商品摘要 GET，A、B 各收到 600 筆，即使排程在結束邊界多啟動一次迭代，仍維持相同的 HTTP 負載。

## 使用 Docker Compose 與 PowerShell 7

準備可執行 Linux 容器的 Docker、Docker Compose 與 PowerShell 7。把 `k6-cache-comparison.zip` 和原本的 `redis-degradation-dotnet10.zip` 解壓縮到同一個父目錄。在有 `Run-CacheComparison.ps1` 的目錄執行。

```powershell
pwsh -File ./Run-CacheComparison.ps1 -ApiProject ../redis-degradation-dotnet10
```

腳本使用 `grafana/k6:2.4.0`，每輪建立獨立的 AP A、AP B、Redis 與 SQL Server，原則上由主機的 5149、5150 存取兩個 AP。k6 從 Compose 網路發出商品查詢。Redis 停止操作只作用於本輪新建的容器。各輪完成後會清除本輪專案與練習資料。

| 情境 | 初始條件 |
| --- | --- |
| `warm` | Redis 已存有這批商品的摘要回應。 |
| `cold` | Redis 可用，商品摘要與兩個 AP 的本機快照均未暖機。 |
| `outage` | 商品 1 到 4 的本機快照已準備，Redis 已停止，兩台 AP 都已進入降級。 |

k6 以相同的商品、`Host` 與輪替順序執行三輪。前 5 秒與全程 30 秒的請求指標依發送時間歸類，另外在兩個時間點向 A、B 擷取 SQL 讀取計數。診斷請求與準備流量不計入測試的 HTTP 指標。

## 門檻與讀法

整輪 p95 小於 300 毫秒、HTTP 錯誤率小於 1%、內容檢查通過率大於 99%，並要求沒有遺漏迭代及兩個 SQL 採樣都有成功。回 `503` 的請求計入錯誤率。整輪 RPS 和成功 RPS、全部請求的 p95 和成功請求的 p95 分開呈現。

腳本會輸出 `K6_CASE` 結果供比對。若 k6 回 `99` 且確有門檻未通過，仍會保留該輪觀測值，以便了解差異。先查看遺漏迭代、A／B 請求數與 SQL 採樣是否可用，再解讀各情境的效能差異。
