---
title: 'Grafana k6 壓力測試系列（二）：用相同負載比較雙 AP 的暖快取、冷快取與 Redis 降級'
author: ruiwen
date: 2026-12-07 00:00:00 +0800
permalink: /posts/grafana-k6-cache-comparison/
last_modified_at: 2026-12-07 00:00:00 +0800
description: 用 Grafana k6 對雙 AP 商品 API 重播相同的固定到達率，對照暖快取、冷快取與 Redis 降級的前五秒、整輪指標及 SQL 回源。
categories: [Blogging, Tutorial]
tags: [k6, 效能測試, ASP.NET Core, Docker, Redis, SQL Server]
render_with_liquid: false
mermaid: true
img_cdn: false
---

商品 API 在暖快取下通過 k6 驗收，部署後第一批查詢或 Redis 停止後仍可能出現不同的結果。若把三次測試的流量、商品種類和節點分配一起改掉，報表就很難看出差異來自哪裡。

這是 **Grafana k6 壓力測試系列第 2 篇**。第 1 篇建立冒煙、固定流量與逐步加壓的驗收流程。本篇讓兩個 ASP.NET Core 10 AP 接收同一組商品查詢，只改每輪開始前的快取與 Redis 狀態。報表同時看前五秒和完整三十秒，再用 AP 計數辨識快取命中、限時本機快照和受限回源各走了多少。[系列第 1 篇：從流量模擬到 API 效能驗收](/posts/grafana-k6-api-load-testing/) · [Redis 故障與雙 AP 快取降級實戰](/posts/aspnet-core-10-redis-cache-degradation/)

[下載 k6 快取對照腳本](/assets/downloads/k6-cache-comparison.zip) · [下載雙 AP 降級商品 API](/assets/downloads/redis-degradation-dotnet10.zip)

## 1. 同一組商品查詢，比較三種起始狀態

兩個 AP 共用 Redis 和 SQL Server。正常時依商品版本存取 Redis Output Cache。Redis 不可用時，每台 AP 可讀自己的限時快照，或使用受限的 SQL 回源。正常與降級路徑共用 SQL 額度，每台最多同時接納兩筆 SQL 工作。沒有名額的請求會收到 `503` 和 `Retry-After`。

| 情境 | 開始前的設定 | 要驗證的問題 |
| --- | --- | --- |
| 暖快取 `warm` | Redis 就緒，商品 `1` 到 `10` 的摘要都已暖好。 | 所有查詢命中共享回應時，AP 還有多少完整 SQL 讀取？ |
| 冷快取 `cold` | Redis 和 SQL 都就緒，商品版本標記已由程式初始化。AP 沒有商品快照，Redis 裡也沒有商品 HTTP 回應。 | 起始流量到達時，有多少工作回源，之後會怎麼改變？ |
| Redis 降級 `outage` | A、B 各自預先保留商品 `1` 到 `4` 的本機快照，然後停止 Redis。 | 有多少查詢能讀本機快照，有多少回源或被拒絕？ |

```mermaid
flowchart LR
  Load[k6 負載 40 次每秒] --> A[AP A]
  Load --> B[AP B]
  A --> R[Redis 共享版本與回應]
  B --> R
  A --- LA[A 的本機快照]
  B --- LB[B 的本機快照]
  A -->|SQL 名額最多 2 個| Sql[SQL Server]
  B -->|SQL 名額最多 2 個| Sql
  Observe[k6 診斷請求] -.->|取得本機計數| A
  Observe -.->|取得本機計數| B
```

## 2. 固定到達率、商品分布與節點分派

每輪使用 `constant-arrival-rate`，三十秒內以每秒 40 次安排迭代，目標為 `1,200` 次。每個負載迭代只送一次商品摘要 GET，失敗時不重送。k6 偶爾會在時間邊界多啟動一次迭代，因此程式只讓索引 `0` 到 `1,199` 發出 HTTP 請求。若可用 VU 不足，仍須從 `dropped_iterations` 及實際請求數核對原先排定的流量。 [Grafana k6：固定到達率](https://grafana.com/docs/k6/latest/using-k6/scenarios/executors/constant-arrival-rate/)

以迭代索引的奇偶交替分配 A、B。每相鄰兩個迭代使用同一個商品 ID，所以兩台都會依序查同一組商品。完整送出 `1,200` 筆時，兩台預期各收到 `600` 筆。若直接用 `index % 10` 取商品，可能讓 A 和 B 分別只查到奇數或偶數 ID。 [Grafana k6：`k6/execution` 的迭代索引](https://grafana.com/docs/k6/latest/javascript-api/k6-execution/)

```javascript
const totalSeconds = 30;
const requestsPerSecond = 40;
const requestLimit = totalSeconds * requestsPerSecond;

export default function () {
    const index = exec.scenario.iterationInTest;
    if (index >= requestLimit) return;

    const node = index % 2 === 0 ? 'A' : 'B';
    const productId = 1 + Math.floor(index / 2) % 10;
    // 後續用 node 和 productId 組合本輪唯一的商品查詢。
}
```

兩台都收到 `GET /products/{id}?view=summary` 和相同的 `Host: products.demo`。暖、冷兩輪的比較才不會因為 Host 或 `view` 不同，讓原本可共享的 Redis Output Cache 分成多個變體。跟上一份 k6 入門練習相比，這次固定用兩台 AP，並用相同速率跑三個情境。

## 3. 每輪重建環境，分開暖機、冷啟與故障準備

驗收工具為每輪準備乾淨的 SQL 種子資料、Redis 和 AP 程序。保留同一組設定，避免上一輪留下商品回應或本機快照。所有暖機及探測都在正式計時之前完成。

1. **暖快取**先由 A 查商品 `1` 至 `10` 的摘要並放入共享 Redis。B 用相同 Host 和視圖確認十份摘要都重用 A 的 `X-Generation-Id`，而且 B 的商品端點執行和 SQL 讀取次數沒有增加。
2. **冷快取**等服務就緒後直接開始負載。健康檢查和讀取統計可以執行，正式開始前不查商品端點。Redis 內的版本標記在 API 啟動時已初始化，因此這輪模擬的是資料與 HTTP 回應未暖機。
3. **降級**先讓 A 查商品 `1` 至 `4` 的摘要，讓 B 查這四個商品的詳情。兩個視圖使用不同的 Output Cache 鍵，促使兩台分別取得各自的本機快照。停止 Redis 後，分別從 A、B 查商品 `1`，確定兩台均回報 `X-Cache-Path: stale`，再取正式基準。

`stale` 是這次回應走本機快照的標記。練習沒有更新商品，同一份快照在 SQL Server 也可以仍是目前版本。未預先暖機的商品若成功由 SQL 回源，之後同節點也可能從這次讀到的本機快照回應。這讓降級結果能反映三十秒內的快照建立過程。

## 4. 分開計算前五秒與整輪，再看 SQL 增量

整輪 p95 是一個重要摘要。若冷快取只讓最初少量請求變慢，三十秒統計可能看不清楚起始變化。每輪會另外記錄發出時間落在前五秒的 GET，將這批請求的 p95、錯誤率與成功吞吐量和全程並列。請求若在第五秒後才回應，仍歸到發出的時間窗。各種快取回應路徑則統計整輪。

```mermaid
flowchart LR
  Setup[準備情境與讀取各 AP 基準] --> Start[0 秒 正式負載開始]
  Start --> Early[5 秒 取得各 AP 統計]
  Early --> Finish[30 秒 取得各 AP 統計]
  Finish --> Summary[比對前五秒與全程的 k6 指標及 SQL 增量]
```

商品負載用 `purpose:load` 標籤。`setup()` 在負載開始前取得 A、B 的 `/lab/stats` 基準，另在第 `5` 秒與第 `30` 秒各啟動一次單迭代情境，用 `http.batch()` 向兩台擷取標成 `purpose:stats` 的診斷數據。報表把兩台的 `sourceReads` 分別扣除自己的基準，得出已啟動的完整商品 SQL 查詢增量。診斷是排程時間點的計數快照，與商品 HTTP 的開始時間取樣會有短暫交界。 [Grafana k6：標籤與篩選](https://grafana.com/docs/k6/latest/using-k6/tags-and-groups/)

| 項目 | 在報表裡怎麼看 |
| --- | --- |
| 商品總 RPS | 時間窗內發出的負載請求數除以 `5` 或 `30` 秒。管理請求獨立計量。 |
| HTTP `200` 的 RPS 與 p95 | 只納入狀態碼為 `200` 的回應，用來和含錯誤回應的整體 RPS、p95 比較。商品內容還需通過另外的檢查。 |
| HTTP 錯誤率與商品檢查 | HTTP 是否成功和 JSON 的商品 ID、版本是否正確，各由對應門檻確認。 |
| 整輪回應路徑 | `normal`、`stale`、`sql-fallback` 分別是正常路徑、本機快照、成功的受限 SQL 回源，另記錄 `503` 或其他回應。`sql-fallback` 是 HTTP 回應數，`sourceReads` 是 SQL 工作次數。同鍵的請求可能一起等待同一次 SQL 查詢。 |
| `dropped_iterations` | 未能開始的負載迭代數。必須和實際請求量一起讀。 |

效能與商品內容門檻都以整輪計算。p95 應 `<300 ms`、HTTP 錯誤率 `<1%`、商品檢查率 `>99%`，遺漏迭代需為 `0`。兩次 SQL 採樣也都要成功，缺少時以 `N/A` 呈現。前五秒指標提供定位起始問題的線索。k6 結束碼 `99` 表示有門檻未通過，工具會保留這輪的結果供比較。 [Grafana k6：Thresholds](https://grafana.com/docs/k6/latest/using-k6/thresholds/)

```javascript
const gates = {
    p95: ['http_req_duration{purpose:load}', 'p(95)<300'],
    httpErrors: ['http_req_failed{purpose:load}', 'rate<0.01'],
    domainChecks: ['checks{purpose:load}', 'rate>0.99'],
    noDrops: ['dropped_iterations', 'count==0'],
    statsFirst: ['cache_stats_samples{window:first}', 'count==1'],
    statsTotal: ['cache_stats_samples{window:total}', 'count==1'],
};
```

## 5. 用 Docker Compose 跑完相同負載的三輪實驗

準備 PowerShell 7 和可執行 Linux 容器的 Docker Compose。把兩個下載包解壓到同一層。切到含 `Run-CacheComparison.ps1` 的目錄，指定旁邊的商品 API 範例資料夾。

```powershell
pwsh -File ./Run-CacheComparison.ps1 -ApiProject ../redis-degradation-dotnet10
```

腳本以 `grafana/k6:2.4.0` 容器執行 `cache-comparison.js`，啟動兩台 AP、Redis 與 SQL Server。主機上的預設位址是 A 的 `127.0.0.1:5149` 和 B 的 `127.0.0.1:5150`。k6 透過同一個 Compose 內部網路送出商品查詢，每輪完成後清除該輪練習專案。執行時讓腳本獨自準備快取、停止 Redis 和讀取診斷，以保留三輪可比較的起始狀態。

| 步驟 | 核對內容 |
| --- | --- |
| `warm` | 確認預先查詢的十個摘要有共享回應，然後記錄負載開始前的 AP 基準。 |
| `cold` | 確認這輪從新環境開始。查看前五秒的 p95 與 SQL 增量，再比對整輪。 |
| `outage` | 確認兩個 AP 的本機快照就緒，Redis 停止後觸發兩次 `stale` 探測。正式流量再比對各回應路徑與 SQL 讀取。 |
| 門檻 | 檢視每輪的 `K6_CASE` 結果，從 k6 結束碼 `0` 或 `99` 對照各項門檻。外層腳本還會核對 k6 向 A、B 各送了 `600` 筆、沒有遺漏迭代，以及兩個時間窗的 SQL 採樣均可用。 |

## 6. 讀懂前五秒、全程及門檻結果

先對照三輪的實際請求數和遺漏迭代，確認各輪都送出了 `1,200` 筆，兩台分派也維持平衡。再比較前五秒的完整 SQL 查詢和 p95，找出起始時差異。讀全程時，除了整體 RPS 和 p95，也要比較 HTTP `200` 的 RPS、p95 及 `503`。這樣即使拒絕比成功回應更快，也能看出成功完成的查詢是否變少。

![相同流量下三種快取狀態的前五秒結果與 SQL 回源](/assets/img/posts/k6-cache-comparison/first-five-seconds.png)

![暖快取、冷快取和 Redis 降級的三十秒完整試驗結果](/assets/img/posts/k6-cache-comparison/full-run.png)

![三種情境的 p95、錯誤率、內容檢查與遺漏迭代門檻](/assets/img/posts/k6-cache-comparison/thresholds.png)

### Docker Compose 實測結果

三輪都送出 `1,200` 筆商品 GET，A、B 各 `600` 筆，沒有遺漏迭代。每輪的前五秒都送出 `200` 筆。HTTP 錯誤率皆為 `0%`，因此整體 RPS、p95 均與 HTTP `200` 樣本相同。

| 情境 | 時間窗 | 請求數 | 總 RPS／HTTP `200` RPS | 整體／HTTP `200` p95（毫秒） | SQL 查詢 A／B |
| --- | --- | --- | --- | --- | --- |
| 暖快取 | 前 5 秒 | 200 | 40／40 | 2.55／2.55 | 0／0 |
| 冷快取 | 前 5 秒 | 200 | 40／40 | 4.56／4.56 | 10／3 |
| Redis 降級 | 前 5 秒 | 200 | 40／40 | 2.58／2.58 | 6／6 |
| 暖快取 | 全程 30 秒 | 1,200 | 40／40 | 2.23／2.23 | 0／0 |
| 冷快取 | 全程 30 秒 | 1,200 | 40／40 | 2.23／2.23 | 10／3 |
| Redis 降級 | 全程 30 秒 | 1,200 | 40／40 | 1.11／1.11 | 6／6 |

暖快取與冷快取三十秒的 p95 四捨五入後都是 `2.23 ms`。差異出現在前五秒。冷快取已執行 `13` 次 SQL 查詢，之後完整商品 SQL 讀取沒再增加。冷資料逐步填入共享快取後，後續也能受益。

Redis 降級一開始每個節點已有四個商品的本機快照，另外六個商品在各自節點回源，共 `12` 次 SQL 查詢，且都在前五秒的診斷點前發生。整輪有 `1,188` 筆走 `stale`、`12` 筆走 `sql-fallback`，沒有 `503`。降級的短 p95 反映這輪多數流量由本機快照送出。

三輪的整輪 p95、HTTP 錯誤率、商品檢查、遺漏迭代和兩個 SQL 採樣門檻均通過，k6 結束碼都是 `0`。

這次測試固定十個商品、摘要 GET、同一台 Docker 開發機和固定到達率。若要用這個方法做正式效能驗收，可根據實際服務目標換成代表性流量組成和業務檢查，並把量測結果連同該輪的環境及快取條件保存。

若要進一步定位哪台 AP 變慢，以及請求的時間花在 Redis 版本檢查還是 SQL 指令，可以在同一套雙 AP 上加入指標、分散式追蹤與結構化日誌。[OpenTelemetry 與正式環境排障](/posts/aspnet-core-10-opentelemetry/)

## 7. 常見問題

### 為什麼暖讀與冷讀都要用同一個 Host？

ASP.NET Core Output Cache 預設把主機和路徑納入快取鍵。不同 Host 可能各自建立回應，也會讓兩個 AP 無法分享同一個熱商品摘要。這次用固定的 `products.demo`，並交替連進兩台 AP。

### 為什麼前五秒和整輪的 SQL 次數可能相同？

冷查詢集中在剛開始時。若前五秒內已把需要的商品回應或本機快照建立，後續相同查詢即可重用，不會再增加完整 SQL 讀取。可用 `X-Cache-Path` 和該節點計數一起確認實際走的路徑。

### 所有請求都是每秒 40 次，為什麼成功 RPS 可能較低？

每秒 40 次是到達率目標，總請求 RPS 也會計入收到 `503` 的查詢。成功 RPS 只計成功回應。另看 `dropped_iterations`，可以分辨負載沒有送出與 API 收到後拒絕這兩種狀況。

### 第五秒的 SQL 統計為何不能逐筆對上前五秒 HTTP 回應？

HTTP 落在何秒，以 k6 發出請求的時間分組。SQL 統計是另一個診斷請求到達 AP 時看到的累計值。兩個 AP 的快照也可能差數毫秒。這兩種量測用來對照趨勢，若需要逐筆追蹤，可以再加連結 HTTP 與 SQL 的追蹤資料。

### `outage` 的 `stale` 多，能直接判定資料已經過時嗎？

`stale` 說明 AP 當下使用自己的限時快照。快照是否落後要看快照版本與 SQL Server 的目前版本。本篇故障輪只執行讀取，另篇降級演練才會在 Redis 暫停期間更新商品。 [Redis 降級演練](/posts/aspnet-core-10-redis-cache-degradation/)
