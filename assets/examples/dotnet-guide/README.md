# .NET 10 待辦 API 範例

搭配文章「.NET 框架開發大師：從基礎到進階實作」。所有專案以 net10.0 為目標，需安裝穩定 .NET 10 SDK；global.json 允許同系列較新的 feature band。EF Core、OpenAPI、Mvc.Testing、dotnet-ef 固定 10.0.15，MSTest 固定 4.5.3。

## 建置與測試

在包含 DotnetGuide.sln 的目錄執行：

```shell
dotnet tool restore
dotnet restore DotnetGuide.sln
dotnet build DotnetGuide.sln -c Release --no-restore
dotnet test TodoApi.Tests/TodoApi.Tests.csproj -c Release --no-build --no-restore
```

整合測試每項使用隔離的 SQLite 記憶體資料庫並套用真實 migration，不修改開發資料庫，也不需要先啟動 API。

## 建立開發資料庫並啟動

下載包已有 InitialCreate migration，不要再次建立同名 migration。

```shell
cd TodoApi
dotnet ef database update --configuration Release --no-build
dotnet run -c Release --no-build --launch-profile http
```

API 在 http://127.0.0.1:5080 啟動，Development 提供 /openapi/v1.json，沒有 Swagger UI。可使用 TodoApi.http 或文章中的 PowerShell 命令執行 CRUD；請把建立回應的實際 ID 帶入後續操作。

TodoDatabasePath 預設為 data/todos.db，相對於 Content Root。程式不會在啟動時自動建立 schema，須先套用 migration。/healthz 只代表程序可回應，不驗證資料庫 readiness。標題 trim 後限 1–120 個 UTF-16 code units。

此 API 沒有登入與授權，僅供本機學習；正式使用前需要另外設計身分、授權、HTTPS、持久化儲存與維運。

## 發布與執行

停止開發服務，回 solution 根目錄：

```shell
dotnet publish TodoApi/TodoApi.csproj -c Release --self-contained false --no-restore -o artifacts/todo-api
```

PowerShell 本機演練沿用已套用 migration 的開發資料庫，路徑放在發布目錄外：

```powershell
$databasePath = (Resolve-Path -LiteralPath './TodoApi/data/todos.db').Path
$env:TodoDatabasePath = $databasePath
$env:DOTNET_ENVIRONMENT = 'Production'
Set-Location './artifacts/todo-api'
dotnet ./TodoApi.dll --urls 'http://127.0.0.1:5081'
```

在另一個終端使用 http://127.0.0.1:5081 呼叫 /healthz、/todos，並完成新增與刪除。Production 不映射 OpenAPI JSON。執行主機須有相容 .NET 與 ASP.NET Core Runtime；此流程不會自動部署到雲端。測試完成後關閉設定 Production 的終端，避免後續開發沿用其環境變數。

正式部署應以專用持久化路徑取代開發資料庫路徑，分開管理程式、資料與 migration。ci.yml 是獨立範例儲存庫的 CI 參考，非部落格部署流程。

來源依 MIT 授權；依賴套件各自遵循其授權。
