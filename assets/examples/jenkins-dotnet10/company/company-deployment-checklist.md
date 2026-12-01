# 公司 Jenkins 部署與 AD 驗收清單

**文件狀態：待公司驗證。** 本機沒有 AD 環境；下表沒有任何已通過的公司測試。所有 `EXAMPLE_` 代號與 `example.invalid` 都是範例。此清單不會變更 AD、開放網路或啟用權限；須由公司授權人員依變更流程執行。

填入實際資料後另存內部受管位置，公開儲存庫保留空白範本。密碼、API token、Agent secret、私鑰及 bind password 都不填入文件或 CSV；只記內部 credential ID、保管責任與證據參照。

搭配 [主文第 16 章的公司部署與防鎖定順序](https://ruiwen523.github.io/posts/Jenkins-%E6%9C%AC%E5%9C%B0-CICD-%E5%AF%A6%E6%88%B0/) 閱讀；切 realm 前先完成下列管理角色、預存 AD admin 映射與備份，再以新 session 驗證真正的 AD 管理員。

## 0. 事前資料

| 必填項目 | 公司填寫 |
| --- | --- |
| 變更單／維護窗口／回復決策期限 | |
| 申請人／公司平台 Owner／SIT Owner／UAT Owner | |
| AD 管理員／資安覆核人／離場撤權負責人 | |
| Jenkins 主機／Windows 版本／對外 URL | |
| Windows MSI／Java／Jenkins／外掛核准版本與來源 | |
| 全新 JENKINS_HOME／備份位置／還原演練安排 | |
| Jenkins 服務帳號／服務登入權／目錄 ACL | |
| AD Domain／DC／DNS／群組 scope／canonical group 名稱 | |
| AD 核准登入格式／員編欄位用途／測試帳號與鎖定政策 | |
| AD 連線模式／允許的連線路徑／公司 CA／JVM trust store | |
| 網站 LDAP 設定與 Jenkins realm 是否由不同管理員負責 | |
| 內部受保護 Pipeline repo 或 seed／審核與變更規則 | |
| App Git repo／允許 ref 格式／checkout credential ID | |
| CI Agent／OS 帳號／隔離 VM／候選 artifact store | |
| SIT Agent／OS 帳號／部署主機／服務／應用目錄 | |
| UAT Agent／OS 帳號／部署主機／服務／應用目錄 | |
| 各 Agent 的 Controller／跨環境網路與檔案權限邊界 | |
| SIT／UAT 部署 credential ID／可用工作／輪替責任 | |
| 固定 artifactId／40 位 commit SHA／SHA256 與保存期限 | |
| UAT 核准人／是否須雙人覆核／權限到期日 | |
| 驗收證據內部位置／日誌遮罩與保存期限 | |

## 1. 安裝與安全管理入口

| 檢查 | 預期 | 結果／執行人／時間／證據 |
| --- | --- | --- |
| 使用公司核准 Windows MSI 與相容 Java | 版本、來源、雜湊有記錄；不是套用 lab runtime | 未執行； |
| 建立新的 Windows 服務與 JENKINS_HOME | 不複用 lab home、secret、bootstrap、jobs 或 demo-admin | 未執行； |
| 稽核公司實際啟動來源 | 查 init.groovy／init.groovy.d、seed／jobs、JCasC、Windows 服務環境 CASC_JENKINS_CONFIG 與 -Dcasc.jenkins.config；無舊 lab realm、完整控制或 TARGET 覆寫；新 home 也不能略過此項 | 未執行； |
| 專用服務帳號 | 僅必要服務登入權及目錄權，不用 LocalSystem 或高權限 AD 帳號作預設 | 未執行； |
| 初始管理帳號與 realm | 秘密由公司保管；不開放自行註冊；匿名沒有 Overall/Read | 未執行； |
| 安裝公司審核的 AD 與 Role Strategy 外掛 | 另記版本與相依性；不聲稱本機 72-plugin lock 已驗證 AD | 未執行； |
| 保留本機 realm，先切 Role Strategy | 先維持原本可登入的 realm，啟用 Role Strategy 並驗證當前管理員 Overall/Administer；另開新 session 驗，不依賴外掛自動遷移或舊 session | 未執行； |
| 預存 AD admin／部署角色與備份 | 預先保存 Jenkins-Admins 的 global Overall/Administer 與部署角色；核對 group 名稱與映射類型，備份後才進第 4 節單獨切 AD realm | 未執行； |
| 公司管理群組與復原計畫 | Jenkins-Admins 的全面管理權有核准；已知可用的管理／復原途徑不依賴單一未驗證 AD 設定 | 未執行； |
| 服務重啟與備份還原 | 可還原安全設定；啟動後重驗 realm、角色、工作與 TARGET，未被舊設定覆寫；不藉關閉 security 或放寬匿名權限處理登入錯誤 | 未執行； |

Windows 安裝與服務帳號依 [Jenkins 官方文件](https://www.jenkins.io/doc/book/installing/windows/)；Security Realm 與 Authorization Strategy 分開核對，參照 [Jenkins 存取控制](https://www.jenkins.io/doc/book/security/securing-jenkins/)。

## 2. 先建立受信 Git CI 與產物邊界

| 檢查 | 預期 | 結果／執行人／時間／證據 |
| --- | --- | --- |
| CI Pipeline 的來源 | Company/CI/build 定義由內部 protected repo 或受管 seed 固定；不讀廠商可修改 app ref 的 Jenkinsfile | 未執行； |
| App checkout 資料 | repo、ref 格式及允許來源由受信定義限制；解析完整 40 SHA 後固定；不接受任意 job／node／credential ID | 未執行； |
| CSProj／MSBuild／測試的執行權 | 視為可執行任意碼，只跑在專用隔離 CI OS 帳號／Agent／VM；不使用 Controller 或部署服務帳號 | 未執行； |
| CI 主機與檔案權 | 無 Controller home 讀寫權，無 SIT／UAT OS 讀寫權；不可存取跨環境部署分享或服務控制介面 | 未執行； |
| CI 秘密與網路權 | 只讀必要 app repo；沒有 Jenkins 管理 token、可觸發 UAT 的 token 或 SIT／UAT 部署 credential | 未執行； |
| 產物發布 | 只寫候選區；artifactId 不覆寫；產物清單與 SHA256 固定；不在 UAT 重新建置 | 未執行； |
| 部署工具來源 | SIT／UAT 使用內部受審工具，不執行 app artifact 夾帶的部署指令 | 未執行； |
| 如接受任意不受信 Jenkinsfile | 另審 Controller isolation、build authorization、node restriction 與跨環境負面測試；未通過不得開放 | 未執行／不採用； |

Jenkins build 的預設 SYSTEM 權限與使用者登入 ACL 不同，參照 [Build authorization](https://www.jenkins.io/doc/book/security/build-authorization/) 與 [Controller isolation](https://www.jenkins.io/doc/book/security/controller-isolation/)。

## 3. 先完成 Agent／OS 邊界，再授權廠商

| 檢查 | 預期 | 結果／執行人／時間／證據 |
| --- | --- | --- |
| Controller executors | 設為 0，建置工作在核准 Agent 執行 | 未執行； |
| CI／SIT／UAT Agent | 專用 OS 帳號、工作目錄及執行用途；由公司管理員設定，部署者不具 Agent/Configure | 未執行； |
| Agent labels 與排程 | 審查各受信定義只選固定節點，沒有任意 node 參數；label 不作為權限隔離證據 | 未執行； |
| Agent roles／build authorization 決策 | 記下是否啟用 build authorization 與固定執行身分；如使用 Agent/Build，另審對應 agent role | 未執行； |
| 受信 Pipeline 基線與 SYSTEM 能力 | 外部成員只能觸發固定受信定義，不能修改定義或提供任意 job／node 參數；記錄預設 SYSTEM 的跨 Job／Agent 能力仍存在，不宣稱已被登入者 ACL 限權 | 未執行； |
| 如接受不受信 Pipeline 的額外驗收 | 必須另設並實測 build authorization、node restriction 與 Controller isolation 的跨 Job／Agent 邊界；沒有通過的隔離方案就不開放此模式 | 未執行／不採用； |
| OS／網路／credential 實際限制 | CI 不能操作 UAT，SIT 身分不能管理 UAT；部署 key 不在 CI 節點，環境檔案與服務權限獨立 | 未執行； |
| 對廠商授權前檢查 | 以上邊界、工作定義與測試方法經公司核准後，才加入實際群組成員 | 未執行； |

## 4. AD 群組與 Jenkins realm 驗證

| 檢查 | 預期 | 結果／執行人／時間／證據 |
| --- | --- | --- |
| AD 申請表 | ad-groups.example.csv 已由 AD 管理員審查；Security 類型、scope、Owner、成員與到期方式皆確認 | 未執行； |
| 成員安排 | 廠商只 SIT；員工依職務可同時在 SIT、UAT；Admins 只有公司管理員 | 未執行； |
| 巢狀群組 | 無 SIT→UAT 或部署者→Admins 的意外有效成員；含巢狀與跨 Domain 的實際解析有證據 | 未執行； |
| AD 連線與 TLS | 實際模式、DNS、Domain/DC、加密及憑證鏈通過；未用 Trust All／關閉驗證 | 未執行； |
| 切 realm 前再次確認管理入口 | 本機 realm 下的 Role Strategy 管理員已用新 session 驗證；AD admin／部署角色已保存；變更單與可用離線還原備份已確認 | 未執行； |
| 單獨切換 AD realm | 不同時更換授權策略或等切換後才配置 admin；此步僅在上一列完成後由公司管理員執行 | 未執行； |
| 新 session 驗證真正 AD 管理員 | 使用 AD 核准管理身分的新 session，核對 name／authorities 及實際管理頁權限；舊 session 仍可瀏覽不算成功 | 未執行； |
| 驗證後清理舊映射 | 只有真正 AD 管理入口已確認可用，才移除不再需要的舊 bootstrap 映射；公司核准的復原安排另保留 | 未執行； |
| 網站 LDAP 與 Jenkins realm | 沒有因網站可登入就認定 Jenkins 已設定；AD plugin 與 Generic LDAP 欄位不混用 | 未執行； |
| 群組名稱解析 | 記錄 Jenkins 實際得到的 group authority／名稱大小寫；Role Strategy 映射一致 | 未執行； |
| AD 故障與管理復原 | fallback 僅單一預建帳號與特定連線例外；AD 正常但角色誤配不會救援；已驗公司 break-glass 與離線備份還原 | 未執行； |
| membership cache／session | 記錄公司使用的 cache、重登及撤權生效方式，沒有以未更新 session 當作驗證結果 | 未執行； |

連線與 fallback 行為依 [Active Directory plugin](https://plugins.jenkins.io/active-directory/)；群組範圍由 AD 管理員依 [Microsoft AD security groups](https://learn.microsoft.com/en-us/windows-server/identity/ad-ds/manage/understand-security-groups) 確認。

## 5. 權限正反向測試：UI、API、重登與重啟

先依 jenkins-access-matrix.csv 配置角色。部署群組 global 只有 Overall/Read；Company 與環境父資料夾只 Read，Build 只配完整工作名。可選 CI Read 列預設不配置。角色採加總授權，不使用 deny 抵銷 broad grant。

驗證期間由管理員在固定工作名配置經審核、**沒有部署副作用**的受信測試定義；不假設本範例存在 DRY_RUN 參數。正反驗證完成後再由管理員切換正式受信定義，重新確認 ACL、節點與 credential 邊界，才做 SIT 試點。API POST 只由核准測試人員在受控窗口執行，不在本文件中自動呼叫。若需測試網站／AD 的錯誤密碼，使用 AD 管理員核准的測試帳號與嘗試次數，遵守鎖定政策，不拿真實員工帳號重試。

| 測試身分（虛構代號） | 預期群組 | 正向預期 | 負向預期 | 結果／執行人／時間／證據 |
| --- | --- | --- | --- | --- |
| EXAMPLE_VENDOR_SIT | 僅 Jenkins-SIT-Deployers | 可讀 Company／SIT／deploy 並觸發 SIT 驗證工作 | 不可讀／觸發 UAT；不可 Build CI；不可管理 Agent、工作或 credential | 未執行； |
| EXAMPLE_INTERNAL_DEPLOYER | SIT 與 UAT 兩群組 | 可依流程觸發兩環境；UAT 仍經固定產物核准 | 不可 Configure／Create／Delete／Replay 或管理 credential；CI Build 未另授予 | 未執行； |
| EXAMPLE_UNASSIGNED_USER | 三個授權群組皆無 | 只能走公司允許的登入／錯誤頁流程 | 不因 authenticated 自動得到 Overall/Read、任何 Job Build 或 Agent 管理 | 未執行； |
| EXAMPLE_JENKINS_ADMIN | 僅公司 Jenkins-Admins | 可管理與檢查角色設定 | 不把管理員成功當作部署者測試成功 | 未執行； |

| API／路徑測試 | 預期與判讀 | 結果／證據 |
| --- | --- | --- |
| GET /whoAmI/api/json | 核對 name／authorities 與實際測試身分；員編不一定是登入 ID；不要用管理員 token 代替廠商身分 | 未執行； |
| GET /job/Company/job/SIT/job/deploy/api/json | SIT 成員可讀，未授權者不可讀 | 未執行； |
| GET /job/Company/job/UAT/job/deploy/api/json | UAT 成員可讀；僅 SIT 成員不可讀 | 未執行； |
| POST 上述工作 /build 或 /buildWithParameters | 用實際核准身分與合法請求驗證；SIT 不可觸發 UAT，授權工作才可排程 | 未執行； |
| 同一廠商身分的 SIT 成功對照與 UAT 拒絕 | 相同有效認證可正確操作 SIT；UAT 負向請求前後，UAT queue／build 計數均未新增 | 未執行； |
| Replay／TARGET／環境與節點參數繞過 | SIT 使用者不能以 Replay、改 TARGET 或其他參數讓 UAT 執行；受信定義不提供任意環境／node 入口；UAT queue／build 計數均未新增 | 未執行； |
| POST /job/Company/job/CI/job/build/build | 部署群組未授 CI Build；不得被選配 CI Read 隱式開放 | 未執行； |
| 工作 configure／config.xml／已存在 build 的 replay 頁 | 部署者不可設定、取得需額外設定權的資料或 Replay；管理員先確認測試 URL 有效 | 未執行； |
| Agent configure、credential 管理與跨工作觸發 | 部署者不得操作；受信 CI 定義也不得提供可間接繞過的入口 | 未執行； |
| 重登及服務重啟後重跑同一組測試 | 角色、群組解析、父 folder 範圍及拒絕結果維持一致；Windows 服務帳號未漂移 | 未執行； |

未授權請求可能回 403、404 或登入導向；須核對身分與可用端點。錯誤密碼、過期 token、CSRF／crumb 不合法、URL 不存在或參數錯誤造成的失敗，不能當作權限隔離通過的證據。Jenkins 的權限定義依 [Permissions](https://www.jenkins.io/doc/book/security/access-control/permissions/)；item pattern 與父資料夾讀取需求依 [Role Strategy](https://plugins.jenkins.io/role-strategy/)。

## 6. SIT 試點、同包提升 UAT 與復原

| 檢查 | 預期 | 結果／執行人／時間／證據 |
| --- | --- | --- |
| 固定候選包 | 完整 source SHA、受信 Pipeline 定義版本、source build、artifactId、SHA256 可追溯；測試有真實報告 | 未執行； |
| SIT 試點 | 固定包經核准節點部署；健康、API 版本與公司驗收有證據 | 未執行； |
| 填寫部署紀錄 | deployment-record.example.json 另存內部記錄；所有 null／PENDING 依證據填，保留失敗狀態 | 未執行； |
| UAT 核准 | 顯示固定 artifactId／full SHA／checksum／SIT 紀錄；核准者符合 UAT 群組，雙人覆核依公司規則驗證 | 未執行； |
| 同包提升 | UAT 包的 bytes／SHA256 與 SIT 相同；不重新 checkout、build 或改寫原包 | 未執行； |
| 應用執行身分 | UAT 應用本身亦用受限身分，不可取得 Jenkins 管理、Controller 或其他環境權限 | 未執行； |
| 上一版與失敗演練 | rollback 使用已核准舊產物；核准等待期間的目標變動有偵測；失敗復原後再驗健康與版本 | 未執行； |
| 放行與稽核 | 公司 Owner 確認結果、維護窗口、日誌、部署記錄與保存期限 | 未執行； |

## 7. 撤權、離場與定期覆核

| 檢查 | 預期 | 結果／執行人／時間／證據 |
| --- | --- | --- |
| 移除到期人員／廠商 | AD 管理員依核准移除直接與巢狀有效成員，保留異動單 | 未執行； |
| session、API token 與其他入口 | 依公司流程撤銷或失效；記錄 LDAP／群組 cache 與 session 的實際生效時間，不假設移出群組即瞬間撤權；確認排程、既有核准等待、代理帳號與其他群組沒有殘留權限 | 未執行； |
| 撤權後 UI/API 重測 | 原成員重新認證後不可再讀／觸發原授權工作；記錄 cache 生效時點 | 未執行； |
| 核准中的部署 | 權限或成員在等待中改變時，部署前重新確認核准有效性與固定 artifact | 未執行； |
| credential 與設備交接 | 若有曝露風險依公司流程輪替；撤銷臨時主機存取與分享，不把 secret 帶離公司 | 未執行； |
| 文件與證據歸檔 | 實際公司資料只留內部受管位置；公開範例仍是假資料；Owner 完成覆核 | 未執行； |
