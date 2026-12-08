---
title: Jekyll 和 GitHub Pages：完美搭檔快速上線你的網站
author: ruiwen
date: 2024-04-29 11:45:00 +0800
last_modified_at: 2026-11-30 00:00:00 +0800
description: 從 Chirpy Starter、本機預覽到 GitHub Actions 發布，釐清網址與分支設定，完成第一篇文章並學會排查常見錯誤。
categories: [Blogging, Tutorial]
tags: [Markdown, Jekyll, 靜態網站生成器]
render_with_liquid: false
mermaid: true
---

想建立自己的部落格，可以讓 Jekyll 把文章轉成靜態網頁，再交給 GitHub Pages 託管。這篇使用 Chirpy Starter，依序完成環境準備、網站設定、本機預覽與正式發布，並把常見錯誤放在對應的檢查階段。

第一次建立網站，請按章節順序操作；接手已有網站時，先確認主題版本、發布分支與既有 workflow，再套用需要的部分。本文以本站 Ruby 3.2、Chirpy 7.5 系列與 GitHub Actions 設定為核對基準。

## 核心觀念：從原始碼到公開網站

先分清楚五項工具的工作，後面的安裝與部署步驟才容易對照。

| 工具 | 負責的工作 | 你會接觸的內容 |
| --- | --- | --- |
| Git | 記錄版本、同步原始碼 | `clone`、`commit`、`push` |
| Jekyll | 將文章與樣板建置成靜態檔案 | `_posts`、`_layouts`、`_site` |
| Chirpy | 提供版面、導覽與文章功能 | 主題、`_config.yml`、提示框 |
| GitHub Actions | 在 GitHub 執行建置、檢查與部署工作 | `.github/workflows/` |
| GitHub Pages | 託管建置完成的公開網站 | 網站網址、Pages 設定 |

Ruby 是 Jekyll 執行時使用的程式語言；Bundler 則管理這個專案需要的 Ruby 套件，後面會分別說明。

### 靜態網站能做什麼？

Jekyll 先把 Markdown、Liquid 樣板、主題與設定轉換成 HTML、CSS、JavaScript 等檔案。讀者瀏覽網站時，Pages 傳送的是建置結果，並不為每位讀者即時執行 Ruby。

因此，文章、作品集與文件很適合這種模式。瀏覽器端 JavaScript 仍可提供搜尋與互動；需要資料庫、登入或即時留言時，則要另外串接合適的服務。GitHub Pages 本身不提供這些後端程式的執行環境。

```mermaid
flowchart TD
    S["原始碼：Markdown、Liquid、Chirpy 與設定"]
    S --> L["本機：Jekyll serve"]
    L --> LO["本機 _site 靜態檔案"]
    LO --> B["瀏覽器預覽 localhost"]
    S --> G["Git commit／push"]
    G --> A["Actions：安裝相依套件並執行 Jekyll build"]
    A --> AO["Actions 的 _site 靜態檔案"]
    AO --> P["GitHub Pages 託管"]
    P --> R["讀者瀏覽器"]
```

`serve` 會建置網站並開啟本機預覽伺服器；`build` 只產生檔案。本機預覽成功，還需要完成提交、推送及部署，公開網站才會更新。

## 選擇建立方式：本文使用 Chirpy Starter

以下三種方式各有用途。本文以 **Chirpy Starter 範本儲存庫**作為唯一主線，從建立儲存庫一路走到發布。

| 建立方式 | 適用情況 | 開始前要知道的事 |
| --- | --- | --- |
| Chirpy Starter | 以寫作為主，<br>使用 Chirpy 既有功能 | 已準備主題設定與部署流程，<br>本文採用此路線 |
| Fork Chirpy 主題 | 要大量修改<br>主題功能或介面 | 需處理主題開發檔案、<br>初始化與後續更新整合 |
| `jekyll new` | 學習純 Jekyll，<br>或自行組合網站 | 建立的是基本網站；<br>加入主題仍需依主題文件設定 |

```mermaid
flowchart TD
    Q{"建立網站的主要目的？"}
    Q -->|使用 Chirpy 寫文章| S["使用 Chirpy Starter"]
    Q -->|深入修改 Chirpy 功能| F["Fork 主題並依文件初始化"]
    Q -->|從基本 Jekyll 開始學習| J["jekyll new 建立新專案"]
```

Starter 與 fork 的差異，請參考 [Chirpy 官方入門指南](https://chirpy.cotes.page/posts/getting-started/)。Fork 路線可能需要 Node.js 與 `bash tools/init.sh`；不要把這些步驟套到已建立的 Starter 專案，也不要在現有專案內再次執行 `jekyll new .`。

## 準備環境：先核對版本，再安裝套件

### Git、Ruby 與 Bundler

Git 負責取得與推送專案；Ruby 負責執行 Jekyll；Bundler 負責安裝並選用專案宣告的 gems。先在準備使用的終端機確認：

```shell
git --version
ruby -v
gem -v
bundle -v
```

若找不到指令，先完成安裝或重新開啟終端機，讓 `PATH` 更新生效。尚未安裝 Git 時，可依 [Git 官方安裝文件](https://git-scm.com/book/en/v2/Getting-Started-Installing-Git)處理。

這個網站目前使用 Ruby 3.2，Gemfile 宣告 Jekyll `~> 4.3`、Chirpy `~> 7.5`，可作為本文核對既有專案的基準。這些是本站的設定，並不是「目前最新版」的宣告。

選版本時應同時查看：

1. 所選 Chirpy 版本的 Ruby 與 Jekyll 相依條件。
2. 專案的 `Gemfile` 與 `Gemfile.lock`。
3. Actions 工作流程使用的 Ruby 版本。

例如，[Chirpy 7.5.0 的 gem 規格](https://github.com/cotes2020/jekyll-theme-chirpy/blob/v7.5.0/jekyll-theme-chirpy.gemspec)要求 Ruby `~> 3.1`，不能只用「Ruby 大於 2.5」判斷相容性。剛下載的 Starter 可能已使用不同版本，應以該份專案的設定為準；不要直接把它改成本文網站的版本。

如果系統沒有 Bundler，可安裝與 Ruby 相容的版本；一般安裝命令如下：

```shell
gem install bundler
```

接手已有 `Gemfile.lock` 的專案時，也要留意檔案末尾的 `BUNDLED WITH`，避免只更換全域工具就期待既有專案自動相容。

### Windows：Ruby+Devkit 與 MSYS2 工具鏈

Windows 可以使用原生 RubyInstaller，也可以選擇 WSL 或 Dev Containers。本文後續的基本 Git、Bundler 與 Jekyll 命令可在各方案中使用；安裝 Ruby 的步驟則必須依所選環境處理。

| 方案 | Ruby 執行的位置 | 需要注意的事 |
| --- | --- | --- |
| RubyInstaller<br>原生環境 | Windows | 安裝 Ruby+Devkit，<br>確認 MSYS2 原生擴充編譯工具可用 |
| WSL | Linux 子系統 | 依 Linux 指南安裝，<br>並在 WSL 終端機操作專案 |
| Dev Containers | 容器 | 需要 Docker 與 VS Code Dev Containers；<br>在容器終端機操作 |

Chirpy 官方目前將 Dev Containers 列為 Windows 的建議選項；若沿用本站這種原生 Windows 環境，可按以下方式準備：

1. 從 [RubyInstaller 官方下載頁](https://rubyinstaller.org/downloads/)選擇符合專案條件的 **Ruby+Devkit** 安裝包。
2. 安裝時啟用將 Ruby 執行檔加入 `PATH` 的選項。
3. 安裝末段執行 `ridk install`，完成 **MSYS2 and MINGW development toolchain**。
4. 開啟新的 PowerShell 或命令提示字元，再檢查 Ruby 與 Bundler。

若安裝時跳過工具鏈，可在 RubyInstaller 終端機執行：

```shell
ridk install
```

Devkit 工具鏈用來編譯需要原生擴充的 gems。只有 `ruby -v` 成功，並不代表這類套件的建置工具已經齊全；例如 Windows 上的 `wdm` 安裝也需要這些工具。

原生 Windows、WSL 與容器是不同執行環境。請在同一環境安裝套件、執行 `bundle install` 與啟動 Jekyll，避免混用不同環境的 Ruby 路徑。

macOS 與 Linux 的讀者請依 [Jekyll 官方安裝指南](https://jekyllrb.com/docs/installation/)準備 Ruby、RubyGems 與必要編譯工具。本文不要求先安裝 RVM 或 rbenv；是否使用版本管理器，可依既有開發環境決定。

## 建立 Starter 專案並在本機預覽

### 步驟 1：從範本建立自己的儲存庫

1. 登入 GitHub，開啟 [Chirpy Starter](https://github.com/cotes2020/chirpy-starter)。
2. 選擇 **Use this template → Create a new repository**。
3. 建立個人網站時，儲存庫名稱填入 `YOUR_USER.github.io`。
4. 使用 GitHub Free 的讀者，將網站原始碼儲存庫設為 Public。

本文的 `YOUR_USER` 是佔位文字，請在儲存庫名稱、網址與指令中全部換成自己的 GitHub 帳號；名稱建議依官方範例使用小寫。若帳號是 `sampleuser`，儲存庫便是 `sampleuser.github.io`。

### 步驟 2：下載並進入專案根目錄

以下兩行可用於 PowerShell、命令提示字元或 Bash：

```shell
git clone https://github.com/YOUR_USER/YOUR_USER.github.io.git
cd YOUR_USER.github.io
```

確認目前目錄內有 `Gemfile`、`_config.yml` 與 `.github`。後面的 Bundler 與 Jekyll 命令，都在這個**專案根目錄**執行。

### 步驟 3：安裝專案需要的套件

Starter 已附上 Gemfile，直接安裝即可：

```shell
bundle install
bundle exec jekyll -v
```

`bundle install` 讀取專案的相依宣告；若已有 lock 檔，會依鎖定條件安裝。出現套件缺失時，先核對目錄、Ruby 版本、Bundler 與安裝輸出，再處理具體錯誤。

`bundle exec` 讓後面的程式使用這份專案的套件組合。例如 `bundle exec jekyll -v` 顯示的是專案可用的 Jekyll，不必依賴全域安裝的同名指令。

### 步驟 4：啟動本機預覽

```shell
bundle exec jekyll serve --livereload --open-url
```

終端機顯示伺服器啟動成功後，開啟它列出的網址，通常是 `http://127.0.0.1:4000/`。保持這個終端機執行，修改文章時才會繼續自動建置。

| 選項 | 用途 |
| --- | --- |
| `--livereload` | 建置變更後通知瀏覽器重新整理 |
| `--open-url` | 啟動後嘗試開啟預覽網址，亦可使用 `-o` |
| `--port 4001` | 需要時改用其他連接埠 |

本站先前使用的 `--open` 也能正常執行；本文採用官方列出的完整選項 `--open-url`，方便查閱文件。若自動開啟瀏覽器沒有成功，可直接開啟終端機列出的網址。

停止伺服器可按 `Ctrl+C`。**修改 `_config.yml` 後應重新啟動**，不要只等待瀏覽器重新整理；設定檔變更不會像一般文章變更一樣自動套用。

## 看懂專案結構與相依檔案

以下是常用位置，實際 Starter 版本可能另有檔案：

```text
YOUR_USER.github.io/
├── .github/workflows/    # Actions 建置與部署流程
├── _config.yml          # 網站與 Chirpy 設定
├── _data/               # 作者、導覽與其他資料
├── _posts/              # 文章原始碼
├── _tabs/               # 關於等獨立分頁
├── assets/              # 圖片與自訂靜態資源
├── Gemfile              # 套件需求
├── Gemfile.lock         # 解析後的套件版本，可能於安裝後產生
└── _site/               # Jekyll 建置結果
```

`_layouts`、`_includes` 與部分樣式可能來自主題 gem，因此 Starter 根目錄不一定看得到所有主題檔案。需要覆寫樣板時，再依 Chirpy 文件建立對應路徑。

| 檔案或命令 | 負責什麼 | 日常操作方式 |
| --- | --- | --- |
| `Gemfile` | 宣告直接相依<br>與版本範圍 | 增減套件或<br>調整需求時修改 |
| `Gemfile.lock` | 記錄解析後的<br>具體版本與平台 | 配合專案的<br>版本管理策略維護 |
| `bundle install` | 安裝符合專案<br>條件的相依 | 下載專案、<br>變更相依後執行 |
| `bundle update 套件名稱` | 重新解析指定套件<br>與必要相依 | 有更新需求時才使用 |
| `bundle exec` | 用專案套件環境執行程式 | 搭配 `jekyll`、`htmlproofer` 等使用 |

Bundler 可讓每個專案使用自己的相依組合，但不代表它會解決任何互斥的版本要求；條件無法同時成立時，仍會回報解析錯誤。也不要把日常安裝一律改成不帶套件名稱的 `bundle update`，因為那會重新考慮整組相依。

`_site` 是產物，文章與設定應修改原始檔，再重新建置。直接修改 `_site`，下一次建置時可能被覆寫。

## 設定網站：網址、路徑與個人資訊

### 先分清楚 `url` 與 `baseurl`

`url` 是網站的協定與主機名稱；`baseurl` 是網站位於該主機下的路徑前綴。`url` 不包含專案子路徑，也不要在結尾加 `/`。

下表以 GitHub 帳號 `demo` 為例，實際使用時請換成自己的帳號：

| 網站種類 | 公開網址 | Jekyll 設定 |
| --- | --- | --- |
| 個人網站 | `https://demo.github.io/` | `url: "https://demo.github.io"`<br>`baseurl: ""` |
| 專案網站 | `https://demo.github.io/my-blog/` | `url: "https://demo.github.io"`<br>`baseurl: "/my-blog"` |

本文採個人網站作為主線。專案網站可沿用相同觀念，但儲存庫名稱與 `baseurl` 要互相對應；本機網址也會帶上該路徑。自訂網域的設定則要以實際掛載位置為準。

### 修改 Starter 現有設定

在 `_config.yml` 找到下列欄位並更新；以下是**覆寫欄位範例**，其餘 Starter 設定應保留，也不要在同一檔案重複加入第二組同名鍵。

```yaml
title: 我的部落格
tagline: 記錄技術與生活
description: 分享學習筆記、實作經驗與日常觀察
lang: zh-TW
timezone: Asia/Taipei
url: "https://YOUR_USER.github.io"
baseurl: ""
avatar: "/assets/img/avatar.png"
github:
  username: YOUR_USER
social:
  name: 你的顯示名稱
  email: "you@example.com"
  links:
    - "https://github.com/YOUR_USER"
```

範例的圖片檔必須真的放在 `assets/img/avatar.png`。使用儲存庫內的頭像與圖片前，先將所選版本既有的媒體 CDN 欄位清空：新版使用 `cdn: ""`；舊版或沿用舊樣板的專案可能是 `img_cdn: ""`。請調整實際存在且被樣板讀取的欄位，避免本地圖片被加上外部 CDN 前綴。

Chirpy 使用 `tagline` 顯示副標題、頂層 `avatar` 指定頭像，並從 `social.name` 與 `social.links` 取得預設作者資訊。不要套用其他主題的 `subtitle` 或 `author.avatar` 設定。側邊欄聯絡方式另由 `_data/contact.yml` 管理。

單一作者通常可省略文章中的 `author`。若要指定不同作者，`author: ruiwen` 代表 `_data/authors.yml` 內的作者 ID，需有對應資料；它不是直接顯示的姓名文字。

本文中的 Liquid 原始碼會原樣展示，方便複製閱讀。實際新文章若要使用 `relative_url` 等 Liquid filter，請保留 Liquid 處理功能；不要同時設定 `render_with_liquid: false` 卻期待樣板標籤會執行。

完成設定後，重新啟動 Jekyll，核對標題、副標題、作者、圖片與連結。公開網址與本機預覽網址各有用途；正式設定的 `url` 應填寫公開網址。

## 部署到 GitHub Pages

本篇沿用 Chirpy 提供的 `.github/workflows/pages-deploy.yml`，由 GitHub Actions 建置並發布網站。先檢查儲存庫是否已有這個檔案；已有發布流程時，不必再從 Pages 畫面建立另一份 Jekyll 模板。

### 先確認發布來源與分支

1. 開啟儲存庫的 **Settings → Pages**。
2. 在 **Build and deployment → Source** 選擇 **GitHub Actions**。
3. 檢查 workflow 的 `on.push.branches`，確認哪個分支負責正式發布。本文的範例允許 `main`、`master`；你的專案可能只存在其中一個，應依實際分支調整。
4. 到 **Settings → Environments → github-pages**，將部署分支規則限制為實際使用的發布分支，並確認它與 workflow 一致。

GitHub 可能會在 Pages 畫面建議建立 workflow；若 Chirpy 已附上發布流程，可以跳過。其他負責程式檢查、提交格式或安全掃描的 workflow 有各自用途，應先讀懂再整理；只處理會重複發布同一網站的流程。[官方發布來源說明](https://docs.github.com/en/pages/getting-started-with-github-pages/configuring-a-publishing-source-for-your-github-pages-site)

### 從提交到公開網站，中間發生了什麼？

以下圖解對應本文採用的 workflow 條件：PR 用來檢查，符合條件的發布分支 push 才更新公開網站；手動執行也必須通過分支檢查。

```mermaid
flowchart TD
    A["Push"] --> D{"分支／路徑<br/>符合？"}
    D -->|"否"| E["不觸發本次工作流程"]
    D -->|"是"| F["取得原始碼、建置、檢查與上傳 artifact"]
    R["Pull request"] --> F
    M["手動執行"] --> F
    F --> K{"可部署？"}
    K -->|"否"| L["完成檢查，不更新公開網站"]
    K -->|"是"| N["Deploy：發布至 GitHub Pages"]
```

圖中的 `main`、`master` 是範例設定。若改用其他發布分支，必須一起調整觸發條件、deploy 條件與 environment 的分支規則。

建置工作內部再依序執行以下步驟；任何一步失敗，都應先修正該步驟，再繼續發布。

```mermaid
flowchart LR
    A["Checkout"] --> B["Ruby／Bundler"]
    B --> C["Jekyll build"]
    C --> D["HTMLProofer"]
    D --> E["Upload artifact"]
```

### 讀懂 workflow 的關鍵設定

以下只是既有檔案的關鍵摘錄，方便閱讀；請合併到原本的位置，不要把摘錄當成完整 workflow，也不要在同一檔案重複建立第二組 `on` 或 `jobs`。

```yaml
on:
  pull_request:
  push:
    branches: [main, master]
    paths-ignore:
      - .gitignore
      - README.md
      - LICENSE
  workflow_dispatch:

# 省略 build 與其他設定
jobs:
  deploy:
    if: >-
      (github.event_name == 'push' || github.event_name == 'workflow_dispatch')
      && (github.ref == 'refs/heads/main' || github.ref == 'refs/heads/master')
```

這裡的 `paths-ignore` 代表只改到這些檔案時，push 不觸發此流程。因此應說「符合設定的 push 會發布」，不能保證每次 `git push` 都更新網站。

| 設定或步驟 | 在這個專案的用途 |
| --- | --- |
| `actions/checkout` | 取得要建置的原始碼；使用子模組時，<br>也要依專案需要取得子模組內容 |
| `ruby/setup-ruby` | 使用指定 Ruby，並透過 `bundler-cache`<br>安裝或還原相依套件 |
| `JEKYLL_ENV: production` | 使用正式建置環境；它本身不會自動把<br>錯誤的 `url` 修正成正式網址 |
| Jekyll build | 將文章、Liquid、版型與資源轉成可發布的靜態檔案 |
| HTMLProofer | 檢查建置輸出；本站設定略過外部網址，<br>因此仍要人工確認外部連結 |
| `upload-pages-artifact` | 上傳本次建置產物，讓 deploy job 取用 |
| `pages: write` | 允許發布 GitHub Pages |
| `id-token: write` | 允許取得部署時使用的 OIDC 身分權杖 |
| `needs: build` | 等 build 成功後才執行 deploy，<br>避免找不到尚未產生的 artifact |
| `environment: github-pages` | 套用部署環境規則，<br>並顯示本次發布的網站網址 |

官方文件說明了 artifact、權限與建置／部署 job 的關係；升級 action 版本時，應以官方與所用 Chirpy 版本的文件為準。[GitHub Pages 自訂 workflow](https://docs.github.com/en/pages/getting-started-with-github-pages/using-custom-workflows-with-github-pages)

### 第一次發布時，要檢查哪裡？

將修改提交並推送到發布分支後，開啟儲存庫的 **Actions**，選擇這次提交對應的 **Build and Deploy**：

1. 先看 build job。若失敗，展開第一個失敗步驟，閱讀錯誤附近的訊息；相依套件、Jekyll 語法與 HTML 檢查屬於不同階段。
2. 再看 deploy job。若顯示 skipped，先核對事件與分支條件；PR 的 deploy 被略過是預期結果。
3. 若 deploy 被 environment 規則擋住，核對允許的發布分支與必要審核規則。
4. deploy 成功後，從 **Settings → Pages** 或部署環境的網址開啟正式網站。
5. 核對首頁、剛新增的文章、圖片、導覽與分享連結；最後再用手機寬度檢查。

> 本機預覽成功、Actions 建置成功與正式網站更新成功，是三個不同的檢查點。以對應提交的部署結果與正式網址呈現共同確認發布完成。
{: .prompt-info }

### 什麼時候使用手動執行？

若 workflow 設有 `workflow_dispatch`，而且該 workflow 已存在儲存庫的預設分支，可以從 **Actions → Build and Deploy → Run workflow** 選擇分支執行。

本文的 deploy 條件允許在 `main` 或 `master` 手動發布；選其他分支時只建置與測試，不會更新公開網站。environment 仍須允許所選發布分支。手動執行不會替你修正失敗的文章或相依套件，先修好原始碼再重新執行。[手動觸發與篩選條件](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/trigger-a-workflow)

## 完整演練：新增文章，預覽後再發布

這個練習把前面的操作串成一次更新。開始前應已完成 Starter 建立、相依套件安裝、正式網址設定與 Pages 發布來源設定，並能在本機正常啟動網站。

### 步驟 1：準備文章與圖片

在編輯器的檔案總管建立以下內容；檔案總管的操作適用於 Windows、macOS 與 Linux，不需要混用 `touch` 或 PowerShell 指令。

這個練習使用儲存庫內的圖片，並以 `absolute_url` 產生含協定、網域與 `baseurl` 的完整網址，讓沿用圖片 CDN 的網站也能明確指向自己的檔案。先確認 `_config.yml` 的正式 `url` 與 `baseurl` 正確；本機 `serve` 會在開發環境使用預覽網址。

```text
你的網站專案/
├── _posts/
│   └── 2026-11-30-welcome-to-my-site.md
└── assets/
    └── img/
        └── posts/
            └── first-site.jpg
```

`first-site.jpg` 請放入你自己的網站預覽圖片，檔案名稱與大小寫須完全一致；若改用 PNG，也要一起修改文章與 Git 指令的檔名。日期請換成實際發文日期，並確認時間已到，以免未來文章在正式建置時被略過。

### 步驟 2：貼上完整文章

如果想先練習 Markdown 語法、Front matter 與 Chirpy 排版，可從一份可在本機預覽的文章開始，再回到這裡練習發布。[Markdown 魔法的文章撰寫演練](/posts/Markdown-魔法-讓你的部落格文章閃耀的秘訣/#完整演練完成一篇可預覽的部落格文章)

以下是一份可複製的文章原始碼。最外層使用四個反引號，讓內部的程式碼圍欄能完整顯示。

````markdown
---
title: 我的第一篇網站文章
date: 2026-11-30 09:00:00 +0800
categories: [Blogging, Tutorial]
tags: [Jekyll, GitHubPages]
render_with_liquid: true
---

我的網站已經有了自己的首頁，接下來會在這裡整理學習筆記。

## 這次完成了什麼？

1. 使用 Chirpy Starter 建立網站專案。
2. 在本機預覽文章與圖片。
3. 透過 GitHub Actions 發布靜態網站。

![網站首頁的標題、導覽與文章列表]({{ '/assets/img/posts/first-site.jpg' | absolute_url }})
_網站預覽：發布前先確認版面與連結。_

## 發布前的檢查

| 項目 | 確認方式 |
| --- | --- |
| 文章 | 標題、日期與章節正確 |
| 圖片 | 路徑與檔名大小寫一致 |
| 連結 | 可以開啟預期的目標頁面 |

於專案根目錄啟動預覽：

```shell
bundle exec jekyll serve --livereload --open-url
```

> 預覽完成後，還要查看 Actions 部署結果與正式網站。
{: .prompt-tip }

## 接下來的計畫

先持續整理內容，再依需求調整分類與導覽，並保留每次更新的提交紀錄。[^publish]

[^publish]: 本機網站與 GitHub Pages 是不同環境，發布後仍要重新核對正式網址。
````

這份範例刻意使用 `render_with_liquid: true`，讓圖片網址中的 `absolute_url` 生效；它會加入 `url` 與 `baseurl`。一般連結可用 `relative_url` 只加入 `baseurl`，但圖片還可能被 Chirpy 的 CDN／路徑處理再次改寫，應檢查最終網址。本站其他文章可能設為 `false` 以展示 Liquid 語法；複製範例時要一起檢查 front matter。[Jekyll URL filters](https://jekyllrb.com/docs/liquid/filters/)

### 步驟 3：在本機確認效果

在有 `Gemfile` 的專案根目錄執行：

```shell
bundle exec jekyll serve --livereload --open-url
```

這個命令在 PowerShell 與 Bash 的寫法相同。開啟新文章，確認標題、表格、圖片與提示框；再修改一句文字並存檔，檢查瀏覽器是否更新。若改的是 `_config.yml`，停止後重新啟動 Jekyll。

若尚未準備圖片，先完成圖片檔案，再進行發布。無法開啟的圖片會讓讀者看不到示意，也可能使站內檢查失敗。

發布前也可停止預覽伺服器，再以正式模式建置一次，檢查輸出與錯誤訊息。Bash 的環境變數寫法如下：

```bash
JEKYLL_ENV=production bundle exec jekyll build
```

PowerShell 則使用：

```powershell
$env:JEKYLL_ENV = "production"
bundle exec jekyll build
Remove-Item Env:JEKYLL_ENV
```

最後一行移除這次設定的環境變數，讓後續預覽回到預設開發環境。建置成功時，檢查 `_site` 的產物，但提交的仍是文章、圖片與必要設定原始檔。

### 步驟 4：確認差異並建立提交

先確認目前分支與工作目錄，避免把其他工作的修改一起提交：

```shell
git status
git branch --show-current
git diff
git add -- _posts/2026-11-30-welcome-to-my-site.md
git add -- assets/img/posts/first-site.jpg
```

首次建站時，前面修改的網站設定也要送到 GitHub。確認差異屬於本次發布後，再暫存必要設定；若調整過 workflow，也一併加入：

```shell
git add -- _config.yml .github/workflows/pages-deploy.yml
```

若新增了前文設定的頭像，另外執行 `git add -- assets/img/avatar.png`；檔名不同時請使用實際路徑。日常只新增文章時，依當次差異選擇檔案即可。最後再次確認暫存內容，再建立提交：

```shell
git diff --cached
git commit -m "docs: 新增第一篇網站文章"
```

若你改了範例中的日期或檔名，也要一起替換 `git add` 的路徑。圖片是二進位檔時，`git diff` 不會直接顯示圖面，應另外在預覽頁確認內容。

### 步驟 5：依分支策略送出更新

若剛才已確認目前就在發布分支 `main`，而且專案允許直接推送，可以執行：

```shell
git push origin main
```

若實際發布分支為 `master`，請使用相應分支名稱。不要在尚未確認分支時直接照抄；若目前位於工作分支，應推送該分支並開啟 PR：

```shell
git push -u origin 你的工作分支名稱
```

PR 通過檢查並合併到發布分支後，才會觸發正式發布。若採用 `develop` → `main` 的流程，就依專案規則合併；單純推送 `develop` 不會因為它有新文章就自動更新正式網站。

### 步驟 6：完成正式網站檢查

到 Actions 找到這次提交或合併提交，確認 build 與 deploy 均成功，再從 Pages 顯示的網址開啟新文章。

- 首頁與新文章能正常開啟，文章內容與這次提交一致。
- 圖片、CSS 與 JavaScript 正常載入，專案站沒有遺漏子路徑。
- 分類、標籤、內部連結與外部連結指向預期位置。
- 原始碼中的 canonical、分享網址與 sitemap 使用正式網址，沒有 `localhost` 或 `127.0.0.1`。
- 手機寬度下的圖片、表格與程式區塊仍可閱讀。

練習完成後，再修改文章的一句話，重做預覽、提交與發布。這能確認你掌握的是日常更新流程，而不只是第一次建立網站。

> 若 Actions 顯示成功但畫面沒有更新，先核對是否看對正式網址、部署的提交與分支，再檢查瀏覽器快取。避免尚未確認來源就反覆重裝 Ruby 或刪除網站設定。
{: .prompt-tip }

## 日常維護與選用功能

### 安裝依賴與更新主題，是兩種不同的操作

平常拉取文章與設定更新後，先執行 `bundle install`。已有相符的 `Gemfile.lock` 時，Bundler 會依鎖檔安裝；若沒有鎖檔，則會依 `Gemfile` 的版本範圍解析套件。不要為了啟動網站，習慣性執行不帶套件名稱的 `bundle update`，因為那會嘗試更新整組依賴。

| 目的 | 命令 | 應檢查的結果 |
| --- | --- | --- |
| 安裝目前專案<br>的依賴 | `bundle install` | 是否使用預期的<br>Ruby 與鎖檔 |
| 在版本限制內<br>更新 Chirpy | `bundle update jekyll-theme-chirpy` | 主題及其相關<br>依賴的差異 |
| 查看這次<br>更新內容 | `git diff -- Gemfile Gemfile.lock` | 是否出現非預期<br>版本或平台變動 |

更新主題前先閱讀該版本的升級說明，再檢查本站覆寫的 `_layouts`、`_includes`、樣式及設定是否相容。若要跨越 `Gemfile` 目前允許的主題版本範圍，必須先調整版本限制；更新命令不會自行忽略限制。完成本機預覽與正式模式建置，確認導覽、文章、圖片、圖表及 CI 通過後，再提交相關變更。[Bundler 的依賴管理說明](https://bundler.io/guides/bundler_sharing.html)

### 鎖檔必須進入儲存庫，CI 才能共用

`Gemfile.lock` 記錄解析後的套件版本，但**只有把它納入 Git 並推送，CI 才能取得同一份鎖檔**。本機有鎖檔，不等於 GitHub Actions 會使用它；若 `.gitignore` 忽略鎖檔，應先決定專案的鎖版政策，再調整忽略規則與提交範圍。

在專案根目錄檢查：

```shell
git ls-files Gemfile.lock
git check-ignore -v Gemfile.lock
```

第一行若沒有輸出，表示該路徑目前未被 Git 追蹤；第二行可查出是哪一條規則忽略它。即使共用鎖檔，仍需讓本機與 CI 使用相容的 Ruby／Bundler，且鎖檔要涵蓋各自平台。

例如在 Windows 建立鎖檔、使用 Ubuntu x64 runner 建置時，可補入 Linux 平台，再審查變更：

```shell
bundle lock --add-platform x86_64-linux
git diff -- Gemfile.lock
```

平台名稱應以實際 runner 及 Bundler 的錯誤訊息為準，不要刪掉 Windows 平台來遷就 CI；多平台鎖檔可以同時涵蓋開發與部署環境。審查、測試後，將鎖檔與必要的設定一起提交。[RubyGems 的平台與原生套件說明](https://guides.rubygems.org/platforms/)

### Ruby 升級後，重新確認原生套件

原生 gem 可能含有依特定 Ruby ABI 編譯的擴充。切換 Ruby 的次版本或安裝另一套 Ruby 後，先確認 `ruby -v` 與終端機實際找到的執行檔，再於新環境執行 `bundle install`。不要直接把舊 Ruby 的擴充檔複製過去。

若仍出現原生擴充載入錯誤，先確認新環境的編譯工具可用，再針對錯誤指出的套件重建，例如 `bundle pristine eventmachine`。若編譯失敗，應查看該 gem 的 `mkmf.log`／`gem_make.out`，核對 Ruby、CPU 架構、套件相容性與缺少的函式庫；不需要先移除整套 Ruby 與所有 gems。

### 草稿、未來文章與未發布文章

這三種狀態有不同開關，請在專案根目錄按需要執行：

```shell
bundle exec jekyll serve --drafts
bundle exec jekyll serve --future
bundle exec jekyll serve --unpublished
```

| 開關 | 用途 |
| --- | --- |
| `--drafts` | 預覽 `_drafts` 中的草稿 |
| `--future` | 包含日期晚於目前時間的文章 |
| `--unpublished` | 包含 front matter 設為 `published: false` 的文章 |

必要時可組合開關，但這些是本機檢視選項；正式建置沒有啟用相同選項，就不會因此發布。準備公開時，將草稿依命名規則移到 `_posts`、核對日期與 `timezone`，並確認沒有保留 `published: false`。未來日期文章也不會只因時鐘走到該時間就自動重建網站，仍需要一次符合條件的建置與部署。

### 自訂網域與 HTTPS：網站上線後再選用

先讓預設的 `github.io` 網址正常運作，再設定自訂網域。到儲存庫 **Settings → Pages → Custom domain** 指定網域，接著到 DNS 服務商依網域類型設定紀錄：子網域與根網域的設定方式不同，請以 GitHub 官方文件提供的當前值為準。

DNS 檢查完成、憑證可用後，再啟用 **Enforce HTTPS**。同時更新正式環境的 `url`，重新檢查 `baseurl`、分享連結與資源是否仍指向正確位置；檢查頁面是否還有 HTTP 資源造成混合內容問題。完整的 DNS、網域驗證與憑證等待事項，參見 [GitHub 自訂網域說明](https://docs.github.com/en/pages/configuring-a-custom-domain-for-your-github-pages-site/managing-a-custom-domain-for-your-github-pages-site)。

## 常見問題：先找第一個失敗階段

不要只看最後一行錯誤。先定位最早出錯的命令或 Actions 步驟，再檢查該階段的目錄、設定與環境。

```mermaid
flowchart TD
    A["從第一個錯誤開始"] --> B{"依賴安裝<br/>成功？"}
    B -- 否 --> B1["檢查 Gemfile、Ruby、編譯工具"]
    B -- 是 --> C{"本機預覽<br/>成功？"}
    C -- 否 --> C1["檢查埠號、設定、文章內容"]
    C -- 是 --> D{"Actions<br/>完成部署？"}
    D -- 否 --> D1["檢查觸發、建置、deploy 條件"]
    D -- 是 --> E["檢查正式網址、路徑與資源"]
```

### 1. 出現 `Could not locate Gemfile`，要重新建立一份嗎？

先執行 `pwd`／`Get-Location` 確認目錄，再用 `ls`／`Get-ChildItem` 查找現有 `Gemfile`。通常是 clone 後仍停在父層，或終端機開到其他專案。Bundler 會往父目錄尋找 Gemfile，因此不一定在子目錄就會報錯；明確回到正確的專案根目錄再執行 `bundle install`，不要用另一份 Gemfile 掩蓋目錄錯誤。

### 2. Windows 的 `eventmachine`／`wdm` 編譯或載入失敗，如何查？

先確認 `ruby -v`、`where.exe ruby` 與 `ridk version` 指向預期的 RubyInstaller。需要編譯原生 gem 時，使用 `ridk install` 完成相符的 MSYS2／Devkit，再重新開啟終端機安裝依賴；若 gem 已安裝但擴充損壞，可針對該 gem 執行 `bundle pristine`。

`eventmachine` 錯誤若只在啟用 LiveReload 時出現，可先用 `bundle exec jekyll serve` 分辨基本預覽與 LiveReload 的問題。`wdm` 涉及 Windows 檔案監看；不要因為另一台電腦使用不同平台，就直接複製它的原生擴充檔。[RubyInstaller 的 MSYS2／Devkit 說明](https://rubyinstaller.org/add-ons/devkit.html)

### 3. 出現 `TZInfo::DataSourceNotFound` 怎麼辦？

核對 Gemfile 是否為 Windows 平台加入 `tzinfo-data`，再執行 `bundle install`，確認該套件沒有被平台條件排除。`timezone: Asia/Taipei` 指定時區，卻不會替缺少時區資料的 Ruby 環境安裝資料；兩者需要分開檢查。

### 4. 網站埠 4000 或 LiveReload 埠 35729 被占用怎麼辦？

先查看錯誤指出哪個埠號，確認是否已有另一個 Jekyll 行程。可停止自己先前啟動的伺服器，或為這個專案改用其他埠；網站與 LiveReload 的埠要分開設定：

```shell
bundle exec jekyll serve --port 4001 --livereload --livereload-port 35730
```

此時應開啟終端機列出的網站網址，例如 `http://127.0.0.1:4001/`，而非 LiveReload 使用的埠。`--open-url` 只負責開啟瀏覽器，無法修復建置或原生套件錯誤。

### 5. 改了 `_config.yml`，為什麼 LiveReload 沒套用？

設定檔變更通常需要重新啟動 Jekyll。先在原終端機按 `Ctrl+C`，再執行原本的 serve 命令；核對是否使用 `--config` 載入額外設定，因為後面的設定檔可以覆寫前面的值。不要只重新整理瀏覽器。

### 6. 文章中的 Liquid 範例報錯，或變成空白？

程式碼圍欄不會阻止前面的 Liquid 處理。若整篇文章要展示 Liquid 原始碼，可在 front matter 設定 `render_with_liquid: false`；若文章同時需要真正執行 Liquid，則以 Liquid 的 raw 區塊包住純展示片段。停用處理後，該篇內文裡的 Liquid 圖片路徑或變數也不會自動展開。

### 7. 首頁開得了，但 CSS、圖片或文章連結 404？

先在瀏覽器查看失敗資源的完整網址。若專案網站漏掉 `/REPO/`，檢查 `baseurl` 與路徑是否套用正確；若多出兩次 `/REPO/`，檢查是否手動加上前綴後又經過 `relative_url`，或主題又加上一次路徑。也要檢查檔名大小寫、Chirpy 的 `img_path`／`cdn`（舊版 `img_cdn`），以及部署 artifact 是否含有該檔案。需要明確指向自己網站的圖片，可參考演練中的 `absolute_url`。

### 8. 已經 push，Actions 卻沒有執行？

先用 `git branch --show-current` 確認推送分支，再查看工作流程的 `on.push.branches` 與 `paths-ignore`。本站目前自動部署只接受 `main`／`master` 的 push；推送 `develop` 不會觸發這條 push 規則。若只改了被忽略的路徑，也可能不執行。確認儲存庫已啟用 Actions，且工作流程已提交到遠端；不要先重複新增第二份部署工作流程。

### 9. build 已成功，為什麼 deploy 顯示 skipped？

展開 deploy job，查看 `if` 條件、事件種類與分支。本站工作流程讓 PR 只建置；手動執行 `main`／`master` 可以部署，手動執行 `develop` 只建置。若沿用舊版僅允許 `github.event_name == 'push'` 的條件，手動觸發也會跳過部署。部署若是失敗而非 skipped，才繼續查看 Pages 來源、權限、environment 與 artifact 的錯誤訊息。

### 10. 本機看得到文章，正式網站卻找不到？

核對檔案是否已提交到部署分支、是否仍在 `_drafts`、`date` 是否晚於建置時間，以及是否設了 `published: false`。本機啟用 `--drafts`、`--future` 或 `--unpublished`，不代表正式工作流程也啟用。再確認 Actions 部署的是包含該文章的提交，而非前一次版本。

### 11. 分享或 canonical 網址為什麼還是 localhost？

檢查正式建置使用的 `url` 是否為公開 HTTPS 網域，再確認額外設定檔或環境變數沒有覆寫它。`jekyll serve` 的本機網址與正式建置用途不同；應以部署後產生的 canonical、Open Graph、sitemap 與分享網址確認結果，不能只看本機預覽的位址列。不要只讓連結檢查器忽略 localhost，就把這當成正式網址已修好。

### 12. `gem cleanup` 是清快取、修復依賴的命令嗎？

它會移除 GEM_HOME 中符合清理條件的舊版已安裝 gems，不是單純刪除暫存檔，也不會修好 Gemfile 衝突。可先用 `gem cleanup --dry-run` 查看候選項目；某個專案的鎖檔仍可能需要舊版套件，清理前應核對用途。若要清理 Jekyll 產物，使用專案內的 `bundle exec jekyll clean`，再重新建置，並先確認 destination 是可重建的輸出目錄。[RubyGems 命令參考](https://guides.rubygems.org/command-reference/#gem-cleanup)

## 發布前檢查表

- [ ] 文章在 `_posts`、檔名與 front matter 正確，日期和時區符合發布時間。
- [ ] 圖片、連結、程式碼與圖表已在本機檢查，設定變更後已重啟預覽。
- [ ] 正式 `url`／`baseurl` 與網站類型一致，沒有 localhost 或重複路徑。
- [ ] 若採鎖版政策，鎖檔已追蹤並涵蓋 CI 平台，更新差異經過審查。
- [ ] 修改已提交並推送到預期分支，Actions 建置、檢查與部署狀態皆符合預期。
- [ ] 已打開正式網址，檢查首頁、文章、圖片、CSS、分享網址與 HTTPS。

## 官方延伸閱讀

- [Bundler：管理與分享專案依賴](https://bundler.io/guides/bundler_sharing.html)
- [RubyGems：平台、原生套件與跨平台鎖檔](https://guides.rubygems.org/platforms/)
- [RubyInstaller：MSYS2／Devkit](https://rubyinstaller.org/add-ons/devkit.html)
- [Jekyll：設定與命令列選項](https://jekyllrb.com/docs/configuration/options/)
- [Jekyll：Front Matter](https://jekyllrb.com/docs/front-matter/)
- [GitHub Actions：工作流程觸發與篩選](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/trigger-a-workflow)
- [GitHub Pages：自訂網域與 HTTPS 設定](https://docs.github.com/en/pages/configuring-a-custom-domain-for-your-github-pages-site/managing-a-custom-domain-for-your-github-pages-site)
- [RubyGems：命令參考](https://guides.rubygems.org/command-reference/)
