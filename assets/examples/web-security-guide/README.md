# 私人筆記：.NET 10 Web 安全教學範例

這是一個小型 Razor Pages 應用：自行註冊、登入、建立／編輯／刪除自己的純文字筆記。它用 ASP.NET Core Identity 的 UserManager、SignInManager 與密碼雜湊機制，並由 EF Core SQLite 儲存使用者與筆記。

所有命令以解壓縮後的 `web-security-guide/` 為工作目錄。使用 .NET 10 SDK；`global.json` 允許已安裝的穩定 10.0 feature band。專案目標為 `net10.0`，套件固定為 10.0.15，MSTest 為 4.5.3。版本固定便於重現，仍應定期核對官方支援與安全修補，再重新建置測試。

## 建置與測試

在 PowerShell 執行：

```powershell
dotnet --list-sdks
dotnet --list-runtimes
dotnet restore WebSecurityGuide.sln
dotnet build WebSecurityGuide.sln -c Release --no-restore
dotnet test PrivateNotes.Tests/PrivateNotes.Tests.csproj -c Release --no-build --no-restore
```

測試使用隔離的 SQLite 檔案，走真實 Razor 表單、註冊登入、Identity、antiforgery 與授權流程，沒有測試登入端點或正式環境預設帳密。測試狀態位於編譯輸出中的 `test-state/`，不會使用下方手動演練的資料庫。測試用虛構密碼只存在測試專案，不可作為真實帳號密碼。

## 啟動本機 HTTPS 演練

先確認本機已有可用的 SDK 開發憑證。下列 `--check` 只檢查，不會變更信任設定；若不存在或瀏覽器不信任，請依作業系統與組織政策設定適合的本機憑證，不要把略過 TLS 驗證當成正式解法。

```powershell
dotnet dev-certs https --check
$demoRoot = (Get-Location).Path
$env:Notes__DatabasePath = Join-Path $demoRoot '.local-data/notes.db'
$env:Notes__KeyDirectory = Join-Path $demoRoot '.local-keys'
$env:Notes__InitializeDatabase = 'true'
dotnet run --project PrivateNotes/PrivateNotes.csproj -c Release --no-build --launch-profile https
```

開啟 `https://localhost:7243`，從「註冊」建立自己的帳號。密碼至少 12 字，包含大小寫英文字母、數字與符號。筆記標題最多 120 字、內容最多 4000 字，伺服器會驗證；畫面上的長度限制只提供操作提示。

要驗證兩個使用者，先用 Alice 的測試帳號註冊並建立筆記，再登出，以另一個 Bob 測試帳號註冊。也可使用兩個獨立瀏覽器設定檔或一般／私密視窗。不要在同一組共用 Cookie 的分頁假設能同時保持兩個身分。

應用沒有寄送郵件功能，因此此本機演練不要求信箱確認，也沒有密碼重設或 MFA 畫面。公開服務應補齊帳號驗證、復原、防濫用與營運流程，不能直接將教學註冊頁視為完整身分平台。

## 路由與預期行為

| 路徑 | 行為 |
| --- | --- |
| `/Account/Register` | GET 顯示表單；POST 建立 Identity 使用者並登入 |
| `/Account/Login` | GET 顯示表單；POST 驗證密碼；回傳網址只接受站內網址 |
| `/Account/Logout` | GET 顯示確認；帶合法 antiforgery token 的 POST 才登出 |
| `/Notes` | 顯示目前登入者的筆記 |
| `/Notes/Create` | GET／POST 建立自己的筆記；OwnerId 由伺服器身分決定 |
| `/Notes/Edit/{id}` | GET／POST 都同時限制筆記 ID 與目前登入者 ID |
| `/Notes/Delete/{id}` | POST 才刪除自己的筆記；GET 回傳 405 |

未登入存取筆記頁會 302 導向登入。存取不存在或別人的筆記均回傳 404。有效表單成功後 302 回到筆記列表；資料驗證不通過時重新呈現表單，不會儲存。缺少或錯誤的 antiforgery token 回傳 400，不能用 token 通過取代筆記擁有者授權。

## Cookie、輸出與請求限制

- 認證 Cookie 為 `__Host-PrivateNotes.Auth`，固定 Secure、HttpOnly、SameSite=Lax、Path=/，不設定 Domain。不使用持續登入；票證 30 分鐘，SlidingExpiration=false。
- Antiforgery Cookie 亦採 Secure／HttpOnly，SameSite=Strict。一般 Razor POST 表單自動產生 `__RequestVerificationToken`；另設 `X-CSRF-TOKEN` 為程式化請求標頭名稱，本範例 UI 沒有 JavaScript。
- 純文字透過 Razor 正常輸出，不使用 Html.Raw。CSP 只允許同源外部 script／style，實際只載入 `wwwroot/site.css`，沒有行內 JS、CSS、CDN 或富文字功能。
- 回應具有 CSP、nosniff、no-referrer 及 no-store。非 Development 使用通用錯誤頁，錯誤細節仍可能記錄在受控伺服器日誌，不回傳給使用者。
- Kestrel 請求本文上限 32 KiB；表單值上限 8 KiB、最多 16 個欄位，模型另驗證標題與內容長度。反向代理／宿主也須配置適當限制。
- 簡單的程序內 IP 固定視窗限制為整體每分鐘 120 次，登入／註冊端點再限每分鐘 20 次，超出回 429；Identity 每帳號錯誤密碼 5 次鎖定 15 分鐘。這不是分散式 DDoS 防護，也沒有自動信任轉送的來源 IP 標頭。
- 登出會移除此瀏覽器的認證 Cookie，不會立即撤銷其他裝置或已被複製的有效票證。停用帳號、全域撤銷、security stamp 驗證間隔與多裝置政策需要另行設計。

## SQLite 初始化與正式結構變更

`Notes__DatabasePath` 與 `Notes__KeyDirectory` 必須是絕對路徑。`Notes__InitializeDatabase=true` 明確啟用 `EnsureCreatedAsync()`，只用於本篇全新空資料庫演練；完成後可改為 `false`，持續使用已建立的資料庫。

此下載包沒有交付正式 migrations，`EnsureCreated` 不會更新既有結構，也不能在這個資料庫上直接切換成 `Migrate` 就當成移轉完成。正式應另建立、審查與驗證 EF Core migrations，規劃從教學資料庫轉換的方式、備份及回復流程，再由受控部署作業套用結構變更。應用執行帳號與結構變更權限也要分開評估。

SQLite 沒有伺服器端 GRANT／REVOKE；它的檔案、所在目錄與備份必須以 OS／磁碟權限保護。範例沒有對筆記內容或 SQLite 檔案提供額外的靜態加密。

## 發布後使用相同資料與金鑰

停止本機開發程序後，仍在範例根目錄執行：

```powershell
$demoRoot = (Get-Location).Path
$publishDirectory = Join-Path $demoRoot 'artifacts/private-notes'
dotnet publish PrivateNotes/PrivateNotes.csproj -c Release --no-restore -o $publishDirectory
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:DOTNET_ENVIRONMENT = 'Production'
$env:Notes__DatabasePath = Join-Path $demoRoot '.local-data/notes.db'
$env:Notes__KeyDirectory = Join-Path $demoRoot '.local-keys'
$env:Notes__InitializeDatabase = 'false'
dotnet "$publishDirectory/PrivateNotes.dll" --contentRoot $publishDirectory --urls 'https://localhost:7244'
```

這是在受控本機使用既有開發憑證觀察 Production 錯誤處理，不是完整上線設定。正式主機需具備相容 ASP.NET Core Runtime、有效 HTTPS 憑證或已正確配置的可信反向代理，以及合適的服務帳號、限制、監控與備份。框架相依發布不會替你部署主機。

資料庫與 Data Protection key ring 位於發布目錄外，發布不會自動攜帶它們。重啟時使用相同資料路徑、相同 key ring 及固定的 application name，筆記與仍有效的認證票證才可延續。測試驗證的是相同路徑啟動新的 TestServer host；真正發布程序重啟與瀏覽器行為仍應另行驗證。

**自訂 `PersistKeysToFileSystem` 只提供持久化，不預設加密金鑰檔案。** `.local-keys/` 與其備份不可公開、提交或放在可下載目錄。正式請依部署平台配置嚴格 ACL，以及憑證／DPAPI／KMS 等適合的金鑰保護；本機 DPAPI 的同使用者模式不等於跨機共用方案。Data Protection 保護認證等框架資料，不是筆記內容加密，也不負責密碼雜湊。

`.local-data/`、`.local-keys/`、`.local-backups/`、`.local-restores/` 及發布／建置輸出已在 `.gitignore` 排除。備份資料庫與金鑰仍須有自己的權限、保留與還原驗證程序；不要把 key ring XML 分享在文章或截圖中。

`appsettings.json` 的 `AllowedHosts` 僅允許 `localhost`；使用其他正式網域時，需按可信主機名稱設定，例如以 `AllowedHosts` 環境變數覆寫。Host filtering 不等於認證或授權；本例也未替未知反向代理信任任意 `X-Forwarded-*` 標頭。資料庫與 Data Protection 目錄的環境變數不包含在發布產物中。

## 驗證範圍與限制

整合測試涵蓋實際註冊登入登出、密碼雜湊、站內返回網址、CRUD、兩使用者隔離、缺少／錯誤 CSRF、拒絕 GET 刪除、標記輸出編碼、Cookie／標頭、Production 通用錯誤、相同資料與 key ring 的新 host、OwnerId 過度繫結、SQL 外觀文字及限流。

HttpClient／TestServer 檢查的是 HTTP 回應、資料狀態與標頭，**不會執行瀏覽器 JavaScript 或證明 CSP 已由瀏覽器阻擋，也不驗證真實 TLS／代理設定**。這些應由受控瀏覽器與實際宿主另外確認。此範例亦未提供外部身分供應者、信箱確認、密碼復原、MFA、跨程序全域撤銷、分散式限流或正式 migrations。

參考：[Identity](https://learn.microsoft.com/aspnet/core/security/authentication/identity?view=aspnetcore-10.0)、[Razor Pages antiforgery](https://learn.microsoft.com/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)、[Data Protection 金鑰加密](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-encryption-at-rest?view=aspnetcore-10.0)、[EnsureCreated 限制](https://learn.microsoft.com/ef/core/managing-schemas/ensure-created)。
