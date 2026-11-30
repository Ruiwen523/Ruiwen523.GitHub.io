# C# 開發全攻略：.NET 10 範例

文章附帶的可執行原始碼。需要 .NET 10 SDK；所有專案目標是 `net10.0`，啟用 Nullable、ImplicitUsings 與 TreatWarningsAsErrors。

`global.json` 限制使用穩定 .NET 10.0 SDK，允許同系列較新的 feature band。實測 SDK 為 10.0.302，不必固定安裝這個修補版本。DatabaseDemo 使用 Microsoft.Data.Sqlite 10.0.12，測試使用 MSTest 4.5.3；首次還原需要可使用 NuGet 來源。

| 專案 | 內容 |
| --- | --- |
| HelloWorld | 最小頂層陳述式程式 |
| LanguageDemo | 複製、record、nullable、多型、介面、事件與 LINQ |
| DatabaseDemo | 獨立記憶體 SQLite，參數化 CRUD |
| ReliabilityDemo | 取消、逾時、Dispose、容量與安全元件檢查 |
| ExpenseReport | JSON 支出彙整 CLI |
| ExpenseReport.Tests | MSTest 規則與檔案 I/O 測試 |

## 建置與執行

在含有 `CSharpGuide.sln` 的根目錄執行：

```shell
dotnet restore CSharpGuide.sln
dotnet build CSharpGuide.sln -c Release --no-restore
dotnet run --project HelloWorld -c Release --no-build
dotnet run --project LanguageDemo -c Release --no-build
dotnet run --project DatabaseDemo -c Release --no-build
dotnet run --project ReliabilityDemo -c Release --no-build
dotnet test ExpenseReport.Tests/ExpenseReport.Tests.csproj -c Release --no-build
dotnet run --project ExpenseReport -c Release --no-build -- data/expenses.json report.json
```

支出報表預期輸出：

```text
交通：35.00
餐飲：200.50
總計：235.50（3 筆）
```

`report.json` 也會保存統計。金額允許0，拒絕負數、超過兩位小數、空白分類與缺少日期。`data/invalid-expenses.json`、`data/malformed-expenses.json` 可用來測失敗情況。

退出碼：成功0、檔案/權限1、參數/資料/JSON2、取消130。資料錯誤不會先清空既有報表；輸入與輸出不可使用同一路徑。PowerShell使用 `$LASTEXITCODE` 查看退出碼，Bash使用 `echo $?`。

## 發布產物

```shell
dotnet publish ExpenseReport/ExpenseReport.csproj -c Release -o artifacts/expense-report --no-restore
dotnet artifacts/expense-report/ExpenseReport.dll data/expenses.json published-report.json
```

這是需要相容Runtime的框架相依發布。`ci.yml` 是把整份範例作為獨立儲存庫時的CI參考，須放到 `.github/workflows/dotnet.yml` 才會啟用；若範例在子目錄，應調整工作目錄與artifact路徑。CI保存產物，不會自行部署到正式主機。

所有資料庫操作都在獨立記憶體資料庫內；可靠性程式不連外部HTTP。AES-GCM使用本機教學金鑰與記憶體payload，不是長期儲存/網路傳輸協定；正式系統需另處理金鑰保存、nonce政策、輪替與權限。ReliabilityDemo另需要Microsoft.AspNetCore.App shared framework，.NET SDK已包含對應開發環境。

下載包不含套件快取、編譯產物或秘密。授權沿用部落格原儲存庫LICENSE。
