# ASP.NET Core 10 網頁 HTTP 快取練習

同源商品查詢頁沿用 `IMemoryCache` 範例的商品測試資料、版本和改名端點。瀏覽器以 HTTP 回應標頭決定是否重用資料，API 以 `IMemoryCache` 減少讀取資料來源。網頁右側的伺服器計數來自獨立的 `no-store` 端點。

## 啟動

使用 .NET 10 SDK，在解壓後的範例根目錄執行。

```powershell
dotnet run --project ./ProductApi/ProductApi.csproj --no-launch-profile -- --urls http://127.0.0.1:5135
```

在 Chrome 開啟 `http://127.0.0.1:5135`，開 DevTools 的 Network 面板並取消勾選 **Disable cache**。可在請求列表篩選 `products/1`，用 Headers 檢查網路上的狀態碼及標頭。計數端點也會出現在 Network，但不會增加商品查詢次數。

## 觀察兩層快取

| 操作 | 核對項目 |
| --- | --- |
| 選商品 `1`、`max-age`，在 60 秒內連續按兩次一般查詢 | 第一次從 API 取得 `200` 與 `ETag`，第二次可從瀏覽器快取取回。同一個商品的伺服器 GET 計數只增加一次。 |
| 按強制驗證 | 檢查 `If-None-Match`、Network `304` 及畫面仍可顯示的商品資料。 |
| 用下方 PowerShell 從另一個客戶端改名，再按強制驗證 | 原瀏覽器送出先前版本的驗證值，API 回新版 `200`、JSON 及新的 `ETag`。 |
| 選 `no-store`，連續按兩次一般查詢 | 兩次都到 API 取得 `200`，伺服器仍可從 `IMemoryCache` 取得商品。 |

```powershell
Invoke-RestMethod 'http://127.0.0.1:5135/products/1' -Method Patch `
  -ContentType 'application/json' -Body '{"name":"Mechanical Keyboard V2"}'
```

商品資料與所有計數都在記憶體。以 `Ctrl+C` 停止 API 再啟動可以回到初始資料。Chrome 的 HTTP 快取獨立存在，重跑冷快取演練時可清除瀏覽器快取，或使用新的訪客瀏覽器工作階段。變更 `/assets` 中的檔案時，重新產生檔名末尾的內容指紋，並同步更新 `index.html` 的參照。
