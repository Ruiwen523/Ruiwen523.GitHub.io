# Jenkins x Git x .NET 10: native Windows CI/CD lab

這是第一階段的原生 Windows 練習：開發 .NET 10 API、推送 Git、由 Jenkins 建置與部署。Docker 不在本階段的必要環境中。

## 到公司部署前，先看公司擴充資料

`company/README.md` 與 `company/company-deployment-checklist.md` 提供公司 Windows 服務安裝、AD／LDAP 認證、公司 Git Server 與 SIT／UAT 分權的操作順序。另附 AD 群組申請、Jenkins 權限矩陣與部署紀錄範本。

公司擴充是依官方文件整理的設計與待驗收範本，**沒有在本機 AD／LDAP 或公司環境實測**。`Jenkins-SIT-Deployers` 供廠商與內部 SIT 發布者使用，`Jenkins-UAT-Deployers` 僅供指定內部發布者使用；需要兩個環境權限的人加入兩個群組。

公司請使用獨立的 `JENKINS_HOME` 與部署設定，依 `company/` 文件安裝常駐服務。下列 `lab/` 腳本仍只供單人練習；其 bootstrap 會在每次啟動套回本機認證與登入後完整控制，不能拿它維護公司的 AD／LDAP 與角色授權設定。

範本內只有虛構資料；填妥的公司主機、帳號與驗收紀錄應保存於公司內部文件系統，密碼與金鑰則存放在核准的憑證管理系統。

## 可以學到什麼

- Branch 與 Tag 是 Git 來源；掃描、Webhook 與人工操作是觸發原因；部署核准是另一道關卡。
- `demo-auto` 定期掃描指定 Git 儲存庫：`main` 只執行 CI、`develop` 部署 Staging、版本 Tag 部署 Release 示範環境。
- `demo-manual` 可建置指定來源、核准固定版本的部署，或核准回到上一份已驗證產物。
- 測試失敗停止發布；健康檢查失敗則恢復舊版。回滾使用既有產物，不重新編譯壞掉的分支。

## 已驗證的工具版本

| 工具 | 版本 |
| --- | --- |
| Jenkins LTS | 2.580.3 |
| Java | Eclipse Temurin 21.0.13.1+2 |
| .NET SDK | 10.0.302 |
| ASP.NET Core runtime | 10.0.10 |
| Git for Windows | 2.55.0.windows.5 |
| Pipeline 執行環境 | Windows PowerShell 5.1 |

Jenkins 此版本使用支援的 Java 21 或 25。`global.json` 固定 .NET SDK feature band；套件版本與 72 個外掛版本亦固定。`JunitXml.TestLogger` 使用與本例 xUnit/MTP 組合相容的 **7.1.0**。

## 檔案與職責

| 檔案 | 職責 |
| --- | --- |
| `src/ReleaseDemo.Api/` | API、版本資訊與操作首頁 |
| `tests/ReleaseDemo.Api.Tests/` | 15 項 HTTP 與 metadata 測試 |
| `Jenkinsfile` | Multibranch 自動 CI/CD |
| `Jenkinsfile.manual` | 參數化建置、核准、部署與回滾 |
| `eng/Invoke-CI.ps1` | 還原、編譯、測試、發布、SHA256 manifest 與 ZIP |
| `eng/Invoke-Deployment.ps1` | 原生程序部署、健康驗證、狀態與回滾 |
| `eng/Deployment.Common.ps1` | 受限路徑、程序身分、背景啟動等共用邏輯 |
| `jenkins/bootstrap.groovy` | 有認證的 Controller 與獨立 Agent |
| `jenkins/jobs.groovy` | Git discovery、建置策略、定期掃描與人工 Job |
| `jenkins/plugins.lock.txt` | 實際驗證的外掛版本 |
| `lab/Initialize-Lab.ps1` | 建立專用 runtime、帳號與 Git fixture |
| `lab/Start-Lab.ps1` | 啟動或重用本 lab 的服務 |
| `lab/Stop-Lab.ps1` | 停止有身分紀錄的服務，保留資料 |

## 先單獨開發與測試

在本範例根目錄執行：

```powershell
dotnet restore ReleaseDemo.slnx
dotnet build ReleaseDemo.slnx -c Release --no-restore
$reportRoot = Join-Path (Get-Location).Path 'TestResults'
dotnet test ReleaseDemo.slnx -c Release --no-build `
  --logger 'trx;LogFileName=tests.trx' `
  --logger "junit;LogFilePath=$reportRoot/junit.xml;MethodFormat=Class;FailureBodyFormat=Verbose" `
  --results-directory $reportRoot
dotnet run --project src/ReleaseDemo.Api -- --urls http://127.0.0.1:5188
```

開啟 `http://127.0.0.1:5188/`。尚未部署時，版本資訊使用開發預設值。

## 建立與啟動 Jenkins

先閱讀 `lab/` 與 `jenkins/` 內的程式碼，再依你的腳本簽章與執行原則執行；初始化不會永久修改執行政策或全域 Git 設定。

以下路徑請換成自己的 Java 安裝位置；LabRoot 必須是獨立的空目錄，不要指向既有專案或其他 Jenkins home。

```powershell
$ExampleRoot = (Get-Location).Path
$LabRoot = Join-Path $env:LOCALAPPDATA 'JenkinsDotnetLab'
$JavaPath = 'C:\Tools\jdk-21\bin\java.exe'
& .\lab\Initialize-Lab.ps1 -LabRoot $LabRoot -JavaPath $JavaPath -ExampleRoot $ExampleRoot
& .\lab\Start-Lab.ps1 -LabRoot $LabRoot
```

初始化會下載並核對 Jenkins WAR 與外掛管理工具的 SHA256、依 lock 安裝外掛、建立專用 Git source/bare repo，以及設定 Controller 與 Agent。帳號為 `demo-admin`；初次產生的密碼保存在 `$LabRoot\secrets\admin-password.txt`，請只在本機讀取。API token 與 Agent secret 同樣只留在受限的 secrets 目錄。

| 服務 | 位址 |
| --- | --- |
| Jenkins | `http://127.0.0.1:8080/` |
| 唯讀 Git 遠端 | `git://127.0.0.1:9418/demo.git` |
| Staging API | `http://127.0.0.1:5191/` |
| Release API（本機發布示範） | `http://127.0.0.1:5192/` |

Controller 使用 0 個 executor；`windows-dotnet` Agent 使用 1 個 executor。兩者使用相同 Windows 帳號，這是程序分工，不是作業系統權限隔離。這些服務都只綁定 loopback；WAR 程序也不是 Windows Service。

## Branch 演練

初始化已建立 `main` 與 `develop`。作者在 `$LabRoot\source` 修改程式，推送到專用 bare repo；Jenkins 經由 Git 協定讀取同一個儲存庫。

```powershell
Set-Location (Join-Path $LabRoot 'source')
git switch develop
# 修改程式並儲存後：
git add .
git commit -m 'feat: update the release demo'
git push origin develop
```

等待定期 Multibranch 掃描發現新 commit，再確認 `demo-auto/develop`、JUnit 報告、發布 ZIP 與 Staging 首頁。首次建置 main 不會部署應用。

## Tag 演練

```powershell
git tag -a v1.0.0 -m 'Release v1.0.0'
git push origin v1.0.0
```

`demo-auto/v1.0.0` 應自動建置，成功後才更新 Release 示範環境。Jenkins 必須同時啟用 Tag discovery 與 Tags build strategy；單靠 `when { tag ... }` 只會篩選 stage，不能建立 Tag 建置。

不要移動已發布的 Tag；要發布另一版就建立新的版本 Tag。實際部署記錄仍以完整 commit SHA 與產物 SHA256 核對。

## 人工部署與回滾

開啟 `demo-manual` → **Build with Parameters**：

- `ACTION=BUILD`：只執行 CI。
- `ACTION=DEPLOY`：先建置固定的 `SCM_REF`，顯示版本與 SHA，等待 `demo-admin` 核准後部署。
- `ACTION=ROLLBACK`：擷取目前 previous release 身分，核准後套用該份已驗證產物，不執行目前壞分支的測試。
- `SCM_REF`：允許 `refs/heads/main`、`refs/heads/develop` 或 `refs/tags/vX.Y.Z`。
- `TARGET`：選擇 Staging 或 Release。
- `BAD_HEALTH_PROBE=true`：故障演練使用不存在的健康 URL；預期 Jenkins 失敗且舊 release 被恢復。

核准等待不占 Agent executor。若等待核准期間 previous release 改變，回滾會拒絕，必須重新檢視目標。

## 部署與狀態

CI 產物存放於 `$LabRoot\artifacts\<BUILD_TAG>`，拒絕覆寫；每個環境有自己的 release、logs、部署鎖及 state。切換程序前會驗證 manifest、路徑與已記錄程序的 PID／精確啟動時間，健康檢查也會核對 `/api/info` 的版本與 commit。

本例使用固定連接埠切換原生程序，**會有短暫中斷**。Todo 只存在記憶體，程序重啟後會重置。此版本不包含資料庫遷移、零中斷發布、Windows Service 或遠端正式機部署。

`/api/info` 的 metadata 由 `APP_VERSION`、`APP_COMMIT`、`APP_BUILD_NUMBER`、`APP_BRANCH` 優先提供，否則讀取已發布目錄的 `release.json`；環境由 ASP.NET Core host 設定決定。

## 停止練習

先分別停止 Staging／Release API，再停止 Jenkins、Agent 與 Git daemon：

```powershell
& "$ExampleRoot\eng\Invoke-Deployment.ps1" -Action Stop -Target Staging -LabRoot $LabRoot
& "$ExampleRoot\eng\Invoke-Deployment.ps1" -Action Stop -Target Release -LabRoot $LabRoot
& "$ExampleRoot\lab\Stop-Lab.ps1" -LabRoot $LabRoot
```

停止不會刪除 Jenkins home、產物或部署歷史；再次 Start-Lab 可重啟 Jenkins。API 則透過已驗證產物重新部署。第二階段再把原生發布步驟換成 Docker 映像與 Compose 部署。
