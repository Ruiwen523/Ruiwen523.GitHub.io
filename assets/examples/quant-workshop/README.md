# Python 歷史資料量化學習工作台

把你已擁有的書籍範例與本機 CSV 串成可檢查的學習作品：逐題回放指標、進出場條件、已平倉統計與歷史訊號，產生 HTML、PNG、CSV 與 JSON 證據。程式使用資料轉接器與新的統計定義，**不重製原書未修正的數字**。

## 先備資料與檔案範圍

你需要另行準備自己有權使用的書籍範例根目錄，至少包含：

```text
書籍範例/
├─ Data.py
├─ 3-1.html
├─ module_3_2.py
├─ ...
├─ module_11_2.py
└─ data/
   ├─ YF_0050_2010-01-01_2024-02-06_stock_daily_adj.csv
   ├─ TSE_StockList.csv
   └─ ...其他原有 CSV 快照
```

本下載包只包含新的回放器、轉接器、練習目錄與文件，**沒有書籍原始碼、市場 CSV、瀏覽器 driver 或通知憑證**。原始資料保留在自己的資料夾；不要把 `--output-dir` 指向書籍根目錄或其子目錄。

工作台會載入並執行你提供的 Python 範例，應使用自己已檢查、信任的來源。Worker 停用網路存取與實際通知；這項設定不是任意 Python 的安全沙箱。

## 安裝環境

預設支援本次驗證的 **64 位元 CPython 3.12**。以下命令適用 Windows PowerShell 5.1／PowerShell 7，先進入解壓後、含 `main.py` 的工作台目錄。

```powershell
py -3.12 -m venv .venv
$quantPython = '.\.venv\Scripts\python.exe'
& $quantPython -m pip install --only-binary=:all: --index-url https://pypi.org/simple -r requirements.txt
& $quantPython -c "import talib, numpy, pandas, matplotlib, mplfinance, requests, bs4; print(talib.__version__)"
```

直接呼叫虛擬環境的 Python 即可，無須執行 `Activate.ps1`。若沒有 `py`，可用已確認為 Python 3.12 的 `python -m venv .venv`。

`requirements.txt` 固定本次實際匯入的七個套件：

| 套件 | 版本 |
|---|---|
| TA-Lib | 0.6.8 |
| numpy | 2.1.1 |
| pandas | 2.2.2 |
| matplotlib | 3.9.2 |
| mplfinance | 0.12.10b0 |
| requests | 2.32.3 |
| beautifulsoup4 | 4.12.3 |

TA-Lib 官方自 0.6.5 起提供內含底層 C library 的 binary wheel；PyPI 的 0.6.8 有 CPython 3.12／Windows x86-64 wheel，這條安裝路徑不需要另外編譯 C library。`--only-binary=:all:` 會在平台沒有相容 wheel 時明確失敗，避免意外改走本機 C 編譯。先檢查 Python 版本與位元架構，不要從來路不明的網站下載 wheel。[官方 PyPI 0.6.8 說明與檔案](https://pypi.org/project/TA-Lib/0.6.8/)

`requirements-replay-original.txt` 只是本機升級前 TA-Lib 0.5.2 的環境對照紀錄，**不是新讀者的安裝入口，也不是原書出版時的完整環境清單**。不要在同一個環境依序安裝兩份 requirements。

此次環境匯入驗證使用 Python 3.12.5 與專案內 `--system-site-packages` venv，沿用既有六套件，只把 TA-Lib 0.6.8 安裝到 venv；TA-Lib Function／Abstract API 的 SMA 小型數值檢查已通過。上方讀者流程則建立不共用全域套件的乾淨 venv。環境匯入通過與完整練習完成是不同檢查，逐題結果以自己的 `results.json` 為準。

## 第一次回放

將路徑改成自己的書籍範例根目錄。命令中的輸出資料夾位於工作台下，與原始資料分離。

```powershell
$bookDir = 'C:\Data\Python股市量化分析\程式練習\書籍範例'
$quantPython = '.\.venv\Scripts\python.exe'
& $quantPython main.py --book-dir "$bookDir" --output-dir .\output
```

原書這一組來源共有 39 個 `module_*_*.py`，加上 `3-1.html` 共 **40 個練習案例**：33 個模組可嘗試用現有快取回放，另有 6 個需要外部網頁／爬蟲來源的模組，HTML 為獨立案例。這是案例分類，**不是承諾 34 個一定通過**；來源版本、快取範圍與執行環境不同仍可能失敗。

每題由獨立 worker 執行，90 秒逾時會列為錯誤；後續案例仍會繼續，應檢查最終報告，不能只看主程序有沒有結束。

只執行一題時可縮短檢查時間，建議使用另一個輸出資料夾，以免覆蓋完整報告：

```powershell
& $quantPython main.py --book-dir "$bookDir" --module module_6_3.py --output-dir .\output-one
```

此模式只包含指定模組，不會額外加入 HTML 案例。

## 開啟報告與批次入口

已有輸出後，啟動只綁定本機的 HTTP 預覽，不重新執行練習：

```powershell
& $quantPython main.py --book-dir "$bookDir" --output-dir .\output --serve-only --port 4006
```

在瀏覽器開啟 `http://127.0.0.1:4006/`，結束時於原終端機按 `Ctrl+C`。`--serve-only` 仍需 `--book-dir`，因為它是共用 CLI 的必填參數。若要回放完成後持續預覽，改用 `--serve`；`--port` 可改成其他未使用的本機連接埠。

新的批次入口會接收原書目錄參數，優先使用工作台的 `.venv`，並執行完整回放與預覽：

```powershell
.\autorun.bat "$bookDir"
```

它呼叫 `main.py --book-dir ... --serve`，不使用原書批次檔的錯誤檔名 `11-2.py`，也不以 `python -i` 留下互動式 Python。要自訂單題、輸出位置或連接埠，使用上面的 CLI 命令。

## 輸出與狀態怎麼讀

```text
output/
├─ index.html                # 可瀏覽的逐題報告
├─ results.json              # 環境版本、各題結果、狀態計數
├─ html_3_1.json             # HTML 解析案例
└─ module_6_3/               # 每題獨立資料夾
   ├─ result.json            # 來源 SHA、清理紀錄、參數修正、錯誤
   ├─ stdout.txt
   ├─ chart-001.png          # 有產生圖表時才存在
   ├─ closed-trades-001.csv  # 有呼叫統計函式時才存在
   └─ closed-returns-001.png # 有已平倉交易時才存在
```

| 狀態 | 意義 |
|---|---|
| `passed` | 這次回放執行完成；不表示策略獲利、無偏或適合實際交易 |
| `external_required` | 原題依賴外部網頁／爬蟲；僅語法檢查，沒有啟動爬蟲，不能算成執行通過 |
| `missing_snapshot` | 缺少允許使用的快照，停止該題；不會自動下載補齊 |
| `failed` | schema、資料品質、例外或逾時等問題，應閱讀錯誤與事件 |

6 個外部案例為 `module_3_2.py`、`module_7_1.py`、`module_8_1.py`、`module_9_1.py`、`module_9_2.py`、`module_10_1.py`。現成籌碼與營收 CSV 可用來學習其後續題目，不能宣稱這次已重建它們的下載流程。

圖表只預覽最後最多 240 根資料列，交易標記也只顯示這個視窗；完整已平倉清單請看 CSV，不要把截圖當成全部期間的成交紀錄。

## 資料與統計的明確界線

- `lab_data.py` 只讀取原始 `data/`。價格優先使用 exact 檔名；缺少時選一份檔名請求區間完整涵蓋 `[start,end)` 的快取，再裁切。不拼接不同快取版本；FinMind 類資料只讀取 exact 快取。
- 價格日期必須有序、唯一；缺必要欄位或無法判定日期就失敗。價格工作副本會排除非有限／非正／不符合高低價界線的 OHLC、非有限／負成交量，以及 `volume=0` 列；事件記錄原因計數、聯集刪除數、日期、實際範圍及 SHA。清理後沒有資料仍失敗，原 CSV 不修改，也不補造價格。
- 排除資料列會改變 rolling、指標與訊號。這是**清理後的教學回放**，不能說成原書原數字或無偏的可交易績效。
- 價格採供給CSV的OHLC欄，調整來源與參數資訊不完整，不能推論提供者完全沒有調整；`adj close` 不套入成交價。未建模股利、拆股、滑價、流動性、撮合或每日帳戶資金。
- 原股權與營收彙整 helper 保留。每列是兩次報表日期之間的區間，不是每天；第一日 open 可能早於 index 日期。資料的日期標籤不等於實際公告／取得時間，歷史 `available_at` 未知，不補造，也不宣稱已消除偷看風險。
- 月營收原快取可能超過檔名結束日期；轉接器記錄這件事，保留原 helper 的行為供研究，沒有偷偷把超界資料變成可信公告時間。
- 現有股票名單不代表歷史成分；多標的題只使用具備對應快取的子集合。逐檔結果不是投資組合績效，仍有樣本選擇與生存者偏差。
- `lab_backtest.py` 重新定義**已平倉多單的單筆淨報酬**。買賣手續費各 0.1425%，教學賣出稅假設 ETF 0.1%、股票 0.3%；這些固定參數是教學假設，並非目前稅務或券商費率建議。
- 勝率以所有已平倉交易為分母，損益兩平另列；profit factor 是獲利交易報酬率總和除以虧損交易報酬率絕對值總和，不是現金損益。沒有虧損等情況會標未定義，不填成假數字。
- 統計不將 `order_unit` 當資本倍率，不推算每日淨值、CAGR、Sharpe 或最大回撤，也不自動結清期末持倉。期末尚有部位時，報告明示未列入已平倉損益。
- `module_11_2.py` 固定歷史截止 **2024-02-06**，價格 end 不含當日；以實際最後一根資料日期為準。通知只寫入本機事件與文字，沒有傳到 LINE，也沒有下單。

## 合成與手算回歸測試

在含 `main.py` 的工作台根目錄，沿用前面的 `$bookDir` 與 `$quantPython` 執行：

```powershell
$env:QUANT_BOOK_DIR = $bookDir
& $quantPython -m unittest discover -s tests -v
```

本包包含 14 項資料轉接器測試與 14 項回測／繪圖轉接器測試。它們使用合成暫存 CSV 與可手算的交易案例，檢查日期區間、快取選擇、資料排除、成本、零交易、單側盈虧與圖表標記；**這 28 項測試不是原書歷史績效，也不等於 40 個練習都通過**。

資料測試從 `QUANT_BOOK_DIR` 唯讀取得你提供的可信 `Data.py`，複製到暫存目錄，搭配合成資料驗證原 helper 與新 adapter 的接線；不執行 `module_*.py`、不讀真實 CSV、不呼叫網路。未設定該變數或找不到 `Data.py` 時，14 項資料測試會明確顯示 `skipped`，不能當成已通過。回測測試獨立於原書目錄，無須提供該變數；圖檔及測試資料使用暫存目錄。

查看 unittest 的實際測試數、失敗與跳過狀態，不只看最後一行 `OK`。更換 adapter、資料規則或套件後，先重跑這組固定案例，再比較歷史練習報告。

## 常見問題

**`No matching distribution found` 或出現 C header／編譯錯誤？**

確認正使用工作台的 CPython 3.12 x64 venv 與 `requirements.txt`，沒有改裝 0.5.2。預設 binary-only 安裝找不到 wheel 時應先檢查 Python／平台是否相符，不必先安裝 C 編譯工具。[TA-Lib 官方 wheel 說明](https://github.com/TA-Lib/ta-lib-python#installation)

**只有幾題成功，或 `missing_snapshot`？**

查看該題 `result.json` 指出的檔名與請求範圍。不同版本的書籍資料不一定相同；工作台不會為了得到成功狀態而連網或拼接不同版本。

**為何日線不到檔名 start，或結束日少一天？**

`end` 採不含當日的區間；上市較晚、休市與資料缺漏也會影響觀察範圍。事件同時記錄檔名宣告範圍與實際可觀察日期，檔名不能證明完整歷史。

**`passed` 是否代表回測沒有偷看？**

它只代表本次程式回放完成。股權、法人與營收等資料還缺可核對的歷史發布版本與可得時間，不能把日期 inner join 或 shift 一列當成時點驗證。

**可以改成實際 LINE 通知嗎？**

本工作台沒有實作。LINE Notify 已於 2025-03-31 終止；目前 Messaging API 採另一套官方帳號與授權流程，不能只替換舊 token。[LINE 官方終止公告列表](https://developers.line.biz/en/news/tags/end-of-life/)

## 授權

此工作台新增程式與文件依附帶的 MIT `LICENSE` 授權。書籍範例、市場資料、第三方套件、商標與外部網站另依各自權利與使用條款；本包的授權不涵蓋那些外部內容，也不授權重新散布讀者的原始資料。
