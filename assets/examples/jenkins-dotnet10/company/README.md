# 公司 Jenkins 部署文件範本

本目錄供出差到公司時，依序準備 AD 群組、Jenkins 權限與 SIT／UAT 交付紀錄。**目前沒有 AD 環境，AD 登入、群組解析、企業網路、Windows 服務部署及公司權限驗收都尚未驗證。** 文件中的狀態一律待公司實測，沒有已通過的企業驗收紀錄。

這裡只有 Markdown、CSV、JSON 範本，沒有建立 AD 群組、加入成員或啟用 Jenkins 權限的自動腳本。假員編、`EXAMPLE_` 代號、雜湊及 `example.invalid` 網址都不可當作實際設定。填入真實公司資料後，請另存內部受管文件；不要將員編、AD 結構、內部端點或秘密提交到公開儲存庫。

## 到公司後的使用順序

1. 先填 [company-deployment-checklist.md](company-deployment-checklist.md) 的事前資料：負責人、變更單、服務帳號、主機、AD、憑證、Git、Agent 與部署目的地。
2. 以 [ad-groups.example.csv](ad-groups.example.csv) 向公司 AD 管理員申請；由管理員確認群組類型、scope、成員、Owner、核准與到期方式。
3. 使用 Windows MSI 安裝公司審核版本的 Jenkins，建立全新的 `JENKINS_HOME`，先建立受控管理入口與復原安排。
4. 建立受信 CI 定義、隔離 CI Agent、SIT／UAT Agent 與 OS／網路／credential 邊界；**此時先不把廠商加入有權限的群組**。
5. 保留原本可用的本機 realm，先啟用 Role Strategy，以新 session 驗證當前管理員仍有 Overall/Administer。依 [jenkins-access-matrix.csv](jenkins-access-matrix.csv) 預先配置並保存 AD `Jenkins-Admins` 的 global admin 與部署角色，備份後才單獨切換 AD realm。以另一個新 session 真正登入 AD 管理員並核對身分及管理權，確認可用後才移除不再需要的舊映射；不能一次切 realm 與授權策略後才配置 admin，也不把舊 session 當作復原保證。
6. 以不同測試身分做 UI、API、重登及 Windows 服務重啟的正反向測試。全部符合核准的預期後，才給實際成員權限並做 SIT 試點。
7. 使用 [deployment-record.example.json](deployment-record.example.json) 記錄固定產物；SIT 驗證後將**同一包**經 UAT 核准提升，不在 UAT 重新 checkout／build。
8. 出差結束、合約到期或成員轉調時，執行撤權清單並留存證據。

## 公司安裝與本機 lab 的界線

公司環境使用獨立 Windows 服務帳號、新的 `JENKINS_HOME`、公司核准的安裝來源與網路設定。不要複製本機 lab 的 home、secret、帳號、Agent 參數、`bootstrap.groovy` 或 `jobs.groovy`。Windows MSI 的服務帳號需要公司核准的服務登入權與必要目錄權限；採專用低權限帳號，不把 LocalSystem 當作正式環境預設。[Jenkins Windows 安裝文件](https://www.jenkins.io/doc/book/installing/windows/)

新 home 之外，也要稽核實際啟動來源：`init.groovy`／`init.groovy.d`、seed／jobs 定義、JCasC，以及 Windows 服務的 `CASC_JENKINS_CONFIG` 環境變數與 `-Dcasc.jenkins.config` 參數。確認服務沒有讀取舊 lab 的本機 realm、登入後完整控制或 TARGET／工作定義覆寫；服務重啟後再驗身分、角色及部署目標，不能只憑建立新 home 判定已分離。[JCasC 來源設定](https://plugins.jenkins.io/configuration-as-code/)、[Groovy 啟動 hook](https://www.jenkins.io/doc/book/managing/groovy-hook-scripts/)

本範例現有 `Jenkinsfile*`、`lab/` 與 `eng/` 是本機教學；`eng/Invoke-Deployment.ps1` 的 Target 為 Staging／Release。下列 Company／SIT／UAT 是**公司設計範本**，沒有附上可直接套用公司服務、AD 或正式部署端點的實作。公司管理員須另審 Pipeline、服務控制、憑證、存放區與復原流程。

## 認證來源與部署權限分開設定

Security Realm 決定登入身分與群組；Authorization Strategy 決定該身分可操作哪些 Jenkins 物件。公司的網站即使用 LDAP，也不會讓 Jenkins 自動取得同一認證或授權設定；LDAP plugin 的搜尋欄位也不能直接當作 Active Directory plugin 的欄位。這份權限表採 **Active Directory realm + Role Strategy**，是否改用 Generic LDAP 必須另由公司設計並實測。[Jenkins 存取控制模型](https://www.jenkins.io/doc/book/security/securing-jenkins/)

切換順序依上方第 5 步與清單第 1、4 節逐項確認。即使外掛從其他授權策略遷移時可能提供當前使用者的初始 admin role，也須實際驗證；不要假設既有 session 或自動遷移一定保留公司管理入口。

AD 連線需確認實際模式、DNS、Domain／DC、公司 CA 與 JVM trust store。依公司政策要求加密及伺服器憑證驗證；新安裝的預設不能用來保證既有升級設定安全。不能以「已開 Require TLS」代替現場連線證據，也不能用 Trust All 或關閉驗證處理憑證錯誤。AD plugin 的 fallback 僅針對一個事先建立的帳號與特定連線例外；AD 正常但角色配錯時不會自動救援。先演練公司核准的 break-glass 與離線備份還原方法。[Active Directory plugin](https://plugins.jenkins.io/active-directory/)

公司員編是業務識別欄位，不一定是 Jenkins 登入 ID。由 AD 管理員確認登入格式與 Jenkins 實際得到的 `name`／`authorities`；不要把假員編或 Generic LDAP 的搜尋設定直接填成 AD plugin 登入規則。

## 固定工作名稱與最小權限

| 工作 | 定義來源 | 部署群組的基本權限 |
| --- | --- | --- |
| `Company/CI/build` | 內部受保護 Pipeline 儲存庫或受管 seed | 預設不授廠商 Build；Read 另行申請 |
| `Company/SIT/deploy` | 內部受保護的部署定義與工具 | `Jenkins-SIT-Deployers`：Read、Build |
| `Company/UAT/deploy` | 內部受保護的部署定義與工具 | `Jenkins-UAT-Deployers`：Read、Build |

兩個部署群組的 global role **只有 Overall/Read**；父資料夾 `Company` 與對應的 `Company/SIT` 或 `Company/UAT` 只給 Job/Read；Job/Build 只配到表中的完整工作名稱。正規表示式大小寫及完整名稱必須與公司實際名稱一致。另設 `Jenkins-Admins` 對應 Overall/Administer，只有公司授權管理員加入。

角色權限會相加。不要授 global Job/Read／Job/Build，再期待 item role 把權限縮回來；也不要把「未授予」寫成 deny，宣稱能抵銷其他群組或全域權限。父資料夾可讀不等於子工作可 Build。[Role Strategy 文件](https://plugins.jenkins.io/role-strategy/)

員工若職務同時需要 SIT 與 UAT，分別加入兩群組；廠商只加入 SIT 群組。不要把 SIT 群組巢狀加入 UAT 群組，也不要先給廠商 UAT、再嘗試用另一個角色拒絕。AD 管理員應核對有效成員及群組 scope；巢狀關係變更後須重做 Jenkins 實際群組解析測試。[AD security groups](https://learn.microsoft.com/en-us/windows-server/identity/ad-ds/manage/understand-security-groups)

部署群組不授 Configure、Create、Delete、Move、Run/Replay、credential 管理或 Agent/Configure 等管理能力；CI Read 的選配列預設也未授予。Overall/Administer 是公司管理員的全面權限，不受這些部署者限制。Read／Build 不等於核准權；若公司要求雙人覆核，須另定申請者與核准者分離規則並實測，不能只靠加入兩個群組。[Jenkins permissions](https://www.jenkins.io/doc/book/security/access-control/permissions/)

## 先隔離 CI，再授權人員

CI 的 Pipeline 定義也必須來自內部受保護儲存庫或受管 seed，**不可從廠商可修改的 app branch 直接讀 Jenkinsfile**。App repository/ref 只是經允許清單驗證的 checkout 資料；完整 commit SHA 解析後固定。CSProj、MSBuild targets、測試與其他建置內容仍能執行任意碼，必須在專用隔離 CI OS 帳號／Agent／VM 執行。

CI 不持有可觸發 UAT 或管理 Jenkins 的 API token，不掛載 Controller home，也沒有 Controller、SIT、UAT 主機的 OS 寫入權或部署網路權。CI checkout credential 只讀必要的 app repository；CI 只可發布候選產物到核准區域。SIT／UAT 工作不把 app 提供的部署腳本當作受信工具，也不接受任意 job、node、主機路徑或 credential ID 參數。

Jenkins build 預設以 SYSTEM 權限執行；使用者的 Job/Build ACL 不等於 build 執行身分的限制。本範本的受信定義基線須記錄這項能力仍存在；固定 Pipeline 沒有呼叫 UAT，不代表 SYSTEM 已被限權。Folder、label 與 Agent role 本身不足以防止任意 Pipeline 跨工作／節點操作。公司若需要 build authorization，應另審執行身分與 Agent/Build 配置並測試；即使配置，也須保留實際 OS、網路與 credential 隔離。[Build authorization](https://www.jenkins.io/doc/book/security/build-authorization/)

若公司仍決定接受不受信的 Jenkinsfile，這份最小權限表不能作為充分保障；需另審 Controller isolation、build authorization、節點限制及外掛風險，增加跨 Job、跨 Agent、credential 與 Controller 檔案的負面測試，通過之前不開放該模式。[Controller isolation](https://www.jenkins.io/doc/book/security/controller-isolation/)

## 驗收與留存

CSV 是人工審查與結果記錄範本，並非可直接匯入 AD／Jenkins 的設定檔。JSON 的 SHA、網址、時間與核准者都是明確範例；`PENDING`、`NOT_RUN`、`null` 必須保留到有真實證據後再填寫。公司實測資料另存內部版本，記下核准、異動、撤權與保存期限。
