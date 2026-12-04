# .NET 10 Todo API 與 Swagger UI

本範例沿用 `dotnet-guide` 的 SQLite 資料模型與 InitialCreate migration，另加入 DTO、JWT Bearer 授權、OpenAPI 3.1 文件及 Swagger UI。需要 .NET 10 SDK。ASP.NET Core 與 EF Core 套件固定為 `10.0.15`，Swagger UI 套件固定為 `10.3.1`。

## 建置與測試

從含 `SwaggerTodo.slnx` 的目錄執行：

```shell
dotnet restore SwaggerTodo.slnx
dotnet build SwaggerTodo.slnx --no-restore -c Release
dotnet test SwaggerTodo.slnx --no-build -c Release
```

整合測試使用獨立 SQLite 資料庫與測試簽章，啟動實際 JWT Bearer 驗證，不需先開 API 或建立本機權杖。

## 建立本機測試權杖並啟動

```shell
dotnet user-jwts create --project TodoApi/TodoApi.csproj --name demo-reader --audience http://127.0.0.1:5086 --valid-for 30m --output token
dotnet user-jwts create --project TodoApi/TodoApi.csproj --name demo-writer --role TodoWriter --audience http://127.0.0.1:5086 --valid-for 30m --output token
dotnet run --project TodoApi/TodoApi.csproj --launch-profile http
```

前兩行輸出實際測試權杖。`dotnet user-jwts` 會更新 `TodoApi/appsettings.Development.json` 的 Bearer issuer 與 audience，簽章密鑰及已發行權杖的紀錄則儲存在這個專案的本機使用者資料中。請先產生權杖再啟動 API，將兩種權杖分開保管。該設定檔已含空白基線，改連接埠時要同步更新 audience 與服務網址，測完可還原基線。

開啟 `http://127.0.0.1:5086/swagger`。`/openapi/v1.json` 是文件，Swagger UI 會讀取這份文件。Development 啟動時自動套用既有 SQLite migration，預設檔案在專案的 `data/todos.db`。請用專屬練習資料庫測試。可用 `TodoDatabasePath` 設定另一個檔案位置。

## Swagger UI 演練

| 步驟 | 操作 | 預期 |
| --- | --- | --- |
| 1 | 不帶權杖呼叫 `GET /todos` | `401` |
| 2 | 按 **Authorize**，貼上 reader 權杖原文，呼叫 `GET /todos` | `200` |
| 3 | 使用同一權杖與合法的 JSON 呼叫 `POST /todos` | `403` |
| 4 | 按 **Authorize**，先登出 reader，再貼 writer 權杖 | 取得寫入權限 |
| 5 | `POST /todos` 使用 `{"title":"Learn Swagger UI","isComplete":false}` | `201`，記住回應的 `id` 及 `Location` |
| 6 | `GET /todos/{id}`、`PUT /todos/{id}` 更新完成狀態、`GET /todos?isComplete=true` | `200`、`204`、`200`，該筆出現在已完成清單 |
| 7 | `POST /todos` 傳送空白 `title`；接著刪除步驟 5 的 ID 並再查詢 | `400`、`204`、`404` |

Swagger UI 會自行組合 `Authorization: Bearer …`，輸入框只需貼權杖。帶權杖的請求在 Swagger UI 的 cURL 預覽中可能顯示原值。截圖前先確認預覽未包含權杖、帳號或本機路徑。

也可在支援 `$dotenv` 的 HTTP 編輯器使用 `TodoApi/TodoApi.http`。將本機權杖分別放進 `TodoApi/.env` 的 `TODO_DEMO_READER_TOKEN` 與 `TODO_DEMO_WRITER_TOKEN`，勿提交該檔，第 5 步建立後以實際 ID 更新 `.http` 的 `todoId`。用完移除這份暫存檔。

## 部署對照

`Development` 提供互動文件與本機簽發的短效 JWT，啟動網址僅綁 loopback。其他環境保留 API，使用 `Jwt__Authority`（HTTPS 身分提供者）及 `Jwt__Audience`，並使用獨立的 Bearer scheme。請先依部署流程套用 SQLite migration、提供可寫入的持久化資料庫目錄，並確認身分提供者發行的 access token 含應用可識別的角色。本機 `dotnet user-jwts` 權杖只用於測試。Swagger UI 與 OpenAPI JSON 僅由 Development 路由提供。

- [產生本機 JWT](https://learn.microsoft.com/aspnet/core/security/authentication/jwt-authn?view=aspnetcore-10.0)
- [ASP.NET Core JWT Bearer 驗證](https://learn.microsoft.com/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0)
- [使用產生的 OpenAPI 文件](https://learn.microsoft.com/aspnet/core/fundamentals/openapi/using-openapi-documents?view=aspnetcore-10.0)

範例沿用 MIT 授權，依賴套件各自遵循其授權。
