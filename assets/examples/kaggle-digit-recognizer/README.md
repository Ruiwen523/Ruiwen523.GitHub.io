# Digit Recognizer：PyTorch CNN 學習作品

用 Kaggle 官方競賽 CSV 完成資料檢查、固定切分、基準比較、CNN 訓練、驗證誤差分析及 `submission.csv`。程式不會上傳 Kaggle，也不會下載、補造或替換競賽資料。

## 準備官方資料

自行從 [Digit Recognizer](https://www.kaggle.com/competitions/digit-recognizer/data) 取得三個檔案，放在工作坊之外的資料夾：

```text
digit-recognizer-data/
├─ train.csv
├─ test.csv
└─ sample_submission.csv
```

先閱讀該競賽當前的資料使用與參賽規則。這份下載包只包含新寫的程式與測試，不附競賽資料、憑證或預訓練模型。其他套件內建的 MNIST 不會被自動當成本競賽 CSV 使用。

`train.csv` 的第一欄是 `label`，其餘依序為 `pixel0` 至 `pixel783`；`test.csv` 只有同序像素欄。預測檔以 `sample_submission.csv` 的 `ImageId,Label` 與列數核對，保持測試檔原順序。

## 環境與安裝

以下採 Windows PowerShell 與 CPython 3.12，在含 `main.py` 的目錄執行。若沒有 Python Launcher，將 `py -3.12` 換成自己 Python 3.12 的完整路徑。

```powershell
py -3.12 -m venv .venv
$digitPython = '.\.venv\Scripts\python.exe'
& $digitPython -m pip install --only-binary=:all: -r requirements.txt
& $digitPython -c "import torch, sklearn, numpy, pandas, matplotlib; print(torch.__version__)"
```

直接呼叫 venv 的 Python 即可，不需要執行 `Activate.ps1`。此教材使用 CPU 路線，未提供 CUDA 訓練分數；若改用 GPU，請依 [PyTorch 官方安裝選項](https://pytorch.org/get-started/locally/) 與自己的環境另行驗證。

## 執行完整流程

將資料位置改成自己的路徑。輸出必須位於原始資料夾之外。

```powershell
$digitData = 'D:\Datasets\digit-recognizer'
& $digitPython .\main.py --data-dir $digitData --output-dir .\output --epochs 8 --threads 2
```

預設為 8 epochs、batch size 128、Adam learning rate 0.001、seed 42、CPU 2 threads。模型為兩個卷積／ReLU／池化區塊，接十類 logits；訓練與基準共用相同資料切分。

先檢查完全相同影像：若有重複，依影像 hash 分組，採五折 `StratifiedGroupKFold` 的第一折作驗證；若無重複，採分層 80/20 切分。同圖若出現矛盾標籤會停止。驗證結果中的類別比例及筆數以實際保存的切分為準。

競賽 `test.csv` 不含標籤，不能在本機計算它的 accuracy。報告顯示的是保留驗證資料的表現，該資料也用於 checkpoint 選擇，並非另一次完全獨立的最終測試。

## 輸出與解讀

| 檔案 | 用途 |
| --- | --- |
| `metrics.json` | 資料雜湊、環境、參數、切分、基準與 CNN 指標 |
| `history.csv` | 每個 epoch 的 train／valid loss、accuracy 與時間 |
| `split_assignments.csv` | 原訓練 CSV 的零起算 row_id、split 與 label |
| `best.pt` | 驗證 loss 最低的模型 state_dict 與重載所需資料 |
| `checkpoint.json` | checkpoint 的選擇依據 |
| `validation_predictions.csv` | 原 row_id、真值、預測與信心值 |
| `submission.csv` | 依官方測試原序輸出的 `ImageId,Label` |
| `*.png` | 樣本、類別分布、學習曲線、混淆矩陣與錯分類 |
| `index.html` | 可直接閱讀的本機成果報告 |

模型由驗證 loss 選取；最低 loss 的 epoch 不一定同時擁有最高 accuracy。`best.pt` 由本程式產生並以 `weights_only=True` 重載，不需要外部權重。

基準包含 `DummyClassifier` 與全訓練切分上的 Logistic Regression。後者若達到迭代上限，警告會保存於結果中，不把未收斂當成成功收斂。每筆準確率都需連同樣本數、切分與模型設定閱讀。

## 開啟成果報告

訓練結束後只開預覽，不重跑訓練：

```powershell
& $digitPython .\main.py --data-dir $digitData --output-dir .\output --serve-only --port 4008
```

在瀏覽器開啟 `http://127.0.0.1:4008/`，於終端機按 `Ctrl+C` 結束。若要訓練完成後直接啟動預覽，在完整命令加入 `--serve`。只重製現有結果的圖表與 HTML，可使用 `--report-only`。

## 檢查提交檔

輸出需滿足：

- 欄位恰為 `ImageId,Label`，不輸出 DataFrame 索引。
- 筆數與官方測試資料、sample 相同。
- ID 按原順序從 1 開始，沒有重複或遺漏。
- Label 是 0–9 的整數，不是十維機率，也沒有缺值。

本機產生檔案不等於 Kaggle 已接受提交。平台規則、額度與回饋須另行查看；程式沒有提交憑證或上傳功能。

## 測試

```powershell
& $digitPython -m unittest discover -s tests -v
```

測試以小型合成資料驗證資料邊界、模型形狀與輸出契約，不代表已在競賽資料上達到某個分數。實際訓練證據以自己的輸出檔為準。

## 常見問題

- **找不到檔案：** `--data-dir` 應指向三個 CSV 的共同父目錄。
- **像素或標籤被拒絕：** 檢查是否用錯版本、改過欄名、混入索引或讀到空表；不要直接補值以繞過檢查。
- **沒有 GPU：** 預設就是 CPU。先減少 epochs 測通操作，再執行完整設定，並記錄差異。
- **同 seed 分數不同：** 還須比對套件、資料、切分、裝置與演算法；跨平台不保證逐位元重現。
- **報告缺少圖表：** 確認訓練已完成，再用同一份資料與 `--report-only` 重製。
