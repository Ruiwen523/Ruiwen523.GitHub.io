# ASP.NET Core 10 商品 API 記憶體快取

範例使用 ASP.NET Core 共用框架內建的 `IMemoryCache`。商品資料預載在記憶體中，查詢會回傳 `cache`、`sourceReads` 與商品的 `version`，用來觀察讀取流程。

## 啟動

使用 .NET 10 SDK，在解壓後的範例目錄執行下列指令。

```powershell
dotnet run --project ./ProductApi/ProductApi.csproj --no-launch-profile -- --urls http://127.0.0.1:5131
```

| 商品 ID | 到期設定 |
| --- | --- |
| `1` | 絕對到期 8 秒 |
| `2` | 滑動到期 5 秒 |
| `3` | 絕對到期 10 秒，滑動到期 5 秒 |
| `4` | 絕對到期 60 秒，供更新測試 |

## 查詢與更新

在另一個 PowerShell 7 視窗執行。連續查詢同一商品時，若快取有效，第二次會回傳 `cache = hit` 且讀取次數維持一樣。商品更新後，下一次查詢會讀取新版本。

```powershell
$api = 'http://127.0.0.1:5131'
Invoke-RestMethod "$api/products/4"
Invoke-RestMethod "$api/products/4"
Invoke-RestMethod "$api/products/4" -Method Patch -ContentType 'application/json' `
  -Body '{"name":"Monitor Arm Pro"}'
Invoke-RestMethod "$api/products/4"
```

## 自動驗收

讓 API 使用剛啟動的測試資料，在另一個 PowerShell 7 視窗切到範例目錄後執行。

```powershell
pwsh -NoProfile -File ./Test-CacheFlow.ps1
```

腳本會查詢四筆商品、等待到期並修改第 4 筆商品。先以 `Ctrl+C` 停止 API 再重新啟動，即可重跑驗收。重啟也會還原範例商品及讀取計數。
