# ASP.NET Core 10 商品 API 多 AP 快取

兩個 API 執行個體使用各自的記憶體快取、共用的 Redis 和同一個 SQL Server。一般查詢使用 `HybridCache`。滑動到期的對照直接使用 Redis 的 `IDistributedCache`，並使用獨立的快取鍵。

## 啟動 SQL Server 與 Redis

準備 .NET 10 SDK、PowerShell 7.2 以上，以及可執行 Linux x64 容器的 Docker。在解壓後的範例根目錄執行。

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host -Prompt '輸入 SQL Server 演練密碼' -MaskInput
docker compose up -d --wait --wait-timeout 120
```

用符合 SQL Server 複雜度要求的演練密碼。兩個服務只綁定本機回環位址。SQL Server 使用 Developer 映像，示範連線使用 `sa` 和自簽憑證。

## 用 dotnet run 啟動兩個 API

第一個終端機啟動 A，沿用已設定的密碼。

```powershell
$env:Lab__Node = 'A'
$env:Database__Initialize = 'true'
dotnet run --project ./ProductApi/ProductApi.csproj --no-launch-profile -- --urls http://127.0.0.1:5133
```

另開終端機，等 A 的 `/healthz` 回 `ready` 再用同一個演練密碼啟動 B。

```powershell
Invoke-RestMethod 'http://127.0.0.1:5133/healthz'
$env:MSSQL_SA_PASSWORD = Read-Host -Prompt '輸入同一個 SQL Server 演練密碼' -MaskInput
$env:Lab__Node = 'B'
$env:Database__Initialize = 'false'
dotnet run --project ./ProductApi/ProductApi.csproj --no-launch-profile -- --urls http://127.0.0.1:5134
```

## 驗收

在第三個終端機從範例根目錄執行腳本。

```powershell
pwsh -NoProfile -File ./Test-CacheFlow.ps1
```

| 端點 | 用途 |
| --- | --- |
| `GET /products/{id}` | 商品查詢依序使用本機快取、Redis 與 SQL Server。 |
| `GET /products/{id}/fresh` | 直接讀取 SQL Server，也會計入該台 AP 的來源讀取次數。 |
| `GET /products/{id}/sliding` | 對照 Redis 滑動到期。每次在有效期內讀取會刷新 5 秒閒置期限，總存放時間最多一分鐘。 |
| `PATCH /products/{id}` | 傳入 `{"name":"新名稱"}`，更新 SQL 版本並讓該商品兩種快取鍵失效。 |

`sourceReads` 是該執行個體成功讀取此商品 SQL 資料的累計次數。驗收腳本假設原始商品版本全為 `1`、Redis 未載入商品，以及 A、B 尚未查詢商品。重跑前先以 `Ctrl+C` 停止兩個 API，再由設有演練密碼的終端機執行 `docker compose down`。下次 `up` 會重新準備範例資料。
