---
title: Jenkins 本地 CI/CD 實戰：串接 Git，完成 Branch、Tag 與手動部署
author: ruiwen
date: 2026-12-01 00:00:00 +0800
last_modified_at: 2026-12-01 00:00:00 +0800
description: 從 Windows 原生 Jenkins、Git 與 .NET 10 API 出發，建立 Branch 自動 CI、Tag 發布與人工核准部署，實作版本追蹤、HTTP 驗收與回滾。
categories: [Blogging, Tutorial]
tags: [Jenkins, Git, CI/CD, .NET, PowerShell, DevOps]
render_with_liquid: false
mermaid: true
img_cdn: false
---

寫好 API、在自己的終端機跑起來，只完成了交付的一部分。當程式碼改動後，還需要知道：誰負責測試、哪個版本可以發布、誰同意部署，以及部署失敗時要回到哪一份產物。

這篇從 **開發 × Git × Jenkins** 開始。你會在 Windows 啟動 Jenkins controller 與獨立 agent，把 .NET 10 API 放進 Git，再完成 Branch 自動 CI、Tag 發布與人工指定版本部署。

這一階段使用 `dotnet publish` 產生資料夾，以本機程序執行 API。讀者先掌握版本、流程與驗收，後續再把部署產物換成容器映像。

[下載完整範例專案](/assets/downloads/jenkins-dotnet10.zip)。範例包含 .NET 10 API、15 項測試、Jenkinsfile、Windows 本機初始化與啟動腳本、部署與回滾腳本。

**已完成本機實測：** 原生 Jenkins 的 `main #4`、`develop #5`、Tag `v1.1.1 #1` 與人工核准 `demo-manual #2` 均為 `SUCCESS`，各通過 15 項測試，來源皆為 `aafb43ecebd4888f7537a7517136ee3d92bd02c1`。人工核准前 API 維持原版、agent 已釋放；核准後 Staging 回傳 `v1.1.1` 與 build `2`。測試失敗與人工取消也已證明不會部署候選版本。

故意使用不存在的健康端點後，`demo-manual #3` 正確回報失敗並恢復原來的 Release；`demo-manual #4` 則成功從已保存產物回滾到 `v1.0.0`。這些結果由 Jenkins build、Console Output、部署狀態與 HTTP metadata 交叉核對。

## 1. 完成後，你會得到什麼？

最後的成果是一條能重跑、能辨識版本、也能看見失敗原因的 Pipeline。

| 操作 | Jenkins 做什麼 | 你要驗證什麼 |
| --- | --- | --- |
| 更新 Branch | 取出指定 commit，還原、測試與發布 | Git SHA、測試結果、產物 |
| 建立 Tag | 從發行標記建立對應版本 | Tag 名稱與 commit SHA 一致 |
| 人工指定版本 | 讀取參數、固定來源、等待核准 | 選擇的 ref、核准者與實際版本 |
| 部署 API | 將產物放到版本目錄並啟動 | HTTP、執行中的版本與 build 編號 |
| 故意破壞測試 | 擋下後續發布與部署 | 失敗 stage、API 仍是哪個版本 |
| 回滾 | 從保留的舊產物恢復 | 服務恢復與版本識別 |

```mermaid
flowchart TD
    A[開發者修改 API 並建立 Git commit] --> B[推送到 Git repository]
    B --> C[Jenkins controller 排程]
    C --> D[Windows agent 還原、測試與 publish]
    D --> E[保存帶版本與 SHA 的產物]
    E --> F[部署本機 API 並以 HTTP 驗收]
```

不要只看 Jenkins 的綠色成功圖示。假如 Pipeline 編譯成功，但瀏覽器連到的還是舊 API，那只是成功建立了產物，尚未證明新版本已經執行。

本篇的判斷方式是把 **來源 SHA、Jenkins build、產物 manifest 與 API 回應** 接起來。這些資訊必須能互相對上。

### 本篇的三條路線

| Jenkins 工作 | Git 來源／操作 | 結果 |
| --- | --- | --- |
| `demo-auto` | `main` | 還原、測試與發布，只做 CI |
| `demo-auto` | `develop` | 通過 CI 後部署到 Staging |
| `demo-auto` | `v*` Tag | 從發行標記建立並部署 Release |
| `demo-manual` | `BUILD` | 人工指定 ref，只建立產物 |
| `demo-manual` | `DEPLOY` | 人工指定 ref，等待核准後部署 |
| `demo-manual` | `ROLLBACK` | 核准後恢復目標環境的舊 release |

兩個 API 環境使用不同 port，所以 Staging 演練不會直接覆蓋 Release。它們仍然都在同一台 Windows 電腦，不代表有兩台伺服器。

| 已完成的驗證 | 結果 | 可對照的證據 |
| --- | --- | --- |
| `demo-auto/main #4` | `SUCCESS`，15／15 | 只做 CI，保存 ZIP 與 metadata |
| `demo-auto/develop #5` | `SUCCESS`，15／15 | Staging：`develop-5-aafb43ec` |
| `demo-auto/v1.1.1 #1` | `SUCCESS`，15／15 | Release：`v1.1.1`，build `1` |
| `demo-manual #2` | `SUCCESS`，15／15，`demo-admin` 核准 | Staging：`v1.1.1`，build `2` |

初始測試曾遇到環境模組與背景程序問題，修正後才得到上述結果。本文以最後可重現的設定教學，故障診斷則放在第 12 章。

**本章檢查點：** 能說明為什麼「測試成功」「產物建立」「部署成功」需要分別驗證。

## 2. 先理解 Git、Jenkins 與 CI/CD 的分工

### Git 保存版本，Jenkins 執行流程

Git 記錄程式碼的版本與關係。Jenkins 讀取 repository，依照 `Jenkinsfile` 執行命令，保存結果，並協調在哪一個 agent 上工作。

| 名稱 | 責任 | 在本篇的位置 |
| --- | --- | --- |
| Repository | 保存程式碼、Jenkinsfile 與腳本 | Git remote |
| Commit | 一次版本快照 | 用 SHA 辨識本次來源 |
| Branch | 指向開發進度的可移動參照 | 例如 `main`、`feature/example` |
| Tag | 標記特定版本 | 例如 `v1.0.0` |
| Controller | UI、工作設定、排程與結果 | Jenkins WAR 程序 |
| Agent | 執行 checkout、測試、發布等命令 | 獨立 Windows Java 程序 |
| Workspace | 本次工作的暫存工作目錄 | Agent 管理的 checkout |
| Artifact | 建置後保存的交付檔案 | 發布資料夾與 manifest |
| Deployment | 改變實際執行環境 | 啟動某一版 API |

Workspace 可以被 Jenkins 清理或被下一次建置改寫。部署後的 API 應從獨立 release 目錄執行，避免清 workspace 時連正在執行的程式一起移除。

### CI、持續交付與持續部署

持續整合（Continuous Integration，CI）讓提交的程式碼經常接受自動檢查。常見步驟是還原套件、編譯、測試與保存結果。

持續交付（Continuous Delivery）進一步產生可以部署的版本，在正式變更環境前保留人的決策。持續部署（Continuous Deployment）則讓通過條件的版本自動進入目標環境。

本篇包含自動 CI，以及需要人工確認的部署流程。把 Jenkins 裝好，不代表專案已具備 CI/CD；流程必須真的讀取 Git、檢查版本並改變執行環境。

### 來源、觸發與核准是三個不同問題

「Branch、Tag、手動」常一起出現在工作選單，卻不是同一層的概念。

| 維度 | 要回答的問題 | 本篇的例子 |
| --- | --- | --- |
| 來源版本 | 執行哪一份程式碼？ | Branch、Tag、commit SHA |
| 建置觸發 | 為什麼現在開始建置？ | 掃描、SCM polling、按下建置 |
| 部署核准 | 通過檢查後能改變環境嗎？ | 等待 `input` 核准 |

人工按下建置，也可以取 Tag；Branch 自動觸發，也可以在部署前等待人工核准。不要用「手動」推測這次程式碼從哪裡來。

```mermaid
flowchart TD
    A[來源 ref] --> A1[Branch 或 Tag]
    A1 --> A2[解析為 commit SHA]
    B[觸發原因] --> B1[掃描或 polling 或人工]
    A2 --> C[一次 Jenkins build]
    B1 --> C
    C --> D[測試與發布]
    D --> E[部署政策]
    E --> F[自動允許]
    E --> G[等待人工核准]
    F --> H[部署固定產物]
    G --> H
```

**本章檢查點：** 能回答一次建置的來源版本、觸發原因與核准政策。

## 3. 環境、目錄與 Windows 指令準備

### 這個案例的實測版本

| 元件 | 本機實測版本／選擇 | 用途 |
| --- | --- | --- |
| OS | Windows NT `10.0.26300.0` | 開發與執行環境 |
| Jenkins | `2.580.3` LTS WAR | 本機 controller |
| Java | Temurin JDK `21.0.13.1+2` | Controller 與 agent |
| Git | `2.55.0.windows.5` | 本機版本庫與 Git daemon |
| .NET SDK | `10.0.302` | 還原、建置、測試與發布 |
| ASP.NET Core Runtime | `10.0.10` | 執行 framework-dependent API |
| Pipeline shell | Windows PowerShell `5.1` | Pipeline 的 `powershell` step |
| 其他管理工具 | PowerShell `7.6.9` | 本機管理與驗證工具 |

`powershell` 與 `pwsh` 是 Jenkins 的不同 step。本文的 Pipeline 選擇 Windows PowerShell 5.1，相依腳本也必須能在 5.1 執行；管理終端機裝有 PowerShell 7，不代表 Pipeline 自動改用 7。

本次 Jenkins 與 JDK 下載後均核對 SHA-256。版本與檔案完整性是兩件事：版本字串辨識要使用哪一版，checksum 核對下載的內容是否與發布者提供的一致。

### 必要外掛

| 外掛 ID | 在本篇的用途 |
| --- | --- |
| `workflow-aggregator` | Pipeline 與相關流程元件 |
| `git` | Git checkout 與 branch source |
| `basic-branch-build-strategies` | 控制 Branch／Tag 自動建置 |
| `junit` | 讀取 JUnit XML 測試報告 |
| `timestamper` | Console Output 時間標記 |
| `pipeline-stage-view` | 檢視 stage 結果 |

這是直接選擇的外掛清單。Jenkins 還會安裝相依外掛，本次 controller 共載入 72 個外掛；不要把清單上的六個 ID 誤解成磁碟裡只有六個檔案。

本文會固定記錄實測版本。你下載時可能看見較新的版本，請先核對 Jenkins 的 Java 支援政策，再決定 controller 與 agent 的 Java 版本。[Jenkins Java 支援政策](https://www.jenkins.io/doc/book/platform-information/support-policy-java/)

Java 用來啟動 Jenkins controller 與 agent；.NET SDK 用來還原、測試及發布 API。兩套工具的版本與用途不同，安裝 Java 不會讓 `dotnet` 自動出現。

### 專案與執行資料要分開保存

專案原始碼位於網站的 `assets/examples/jenkins-dotnet10`，下載 zip 後可解壓到自己的工作目錄。另用 `LabRoot` 保存 Jenkins、專用 Git repository、agent 與部署結果。

```text
jenkins-dotnet10/
├─ global.json
├─ Directory.Build.props
├─ ReleaseDemo.slnx
├─ Jenkinsfile
├─ jenkins/
│  ├─ bootstrap.groovy
│  └─ plugins.txt
├─ eng/
│  ├─ Invoke-CI.ps1
│  ├─ Invoke-Deployment.ps1
│  └─ Deployment.Common.ps1
├─ src/ReleaseDemo.Api/
│  ├─ Program.cs
│  ├─ ReleaseMetadata.cs
│  ├─ TodoStore.cs
│  └─ wwwroot/index.html
└─ tests/ReleaseDemo.Api.Tests/
   ├─ ApiTests.cs
   └─ ReleaseMetadataTests.cs
```

`LabRoot` 的主要目錄如下，全部由附件的 `lab/Initialize-Lab.ps1` 建立：

```text
JenkinsDotnetLab/
├─ downloads/          Jenkins WAR 與外掛安裝工具
├─ home/               JENKINS_HOME，含固定版本外掛
├─ agent/              獨立 Windows agent 工作目錄
├─ git/demo.git/        專用 bare repository
├─ source/             開發者的演練 worktree
├─ seed/               受信任的人工 Pipeline 定義
├─ secrets/            私有密碼、token 與 agent 參數
├─ logs/               Controller、agent、Git 啟動記錄
├─ artifacts/          各次 CI 交付的產物
└─ deploy/             Staging／Release 與部署狀態
```

`LabRoot` 必須是獨立空目錄，不能指向既有專案或其他 Jenkins home。初始化只會建立這個專用 lab；Git 的演練 commit/push 也只發生在它自己的 source 與 bare repository。

| 服務 | 本機位址 | 說明 |
| --- | --- | --- |
| Jenkins | `http://127.0.0.1:8080/` | 登入與工作管理 |
| Git SCM | `git://127.0.0.1:9418/demo.git` | 提供 Jenkins 唯讀 fetch |
| Staging API | `http://127.0.0.1:5191/` | `develop` 演練環境 |
| Release API | `http://127.0.0.1:5192/` | `v*` Tag 發行環境 |

`127.0.0.1` 是目前電腦的 loopback。若將 agent 移到另一台電腦，這些位址會指向 agent 自己，屆時必須一起調整 controller、Git 與部署網路。

### `whereis`、`where.exe` 與 `Get-Command`

如果你從 Linux 教學複製 `whereis java`，Windows PowerShell 很可能回報找不到命令。`whereis` 不是 Windows 的原生工具。

在 PowerShell 可使用：

```powershell
Get-Command java.exe -All
Get-Command git.exe -All
Get-Command dotnet.exe -All

where.exe java
where.exe git
where.exe dotnet
```

`Get-Command` 顯示 PowerShell 解析到的命令；Windows 的 `where.exe` 會搜尋目前目錄與 `PATH`。不要省略 `.exe` 寫成 `where git`，因為 PowerShell 的 `where` 是 `Where-Object` 的別名，作用是篩選物件。[Get-Command](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/get-command)、[Windows where](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/where)、[Where-Object](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/where-object)

查到工具之後，還要確認版本：

```powershell
java -version
git --version
dotnet --info
```

若工具不在 PATH，用完整路徑執行也可以。PowerShell 在字串路徑前加 `&`，將它當成命令：

```powershell
& 'C:\Program Files\Git\cmd\git.exe' --version
```

PATH 是程序啟動時繼承的環境。安裝 SDK 後，你重新開了開發終端機，但早已啟動的 agent 仍可能持有舊 PATH；這時應檢查 agent 的環境並重新啟動 agent。

**本章檢查點：** 從預計啟動 agent 的終端機找到 Git、Java 與 .NET，且能顯示版本。

## 4. 在 Windows 啟動 Jenkins controller 與 agent

### 使用 WAR，先看見每個程序

Jenkins WAR 內含執行所需的 servlet container，可直接以支援的 Java 執行。官方提供 `java -jar jenkins.war`、`JENKINS_HOME` 與 `--httpPort` 的啟動方式。[Jenkins WAR 安裝](https://www.jenkins.io/doc/book/installing/war-file/)

建議先從官方來源取得指定 Jenkins WAR 與支援的 JDK，將 JDK 解壓到專用目錄。Portable JDK 不必改變整台電腦的 Java 預設值，啟動時直接指定 `java.exe`。

在解壓後的範例根目錄執行，並將 `$JavaPath` 換成你實際解壓的 JDK：

```powershell
$ExampleRoot = (Get-Location).Path
$LabRoot = Join-Path $env:LOCALAPPDATA 'JenkinsDotnetLab'
$JavaPath = 'C:\Tools\jdk-21\bin\java.exe'

& .\lab\Initialize-Lab.ps1 `
    -LabRoot $LabRoot `
    -JavaPath $JavaPath `
    -ExampleRoot $ExampleRoot

& .\lab\Start-Lab.ps1 -LabRoot $LabRoot
```

`JENKINS_HOME` 保存 controller 的設定與建置資料，不是放 WAR 的資料夾。改變它相當於讓 Jenkins 使用另一份狀態，容易產生「怎麼又變成全新安裝」的誤會。

初始化會下載固定的 Jenkins WAR 與 Plugin Installation Manager，核對腳本內的 SHA-256，再依 `jenkins/plugins.lock.txt` 安裝外掛。JDK 則由你先從 [Eclipse Temurin](https://adoptium.net/temurin/releases/) 取得，本文使用 Windows x64 的 Java 21。

Start 腳本將 `JENKINS_HOME` 設為 `LabRoot\home`，先啟動唯讀 Git daemon，再啟動 WAR，等待有認證的 controller 回應後才啟動 agent。再次執行時會核對紀錄的 PID、時間與執行檔，重用仍相符的程序。

本次也用附件腳本實際停止並重新啟動這三個程序：controller 保留建置記錄、匿名 API 存取仍回覆 `403`，`windows-dotnet` 恢復 online。獨立執行的 Staging／Release API 版本與啟動時間均未改變。憑證目錄的權限工具只處理 DACL，保留本人與 SYSTEM 的存取規則，重跑時不需變更擁有者或要求額外的稽核權限。

若 PowerShell 執行政策阻擋腳本，先檢視 `Get-ExecutionPolicy -List`，再依你所在環境的簽章規則執行已審閱的本機腳本。範例不會永久修改整台機器的執行政策。

這裡啟動的是 Java 程序，沒有自動註冊為 Windows service，也沒有開機自動啟動。附件腳本以背景程序啟動，關閉操作終端機不等於停止 lab；重開機或程序被停止後，則需再次執行 Start 腳本。若自行在終端機前景執行 WAR，該終端機的生命週期也會影響它。

Windows MSI 是另一條安裝路線，可以建立 Windows service。若日後改用服務，應另外規劃服務帳號、檔案權限、啟動與復原設定。[Jenkins Windows 安裝](https://www.jenkins.io/doc/book/installing/windows/)

### 這個範例以 bootstrap 完成首次設定

一般 WAR 新安裝會進入 Unlock Jenkins 與外掛設定精靈；這份範例改用 `jenkins/bootstrap.groovy`，在專用的首次啟動環境完成可重複的設定。本機實測沒有逐頁操作初始解鎖精靈。

Bootstrap 是受信任的管理程式，會建立或設定下列項目：

1. 本機帳號 `demo-admin`，密碼由私有檔案讀取。
2. 登入前不允許匿名讀取。
3. Built-in node 的 executors 設為 `0`。
4. 關閉傳統 inbound agent TCP port，改用 WebSocket。
5. 設定 controller URL 與本機 Git URL。
6. 建立只有一個 executor 的 `windows-dotnet` agent。
7. 在私有目錄保存管理 API token 與 agent 連線參數。

這是為本機單人 lab 設計的初始化方式。`FullControlOnceLoggedInAuthorizationStrategy` 讓已登入使用者有完整控制，因此不要直接將它當成多人團隊的權限配置。

密碼、API token、agent secret 都只保存在 `LabRoot\secrets`，不進 Git、不放 zip，也不出現在截圖。你只需依初始化輸出找到私有密碼檔，以 `demo-admin` 登入。

在自己的本機終端機讀取登入密碼：

```powershell
Get-Content -LiteralPath (Join-Path $LabRoot 'secrets\admin-password.txt')
```

只將這個值填入本機 Jenkins 登入頁，不要貼到對話、公開記錄或 Console Output。初始化對 `secrets` 設定私有 ACL，並且不會將密碼印在腳本輸出。

日後若選擇手動安裝，可參考官方 WAR wizard 流程；但不要將它與本範例的 bootstrap 重複套用到同一個既有 `JENKINS_HOME`。

### Controller 不直接執行建置

將 built-in node 的 executors 設為 `0`，讓 controller 負責協調，建置命令交給 agent。官方也建議在 controller 使用 `0` executors。[Using Jenkins agents](https://www.jenkins.io/doc/book/using/using-agents/)

本範例由 bootstrap 建立的 agent 設定如下：

| 欄位 | 值 |
| --- | --- |
| Name | `windows-dotnet` |
| Labels | `windows-dotnet` |
| Number of executors | `1` |
| Usage | Only build jobs with label expressions matching this node |
| Launch method | Agent 主動連回 controller |
| Transport | WebSocket |

WebSocket 使用 controller 的 HTTP 入口，所以此 lab 不必另外開放 agent TCP port。Agent 仍需使用正確名稱與 secret 證明自己的身分。[Exposed Services and Ports](https://www.jenkins.io/doc/book/security/services/)

Agent 命令的核心結構是：

```powershell
& $JavaPath -jar '.\agent.jar' `
    -url 'http://127.0.0.1:8080/' `
    -name 'windows-dotnet' `
    -secret '<由私有連線設定提供>' `
    -webSocket `
    -workDir '<LabRoot的agent目錄>'
```

實際啟動腳本使用私有 `agent.args`，避免在公開文章或命令記錄直接列出 secret。不要把上面說明用的尖括號字串直接當成可用密碼。

```mermaid
flowchart TB
    subgraph W[Windows 本機]
        C[Java 程序一 Jenkins controller]
        A[Java 程序二 Windows agent]
        D[dotnet 程序 API]
        H[JENKINS_HOME]
        X[Agent workspace]
        R[Release 目錄]
        C --- H
        A --- X
        A -->|部署| R
        R --> D
        A -->|WebSocket| C
    end
    B[瀏覽器] --> C
    B --> D
```

同一台電腦也能執行獨立 agent 程序，便於觀察 controller 與建置工具的分工。若兩者使用同一個 Windows 帳號，這只建立程序層級的分工，沒有建立不同帳號的檔案權限隔離。

要進一步隔離，使用不同 OS 帳號執行 agent，並讓 agent 無法讀寫 `JENKINS_HOME`。不要只因為 UI 上有兩個 node，就假設 agent 不能接觸 controller 的檔案。[Controller isolation](https://www.jenkins.io/doc/book/security/controller-isolation/)

**本章檢查點：** Controller executors 為 0，Windows agent online，且 Pipeline 的 label 能選到它。

## 5. 讓 Jenkins 讀取 Git repository

### 開發目錄與 Jenkins workspace 要分開

開發者在自己的 clone 修改檔案，提交後推到 remote；Jenkins 從 remote checkout 到 agent workspace。這個流程才能證明 Jenkins 測的是 Git 已保存的內容，而非你終端機裡尚未提交的檔案。

這份 lab 建立專用的 bare repository `demo.git`，以及供演練使用的 developer worktree。它們都獨立於部落格網站的 repository。

兩種存取方式刻意分開：

| 使用者 | 連線方式 | 權限 |
| --- | --- | --- |
| 開發者 worktree | 推送到本機 bare repository 路徑 | 在專用 lab 中提交與推送 |
| Jenkins SCM | `git://127.0.0.1:9418/demo.git` | 讀取版本，不能透過 daemon 推送 |

這樣 Jenkins checkout 使用真正的 Git transport，也不必解除 Git plugin 對 local path fetch 的預設防護。

Git daemon 的關鍵參數如下，實際路徑由啟動腳本代入：

```powershell
git daemon `
    --listen=127.0.0.1 `
    --port=9418 `
    --reuseaddr `
    --base-path='<保存bare repositories的目錄>' `
    --export-all `
    '<保存bare repositories的目錄>'
```

不加入 `--enable=receive-pack`，維持 daemon 的 fetch 用途。`git://` 本身沒有這個 lab 以外所需的認證與加密，因此這裡只綁定 loopback。[git-daemon](https://git-scm.com/docs/git-daemon)

啟動後先確認 Jenkins 即將讀取的 remote refs：

```powershell
git ls-remote 'git://127.0.0.1:9418/demo.git'
```

若看不到預期 branch/tag，先修正 remote，再處理 Jenkins；Jenkins 不會替你找到尚未 push 的 commit。

如果採用本機 Git daemon，只讓它監聽 loopback，且維持唯讀 fetch。這是為了讓單機練習能使用真正的 Git transport；多人開發可改成具身分驗證的 Git 服務。

### 建立 Multibranch Pipeline

Multibranch Pipeline 會掃描 repository，針對包含 `Jenkinsfile` 的 branch 建立子工作。你不必為每個 branch 手動建立一個 Pipeline。[Branches and Pull Requests](https://www.jenkins.io/doc/book/pipeline/multibranch/)

在 Jenkins 建立或檢查 `demo-auto`：

1. 從 Dashboard 選 **New Item**。
2. 名稱輸入 `demo-auto`，類型選 **Multibranch Pipeline**。
3. 在 **Branch Sources** 加入 **Git**。
4. Repository URL 填 `git://127.0.0.1:9418/demo.git`。
5. 在 Behaviors 啟用 **Discover branches** 與 **Discover tags**。
6. 在 Build Strategies 同時加入 **Regular branches** 與 **Tags**。
7. Tags 的新舊年齡限制留空，避免剛建立的 tag 被排除。
8. Build Configuration 使用 `Jenkinsfile`。
9. 在 **Scan Multibranch Pipeline Triggers** 啟用週期掃描，間隔一分鐘。
10. 儲存設定，等待初次索引建立子工作。

附件的 `jobs.groovy` 在首次建立 `demo-auto` 時立即排一次索引；從 UI 建立工作時也會有初始索引。後續的每分鐘排程則由 Timer 發起掃描，這兩種起因要分清楚。

### 掃描、SCM polling 與 webhook

| 機制 | 主要動作 | 本機練習要觀察什麼 |
| --- | --- | --- |
| Multibranch scan | 更新 branch/tag 清單並依策略排程 | 新 branch/tag 能否被發現 |
| SCM polling | 查詢既有來源是否出現新 revision | push 後下一次 polling 是否建置 |
| Webhook | Git 平台通知 Jenkins 發生事件 | Git 平台能否連到 Jenkins |
| Build Now | 人工要求執行既有工作 | build cause 為使用者 |

Webhook 需要 Git 平台可以連到 Jenkins。外部 Git 服務無法直接呼叫你電腦的 `127.0.0.1`。本篇採用的本機觸發方式請依實際設定操作，不要只建立 remote 就預期 push 會立刻通知 Jenkins。

本篇採用 **每一分鐘的 Multibranch 週期掃描**，由掃描發現 branch/tag 與 revision，再依 build strategy 自動排程。

因此 push 後會有等待時間，還要加上掃描、agent 排隊與建置時間。想確認有沒有被發現，先看 **Scan Multibranch Pipeline Log**，再看子工作的 build history。

掃描追蹤它觀察到的分支 revision。如果一分鐘內連續 push 多個 commit，可能只為掃描當下看到的最新 revision 建置，**不保證每個 commit 都各跑一次**。需要逐 commit 驗證的團隊，應另外設計事件與排程政策。

手動按 **Scan Multibranch Pipeline Now** 可用於診斷，但不能把這次人工掃描當成「Git push 自動觸發」的證據。本文的自動化驗收會標示真正的週期掃描結果。

GitHub webhook 留作延伸路線，本篇沒有實測外部 Git 平台通知，不會將本機掃描結果宣稱成 GitHub webhook 成功。

### 不為了方便解除本機 checkout 保護

目前 Git plugin 預設拒絕從 local path 或 `file:` URL fetch，這是 controller 的安全防護。本篇若使用 Git transport，就不必開啟 `ALLOW_LOCAL_CHECKOUT`。不要遇到 checkout 錯誤就直接貼上全域解除保護的參數。[Git plugin](https://plugins.jenkins.io/git/)

**本章檢查點：** Scan log 能發現預期 branch，checkout 的 repository URL 與你推送的 remote 對得上。

## 6. 讀懂 Jenkinsfile：把流程放進版本控制

### Jenkinsfile 也屬於專案版本

`Jenkinsfile` 描述本次版本要怎麼還原、測試、發布與部署。將它放進 Git，流程變更就能與程式碼一起檢視、比較及追蹤。

Multibranch 的 `checkout scm` 會取得該次 Jenkinsfile 對應的特定 commit，而不是不加區別地抓取當下最新的 `main`。[Pipeline as Code](https://www.jenkins.io/doc/book/pipeline/pipeline-as-code/)

### 先認識要交付的 API

`ReleaseDemo.Api` 是沒有外部資料庫的 .NET 10 Minimal API。首頁提供 Release Console，直接向 API 讀取版本與待辦事項，方便比較兩個部署環境。

| 路由 | 功能 | 驗收重點 |
| --- | --- | --- |
| `GET /` | 本機操作頁 | 能看見版本及記憶體資料提醒 |
| `GET /health` | 回傳健康狀態 | `status` 為 `healthy` |
| `GET /api/info` | 版本、SHA、build、環境 | 與本次發布 metadata 一致 |
| `GET /api/todos` | 讀取待辦事項 | 回傳可供操作頁使用的 JSON |
| `GET /api/todos/{id}` | 查單筆待辦事項 | 不存在時為 404 |
| `POST /api/todos` | 新增待辦事項 | 201、Location、輸入檢核 |

待辦資料存放在記憶體，程序重啟後回到初始狀態。本篇用它觀察 API 與 HTTP 行為，不把它當成持久資料方案。

API 的 `release.json` 在 publish 後寫入，啟動時讀取。`startedAt` 則在程序啟動時產生，可用來確認重啟是否真的發生。

測試涵蓋健康狀態、首頁、版本資訊、讀取與新增待辦、去除空白、空值與過長標題、錯誤 JSON，以及 metadata 的讀取行為。目前範例的 15 項測試已在本機通過。

```powershell
dotnet restore .\ReleaseDemo.slnx
dotnet build .\ReleaseDemo.slnx -c Release --no-restore
dotnet test .\ReleaseDemo.slnx -c Release --no-build --no-restore
```

Jenkins 還需要 JUnit XML 報告，方便在 UI 顯示測試趨勢。測試專案固定 `JunitXml.TestLogger` 為 `7.1.0`；這次套件組合使用 MTP v1，相容性測試不能直接升到 logger 8.x。維護者也明確區分 MTP v1 使用 7.x、MTP v2 使用 8.x 以上。[.NET test loggers](https://github.com/spekt/testlogger)

### 自動工作的 Jenkinsfile

以下保留自動流程的主要結構；報告歸檔的 `post` 與完整錯誤處理請以附件 `Jenkinsfile` 為準。

```groovy
pipeline {
    agent { label 'windows-dotnet' }
    options {
        skipDefaultCheckout(true)
        disableConcurrentBuilds()
        timeout(time: 25, unit: 'MINUTES')
        timestamps()
    }
    stages {
        stage('Checkout') {
            steps { checkout scm }
        }
        stage('CI: restore, build, test, publish') {
            steps {
                script {
                    def sourceRef = env.TAG_NAME
                        ? "refs/tags/${env.TAG_NAME}"
                        : "refs/heads/${env.BRANCH_NAME}"
                    withEnv([
                        "CI_SOURCE_REF=${sourceRef}",
                        "CI_VERSION=${env.TAG_NAME ?: ''}"
                    ]) {
                        powershell '& ./eng/Invoke-CI.ps1; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }'
                    }
                }
            }
        }
        stage('Archive immutable candidate') {
            steps {
                archiveArtifacts artifacts: 'build-output/release.zip,build-output/release-metadata.json', fingerprint: true, allowEmptyArchive: false
            }
        }
        stage('Deploy Staging') {
            when { branch 'develop' }
            steps {
                powershell '''
                    $ErrorActionPreference = 'Stop'
                    $candidate = Join-Path $env:JENKINS_LAB_ROOT ('artifacts/' + $env:BUILD_TAG)
                    & ./eng/Invoke-Deployment.ps1 -Action Deploy -Target Staging -ArtifactPath $candidate
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                '''
            }
        }
        stage('Deploy Release') {
            when { tag pattern: 'v*', comparator: 'GLOB' }
            steps {
                powershell '''
                    $ErrorActionPreference = 'Stop'
                    $candidate = Join-Path $env:JENKINS_LAB_ROOT ('artifacts/' + $env:BUILD_TAG)
                    & ./eng/Invoke-Deployment.ps1 -Action Deploy -Target Release -ArtifactPath $candidate
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                '''
            }
        }
    }
}
```

```mermaid
flowchart TD
    A[Checkout 固定版本] --> B[Restore]
    B --> C[Build 與 Test]
    C -->|失敗| X[停止並保留紀錄]
    C -->|成功| D[Publish]
    D --> E[保存 Artifact 與 Manifest]
    E --> F{部署政策允許嗎}
    F -->|否| Y[完成 CI]
    F -->|需人工確認| G[Input 與 Timeout]
    F -->|可自動部署| H[部署同份產物]
    G -->|核准| H
    G -->|拒絕或逾時| Z[中止部署]
    H --> I[HTTP 驗收與版本核對]
```

### Agent label 決定在哪裡跑命令

`agent` 指定本次工作的執行位置。使用明確 label，可避免依賴 controller 或誤排到未安裝 .NET 的 agent。

本篇使用 `agent { label 'windows-dotnet' }`，與 bootstrap 建立的 agent label 一致。若 UI 上 agent online，工作卻一直排隊，核對這兩處的拼字。

`disableConcurrentBuilds()` 避免同一子工作重疊執行；不同工作仍可能同時要求部署同一環境，因此部署腳本還有每個 target 的跨程序檔案鎖。兩種鎖的範圍不同。

### 外部命令失敗，要讓 Pipeline 失敗

PowerShell 的 `$ErrorActionPreference = 'Stop'` 能處理 PowerShell 錯誤，但外部工具仍應檢查退出碼。`dotnet` 回傳非零退出碼時，腳本必須停止，不能繼續 publish 或 deploy。

`Invoke-CI.ps1` 使用 helper 將外部命令失敗轉成 PowerShell 錯誤，最外層再以退出碼 `1` 告知 Jenkins：

```powershell
function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet failed with exit code $LASTEXITCODE"
    }
}
```

### Restore、test、publish 各有目的

先還原再以 `--no-restore` 執行後續命令，有助於讓失敗位置清楚。測試通過後再 publish，避免把已知失敗的版本當成可交付產物。

`dotnet publish` 會產生應用程式、相依檔與 runtime 設定到指定目錄；它本身不負責啟動 API，也不會自動設定常駐服務。[dotnet publish](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-publish)

測試同時產生 `TestResults/tests.trx` 與 `TestResults/junit.xml`。Jenkins 的 `junit` step 讀取後者，前者則作為原始報告歸檔。[JUnit plugin](https://www.jenkins.io/doc/pipeline/steps/junit/)

每次 CI 開始先清掉這個 workspace 上一次的測試報告與輸出，再執行本次測試，避免舊 XML 或 ZIP 被當成本次成功證據。報告不存在會被視為錯誤，沒有使用 `allowEmptyResults: true` 略過測試閘門。

### Artifact 要帶上身分

一份可追蹤的產物至少應記錄來源 ref、resolved SHA、Jenkins job/build 與發布時間。這些欄位能回答「這個資料夾是誰、從哪裡、何時建立」。

發布後的 `release.json` 結構如下；以下是欄位示意，實際值以你的 build 為準：

```json
{
  "version": "v1.0.0",
  "commit": "本次checkout的完整40字元SHA",
  "buildNumber": "Jenkins建置編號",
  "branch": "refs/tags/v1.0.0",
  "generatedAt": "本次產生的UTC時間"
}
```

此外，腳本對發布檔案計算 SHA-256，寫入 `checksums.json`。部署前重新核對檔名、檔案集合及 hash，偵測產物內容是否被改動。

本篇所稱的固定產物，是腳本拒絕覆寫既有 artifact ID，且部署前驗證內容；它不是檔案系統或硬體層的不可修改儲存。使用相同 Windows 帳號的人仍有能力改檔，權限與備份需另外管理。

### 參數先檢核，再傳入命令

人工輸入的字串不應直接透過 Groovy 插值拼接成 PowerShell 或 batch 命令。先限制 ref 型態，使用環境變數或明確參數傳遞，並在 Git 中解析、驗證它。

Groovy 的雙引號字串會先做插值。官方提醒：將使用者控制的內容或 credential 透過插值送入 `sh`、`bat`、`powershell`、`pwsh`，可能造成命令注入或秘密洩漏。[Using a Jenkinsfile](https://www.jenkins.io/doc/book/pipeline/jenkinsfile/)

**本章檢查點：** 能從 stage 名稱找到對應腳本，並知道失敗退出碼如何傳回 Jenkins。

## 7. Branch 流程：追蹤分支更新並執行 CI

### Branch 會移動，所以結果要記錄 SHA

`main` 代表目前的主線，但它會隨 commit 移動。只記錄「部署了 main」，無法在幾天後辨識當時用的是哪個版本。

初始化已建立 `main` 與 `develop`。在專用 source 目錄切到 `develop`，修改 API 或首頁並儲存：

```powershell
Set-Location (Join-Path $LabRoot 'source')
git switch develop
# 修改 src/ReleaseDemo.Api 內的程式或首頁後：
git add .
git commit -m 'feat: update the release demo'
git push origin develop
```

等待一分鐘週期掃描發現變更，再查看 `demo-auto/develop`。請實際修改檔案，不需要用空 commit 偽裝成程式變更。

Jenkins 取得版本後，記錄完整 commit SHA，再將它寫入 manifest。即使 branch 後續往前移動，舊 build 仍可指回當時版本。

### 開發分支通過 CI，不代表要更新共用 API

不同 branch 可以共用還原、測試與發布步驟；部署政策則需要另外判斷。否則開發者只為了試驗而建立的 branch，也可能覆蓋所有人正在使用的測試環境。

`main` 只完成 CI 與產物歸檔；`develop` 符合 `when { branch 'develop' }` 時才部署 Staging。其他分支即使通過測試，也不會符合這兩個部署 stage 的條件。

Branch 產物使用包含 build number 與短 SHA 的版本名稱。完整 SHA 另外保存，不以短 SHA 作為唯一識別。

### 觀察這次建置的證據

打開 build 的 Console Output，核對 branch、checkout SHA、執行 agent、測試結果與保存的 artifact。若版本資訊不一致，先停止部署，回頭檢查 checkout 與 manifest 的來源。

最新完成的 `demo-auto/develop #5` 使用 commit `aafb43ecebd4888f7537a7517136ee3d92bd02c1`，15 項測試全過、保存 release ZIP，並部署 Staging 為 `develop-5-aafb43ec`。Build 的 Git remote 是 `git://127.0.0.1:9418/demo.git`，沒有直接拿開發工作目錄當成結果。

![develop 第五次建置的 Jenkins 流程，CI 與 Staging 部署成功](/assets/img/posts/jenkins-local/07-branch-pipeline.jpg)

*圖：最上方 `develop #5` 成功部署 Staging，Release 跳過；下方保留 `#3` 測試失敗與 `#1` 中止的真實歷史。*

**本章檢查點：** Push 後出現新的 CI build，且 build 對應正確的 Git commit。

## 8. Tag 流程：把可發布版本標記下來

### Tag 的目的不是取代測試

Tag 為某個版本建立可辨識的名稱。團隊通常約定發布 tag 後不再搬動它；Git 本身仍有強制更新 tag 的能力，因此流程要靠權限與慣例維持這個約定。

Annotated tag 會建立含標記者、時間與訊息的 tag object；真正要部署的通常是它指向的 commit。你看見的 tag object SHA 與 commit SHA 可能不同。[git-tag](https://git-scm.com/docs/git-tag)

先確認目前 commit 是預定發布版本，再建立並推送 annotated tag：

```powershell
git tag -a v1.0.0 -m 'Release v1.0.0'
git push origin v1.0.0
git rev-parse v1.0.0
git rev-parse 'v1.0.0^{commit}'
```

本次 `v1.0.0` 的 tag object SHA 是 `5b87d618669f74c432712e03dbb10fd082be822a`，解析出的 commit 則是 `00f2d9407e0ee3c30b85a8e21d83bde74b8a243e`。兩者不同是 annotated tag 的正常結構。

```mermaid
gitGraph
    commit id: "初版"
    commit id: "測試通過" tag: "v1.0.0"
    branch feature
    checkout feature
    commit id: "功能調整"
    checkout main
    commit id: "主線更新"
```

上圖的 `main` 可以繼續往前，`v1.0.0` 保留對既有版本的標記。發布時仍要記錄實際解析出的 commit SHA。

### Tag discovery 與 Tag build strategy 都要設定

第一步是讓 branch source 發現 tags。Git plugin 5.8.0 之後，不能依賴舊版未設定 Tag discovery 仍抓取 tags 的行為。[Git plugin](https://plugins.jenkins.io/git/)

第二步是允許 tags 自動建置。Branch API 沒有明確策略時，預設建置 tags 以外的項目。使用 Basic Branch Build Strategies 加入策略之後，會取代原本的預設行為，所以也要保留 Regular branches 策略。[Basic Branch Build Strategies](https://plugins.jenkins.io/basic-branch-build-strategies/)

本次 `demo-auto/v1.0.0 #1` 為 `SUCCESS`，15 項測試全過。Release API 的 `/api/info` 回傳 `version=v1.0.0`、`branch=refs/tags/v1.0.0`、`buildNumber=1`，commit 與 tag 解析結果一致。

![Jenkins v1.0.0 第一次建置的真實 Stage View；CI、產物歸檔與 Release 部署成功，Staging 部署跳過](/assets/img/posts/jenkins-local/01-tag-pipeline.jpg)

*圖：Tag 子工作使用同一份 Jenkinsfile，`Deploy Staging` 因來源不是 develop 而跳過，`Deploy Release` 執行成功。*

後續的最新版 `v1.1.1 #1` 也已完成 15 項測試與 Release 部署，commit 為 `aafb43ecebd4888f7537a7517136ee3d92bd02c1`。API 回傳 `v1.1.1`、build `1` 與相同 SHA，以下是這次成功紀錄：

![最新版 v1.1.1 Tag 的 Jenkins Stage View，Checkout、CI、產物與 Release 部署成功，Staging 跳過](/assets/img/posts/jenkins-local/04-tag-v1-1-1-pipeline.jpg)

*圖：`demo-auto/v1.1.1 #1` 已完成；前一張保留為首次 `v1.0.0` 發布的對照。*

### `TAG_NAME` 與 `buildingTag()` 的範圍

Multibranch 的 Tag 工作可以透過 `TAG_NAME` 與 `when { buildingTag() }` 區分版本來源。人工工作只是 checkout 一個 Tag 時，不一定會自動具有這些 Multibranch 環境變數，必須看該工作自己的參數與 metadata。

**本章檢查點：** Tag 子工作出現並執行，manifest 的 Tag 與 resolved commit SHA 正確。

## 9. 人工指定版本與人工核准部署

### Build with Parameters 是開始執行

參數讓操作人員選擇這次要建置的來源或環境。按下建置代表「開始執行流程」，並不等於已經核准後續部署。

人工工作 `demo-manual` 使用 `Jenkinsfile.manual`。初始化時先將已審閱的定義複製到 `LabRoot\seed`，由 `jenkins/jobs.groovy` 建立使用 Groovy sandbox 的 **Pipeline** 工作，並事先加入參數。

人工流程的定義來自這份受信任的種子檔；執行中的 build stage 才依 `SCM_REF` checkout 要交付的應用程式。這是「流程定義來源」與「本次應用程式來源」的分工，人工 ref 不會直接決定整個工作要執行哪份 Pipeline 定義。

**更新方式也不同：** 自動工作的 `Jenkinsfile` 會從各 Git ref 讀取；人工 `Jenkinsfile.manual` 修改後，需要同步到 `LabRoot\seed\Jenkinsfile.manual` 並重新套用工作設定，或在 Jenkins GUI 更新 Pipeline script。只 push Git 不會自動更新 controller 裡的種子定義。

| 參數 | 可用值 | 行為 |
| --- | --- | --- |
| `ACTION` | `BUILD`、`DEPLOY`、`ROLLBACK` | 決定建立、部署或回滾 |
| `SCM_REF` | `refs/heads/main`、`refs/heads/develop`、`refs/tags/vX.Y.Z` | 只接受白名單形式的完整 ref |
| `TARGET` | `Staging`、`Release` | 決定目標 port 與部署狀態 |
| `BAD_HEALTH_PROBE` | 預設 `false` | 故障演練時改查不存在的路由 |

這份 bootstrap 已預先建立參數，所以工作建立後就能看到 **Build with Parameters**。若你自行建立只由 Jenkinsfile 宣告參數的工作，才可能需要先執行一次來載入定義；預設 `BUILD` 不會改變 API 環境。

`BAD_HEALTH_PROBE` 是教學故障開關，平常保持關閉。它不代表正式部署應允許任意修改健康檢查路徑。

### Input 是流程中的暫停點

`input` 讓 Pipeline 在指定 stage 等待人同意繼續。核准訊息至少顯示來源 ref、resolved SHA、目標環境與產物編號，讓核准者看得見正在批准什麼。

人工 Pipeline 最外層使用 `agent none`。只有 checkout、建置與部署 stage 需要 `windows-dotnet`，核准階段不占用 agent executor。

核准程式的重點如下：

```groovy
stage('Approve fixed release') {
    when {
        expression { params.ACTION in ['DEPLOY', 'ROLLBACK'] }
    }
    steps {
        script {
            timeout(time: 10, unit: 'MINUTES') {
                input(
                    message: "${params.ACTION} to ${params.TARGET}\n" +
                        "Version: ${env.CANDIDATE_VERSION}\n" +
                        "Commit: ${env.CANDIDATE_COMMIT}",
                    ok: 'Approve fixed release',
                    submitter: 'demo-admin'
                )
            }
        }
    }
}
```

完整範例還會顯示 artifact path 或 rollback release ID，以及健康檢查路徑。`submitter` 限定 `demo-admin`；Jenkins 管理員仍具有管理權限，不能把這個欄位解讀成對管理員的隔離邊界。[Pipeline: Input Step](https://www.jenkins.io/doc/pipeline/steps/pipeline-input-step/)

![demo-manual 第一次建置等待人工核准，顯示 Staging、v1.0.0、完整 commit 與固定產物；可核准或取消](/assets/img/posts/jenkins-local/02-manual-approval.jpg)

*圖：`demo-manual #1` 的真實待核准畫面。這次稍後按下 Abort，最終為 `ABORTED`，沒有執行部署。*

取消後立即對照 Staging 的 `/api/info`，版本、commit 與 `startedAt` 都與取消前相同；當時執行中的 commit 為 `458cf16b212ba6002955ca7f3c77c40fe2c0ad49`。這證明「已建出候選產物」與「已核准並部署」是兩件事，取消不會拿畫面中的舊 Tag 替換服務。

核准應有期限。沒有人處理的 build 不能無限期占用資源，過期後應中止或失敗，再由操作人員重新確認版本。

### 核准前固定版本

如果操作人員輸入 `main`，Pipeline 先解析並 checkout 到一個 commit，建出產物，再等待核准。即使等待期間 `main` 又收到新 commit，核准後也要部署同一份產物。

否則核准者看到的是 A 版 SHA，按下確認後卻重新抓到 B 版，核准就失去意義。

### 只有符合政策的工作才詢問核准

這份人工工作把 `input` step 放在 `steps` 裡，由 stage 的 `when` 先篩選 `DEPLOY` 與 `ROLLBACK`。單純 `BUILD` 不會進入核准階段。

如果日後改成 Declarative 的 stage `input` directive，執行順序不同：它預設在 stage 的 `when` 前發生。這時可用 `when { beforeInput true ... }` 先判斷條件。[Pipeline syntax](https://www.jenkins.io/doc/book/pipeline/syntax/)

**本章檢查點：** 人工選擇版本後，能在核准前後看見同一個 resolved SHA。

## 10. 部署本機 API，並驗證正在執行的版本

### 建置資料夾與執行資料夾分開

每次發布建立自己的 release 目錄，裡面保存 `dotnet publish` 結果與 metadata。執行中的 API 使用其中一版 release，而不是直接依賴 Jenkins workspace。

部署狀態依 target 分開保存：

```text
LabRoot/
├─ artifacts/
│  └─ 各build的固定產物/
│     ├─ ReleaseDemo.Api.dll
│     ├─ release.json
│     └─ checksums.json
└─ deploy/
   ├─ Staging/
   │  ├─ releases/
   │  ├─ logs/
   │  ├─ deployment.lock
   │  └─ state.json
   └─ Release/
      └─ 相同結構
```

`state.json` 追蹤目前與前一個驗證通過的 release；`logs` 保留 stdout、stderr 及啟動紀錄。部署鎖以 target 為單位，同一環境同時只允許一個程序修改。

在已設定 `$env:JENKINS_LAB_ROOT` 的終端機，可以查詢狀態：

```powershell
& .\eng\Invoke-Deployment.ps1 -Action Status -Target Staging
& .\eng\Invoke-Deployment.ps1 -Action Status -Target Release
```

部署的核心命令如下，`$ArtifactPath` 必須指向本次 CI 建立的有效產物：

```powershell
& .\eng\Invoke-Deployment.ps1 `
    -Action Deploy `
    -Target Staging `
    -ArtifactPath $ArtifactPath
```

腳本先驗證產物路徑、檔案與 checksums，再處理目前的 API。驗證失敗時不會為了試運氣而先停掉既有服務。

### 停止程序時，先確認身分

同一台開發機可能同時執行多個 .NET 程式。不要用「停止所有 dotnet」作為部署方式。腳本要讀取自己管理的 PID，確認程序身分與預期一致，再處理它。

PID 有可能在程序退出後被系統重新使用。因此只有 PID 數字還不夠，仍要搭配執行檔、啟動資訊或其他身分核對。

本篇保存 `Start-Process` 回傳的 PID 與程序建立時間 ticks；停止前核對程序名稱是 `dotnet`，且建立時間完全相同。若身分不符，腳本直接拒絕停止它，不為了釋放 port 去殺未知程序。

### 背景程序需要獨立的生命週期

由 build 啟動的子程序可能被 Jenkins 清理；繼承的標準輸入輸出也可能讓 step 無法結束。Jenkins 官方文件說明了這個問題，Pipeline 的背景程序 cookie 使用 `JENKINS_NODE_COOKIE`。[Spawning Processes From Build](https://www.jenkins.io/doc/book/managing/spawning-processes/)

只設定 cookie 與三個標準資料流重導，仍不足以涵蓋這次 Windows 實測的情況。API 曾成功回應，但 Jenkins 的外層 PowerShell reader 因為繼承的其他 pipe handle 沒有 EOF，導致 build 無法結束。

目前 `Deployment.Common.ps1` 使用兩階段啟動：

1. 保存目前程序層級的環境變數。
2. 設定目標 URL、環境與版本資訊。
3. 只替即將啟動的 API 設定新的 `JENKINS_NODE_COOKIE`。
4. 外層透過 ShellExecute 啟動隱藏的乾淨 worker，不使用 `Redirect*` 或 `NoNewWindow`。
5. Worker 讀取 JSON 參數，再啟動 API，將 stdin、stdout、stderr 重導到獨立檔案。
6. Worker 原子寫入 PID 與建立時間 receipt；超時或失敗時處理取消與清理。
7. 外層讀取 receipt，回到一般健康驗查，並在 `finally` 恢復原本環境。

這個設計針對本次 Jenkins／Windows PowerShell 組合驗證。Windows 程序建立可繼承其他 handle，而重導標準資料流所需的直接啟動方式與 ShellExecute 不同，不能僅用「看不到視窗」推斷它已與 Jenkins 分離。[CreateProcessW](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-createprocessw)、[UseShellExecute](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.useshellexecute?view=netframework-4.8.1)

Worker 的程式固定，metadata 只當 JSON 資料讀取，沒有把版本字串拼成可執行 PowerShell。局部 cookie 設定也不需要全域關閉 Jenkins 的程序清理。[Start-Process](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.management/start-process?view=powershell-5.1)

這是本機教學的程序管理方式。正式長駐服務仍應使用 Windows service 或其他 supervisor，處理開機啟動、意外退出與復原。

### HTTP 回應要核對內容

狀態碼 200 只能證明某個程序回應了請求。部署驗收還要讀取版本欄位，確認它是本次 build 的 SHA 與 release。

從外部終端機檢查 Staging：

```powershell
Invoke-RestMethod 'http://127.0.0.1:5191/health'
Invoke-RestMethod 'http://127.0.0.1:5191/api/info' | ConvertTo-Json
```

檢查 Release 時改為 port `5192`。你也可以直接打開首頁，看 Release Console 讀取到的版本。

部署腳本不只檢查 `/health` 的 `healthy`，也逐一核對 `/api/info` 的 `version`、`commit`、`buildNumber`、`branch` 與環境。任何一項與核准產物不同，都不算部署通過。

Staging 使用 ASP.NET Core 環境 `Staging`；Release 目標對應 `Production`。`Release` 是部署目標名稱，`Production` 是 API 執行環境名稱，兩者不要混為 Git branch。

`demo-manual #2` 核准並完成後，Staging 取得的實際版本回應：

```json
{
  "version": "v1.1.1",
  "commit": "aafb43ecebd4888f7537a7517136ee3d92bd02c1",
  "buildNumber": "2",
  "branch": "refs/tags/v1.1.1",
  "environment": "Staging",
  "generatedAt": "2026-12-01T07:09:05.0680661+00:00",
  "startedAt": "2026-12-01T07:12:31.5125959+00:00"
}
```

建置結束後，再從 Jenkins 以外的終端機查詢一次。這一步能抓出「在 build 中短暫成功，build 結束後程序就被清掉」的情況。

**本章檢查點：** Build 已結束，API 仍可回應，且顯示預期版本。

## 11. 三條端到端演練

### 演練 A：Branch 自動 CI

依第 7 章修改並推送 `develop`，等待週期掃描，檢查新 build 的 Checkout SHA、測試、產物與 Staging 回應。最新 `develop #5` 回傳 `develop-5-aafb43ec`、build `5` 與 `refs/heads/develop`；同一 commit 的 `main #4` 通過 CI，但沒有部署。核對的是 Git 變更如何進入 Jenkins，而非只手動按一遍 build。

### 演練 B：Tag 發布

依第 8 章建立並推送 annotated tag，等待掃描，再核對 Tag 工作、artifact 與 Release metadata。最新 `v1.1.1 #1` 通過 15 項測試，API 回傳 `v1.1.1`、build `1`、`Production` 與相符的 commit；真實 Stage View 也在第 8 章。

### 演練 C：人工指定版本並核准

1. 在 `demo-manual` 選 `ACTION=DEPLOY`、`SCM_REF=refs/tags/v1.1.1`、`TARGET=Staging`，保持故障開關為 `false`。
2. 等待測試與產物建立，核對 input 顯示 `v1.1.1`、完整 SHA 及固定 artifact。
3. 以 `demo-admin` 按 **Approve fixed release**。
4. Build 完成後核對 Staging `/api/info`，結果如第 10 章 JSON。

![demo-manual 第二次建置等待核准 v1.1.1，顯示完整 SHA 與固定 artifact](/assets/img/posts/jenkins-local/03-manual-fixed-version.jpg)

*圖：`demo-manual #2` 核准前的真實畫面；這次稍後由 `demo-admin` 核准，最終為 `SUCCESS`。*

等待期間，Staging 仍是 `develop-5-aafb43ec`，版本與啟動時間未變，agent 的 `currentExecutable` 為空。核准後才更新為 `v1.1.1`、build `2`，Console Output 記錄 `Approved by demo-admin`。與第 9 章後來取消的 `#1` 是兩次不同操作。

操作順序是選來源、解析版本、測試與發布、看核准內容、同意部署、核對 HTTP。若按下拒絕或超過期限，應沒有新的部署。

| 情境 | 建置結果 | 已核對的行為 |
| --- | --- | --- |
| 主線 CI | `main #4 SUCCESS` | 15 項測試、產物，不部署 |
| Branch 部署 | `develop #5 SUCCESS` | 同一 SHA，Staging 更新 |
| Tag 發布 | `v1.1.1 #1 SUCCESS` | Release 的版本、ref 與 SHA 一致 |
| 人工核准 | `demo-manual #2 SUCCESS` | 等待時不改服務，核准後部署固定產物 |
| 人工取消 | `demo-manual #1 ABORTED` | 版本與程序啟動時間不變 |
| 測試閘門 | `develop #3 FAILURE` | 1 項失敗，沒有發布 ZIP 或部署 |
| 健康檢查失敗 | `demo-manual #3 FAILURE` | 恢復原來 `v1.1.1` 的 build `1` |
| 已存產物回滾 | `demo-manual #4 SUCCESS` | 取舊產物，Release 回到 `v1.0.0` |

**本章檢查點：** 你能不靠記憶，從 build 與 manifest 找回三次操作的來源與結果。

## 12. 故意失敗、修復與回滾

### 先讓測試失敗一次

Pipeline 是否有用，最清楚的證明之一是它能擋下已知錯誤。修改一個會讓測試失敗的條件，commit 並 push，觀察後續 publish/deploy 是否被跳過。

在專用演練 worktree 的 `tests/ReleaseDemo.Api.Tests/ApiTests.cs`，將健康測試的預期值由 `healthy` 改成 `broken-for-ci-demo`，保留 API 的實際回應：

```csharp
Assert.Equal("broken-for-ci-demo", body.GetProperty("status").GetString());
```

提交並推送這個測試變更：

```powershell
git add tests/ReleaseDemo.Api.Tests/ApiTests.cs
git commit -m 'test: demonstrate a failing health assertion blocking deployment'
git push origin develop
```

本次產生的 `develop #3` 為 `FAILURE`，commit 是 `8c42f42542a4f4dbbc0a09b986518e70b55bedd7`。JUnit 記錄 15 項測試中有 1 項失敗，Console Output 顯示 expected `broken-for-ci-demo`、actual `healthy`，腳本以退出碼 `1` 結束。

`Archive immutable candidate`、`Deploy Staging` 與 `Deploy Release` 都因先前失敗而跳過；build 只保存測試報告，沒有新 release ZIP。再次查 Staging，仍為 `develop-2-00f2d940` 與原來的 `00f2d940...` SHA，證明失敗測試沒有替換執行版本。

失敗 build 應保留原因與測試結果。修復後再提交新的 commit，不要直接改 Jenkins workspace 讓下一次「碰巧成功」。

### 部署失敗與測試失敗不同

測試通過的程式仍可能因為 port、檔案權限、runtime 或設定問題無法啟動。部署腳本要用期限內的 HTTP 檢查判斷是否成功，不能只確認 `Start-Process` 沒有拋例外。

本次以 `demo-manual #3` 選 `ACTION=DEPLOY`、`SCM_REF=refs/tags/v1.1.1`、`TARGET=Release`、`BAD_HEALTH_PROBE=true`。15 項測試通過，經 `demo-admin` 核准後，健康檢查改查 `/does-not-exist`，因 404 逾時而失敗。

Console Output 記錄 `Restored previous active release`；build 最終仍為 `FAILURE`，正確保留部署失敗的事實。恢復後 Release 回傳 `v1.1.1`、`aafb43ecebd4888f7537a7517136ee3d92bd02c1`、原始 build `1`，沒有將候選 build `3` 標成成功。

恢復會重新啟動舊 release，`startedAt` 從 `07:07:08Z` 改為 `07:15:46Z`。這有短暫中斷，記憶體 Todo 也會重置；「已恢復舊版」不代表原程序從未停止。

### Windows 環境與卡住的建置怎麼查？

| 現象 | 本次遇到的原因 | 處理方式 |
| --- | --- | --- |
| WinPS 5.1 找不到 `Get-FileHash` 等模組命令 | 啟動環境繼承了只適用 PowerShell 7 的 `PSModulePath` | 啟動 worker 使用 Windows 原生模組路徑，再啟動 Java |
| API 有回應，Jenkins 一直停在 PowerShell step | API 繼承的其他 pipe handle 讓外層 reader 等不到 EOF | 使用乾淨 worker 兩階段啟動，再核對 build 已完成 |
| 新版本啟動失敗，舊 port 已被占用 | 未知或舊程序仍在執行 | 核對受管理的 PID／建立時間，拒絕停止未知程序 |
| 原子替換 `state.json` 暫時失敗 | 檔案使用中的 Windows 錯誤 32 或 1175 | 保留原子替換，針對可重試錯誤有限等待後重試 |

本次歷史紀錄保留了 `main #1` 的模組失敗，以及中止的 `develop #1`。環境與 launcher 修正後恢復成功，後續狀態寫入修正也已由最新 `main #4`、`develop #5` 與 `v1.1.1 #1` 驗證。排錯時要同時看最後一次結果、Console Output 與 build 完成後 HTTP，不能只看程序曾經啟動。

狀態檔先寫入暫存檔，再以 `File.Replace` 原子替換。對 32／1175，只在原檔與暫存檔都存在時最多嘗試六次，等待為 100、200、400、800、1600 毫秒；其他錯誤立即交給失敗處理。本次曾遇到 1175，無法事後確認是哪個程序持有檔案，因此不將原因歸給特定工具。這也符合 Windows 文件對暫時共享衝突採有限重試與同步存取的方向。[檔案寫入最佳做法](https://learn.microsoft.com/en-us/windows/apps/develop/files/best-practices-writing-files)

```mermaid
flowchart TD
    A[目前版本 R1] --> B[準備版本 R2]
    B --> C[啟動 R2]
    C --> D{HTTP 與版本正確嗎}
    D -->|是| E[記錄 R2 成功]
    E --> F[保留 R1 供回滾]
    D -->|否| G[保存 R2 失敗紀錄]
    G --> H[以 R1 產物恢復]
    H --> I{R1 驗收通過嗎}
    I -->|是| J[標記部署失敗但已恢復]
    I -->|否| K[停止自動嘗試並顯示錯誤]
```

### 回滾使用已保存的產物

回滾是讓執行環境回到已知版本。使用先前保存的 release，可以明確說明恢復的是哪一份檔案。

重新 checkout 舊 tag 再 build，仍可能受套件來源、SDK、外部 feed 或設定改變影響，不保證與先前產物完全相同。

在 `demo-manual #4` 選 `ACTION=ROLLBACK`、`TARGET=Release`、`BAD_HEALTH_PROBE=false`，`SCM_REF` 保持合法值 `refs/tags/v1.1.1`。回滾目的地由 `state.previous` 擷取，核准畫面顯示 `v1.0.0`、完整 `00f2d940...` SHA 與 release ID `jenkins-demo-auto-v1.0.0-1`；它不使用 `SCM_REF` 重新編譯舊版本。

這次工作從受信任的 `main` checkout 最新工具 `aafb43ec...`，跳過 `Build fixed candidate`。`demo-admin` 核准後，套用先前保存的 `artifacts/jenkins-demo-auto-v1.0.0-1`，最終為 `SUCCESS`。若等待核准期間 previous release 改變，腳本會拒絕套用，要求重新確認。

![人工第四次建置的回滾流程，略過建置候選產物並完成核准與回滾部署](/assets/img/posts/jenkins-local/05-rollback-pipeline.jpg)

*圖：最上方 `demo-manual #4` 回滾成功；其下依序是 `#3` 健康檢查失敗、`#2` 核准部署成功與 `#1` 取消。回滾工具來自最新 main，應用程式來自舊產物。*

回滾後 `http://127.0.0.1:5192/api/info` 為 `version=v1.0.0`、`commit=00f2d9407e0ee3c30b85a8e21d83bde74b8a243e`、`buildNumber=1`、`branch=refs/tags/v1.0.0`；state 的 current artifact 仍指向原 Tag 產物。

![回滾後的 Release Console，顯示 v1.0.0 與原始 commit、建置編號和環境](/assets/img/posts/jenkins-local/06-release-console.jpg)

*圖：Release 的 API 操作頁在回滾後讀取真實 `/api/info`，與保存產物的版本一致。*

回滾後重新驗收，並把原因記進工作紀錄。回到舊版不會自動撤銷資料庫 migration；本篇的 API 若未使用資料庫，應清楚標示這個練習範圍。

**本章檢查點：** 能展示一個被 CI 擋下的錯誤，以及一個已驗收的版本回復。

## 13. 權限、憑證與日常維護

### Pipeline 能執行程式，所以 repository 信任很重要

能修改 Jenkinsfile 或建置腳本的人，可能讓 agent 執行任意命令。將部署權限與來源讀取權限分開，避免不可信 branch 自動取得敏感 credential。

機密值放進 Jenkins Credentials，Pipeline 引用 credential ID，不將 token 或密碼寫進 Git。遮罩是避免意外輸出的措施，無法讓不可信程式安全接觸秘密。[Using credentials](https://www.jenkins.io/doc/book/using/using-credentials/)

這個 Git daemon 只提供本機唯讀 fetch，所以 SCM 沒有設定遠端 token。`demo-admin` 的密碼、管理 API token 與 agent secret 則保存在私有 lab 檔案，與 Git repository 分開。

如果之後改接需要登入的 Git 服務，才建立對應的 SCM credential，並將它的 ID 綁到 branch source。不要把本機 lab 的管理 token 拿去當 Git token。

### 只開放需要的連線

本機練習將 Jenkins、Git 與 API 綁定 loopback。若要讓其他電腦使用，先處理身分驗證、TLS、反向代理、網路與服務帳號，再改監聽介面。

### 備份與更新

要保留的是工作設定、帳號與 credentials 所需資料、Pipeline 定義、release 與驗證紀錄。備份策略要能恢復，不只是把 workspace 留著。

先停止這個教學用 controller，再備份設定與建置紀錄，較容易取得一致狀態。若採用線上備份，需另外確保備份方案能處理建置期間的檔案變更。

`JENKINS_HOME` 包含工作與系統設定，也包含敏感資料。官方特別要求將 `master.key` 分開保存到安全位置；不要把 controller 的完整備份當成一般專案附件上傳。[Backing-up/Restoring Jenkins](https://www.jenkins.io/doc/book/system-administration/backing-up/)

備份後要在另一個目錄測試還原，核對帳號、工作、plugin 與產物是否可用。能複製檔案，不等於已證明能恢復。

更新 Jenkins、Java 或 plugins 前，記錄目前版本、查看相容性與安全公告，保留可回復的備份。先讓練習環境完成三條演練，再擴大到重要服務。

### 清理要區分三種檔案

| 類型 | 用途 | 清理前先確認 |
| --- | --- | --- |
| Workspace | 建置工作區 | 沒有執行中的應用依賴它 |
| Jenkins artifacts | 建置交付紀錄 | 保留期限與回溯需求 |
| Releases/runtime | 正在執行或可回滾的版本 | active 與 previous 版本不可誤刪 |

**本章檢查點：** 知道哪些目錄可重建、哪些資料需要備份，以及誰能改變部署流程。

## 14. FAQ：15 個常見問題

### 1. Jenkins 一定要 Docker 才能執行嗎？

不需要。本篇直接以支援的 Java 執行 Jenkins WAR，並讓 Windows agent 執行 .NET 命令。容器是之後可以選擇的部署方式。

### 2. Java 和 .NET SDK 各自負責什麼？

Java 執行 Jenkins controller 與 agent；.NET SDK 還原、編譯、測試及發布 API。API 執行環境則取決於 publish 選擇與機器上安裝的 runtime。

### 3. 為什麼我的 PowerShell 沒有 `whereis`？

那是常見於 Unix 的工具。Windows 使用 `where.exe git`，PowerShell 也可用 `Get-Command git.exe -All`。裸 `where` 在 PowerShell 會解析為 `Where-Object`。

### 4. Controller 和 agent 都在同一台電腦，為什麼還要分開？

可以讓 controller 專心處理 UI、排程與結果，建置命令集中到有明確 label 的 agent。若要達成檔案權限隔離，還需要不同 OS 帳號與正確 ACL。

### 5. 執行 WAR 就安裝成 Windows service 了嗎？

沒有。這裡是一般 Java 程序，需要保持啟動。日後可另行採用 MSI 或適合的服務管理方式，設定服務帳號與自動復原。

### 6. 為什麼 branch push 後沒有立刻 build？

Git push 本身不會通知任意 Jenkins。確認本篇使用的 polling 或 scan 是否開啟、間隔是否已到，或者 webhook 是否能連到 Jenkins；再檢查 branch 是否含 Jenkinsfile。

### 7. SCM polling、Multibranch scan 和 webhook 有何差別？

Polling 查既有來源的新 revision；scan 更新 branch/tag 清單並依策略排程；webhook 是 Git 平台主動通知事件。實際工作會受 source plugin 與設定影響。

### 8. 為什麼建立 tag 後 Jenkins 沒有建置？

先確認 tag 已推到正確 remote，再檢查 Tag discovery、名稱篩選與 Build Strategies。看到 tag 不代表允許自動建置它；加入策略時也別漏掉 Regular branches。

### 9. 手動按 Build Now 就等於手動部署嗎？

只代表人工啟動一次 build。這次是否部署，要看 Pipeline 的政策與 stage；如果還有 input，仍要另外核准。

### 10. Build with Parameters 第一次為什麼沒出現？

只由 Jenkinsfile 宣告參數時，Jenkins 可能需要先執行一次才套用到 UI。本篇的 `jobs.groovy` 已預先加入參數，初始化後即可使用；若看不到，先檢查 bootstrap 記錄是否成功。

### 11. 一般 Pipeline 的 `when { branch 'main' }` 為何不生效？

Declarative 的 branch 條件用於 Multibranch Pipeline。一般參數工作應依實際參數與 checkout 結果判斷，不要只手動設定一個看似 branch 的字串來模擬來源。

### 12. `dotnet publish` 成功，為何 API 還是舊版？

Publish 只建立檔案。確認部署目錄、程序 PID、監聽 port 與 API 版本回應，並檢查是否仍有舊程序佔用目標 port。

### 13. 本機正常，agent 卻找不到 Git 或 dotnet，要查什麼？

先看 agent 使用哪個 Windows 帳號、啟動時的 PATH，以及 Jenkins Tools 設定。新的 terminal 不代表既有 agent 已讀到新的環境變數，必要時重新啟動 agent。

### 14. 回滾為什麼使用舊產物，不直接重建舊 tag？

已保存的產物能指向先前驗收過的檔案。重建可能受 SDK、套件與設定變化影響；若非得重建，應當成一份新的 build 重新驗收。

### 15. 下一步怎麼接到 Docker、registry 或遠端部署？

保留目前的 checkout、測試、版本 manifest、核准與 smoke test，逐步把資料夾產物換成版本化映像，再加入 registry 與遠端主機。這些操作會在下一階段展開。

## 15. 附件、重跑方式與下一階段

完整範例可從[下載附件](/assets/downloads/jenkins-dotnet10.zip)取得。請先解壓縮，再操作內部腳本；不要直接在 zip 檢視器裡執行。

| 檔案 | 用途 |
| --- | --- |
| `Jenkinsfile` | Multibranch CI 與發行流程 |
| `Jenkinsfile.manual` | 人工參數、固定產物、核准與回滾 |
| `src/ReleaseDemo.Api` | .NET 10 API 與 Release Console |
| `tests/ReleaseDemo.Api.Tests` | HTTP 與 release metadata 測試 |
| `eng/Invoke-CI.ps1` | Restore、build、test、publish 與 hash |
| `eng/Invoke-Deployment.ps1` | 部署、狀態、停止與回滾入口 |
| `eng/Deployment.Common.ps1` | 產物驗證、程序身分與健康檢查 |
| `jenkins/bootstrap.groovy` | 專用 controller 與 agent 初始設定 |
| `jenkins/jobs.groovy` | 建立自動與人工工作、來源與掃描策略 |
| `jenkins/plugins.txt`／`plugins.lock.txt` | 直接選擇清單與已驗證的完整版本 |
| `lab/Initialize-Lab.ps1` | 檢查工具、下載、私有帳密與 Git fixture |
| `lab/Start-Lab.ps1` | 啟動或重用 Git daemon、controller、agent |
| `lab/Stop-Lab.ps1` | 只停止有相符身分的 lab 程序 |

重新練習時先切回 `$LabRoot\source`，依第 7、8、9 章操作。你的初始化 commit 與 build number 會不同，應核對自己的完整 SHA，不能直接把文章的 SHA 當成成功條件。

完成練習後，API 與 Jenkins 分別停止：

```powershell
& "$ExampleRoot\eng\Invoke-Deployment.ps1" -Action Stop -Target Staging -LabRoot $LabRoot
& "$ExampleRoot\eng\Invoke-Deployment.ps1" -Action Stop -Target Release -LabRoot $LabRoot
& "$ExampleRoot\lab\Stop-Lab.ps1" -LabRoot $LabRoot
```

停止保留資料，下次用 `Start-Lab.ps1` 重啟 controller 與 agent。API 需再由已驗證的產物部署，不會因為 Jenkins 重啟就自動變成常駐 Windows service。

### 下一階段：將同一套流程交付到容器

這篇先建立 Git 版本與 Jenkins build 的對應，讓 branch、tag 與人工操作都能產生可追蹤的交付結果。

下一階段可依序加入 Dockerfile、版本化映像、registry、遠端部署與容器健康檢查。輸出格式會改變，仍要回答同樣的問題：來源是哪個 SHA、誰允許部署、執行的是哪一版，以及失敗時如何恢復。

延伸閱讀可先看本站的 [Git 實用指南](/posts/Git-實用指南-常用命令及最佳實踐/)。接續容器化時，再參考 [Docker 與 .NET API 容器化部署實戰](/posts/雲端時代的利器-Docker-與-.NET-8.0-API-共舞/)。

操作細節以 [Jenkins Handbook](https://www.jenkins.io/doc/book/)、[Pipeline Syntax](https://www.jenkins.io/doc/book/pipeline/syntax/)、[Git 官方文件](https://git-scm.com/docs)與 [.NET CLI 文件](https://learn.microsoft.com/en-us/dotnet/core/tools/)為準。遇到版本差異，先核對自己實際安裝的版本，再調整命令與外掛設定。
