---
title: 結合 Python 與深度學習：Kaggle 競賽中的實戰指南
author: ruiwen
permalink: /posts/結合-Python-與深度學習-Kaggle-競賽中的實戰指南-copy/
date: 2024-09-02 18:53:00 +0800
last_modified_at: 2026-12-01 00:00:00 +0800
description: 以 Digit Recognizer 官方 CSV 與 PyTorch CNN 完成資料檢查、可靠切分、基準比較、八個 epochs 訓練、錯誤分析與 submission.csv 驗收，附完整程式與實測成果。
categories: [Blogging, Tutorial]
tags: [Python, 深度學習, Kaggle, PyTorch]
render_with_liquid: false
mermaid: true
img_cdn: false
---

從套件名稱走到一個能運作的作品，需要把資料、驗證、模型與輸出接起來。本篇從資料處理開始，用 **Digit Recognizer 手寫數字辨識** 練習這個完整流程；你會知道每一步做了什麼，也能用保存的檔案核對結果。

本次已以官方競賽 CSV 實際訓練，最佳 loss checkpoint 的本機驗證 accuracy 為 **98.0595%（8,237／8,400）**，並產生 28,000 列的 `submission.csv`。這是開發驗證結果；本次沒有上傳 Kaggle，也沒有官方排行榜分數。

[下載完整範例專案](/assets/downloads/kaggle-digit-recognizer.zip)，準備自己的三個競賽 CSV，即可依文中命令重跑。閱讀前只需能執行 Python 與理解函式，本篇不另外展開語法入門、金融投資或其他模型支線。

## 1. 資料處理與分析

我們要解決的問題很具體：讀入一張 28 × 28 的灰階手寫數字影像，預測它代表 `0` 到 `9` 中的哪一類。完成後，應能交代資料從哪裡來、模型見過哪些資料、分數如何計算，以及提交檔的每一列對應哪張影像。

本篇只使用 Kaggle **Digit Recognizer** 競賽提供的 CSV。雖然它與 MNIST 有關，其他教學網站、`torchvision.datasets.MNIST` 或 scikit-learn 的 `load_digits()` 都不是本次實作的輸入來源；替換資料會改變筆數、切分與提交對應關係。

### 1.1 先寫清楚資料契約

一張影像攤平後有 784 個像素。競賽訓練檔共有 42,000 列；測試檔有 28,000 列。像素值是 `0` 到 `255` 的整數，欄位依序為 `pixel0` 到 `pixel783`；訓練檔多出第一欄 `label`。競賽以分類準確率評分，提交欄位為 `ImageId,Label`，其中 `ImageId` 從 `1` 開始對應測試檔原始列順序。[Kaggle 資料與格式說明](https://www.kaggle.com/competitions/digit-recognizer/data)

| 檔案 | 每列內容 | 本篇用途 |
| --- | --- | --- |
| `train.csv` | `label` 加上 784 個像素 | 切出訓練與驗證子集 |
| `test.csv` | 784 個像素，沒有答案 | 選定模型後產生預測 |
| `sample_submission.csv` | `ImageId,Label` | 核對欄名、筆數與列順序 |

`sample_submission.csv` 的 `Label` 是格式示例，不是測試集答案。不能拿它計算模型的測試準確率。

```mermaid
flowchart TD
    A[官方 train.csv] --> B[格式與重複稽核]
    B --> C[固定切分索引]
    C --> D[訓練子集]
    C --> E[驗證子集]
    D --> F[擬合模型]
    E --> G[比較與選模]
    F --> G
    G --> H[載入最佳權重]
    I[官方 test.csv] --> J[維持原順序]
    H --> K[推論]
    J --> K
    K --> L[submission.csv]
```

圖中的驗證子集也來自 `train.csv`。它有答案，供我們在本機比較模型；官方 `test.csv` 沒有答案，不能參與這個比較流程。

### 1.2 pandas 負責表格檢查，NumPy 負責數值陣列

`pandas.DataFrame` 適合查看欄名、缺失值及類別分布；`NumPy ndarray` 適合大量像素運算；PyTorch Tensor 接續負責模型與梯度計算。每次轉換，都應確認形狀、資料型別及列順序是否維持一致。

以下是可在專案目錄額外開啟 Python 後執行的檢查片段；正式入口的 `data.py` 還會檢查筆數、整數範圍及檔案雜湊。

```python
from pathlib import Path
import pandas as pd

data_dir = Path("data")  # 改成實際存放競賽 CSV 的目錄
train_frame = pd.read_csv(data_dir / "train.csv")
pixel_columns = [f"pixel{i}" for i in range(784)]

assert list(train_frame.columns) == ["label", *pixel_columns]
print(train_frame.shape)
print(train_frame["label"].value_counts().sort_index())
print(train_frame.isna().sum().sum())
```

`read_csv()` 讀得進來，只表示 CSV 能被解析。字串像素、無限值、負值、小數或多出來的索引欄，仍可能違反模型輸入契約。因此正式程式會先確認資料有效，再轉為較省空間的整數陣列；先轉 `uint8` 才檢查，可能讓錯誤值在轉型時被截斷或改變。[pandas `read_csv()` 文件](https://pandas.pydata.org/docs/reference/api/pandas.read_csv.html)

這份競賽資料不需要以猜測方式補值。若缺檔、缺欄或出現缺失像素，先檢查下載與解壓縮，讓程式明確停止；不要直接填 `0`，也不要刪除測試列，否則會改變原始影像或破壞提交對應。

### 1.3 看懂 shape、dtype 與向量化

以下片段假設像素已通過正式驗證，示範同一批資料在不同模型中的表示方式：

```python
import numpy as np

pixels = train_frame[pixel_columns].to_numpy(dtype=np.float32)
features = pixels / np.float32(255)
images = features.reshape(-1, 1, 28, 28)
labels = train_frame["label"].to_numpy(dtype=np.int64)

print(features.shape)  # (N, 784)：邏輯斯迴歸使用
print(images.shape)    # (N, 1, 28, 28)：CNN 使用
print(labels.shape)    # (N,)：每張影像一個類別
```

`N` 代表樣本數。`reshape(-1, 1, 28, 28)` 讓 NumPy 推算第一個維度，另三個維度分別是灰階通道、高、寬。它依既有元素順序重排形狀，不會把錯誤的像素欄位順序自動修好。

除以 `255` 是向量化運算，純量會依 broadcasting 規則套用到陣列元素；不必逐列逐像素寫 Python 迴圈。Broadcasting 仍受形狀規則限制，不能靠它補救任意維度錯誤。[NumPy broadcasting 文件](https://numpy.org/doc/stable/user/basics.broadcasting.html)

模型使用 `float32` 影像及整數類別。類別 `9` 表示第九號數字的類別編號，不是比類別 `1` 大九倍的連續目標值。

### 1.4 EDA 要回答問題

探索式資料分析（EDA）不只是列印 `head()`。這個案例至少要回答四個問題：

1. 十個類別都有出現嗎？各類筆數是否接近？
2. 依照欄位順序還原後，影像方向與標籤看起來合理嗎？
3. 是否有完全相同的影像？同圖是否出現互相矛盾的標籤？
4. 模型犯錯時，是哪些筆畫或類別容易混淆？

全檔的欄位、範圍、筆數與重複稽核屬於資料契約檢查，可以在切分前進行；用來決定特徵或模型的探索，則以訓練子集為主，保留驗證資料的評估用途。

本篇報告會用 Matplotlib 呈現每類樣本、類別分布、學習曲線、混淆矩陣與錯分類影像。若自行加入 seaborn，可用它美化統計圖；圖表工具不會替我們決定合理的切分或防止資料洩漏。

每張圖都要交代資料來自哪個子集、橫縱軸與計數方式。錯分類圖可以輔助提出下一個實驗假設，不能只挑成功案例來證明模型有效。

**本章驗收：** 能說明三個輸入檔的用途，將一列像素還原成影像，並區分格式檢查與模型導向的資料探索。

## 2. 統計與機率

模型訓練需要一個可以改善的目標，評估則需要能回答問題的指標。先分清楚數字代表什麼，再討論分數有沒有提升。

### 2.1 描述資料分布

類別計數描述每個數字出現多少次；比例讓不同大小的子集可以比較。平均像素亮度、標準差或非零像素比例可用來了解資料，但單一平均值無法保留筆畫位置，不能代替查看實際影像。

```python
# labels 與 images 沿用前章經驗證的陣列
class_counts = np.bincount(labels, minlength=10)
class_proportions = class_counts / len(labels)
print(class_counts)
print(class_proportions)
print(images.mean(), images.std())
```

比較訓練與驗證子集的類別比例，可以發現切分是否漏掉類別；比例接近並不表示兩個子集在所有面向都相同，更不代表未知資料必然有相同分布。

### 2.2 logits、機率與交叉熵

CNN 對每張影像輸出十個 **logits**：它們是尚未正規化的分數，可以是負值，也不必加總為 `1`。取最大分數所在的索引，就是這個模型的預測類別。

Softmax 可把十個 logits 轉為總和為 `1` 的非負分數，讓我們查看模型對各類別的相對偏好。本篇 `confidence` 記錄預測類別的 softmax 分數；它尚未經過校準，不能解讀成「這張圖一定有同樣比例的機會答對」。

交叉熵（cross-entropy）會懲罰模型給正確類別過低的機率。正確類別的機率越低，損失越高；對錯誤答案非常自信時，懲罰也會很大。

本篇使用 `nn.CrossEntropyLoss()`，輸入直接是 logits，目標是 `torch.long` 的類別索引。這個用法已在損失函式內處理所需的對數機率計算，不要先套 Softmax 再送入。[PyTorch `CrossEntropyLoss` 文件](https://docs.pytorch.org/docs/stable/generated/torch.nn.CrossEntropyLoss.html)

### 2.3 accuracy 與 loss 為什麼要一起看？

準確率（accuracy）是「答對張數 ÷ 評估張數」。以下只用四筆人工小例子說明計算，並非本篇訓練結果：

```python
true = np.array([0, 1, 2, 3])
predicted = np.array([0, 1, 8, 3])
accuracy = (true == predicted).mean()
print(accuracy)  # 0.75
```

準確率只看最高分的類別是否正確，不看模型有多自信。兩個模型可能答對相同張數，卻對錯誤答案給出不同程度的高分，因此交叉熵不同。

| 指標 | 回答的問題 | 閱讀方式 |
| --- | --- | --- |
| 訓練 loss | 模型對已用來更新權重的資料擬合如何？ | 配合驗證 loss 看趨勢 |
| 驗證 loss | 模型對保留資料的機率分數表現如何？ | 本篇據此選最佳 checkpoint |
| 驗證 accuracy | 保留資料中有多少張分類正確？ | 與基準及混淆矩陣一起看 |
| 各類別召回率 | 某個真實數字有多少被辨識出來？ | 檢查整體分數掩蓋的弱項 |

競賽使用 accuracy，不表示訓練時必須直接最佳化不可微的答對比例。本篇用交叉熵訓練，並同時記錄兩種指標；驗證 loss 最低的 epoch 不一定恰好是 accuracy 最高的 epoch。

### 2.4 分數的變動有不同來源

有限的驗證樣本、隨機初始化與批次順序，都可能影響一次實驗的分數。換了書寫者、圖片來源或預處理方式，也可能產生更大的分布差異。

固定種子讓一次實驗比較容易重做，但不能把一次觀察變成可靠的普遍結論。若要比較很接近的模型，應保留同一切分，以多個事先選定的種子重跑，記錄每次結果與耗時，再判斷差異是否穩定。

反覆根據同一驗證集改模型，會讓它逐漸成為選模依據。此時分數仍可協助開發，卻不能再當作完全未參與決策的獨立證據。若要對最終方法做更嚴格的估計，需要額外保留評估集，或設計適合資料結構的交叉驗證。

本篇採一個固定保留切分，目標是建立可追查的完整流程；沒有把一次跑分包裝成顯著性檢定，也沒有宣稱它估計了所有實際應用場景的準確率。

**本章驗收：** 能解釋 logits、softmax、loss 與 accuracy 的差別，並指出單次驗證分數有哪些限制。

## 3. 機器學習與可靠驗證

先建立資料邊界與簡單基準，再加入深度學習。若所有模型都用相同的資料與評估方式，才看得出額外複雜度帶來什麼改變。

### 3.1 切分前先查完全重複影像

本篇先對每列原始像素計算 SHA-256，找出完全相同的影像。若同一張圖被隨機分到訓練與驗證兩邊，評估會混入模型已見過的內容。

工作坊採以下固定政策：

- 有完全重複影像時，以影像雜湊作群組，使用 `StratifiedGroupKFold(n_splits=5, shuffle=True, random_state=42)` 的第一個 fold 作驗證子集。
- 沒有完全重複影像時，使用 `train_test_split(test_size=0.2, random_state=42, stratify=labels)`。
- 同圖若有不同標籤，停止並要求檢查資料來源，不任意挑一個答案或默默刪除。
- Dummy、邏輯斯迴歸與 CNN 共用同一份索引，並保存為 `split_assignments.csv`。

分組切分會盡量保留類別比例，但比例與筆數受群組大小限制，不保證精確的 80% / 20%。實際子集筆數與切分策略應讀取執行產物，不預先寫死。[scikit-learn `StratifiedGroupKFold` 文件](https://scikit-learn.org/stable/modules/generated/sklearn.model_selection.StratifiedGroupKFold.html)

這裡只防止「像素完全相同」的群組跨越邊界，沒有辨識同一書寫者或近似影像。如果應用資料提供病人、使用者或書寫者編號，還需要依那些來源群組設計切分。

訓練檔與官方測試檔的完全同圖數也會列入稽核；本篇仍以模型對測試影像逐列推論，不把訓練標籤透過同圖查表填入提交檔。

### 3.2 會學習參數的前處理也有資料邊界

除以固定的 `255`、依固定欄位順序 reshape，都沒有從其他樣本估計參數。標準化的平均值、缺值補值、PCA 主成分、特徵選擇等則需要從資料學習，因此只能在訓練子集 `fit`，再用同一套結果 `transform` 驗證或測試資料。

```mermaid
flowchart TD
    A[驗證資料契約] --> B[固定切分]
    B --> C[訓練子集]
    B --> D[驗證子集]
    C --> E[fit 前處理]
    E --> F[transform 訓練]
    E --> G[transform 驗證]
    D --> G
    F --> H[fit 模型]
    H --> I[評估]
    G --> I
```

若日後加入標準化與交叉驗證，可用 scikit-learn `Pipeline` 將前處理與模型放在一起，讓每個 fold 的學習範圍維持正確。先用全資料 `fit_transform()` 再切分，即使沒有把 `label` 當特徵，也可能洩漏資訊。[scikit-learn 資料洩漏說明](https://scikit-learn.org/stable/common_pitfalls.html#data-leakage)

本次正式實作只做固定 `/255`，沒有額外擬合標準化或 PCA；圖中的 `fit 前處理` 用來說明日後擴充時的邊界。

### 3.3 第一個基準：只猜最多的類別

`DummyClassifier(strategy="most_frequent")` 從訓練標籤找出最多的類別，之後每張都猜那一類。它不會辨識筆畫，卻能檢查整個分類與評估流程是否至少合理運作。

它的驗證準確率取決於那個類別在驗證子集的比例，不能預先當成固定 `10%`。若 CNN 只得到類似結果，應先查標籤、輸入縮放、梯度更新與切分，暫緩堆疊更多網路層。[scikit-learn `DummyClassifier` 文件](https://scikit-learn.org/stable/modules/generated/sklearn.dummy.DummyClassifier.html)

### 3.4 第二個基準：邏輯斯迴歸

邏輯斯迴歸（Logistic Regression）雖然名字有「迴歸」，這裡處理的是十類分類。它以 `(N, 784)` 的攤平像素學習線性決策，讓我們比較「有學到像素關係的簡單模型」與 CNN。

以下說明擬合介面；`train_indices`、`valid_indices` 必須來自前述共用切分，不要在每個模型內重新抽樣：

```python
from sklearn.dummy import DummyClassifier
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import accuracy_score

models = {
    "dummy": DummyClassifier(strategy="most_frequent"),
    "logistic": LogisticRegression(
        solver="lbfgs", max_iter=200, tol=0.001,
    ),
}
for name, estimator in models.items():
    estimator.fit(features[train_indices], labels[train_indices])
    prediction = estimator.predict(features[valid_indices])
    print(name, accuracy_score(labels[valid_indices], prediction))
```

正式程式還會保存耗時與收斂警告。`max_iter=200` 是迭代上限，不是收斂保證；若出現 `ConvergenceWarning`，模型可能仍能預測，但報告應保留這項限制。可另開實驗增加上限或調整方法，並保留原始設定供比較。[scikit-learn `LogisticRegression` 文件](https://scikit-learn.org/stable/modules/generated/sklearn.linear_model.LogisticRegression.html)

### 3.5 每次實驗只改可以解釋的部分

先固定資料、切分與預處理，建立三個模型的比較表，再一次改一項重要設定。例如只改學習率，或只加入訓練資料增強；同時更動多項，即使分數變好也難以知道原因。

比較紀錄至少包含資料雜湊、切分、模型設定、種子、訓練時間、驗證指標與警告。Kaggle 排行榜提供外部回饋，但反覆依排行榜挑設定，也會把它變成選模流程的一部分；它不能代替本機驗證與錯誤分析。

**本章驗收：** 能證明不同模型共用切分、沒有同圖跨訓練與驗證，並從產物說明基準分數及限制。

## 4. 深度學習與神經網路

CNN 利用影像的局部鄰近關係，透過卷積逐步學習筆畫特徵。這裡只建立一個小模型，讓每個張量形狀、更新步驟與輸出都能追查。

### 4.1 PyTorch 中各元件的工作

| 元件 | 在這個專案中的責任 |
| --- | --- |
| Tensor | 保存影像、標籤與模型參數 |
| Dataset / DataLoader | 將訓練或驗證資料分批送入模型 |
| `nn.Module` | 定義卷積層、線性層及前向計算 |
| autograd | 計算損失對可訓練參數的梯度 |
| Optimizer | 根據梯度更新權重 |
| `state_dict` | 保存或載入模型參數 |

一個 epoch 表示訓練子集完整走過一次。`batch_size=128` 表示每個訓練批次最多 128 張，最後一批可能比較少；它不是整個資料集的筆數。

### 4.2 跟著形狀理解小型 CNN

`model.py` 中的 `DigitCNN` 依序使用兩組卷積、ReLU 與池化，最後輸出十類 logits：

```mermaid
flowchart TD
    A[輸入 N × 1 × 28 × 28]
    A --> B[Conv 1→16／ReLU]
    B --> C[Pool 2：N × 16 × 14 × 14]
    C --> D[Conv 16→32／ReLU]
    D --> E[Pool 2：N × 32 × 7 × 7]
    E --> F[Flatten：N × 1568]
    F --> G[Linear：N × 10 logits]
```

以下是該模型層次的核心；完整的輸入檢查與類別定義請看下載專案，不需把這段另存成第二個模型：

```python
self.features = nn.Sequential(
    nn.Conv2d(1, 16, kernel_size=3, padding=1),
    nn.ReLU(),
    nn.MaxPool2d(2),
    nn.Conv2d(16, 32, kernel_size=3, padding=1),
    nn.ReLU(),
    nn.MaxPool2d(2),
)
self.classifier = nn.Sequential(
    nn.Flatten(),
    nn.Linear(32 * 7 * 7, 10),
)
```

兩個卷積層的 `padding=1` 配合 3 × 3 kernel，保留該層的高與寬；每個 2 × 2 池化將兩個空間維度減半。最後 `32 × 7 × 7 = 1568`，因此線性層的輸入維度是 1568。

ReLU 加入非線性；池化保留局部回應並減少空間大小。這個設計不代表模型已理解數字意義，只表示它能從訓練範例調整一組分類函數。

### 4.3 一個訓練批次做了什麼？

以下是訓練迴圈的核心順序，假設 `model`、`optimizer`、`criterion` 與 `train_loader` 已由專案建立：

```python
model.train()
loss_sum = 0.0
sample_count = 0
for batch_images, batch_labels in train_loader:
    optimizer.zero_grad(set_to_none=True)
    logits = model(batch_images)
    loss = criterion(logits, batch_labels)
    loss.backward()
    optimizer.step()

    batch_size = batch_labels.size(0)
    loss_sum += loss.item() * batch_size
    sample_count += batch_size
epoch_loss = loss_sum / sample_count
```

`zero_grad()` 清掉前一批的梯度，`backward()` 計算本批梯度，`step()` 才真正更新權重。只算出 loss 而沒有後兩步，模型不會因此學習。[PyTorch 最佳化教學](https://docs.pytorch.org/tutorials/beginner/basics/optimization_tutorial.html)

上面按每批實際筆數累加 loss，避免將大小不同的批次當成同等權重。訓練準確率也應累加答對張數後除以樣本總數。

### 4.4 驗證、最佳權重與推論分工

驗證時呼叫 `model.eval()`，並在 `torch.inference_mode()` 中計算，不執行 `backward()` 或 `optimizer.step()`。`eval()` 切換 Dropout、BatchNorm 等層的行為，本身不會關閉梯度；`inference_mode()` 才負責停用這段推論的梯度追蹤。這個小 CNN 沒有 Dropout 或 BatchNorm，仍採用一致的標準流程。

```mermaid
flowchart TD
    A[開始一個 epoch] --> B[train：批次更新]
    B --> C[eval：驗證 loss 與 accuracy]
    C --> D{loss 嚴格下降？}
    D -->|是| E[保存 best.pt]
    D -->|否| F["保留原 best.pt，繼續當前訓練"]
    E --> G{尚有 epoch？}
    F --> G
    G -->|是| A
    G -->|否| H[重新載入 best.pt]
    H --> I[最終驗證與 test 推論]
    I --> J[檢查 submission]
```

預設完整執行八個 epoch，每次驗證 loss **嚴格小於**已知最佳值才存檔；相同值保留較早的 checkpoint。這是選擇最佳權重，沒有提前停止訓練。

完成後重新載入 `best.pt`，再產生最終驗證紀錄及官方測試預測。不能把最後一個 epoch 的模型誤當成已選出的最佳模型；若只保留對 `state_dict()` 的可變參照，也可能在後續更新中失去原本的最佳權重。[PyTorch 儲存與載入教學](https://docs.pytorch.org/tutorials/beginner/basics/saveloadrun_tutorial.html)

測試推論維持 CSV 原順序，對每張取 logits 的 `argmax`。本篇沒有再用全部 42,000 列重訓；提交檔來自保留驗證子集後選出的模型，這樣才能追查 checkpoint 與驗證指標的對應。

### 4.5 從錯誤分析提出下一次實驗

學習曲線可以看出訓練 loss 是否下降，以及訓練與驗證的差距。若訓練持續改善而驗證惡化，可能有過擬合；若兩邊都學不好，先檢查資料與迴圈，再考慮容量、學習率或訓練長度。

混淆矩陣以真實類別為列、預測類別為欄，對角線是答對的數量。搭配錯分類影像，可以辨認相似筆畫、異常樣本或模型過度自信的錯誤，而不是只盯著整體 accuracy。

日後若加入旋轉或平移等資料增強，只對訓練子集隨機套用，並確認轉換後仍保留合理標籤；不要把任意旋轉都視為對數字安全的增強。驗證與測試維持固定處理，才方便比較。

循環神經網路（RNN）、生成對抗網路（GAN）與強化學習分別處理不同類型的問題，本篇不額外建立這些支線。先能解釋這個 CNN 的每一步，才有依據擴充架構。

**本章驗收：** 能從輸入一路算到 logits 的形狀，指出權重在哪裡更新，並確認最終推論載入的是最低驗證 loss 的 checkpoint。

## 5. 執行環境與可重現性

可重現的學習作品應保留執行條件與證據，讓下一個人能分清楚「程式做了什麼」與「這次觀察到什麼」。本篇以 CPU 執行，訓練紀錄與環境版本會在第六章列出；不需要安裝 `torchvision` 或下載另一份 MNIST。

### 5.1 隔離環境、固定資料位置

下載範例專案後，先進入包含 `main.py` 的目錄，依附帶 README 建立虛擬環境並安裝鎖定版本。PowerShell 可以直接呼叫虛擬環境的 Python，避免啟用指令受到執行原則影響：

```powershell
py -3.12 -m venv .venv
$kagglePython = Join-Path $PWD '.venv/Scripts/python.exe'
& $kagglePython -m pip install --only-binary=:all: -r requirements.txt

$dataDir = 'C:\datasets\digit-recognizer'
$outputDir = Join-Path $PWD 'output\run-01'
& $kagglePython main.py --data-dir $dataDir --output-dir $outputDir --epochs 8
```

`$dataDir` 應指向三個官方 CSV 所在目錄。不要把資料放在另一層 ZIP 或壓縮目錄裡，也不要把原始資料目錄當成輸出目錄。每次實驗使用不同輸出資料夾，可以避免新結果覆蓋舊證據。

原始競賽資料由讀者依 Kaggle 當前介面與規則自行取得；範例下載包提供程式，不附競賽 CSV。資料使用、外部資源與公開分享方式，仍應以該競賽最新規則為準。[Digit Recognizer 規則](https://www.kaggle.com/competitions/digit-recognizer/rules)

### 5.2 固定種子仍需要保存切分與設定

本篇預設種子為 `42`、CPU 執行緒為 `2`，並保存實際切分索引。種子影響抽樣、初始化與批次順序，不能保證不同 PyTorch 版本、平台或 CPU / GPU 的結果逐位元完全一致。[PyTorch 可重現性說明](https://docs.pytorch.org/docs/stable/notes/randomness.html)

對一次實驗，至少保留以下資訊：

| 類別 | 應保存內容 |
| --- | --- |
| 輸入 | 檔名、筆數、SHA-256、欄位契約、重複稽核 |
| 切分 | 方法、種子、各子集筆數與類別分布、列索引 |
| 前處理 | 像素欄位順序、`float32`、固定 `/255`、NCHW 形狀 |
| 模型 | 架構、optimizer、學習率、batch size、epoch 數 |
| 環境 | Python 與套件版本、作業系統、CPU、執行緒設定 |
| 選模 | 最佳 epoch、驗證 loss、權重檔及最終驗證指標 |

這個固定切分是開發實驗用的保留驗證。`StratifiedGroupKFold` 在此只取第一個 fold，並沒有訓練五個模型後回報五折平均。

### 5.3 從檔案找到每個結果的證據

| 主要產物 | 用來回答什麼？ |
| --- | --- |
| `metrics.json` | 本次資料稽核、切分、設定與最終指標為何？ |
| `split_assignments.csv` | 原始訓練列被分到哪一個子集？ |
| `baseline_metrics.json` | Dummy 與邏輯斯迴歸的分數、耗時及警告為何？ |
| `history.csv` | 每個 epoch 的訓練與驗證趨勢為何？ |
| `best.pt`、`checkpoint.json` | 被選中的權重及對應設定為何？ |
| `validation_predictions.csv` | 哪些驗證影像答錯，預測分數為何？ |
| `submission.csv` | 是否能以正確順序提交 28,000 個類別？ |
| `index.html` 與圖檔 | 如何在本機檢視這次實驗的圖文報告？ |

`history.csv` 依 epoch 保存 `train_loss`、`train_accuracy`、`valid_loss`、`valid_accuracy` 與 `seconds`。`validation_predictions.csv` 的 `row_id` 用來追查原始訓練列；它與提交檔中從 `1` 開始的 `ImageId` 是不同用途，不能互換。

只重建圖文報告時可使用 `--report-only`；已經有 `index.html`、只想預覽時使用 `--serve-only`。這兩種用途不必重新訓練：

```powershell
& $kagglePython main.py --data-dir $dataDir --output-dir $outputDir --report-only
& $kagglePython main.py --data-dir $dataDir --output-dir $outputDir --serve-only --port 4008
```

預覽服務只綁定 `127.0.0.1`，開啟 `http://127.0.0.1:4008/` 即可檢查報告，以 `Ctrl+C` 結束。完整從資料到提交的操作與實測結果，接在第六章。

### 5.4 CPU 是這個版本的驗證範圍

目前入口固定使用 CPU，沒有 `--device` 旗標，也沒有把 GPU 加速列為必備條件。對這個小模型，先完整跑通資料、驗證、checkpoint 與輸出，比先擴充硬體支援更容易排查問題。

若日後加入 GPU，除了安裝合適版本，還要把模型與每批資料移到同一裝置，確認相關運算及隨機性設定，並重新記錄時間與指標。不能只因電腦有顯示卡就宣稱目前程式已使用 CUDA，也不能將 CPU 實測時間當成 GPU 表現。

**本章驗收：** 能在隔離環境執行入口，從檔案追查資料、切分、最佳權重與預測，並清楚說明目前實測範圍。

## 6. 實戰應用：從官方資料到 submission.csv

這一章把前面的概念串成可實際執行的小作品。下列結果來自本次使用者下載的官方競賽 CSV，沒有改用其他 MNIST 版本，也沒有用合成影像冒充競賽訓練。

### 6.1 取得資料與完整範例

先開啟 [Digit Recognizer 的 Data 頁](https://www.kaggle.com/competitions/digit-recognizer/data)，登入後使用 **Download All**，依頁面要求確認規則，再解壓縮三個 CSV。下載 API 若回傳 401，表示目前請求缺少有效驗證；不要把錯誤頁另存成 CSV，也不要只下載提交範本。

[下載本篇完整範例專案（ZIP）](/assets/downloads/kaggle-digit-recognizer.zip)。壓縮包包含主入口、資料檢查、模型、訓練、圖文報告與測試，**不包含競賽原始資料、帳號憑證、虛擬環境或預先訓練權重**。

```text
kaggle-digit-recognizer/
├─ main.py
├─ data.py
├─ model.py
├─ train.py
├─ reporting.py
├─ requirements.txt
├─ README.md
└─ tests/
   ├─ test_contracts.py
   └─ test_reporting.py

另備的資料目錄/
├─ train.csv
├─ test.csv
└─ sample_submission.csv
```

原始資料與輸出分開保存。資料夾路徑有中文或空白也可使用，只要將完整路徑傳給 `--data-dir`；不要把 ZIP 本身當成資料目錄。

### 6.2 核對環境與資料

本次在 Windows、64 位元 CPython 3.12.5 上執行。驗證環境採獨立 venv，沿用既有的 NumPy、pandas 等套件，新安裝的 PyTorch 與 scikit-learn 放在該 venv；全域環境沒有被修改。讀者依第 5 章建立乾淨 venv，並以 `requirements.txt` 重建依賴。

安裝檔固定 CPU wheel，另列 PyTorch 官方 CPU 套件來源；不需要 `torchvision`，也不需要另外下載內建 MNIST。PowerShell 命令如下：

```powershell
py -3.12 -m venv .venv
$kagglePython = Join-Path $PWD '.venv/Scripts/python.exe'
& $kagglePython -m pip install --only-binary=:all: -r requirements.txt
& $kagglePython -c "import torch, sklearn, numpy, pandas; print(torch.__version__, sklearn.__version__)"

$dataDir = 'D:\Datasets\digit-recognizer'
$outputDir = Join-Path $PWD 'output/run-01'
```

若 `py` 不存在，將建立 venv 的命令改用已安裝 Python 3.12 的完整路徑。不要在另一個 Python 執行 `pip`，再期待這個 venv 自動取得套件。

本次主要版本如下；更換環境時應重新驗證，不宣稱這些是所有平台的最新或唯一版本。

| 元件 | 本次實測版本 |
| --- | --- |
| Python | 3.12.5 |
| torch | 2.9.1+cpu |
| scikit-learn | 1.7.2 |
| numpy | 2.1.1 |
| pandas | 2.2.2 |
| scipy | 1.18.1 |
| matplotlib | 3.9.2 |

本次讀到 **42,000 筆有標籤資料、28,000 筆競賽測試資料**。必要欄位、順序、有限整數值、像素 0–255、標籤 0–9 與 sample ID 檢查通過；沒有補值或刪除測試列。完全重複訓練影像 0 列、訓練與競賽測試的完全同圖群組 0 組，因此本次實際使用一般分層 80%／20% 切分。

訓練子集 **33,600** 筆，驗證子集 **8,400** 筆，列索引與影像群組沒有跨界。來源檔 SHA-256 與切分索引保存在紀錄中，方便核對是否使用同一份實驗資料。

![訓練資料每類一張影像](/assets/img/posts/kaggle-digit-recognizer/training-samples.png)

上圖每個類別只取訓練子集的一張影像；row 是原始 train.csv 的零起算資料列，不是提交檔的 ImageId。這一步先確認影像方向、像素還原與標籤有對齊。

![訓練與驗證子集的類別筆數](/assets/img/posts/kaggle-digit-recognizer/class-distribution.png)

類別 1 有較多樣本，這也解釋了多數類基準為何不恰好等於 10%。分層切分維持比例；它沒有讓各類筆數自動變成相同。

### 6.3 執行基準與八個 epochs

在專案根目錄執行完整入口。這個命令先檢查資料，再用相同切分執行 Dummy、Logistic Regression 與 CNN，最後重載最佳權重並產生圖文報告。

```powershell
& $kagglePython main.py --data-dir $dataDir --output-dir $outputDir --epochs 8 --threads 2
```

此次固定設定：seed 42、batch size 128、Adam learning rate 0.001、CPU 2 threads、模型 20,490 個可訓練參數；邏輯斯迴歸使用 lbfgs、max_iter 200、tol 0.001。沒有資料增強、超參數搜尋、模型集成或全資料再訓練。

每個 epoch 列印訓練與驗證指標，並更新 `history.csv`。完整訓練跑滿八次；保存最佳權重與提前停止是兩件事，本次沒有 early stopping。

| Epoch | Train loss | Train accuracy | Valid loss | Valid accuracy |
| --- | --- | --- | --- | --- |
| 1 | 0.520673 | 85.1786% | 0.188413 | 94.3214% |
| 2 | 0.142048 | 95.7738% | 0.112001 | 96.6548% |
| 3 | 0.096650 | 97.1220% | 0.098185 | 97.0833% |
| 4 | 0.073763 | 97.8690% | 0.082599 | 97.5476% |
| 5 | 0.062209 | 98.1161% | 0.076001 | 97.6310% |
| 6 | 0.052444 | 98.4405% | 0.064322 | 97.9524% |
| 7 | 0.044799 | 98.6310% | 0.061167 | 98.0595% |
| 8 | 0.040160 | 98.7024% | 0.063254 | 98.1190% |

### 6.4 比較本機驗證結果

下表使用相同的保留驗證子集。交叉熵以自然對數計算，數值越低表示對真實標籤分配的機率越合理；它不是錯誤百分比。

| 模型 | 本機驗證 accuracy | 驗證交叉熵 | 狀態 |
| --- | --- | --- | --- |
| DummyClassifier：只猜多數類 | 11.1548% | 32.023070 | 完成，無收斂警告 |
| Logistic Regression | 91.5595% | 0.290921 | 完成，無收斂警告 |
| PyTorch CNN：重載 epoch 7 | **98.0595%** | **0.061167** | 依最低驗證 loss 選取 |

CNN 在 8,400 張驗證影像中答對 **8,237** 張，答錯 **163** 張。Logistic Regression 實際迭代 50 次，未出現收斂警告。資料讀取、基準、CNN 訓練與推論的紀錄耗時約 **85.2 秒**；不包含安裝、圖文報告渲染或瀏覽器操作，也不是其他硬體的耗時保證。

這是一個固定切分上的開發驗證結果，驗證資料參與了 checkpoint 選擇。它不是未碰過的最終測試分數，也不是 Kaggle 官方測試集 accuracy。

![本次八個 epochs 的學習曲線](/assets/img/posts/kaggle-digit-recognizer/learning-curves.png)

**為什麼選第 7 次，而不是第 8 次？** 第 8 次 accuracy 為 98.1190%，稍高於第 7 次，但 loss 回升至 0.063254。本次事先指定以最低驗證 loss 選權重，因此保留第 7 次並用它產生提交檔，沒有看完結果後更換規則。

訓練曲線是每批更新過程中的加權平均；驗證曲線則在 epoch 結束後以固定權重計算。兩者的計算時點不同，因此不能只因早期驗證 loss 較低，就判定發生資料洩漏。

![最佳權重的驗證混淆矩陣](/assets/img/posts/kaggle-digit-recognizer/confusion-matrix.png)

矩陣的列是真實類別、欄是預測類別，對角線代表答對。應同時查看每類總數與錯分方向，不只比較哪個格子最深。

![本次驗證錯分類影像](/assets/img/posts/kaggle-digit-recognizer/validation-mistakes.png)

上圖依原始資料列順序取前 12 個錯誤，不是刻意挑選最好辨識的案例。圖上的 confidence 是最大 softmax 輸出，沒有經過機率校準；例如高信心把 5 判成 3，仍然是錯誤，不能解讀為已驗證的正確機率。

### 6.5 產生與檢查 submission.csv

最終推論會使用 `shuffle=False` 的 DataLoader，逐批處理完整競賽測試集。下列片段說明從 logits 到提交檔的核心動作；正式入口還會檢查數值、機率、筆數與 ID。

```python
import numpy as np
import torch
from model import load_best_model
from train import validate_submission

best_model = load_best_model(output_dir / "best.pt")
with torch.inference_mode():
    # 這裡的 test_batch 由不打亂順序的 DataLoader 提供
    logits = best_model(test_batch)
    predicted = logits.argmax(dim=1).numpy()

# 正式程式先串接所有 batch 的 predicted，再檢查完整提交檔
submission = loaded["sample_submission"].copy()
submission["Label"] = all_predictions.astype(np.int64)
validate_submission(submission, loaded["sample_submission"])
submission.to_csv(output_dir / "submission.csv", index=False)
```

這個片段用來解釋角色，不能只執行單一 batch 就當成完整提交；完整批次串接已放在下載包的 `train.py`。

```mermaid
flowchart TD
    A["載入選定的 best.pt"] --> B["test 依原始列順序推論"]
    B --> C["每列取一個 0–9 類別"]
    C --> D["核對 sample 的 ID 與筆數"]
    D --> E["檢查欄名、整數、範圍與缺值"]
    E --> F["index=False 寫出 submission.csv"]
    F --> G["保存 SHA-256；另行依規則提交"]
```

本次輸出前五列如下，這些 Label 是模型產生的預測，不是公開的測試答案：

```csv

ImageId,Label
1,2
2,0
3,9
4,9
5,3
```

本次檢查通過：恰有 **28,000 列**、欄名為 `ImageId,Label`、ID 從 1 到 28,000 且順序與 sample 一致、標籤均為 0–9 整數、沒有缺值或額外索引欄。

提交檔 SHA-256：

```text
9a5af27a3175cadca13f1d76a49bfc8c4245f132369bb8872687900b62fa7d91
```

產生檔案與平台接受提交是不同步驟。**本次沒有上傳 Kaggle，因此沒有排行榜分數**；需要平台評分時，由讀者在自己的競賽頁依當前規則提交。不能把本機 98.0595% 直接填成 Kaggle 測試分數。

### 6.6 開啟成果工作台

有報告後，不必重跑訓練。使用同一個輸出資料夾開啟本機伺服器：

```powershell
& $kagglePython main.py --data-dir $dataDir --output-dir $outputDir --serve-only --port 4008
```

瀏覽 `http://127.0.0.1:4008/`，可查看三個模型的比較、提交檔前五列、五張實測圖與完整設定，也可以開啟產出的 CSV 與 JSON。檢查後在終端機按 `Ctrl+C` 結束服務。

若只想從既有輸出重製圖表與 HTML，使用 `--report-only`；若要新實驗，改用新的輸出資料夾，保存原本的 checkpoint 與結果。

### 6.7 驗證程式與實際輸出

程式附有合成資料與手算契約測試，使用下列命令執行：

```powershell
& $kagglePython -m unittest discover -s tests -v
```

本次 20 項測試通過、沒有跳過，涵蓋不合法欄位、像素及標籤、相同影像群組、模型形狀、最佳權重重載、提交列順序及報告來源雜湊。測試中的兩個 epoch 小型合成訓練只驗證程式流程，沒有被放進上面的競賽數字。

正式訓練後，另以獨立程序完成 17 項唯讀核對，全部通過：重算驗證 accuracy 與混淆矩陣、從 best.pt 重載後重新推論完整驗證與競賽測試資料、比對輸出 CSV，並核對原三個 CSV 的 SHA-256。驗收重點是輸出與權重、資料及選模規則一致，不能只檢查「檔案存在」。

**作品完成條件：** 能從原始資料找到切分索引，從 history 找到選中的 epoch，從 best.pt 重現預測，再用正確順序產出 submission.csv；同時能解釋本機分數的適用範圍。

## 7. 常見問題與學習檢查點

### 7.1 為什麼不從 Python 語法開始，也不直接複製大型神經網路？

本篇假設你已能執行 Python、理解變數與函式，重點是把資料、驗證、訓練與提交串起來。若遇到某行語法不熟，可以針對那個概念補查；如果連資料切分與指標都無法解釋，換成更大的網路通常只會增加排查難度。

### 7.2 可以改用 torchvision 的 MNIST，或 scikit-learn 的 digits 嗎？

不能直接拿來重現這次實驗。即使主題都是手寫數字，資料來源、大小、列順序或影像尺寸仍可能不同，也無法保證對應 Kaggle 的 `ImageId`。本篇固定使用競賽三個 CSV；其他資料集可以另開練習，但應另列結果與資料契約。

### 7.3 缺檔、NaN、欄位不符或像素超出範圍，該自動修正嗎？

先核對官方下載、解壓縮位置與檔名，並查看錯誤訊息指出的契約。這個入口預期完整的競賽資料，不會自動補缺值、刪列或改欄名。任意修正可能掩蓋損毀資料，刪除測試列更會讓提交錯位；確認來源後，才針對另一種資料建立明確的轉換流程。

### 7.4 不是說 80% / 20% 嗎？為什麼筆數可能不精確？

有完全重複影像時，同一影像群組必須留在同一邊，因此採用分組分層五折的第一個 fold，筆數與類別比例會受群組大小影響。沒有重複才使用一般分層 80% / 20% 切分。以 `metrics.json` 與 `split_assignments.csv` 的實際結果為準；使用五折工具不代表本篇已執行完整五折交叉驗證。

### 7.5 為什麼 Dummy 或邏輯斯迴歸也要跑？

Dummy 提供「不看像素、只猜多數類」的基準；邏輯斯迴歸提供有學習能力的簡單分類器。它們讓 CNN 的分數與耗時有比較對象，也能協助發現資料或評估流程錯誤。比較必須使用相同的切分；不能讓簡單模型與 CNN 各自抽一份容易程度不同的驗證資料。

### 7.6 邏輯斯迴歸出現 ConvergenceWarning，是否代表結果完全不能用？

警告表示指定條件下求解器尚未達到收斂要求，不能默默當作已收斂。模型通常仍可輸出預測，因此工作坊保留它的分數、警告與耗時。若要改善，可另開輸出目錄調整迭代上限或方法，再檢查警告與指標；不要覆蓋原紀錄後只展示較好的數字。

### 7.7 為什麼不用 one-hot，也不在模型最後加 Softmax？

這個專案採用交叉熵的整數標籤介面，目標形狀是 `(N,)`，資料型別是 `torch.long`；模型輸出 `(N, 10)` logits。`CrossEntropyLoss` 會處理所需的對數機率計算。預測類別直接對 logits 取 `argmax`，需要顯示模型分數時才使用 Softmax；不要混用其他損失函式的輸入契約。

### 7.8 驗證 accuracy 上升，loss 卻變差，哪個才對？

兩者可以同時發生：accuracy 只記錄最高分類是否正確，loss 還受到正確類別分數及高信心錯誤的影響。本篇事先指定以最低驗證 loss 選 checkpoint，並同時回報 accuracy。不要看完結果才任意更換選模規則，再把新規則當成原本的實驗設計。

### 7.9 為什麼最後一個 epoch 的分數與報告中的最終分數不同？

程式跑完指定 epoch 後會重新載入最低驗證 loss 的權重，再產生最終驗證與測試預測。這個 checkpoint 可能不是最後一個 epoch，也可能不是 accuracy 最高的 epoch。請對照 `history.csv` 與 `checkpoint.json`；保存最佳權重不等於提前停止。

### 7.10 固定種子後仍有些微差異，或沒有 GPU，怎麼辦？

這個版本以 CPU 執行，沒有 GPU 也能完成流程。先確認資料 SHA-256、切分索引、套件版本、種子與執行緒設定相同，再比較數值。跨版本或硬體不保證逐位元一致；若差異很大，先檢查輸入與設定，而不是直接歸因於隨機性。增加 GPU 支援屬於後續擴充，需要重新驗證。

### 7.11 `submission.csv` 已通過檢查，是否表示分數很好，或已提交 Kaggle？

本機格式通過只證明有正確欄名、28,000 列、依序的 `ImageId` 與合法整數標籤，不代表預測品質，也不代表已上傳。官方測試標籤不公開，不能在本機算出其 accuracy；Kaggle 分數需實際提交後由平台提供。上傳前先核對當前規則、限制與檔案，平台操作及是否分享結果由讀者自行決定。

### 7.12 完成後怎麼判斷自己學會了？下一步做什麼？

先試著不看程式回答：資料從哪裡來？哪些列參與權重更新？同圖如何避免跨界？模型最後輸出什麼？最佳權重如何選？提交第 100 列對應哪張測試圖？能以產物證明答案，才完成這次練習的主要目標。

接著選一個有依據的小實驗，例如依錯分類觀察加入保守的訓練資料增強，或比較預先指定的多個種子。維持資料邊界、保存每次設定與結果，再討論是否改善；不要跳到全套模型搜尋，或只用排行榜名次取代學習紀錄。

### 官方參考資料

- [Kaggle Digit Recognizer：競賽與評估](https://www.kaggle.com/competitions/digit-recognizer)
- [Kaggle Digit Recognizer：資料格式](https://www.kaggle.com/competitions/digit-recognizer/data)
- [Kaggle Digit Recognizer：當前規則](https://www.kaggle.com/competitions/digit-recognizer/rules)
- [NumPy：Broadcasting](https://numpy.org/doc/stable/user/basics.broadcasting.html)
- [pandas：read_csv](https://pandas.pydata.org/docs/reference/api/pandas.read_csv.html)
- [scikit-learn：常見錯誤與資料洩漏](https://scikit-learn.org/stable/common_pitfalls.html)
- [scikit-learn：StratifiedGroupKFold](https://scikit-learn.org/stable/modules/generated/sklearn.model_selection.StratifiedGroupKFold.html)
- [PyTorch：參數最佳化](https://docs.pytorch.org/tutorials/beginner/basics/optimization_tutorial.html)
- [PyTorch：儲存與載入模型](https://docs.pytorch.org/tutorials/beginner/basics/saveloadrun_tutorial.html)
- [PyTorch：可重現性](https://docs.pytorch.org/docs/stable/notes/randomness.html)
