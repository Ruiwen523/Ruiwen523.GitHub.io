# ASP.NET Core 10 商品 API Output Cache

安裝 .NET 10 SDK，在解壓縮後的 `output-cache-dotnet10` 目錄啟動 API。

```powershell
dotnet run --project ./ProductApi/ProductApi.csproj --no-launch-profile -- --urls http://127.0.0.1:5137
```

保持 API 執行，在另一個 PowerShell 7 視窗從相同目錄執行驗證。每次完整驗證使用全新啟動的 API，因為驗證會更新商品 1 與累計計數。

```powershell
pwsh -File ./Test-OutputCache.ps1
```

用 Chrome 開啟 `http://127.0.0.1:5137/`，開啟 DevTools 的 Network 面板，保持 **Disable cache** 未勾選。各按兩次 **Query server cache**、**Query browser cache**，比較請求是否送到 API，以及端點與來源讀取次數。兩個按鈕使用商品 4，與驗證腳本使用的商品分開。

| 方法 | 路徑 | 用途 |
| --- | --- | --- |
| `GET` | `/products/1?view=summary` | 查摘要，可改為 `view=detail` 看完整欄位 |
| `PATCH` | `/products/1` | 送出 `{"name":"Mechanical Keyboard Pro"}` 更新名稱與版本 |
| `GET` | `/lab/stats/1` | 查該商品收到的 GET、端點執行與來源讀取次數 |
| `GET` | `/browser/products/4?view=summary` | 使用瀏覽器 HTTP 快取的對照組 |

商品、資料快取和伺服器回應快取都在程序記憶體中。重啟 API 會重設商品版本與計數。
