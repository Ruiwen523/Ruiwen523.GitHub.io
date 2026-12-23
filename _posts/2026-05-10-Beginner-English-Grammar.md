---
title: English Grammar：從基礎句型到中級應用
author: ruiwen
date: 2026-05-10 23:35:00 +0800
last_modified_at: 2026-12-22 00:00:00 +0800
description: 從句子骨架、代名詞與時態，學到完成式、被動語態、子句與條件句，搭配互動題卡、圖解及自介、行程與工作郵件演練。
permalink: /posts/Beginner-English-Grammar/
categories: [Blogging, Tutorial]
tags: [English, Grammar]
render_with_liquid: true
mermaid: true
custom_css:
  - /assets/css/custom/grammar.css
custom_js:
  - /assets/js/custom/grammar.js
  - /assets/js/custom/chapter-anchor.js
---

英文文法可以從一個問題開始：**這句話想說什麼，誰在做什麼，事件發生在什麼時間？** 先找到句子骨架，再選代名詞、動詞形式與連接方式，比只背「看到某個字就選某個答案」更可靠。

本篇整合基礎文法與原中級文章的學習路線，補上完整中級說明、圖解、互動練習及三組情境。前半適合建立單句能力，後半練習時間關係、被動、子句與假設；可以分次閱讀，不必一次做完所有題目。

## 如何使用這份學習指南

{% assign speaking = '/posts/English-Sentence-Building/' | relative_url %}
第一次讀，可以分兩次去練口說。學完動名詞與不定詞的基礎搭配，先去[練習單句和對話]({{ speaking }}#beginner-training){:target="_blank" rel="noopener"}。學完假設與願望，再去[練習子句和多回合對話]({{ speaking }}#intermediate-training){:target="_blank" rel="noopener"}。實戰文章會另開分頁，保留本頁已作答的題卡。

每節採用「用途 → 句型 → 對照例句 → 練習」的順序。先用自己的話說出規則，再作答；答對後也要確認自己知道其他選項為什麼不適合。

| 階段 | 先學什麼 | 可以完成的任務 |
| --- | --- | --- |
| 句子基礎 | 主詞、動詞、補語、代名詞與名詞片語 | 介紹人、物品與位置 |
| 時間與態度 | 現在、過去、進行、未來與情態助動詞 | 說明習慣、經歷、安排與規定 |
| 句子連接 | 動詞搭配、完成式、被動與各類子句 | 交代先後關係、補充細節與轉述問題 |
| 情境應用 | 條件、假設、分詞形容詞與多詞動詞 | 寫行程敘事、請求與工作郵件 |

題卡中的中文與前後文是題目的一部分。有些題目只有一個答案，有些接受多個符合語境的形式；不能只看空格旁的一個字。每組採固定題序，可用上一題、下一題或左右鍵切換；畫面另外顯示實際已作答與答對題數，重複點同一題不會一直累加。

需要再練時可選「重做本組」。進度只保留在目前頁面，重新載入後會重置；這是練習回饋，不是正式考試成績或能力認證。解析會標明以哪個例答為準，選擇其他正確變體時，也要閱讀本次完整句子與對應意思。

預設按喇叭才朗讀；「答對後自動朗讀」與「答對提示音」預設關閉，可自行選擇。發音播放依瀏覽器、作業系統與已安裝語音而定，選單列出裝置可用的英文語音。美式與英式都存在合理變體，音標也是發音提示；本篇不是以某一個電腦聲音作為唯一標準。無法播放時，仍可作答與閱讀文字解析。

## 先看句子骨架，再判斷要用哪個動詞

### 主詞、動詞、受詞與補語

| 功能 | 縮寫 | 例句中的部分 | 用來回答什麼？ |
| --- | --- | --- | --- |
| 主詞 | S | **Mina** reads. | 誰／什麼？ |
| 動詞 | V | Mina **reads**. | 做什麼／處於什麼狀態？ |
| 受詞 | O | Mina reads **a report**. | 動作涉及什麼？ |
| 主詞補語 | C | Mina is **an engineer**. | 主詞是誰／是什麼狀態？ |
| 時地等附加資訊 | — | Mina reads **at home**. | 何時／何地／如何？ |

`She sleeps.` 可以只用主詞與動詞；`She likes music.` 的 likes 通常需要受詞；`She is tired.` 的 tired 描述主詞，不是動作的承受者。不是所有英文句子都要硬套成 S＋V＋O。

### be 動詞不是「沒有動作時一律加上的字」

`be` 可連接身分、特徵或位置，也能參與進行式與被動語態。一般動詞除了動作，也能表達狀態，例如 `know`、`like`、`need`、表示擁有的 `have`：

- `She is busy.`：busy 是形容詞，用 be 連接。
- `She knows the answer.`：know 本身就是動詞，不寫成 `She is knows...`。
- `She looks tired.`：look 在此作連綴動詞，不需要再加 is。
- `She is checking the answer.`：be＋V-ing，表示正在檢查。

先找動詞片語，再判斷句型，不能只用中文的「動作／狀態」二分法。[British Council：狀態動詞](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/stative-verbs)

```mermaid
flowchart TD
    A[想改成問句] --> B{WH 是肯定句主詞？}
    B -->|是| C[Who called？保留主詞位置]
    B -->|否| D{已有 be 或助動詞？}
    D -->|有| E[將第一個助動詞放主詞前]
    D -->|沒有| F[簡單現在或過去用 do／does／did]
    F --> G[主要動詞用原形]
```

這是本篇中性問句的判斷流程；否定、強調與間接問句還有不同處理，後面會分別說明。

## 人稱代名詞：先看位置，再看指涉

### 一張表比較五種形式

| 主格 | 受格 | 所有格限定詞 | 所有格代名詞 | 反身代名詞 |
| --- | --- | --- | --- | --- |
| I | me | my | mine | myself |
| you（單數） | you | your | yours | yourself |
| he | him | his | his | himself |
| she | her | her | hers | herself |
| it | it | its | 通常不單獨使用 its | itself |
| we | us | our | ours | ourselves |
| you（複數） | you | your | yours | yourselves |
| they | them | their | theirs | themselves |

這裡的「所有格限定詞」也常在教材中稱為「所有格形容詞」。`my` 後面要有名詞，`mine` 可代替整個名詞片語：`This is my notebook. The notebook is mine.`

`its` 通常放在名詞前，如 `its tail`；不要把 `The toy is its.` 當作一般入門範例。`its own` 等結構需另外看待。`it's` 則是 `it is` 或 `it has` 的縮寫，和所有格 `its` 不同。[Cambridge：代名詞與所有格](https://dictionary.cambridge.org/grammar/british-grammar/pronouns-possessive-my-mine-your-yours-etc)

### 主格：主詞的位置

`I work here.`、`They are ready.` 的 I、They 是主詞。`you`、`it` 的主格與受格拼法相同，仍要看句中功能。實際使用時，也要從上下文確認代名詞指誰；例如已知某人的代名詞是 they，就不應只靠姓名猜成 he 或 she。

{% include grammar/subject-pronoun-practice.html %}

### 受格：動詞或介系詞後的位置

`Please call me.`、`This gift is for her.` 使用受格。但「可以放受格的位置」不代表任何受格都符合語意：`I like him.` 與 `I like them.` 指涉不同；當主詞與受詞是同一人，通常要考慮反身形式。

{% include grammar/object-pronoun-practice.html %}

### 所有格限定詞：後面接名詞

`her desk`、`their tickets` 的 her、their 修飾後面的名詞。英文不會因為中文省略「的東西」，就讓 `my` 直接站在句尾代替整件物品。

{% include grammar/possessive-adjective-practice.html %}

### 所有格代名詞：代替名詞片語

`Your ticket is here; mine is in my bag.` 的 mine 代替 my ticket。若題目沒有指定擁有者，mine、yours、hers 等可能都合文法，但意思不同；題卡應依語境或多答案設定判斷。

{% include grammar/possessive-pronoun-practice.html %}

### 反身代名詞：回指同一個主詞

`Mina introduced herself.` 的主詞與受詞指同一人；`Mina introduced her.` 通常表示介紹另一位女性。反身形式也能強調親自做：`I checked it myself.`，或在 `by myself` 表示獨自。

{% include grammar/reflexive-pronoun-practice.html %}

## be 動詞與基本問句

### 肯定與否定

| 主詞 | 現在式 be | 肯定句 | 否定句 |
| --- | --- | --- | --- |
| I | am | I am ready. | I am not ready. |
| he／she／it／單數名詞 | is | The room is quiet. | The room is not quiet. |
| you／we／they／複數名詞 | are | The rooms are quiet. | The rooms are not quiet. |

縮寫如 `I'm`、`isn't`、`aren't` 很常見；`I'm not` 是一般用法，不寫 `I amn't`。簡短肯定回答通常保留完整 be：`Yes, I am.`，不是 `Yes, I'm.`。

{% include grammar/be-verb-affirmative-practice.html %}

{% include grammar/be-verb-negative-practice.html %}

### Yes／No 問句：先確認句中有什麼動詞

| 類型 | 問句 | 簡短回答 |
| --- | --- | --- |
| be | Are you available? | Yes, I am.／No, I'm not. |
| 一般動詞現在式 | Does Mina work here? | Yes, she does.／No, she doesn't. |
| 一般動詞過去式 | Did they arrive? | Yes, they did.／No, they didn't. |
| 情態助動詞 | Can you help? | Yes, I can.／No, I can't. |

be 問句不加 do；一般動詞的簡單式需要 do／does／did 時，主要動詞回到原形：`Does she work here?`，不是 `Does she works here?`。

{% include grammar/simple-questions-practice.html %}

## 名詞、冠詞與數量

### a／an／the 與不使用冠詞

`a／an` 用在非特定的單數可數名詞片語；選 a 或 an 要看**緊接其後的發音**：`a university`、`an hour`、`an old notebook`。`the` 表示說話者與聽者能辨認的人事物，不一定得先出現一次。

| 情境 | 例句 | 判斷 |
| --- | --- | --- |
| 第一次引入一件非特定物品 | I bought a lamp. | 單數可數，先用 a |
| 再談同一件物品 | The lamp is on my desk. | 已能辨認是哪一盞 |
| 共享語境已知 | Please close the window beside you. | 不必先提過才可用 the |
| 泛指複數或不可數名詞 | Cats need water. | 不必一律加 the |

{% include grammar/articles-practice.html %}

### 可數性要連同意思判斷

`a chair／two chairs` 可以直接計數；表示資訊、建議、一般工作量的 `information／advice／work` 通常不可數。不要只記「這個字永遠不可數」：

- `paper` 作紙張材料通常不可數；`a paper` 可指論文、報告或報紙，依語境而定。
- `work` 作工作量不可數；`a work of art` 是一件藝術作品，`works` 也可指作品集或工廠。
- `coffee` 作飲料通常不可數；點餐說 `two coffees`，常是在計算兩份咖啡。

要從意思選形式，不是看到某個名詞就機械刪掉冠詞或複數。[Cambridge：可數與不可數名詞](https://dictionary.cambridge.org/grammar/british-grammar/nouns-countable-and-uncountable)

{% include grammar/countable-uncountable-practice.html %}

### 複數：先學規則，再確認字典變體

| 類型 | 常見變化 | 例子 |
| --- | --- | --- |
| 多數名詞 | 加 -s | desk → desks |
| 常見 -s／-sh／-ch／-x 等字尾 | 加 -es | box → boxes |
| 子音字母＋y | y → ies | city → cities |
| 母音字母＋y | 直接加 -s | key → keys |
| 部分 -f／-fe 結尾 | 可能變 -ves | knife → knives；但 roof → roofs |

不是所有相同字尾都採同一規則。例如 `photo → photos`、`potato → potatoes`，需要確認常用詞。以下分組題庫保留不同生活與工作情境。

{% include grammar/plural-noun-rules-practice.html %}

#### 人物與職場

先記 `person → people`、`child → children`、`man → men`、`woman → women`。`persons` 在某些正式法律或公告語境也存在，不能一概說成拼字錯誤。

{% include grammar/irregular-plural-people-practice.html %}

#### 商務、資料與分析

`criterion → criteria`、`phenomenon → phenomena` 是常見配對；也要看空格前後是否其實需要單數。`indexes／indices`、`appendixes／appendices` 都有合法用法，偏好與領域可能不同。`data` 在不同領域可搭配不同數的一致關係，寫作時應依領域慣例保持一致。

{% include grammar/irregular-plural-business-data-practice.html %}

#### 固定形式與集合名詞

`sheep`、`deer` 常見單複數同形；`news` 雖以 s 結尾，通常搭配單數動詞。`staff` 等集合名詞的動詞一致會受英美用法與「整體／成員」觀點影響，不能脫離語境只承認一種答案。

{% include grammar/irregular-plural-same-form-practice.html %}

#### 身體與日常

`tooth → teeth`、`foot → feet`、`mouse → mice` 等需逐字記憶。查字典時也要查看詞義，不要因為某個領域常用一種形式，就把其他字典承認的形式都判錯。

{% include grammar/irregular-plural-daily-practice.html %}

### some／any／much／many／a lot of

| 表達 | 常見搭配 | 例子與提醒 |
| --- | --- | --- |
| some | 複數可數或不可數 | some notes、some water |
| any | 常見於否定、疑問；也可表示任一 | any questions；Choose any seat. |
| many | 複數可數 | many messages |
| much | 不可數 | How much time?／We don't have much time. |
| a lot of | 複數可數或不可數 | a lot of messages／water |

日常肯定句常用 `a lot of water`，不必為了表達很多就一律選 much。much 在正式或特定結構中仍可用，並非絕對錯誤。提出邀請或請求時也常用 some：`Would you like some tea?`，所以「問句永遠 any」不是完整規則。

{% include grammar/quantifiers-practice.html %}

### 用單位說清楚數量

常見結構是「數字＋可數單位＋of＋內容」：`two bottles of water`、`three pieces of advice`。單位本身要隨數量變複數；內容名詞的形式則依意思判斷。

#### 飲料與液體

`a cup of tea`、`two glasses of juice`、`a bottle of water`。容器大小可能不同，語言中的一杯不等於固定容量。

{% include grammar/unit-quantifiers-drinks-practice.html %}

#### 食物與包裝

`a slice of bread`、`a bowl of rice`、`a loaf of bread`。討論麵包品種時可用複數 breads，但一般數切片時使用 slices of bread。

{% include grammar/unit-quantifiers-food-practice.html %}

#### 文件、資訊與辦公

`a sheet of paper`、`a piece of information`、`two items of equipment`。不是把不可數名詞直接加 s 就能表示件數。

{% include grammar/unit-quantifiers-office-practice.html %}

#### 商務與工作搭配

`a piece of advice`、`an item on the agenda`、`a piece of feedback` 都需連同搭配記憶；同一個名詞在另一種意思下可能改變可數性。

{% include grammar/unit-quantifiers-business-practice.html %}

## 指示、存在與位置

### this／that／these／those

| 數量 | 較近或當前談論 | 較遠或另有所指 |
| --- | --- | --- |
| 單數 | this | that |
| 複數 | these | those |

它們可以單獨用，也可以放名詞前：`This is useful.`、`These notes are useful.`。近遠也可能是談話、時間或心理距離，不只指實際公尺數。

{% include grammar/demonstratives-practice.html %}

### There is／There are

用來引入某地存在的人事物：`There is a printer here.`、`There are two printers here.`。正式基本寫作依後面的名詞選 is／are；`There is some paper.` 中 paper 作不可數材料。

There 在此不是那個物品的代名詞。`There is a printer. It is new.` 的第二句才用 it 指那台印表機。

{% include grammar/there-is-are-practice.html %}

### 地點介系詞：看關係與觀點

`The keys are on the table.`、`Mina is at the station.`、`The files are in the folder.` 都需要從描述的關係理解。in 常著眼於範圍內，on 常著眼於表面，at 常把位置看成活動點；不能當作所有地點都能機械套用的唯一公式。

{% include grammar/be-place-prepositions-practice.html %}

#### 空間圖解與練習

以下位置圖是概念示意，不是距離量尺。near、far from、beside、behind 等表達由語境與參照物決定，沒有固定的公分或公尺門檻。

{% include grammar/spatial-prepositions-distance.html %}

`between`、`among` 也不能只用「兩個／三個以上」概括全部用法；先掌握具體參照關係，遇到不同情境再查證。across from 與 opposite 在描述相對位置時可能同樣合理。

{% include grammar/spatial-prepositions-practice.html %}

### 時間 at／on／in

| 表達 | 常見範圍 | 例子 |
| --- | --- | --- |
| at | 時點與固定搭配 | at nine、at noon、at night |
| on | 日期、星期、特定一天的時段 | on Tuesday、on Friday morning |
| in | 月、年、季節、一般時段 | in May、in 2026、in the evening |

`next week`、`last night`、`this morning`、`every day` 前通常不再加 at／on／in。英式常見 `at the weekend`，美式常見 `on the weekend／on weekends`，兩者不必互相判錯。

{% include grammar/time-prepositions-practice.html %}

## 現在式、頻率與現在進行式

### 一般動詞現在式

表達習慣、一般事實或目前狀態：`I cycle to work.`、`Mina works nearby.`、`I know the route.`。第三人稱單數通常變成 -s／-es，也有 `have → has`。

| 肯定 | 否定 | Yes／No 問句 |
| --- | --- | --- |
| I work here. | I don't work here. | Do you work here? |
| Mina works here. | Mina doesn't work here. | Does Mina work here? |

`does／doesn't` 已表達第三人稱單數，主要動詞用原形。不要同時在助動詞與主要動詞上重複加 s。

{% include grammar/simple-present-practice.html %}

{% include grammar/simple-present-negative-practice.html %}

{% include grammar/simple-present-question-practice.html %}

### WH 問句：主詞問句與受詞問句

| 想問什麼 | 問句 | 判斷 |
| --- | --- | --- |
| Mina 在哪裡工作？ | Where does Mina work? | Mina 仍是主詞，用 does |
| 誰在這裡工作？ | Who works here? | Who 本身是主詞 |
| 誰打電話給 Mina？ | Who called Mina? | Who 本身是主詞，用過去式 called |
| Mina 打給誰？ | Who did Mina call? | Mina 是主詞，用 did＋call |

中性的**肯定主詞問句**，在簡單現在／過去式通常不加 do／does／did。否定如 `Who didn't come?` 仍會有 did；為了強調也可能說 `Who did call?`，所以不能寫成「who 後永遠不能有助動詞」。[Cambridge：問句形式](https://dictionary.cambridge.org/grammar/british-grammar/questions)

{% include grammar/wh-do-questions-practice.html %}

### 頻率副詞

always、usually、often、sometimes、rarely、never 描述頻率，不是固定百分比。常見位置是一般動詞前、be 後：`I often walk.`、`She is usually early.`；有助動詞時常放第一個助動詞後，如 `I have never tried it.`。

`never` 本身已有否定意思，標準基本句型不再加 don't：`I never skip breakfast.`。sometimes 也可放句首或句尾，位置不只一種。

{% include grammar/frequency-adverbs-practice.html %}

### 現在進行式：be＋V-ing

表示正在發生的活動、暫時情況，也可表達已安排的未來：`I am checking a file.`、`We are staying here this week.`、`I am meeting Mina tomorrow.`。today 不是進行式的強制開關，要看句子在談什麼。

狀態動詞在其狀態意思下通常不用進行式：`I understand.`、`She owns this shop.`。同一個字換意思可能可以用：`I think it is useful.` 表示想法；`I am thinking about the plan.` 表示正在思考。

| 變化 | 例子 | 提醒 |
| --- | --- | --- |
| 通常加 -ing | read → reading | 先確認原形 |
| 常見不發音 -e 字尾去 e | write → writing | see → seeing 不去 e |
| 常見 -ie → -ying | lie → lying | 不寫 lieing |
| 符合重讀條件的短母音＋單子音字尾 | run → running、begin → beginning | visit → visiting，不因外觀類似就雙寫 |

雙寫還要考慮重音與字尾；w、x、y 通常不雙寫。英美也有 `travelling／traveling` 等拼字差異，查字典並維持一致即可。

{% include grammar/present-continuous-practice.html %}

### be 句與進行式對照、句型轉換

`She is a designer.` 的 a designer 是身分；`She is designing a poster.` 才有 be＋V-ing。否定把 not 加在 be 後，問句移動 be，WH 受詞問句則把疑問詞放前面：

| 類型 | 例句 |
| --- | --- |
| 肯定 | Mina is reading a report. |
| 否定 | Mina isn't reading a report. |
| Yes／No | Is Mina reading a report? |
| WH 受詞 | What is Mina reading? |
| WH 主詞 | Who is reading a report? |

{% include grammar/present-continuous-or-be-practice.html %}

## 過去式與過去進行式

### 過去式：把事件放在過去的時間框架

過去式可敘述完成的過去事件、當時狀態或過去習慣：`We moved last year.`、`I knew the answer then.`。不能只用「已經發生」判斷，因為現在完成式也能談過去事件，但關注點不同。

| 類型 | 肯定 | 否定 | 問句 |
| --- | --- | --- | --- |
| be | She was busy. | She wasn't busy. | Was she busy? |
| 一般動詞 | She checked it. | She didn't check it. | Did she check it? |

was 搭配 I／he／she／it 或單數主詞；were 搭配 you／we／they 或複數主詞。一般動詞用了 did，後面回原形。

{% include grammar/simple-past-practice.html %}

{% include grammar/simple-past-be-or-did-practice.html %}

### 規則與不規則過去式

| 變化 | 例子 | 要注意什麼？ |
| --- | --- | --- |
| 通常加 -ed | work → worked | 拼字與發音是兩件事 |
| -e 字尾加 -d | live → lived | 不再重複 e |
| 子音＋y 改 -ied | study → studied | play → played |
| 符合重讀與字尾條件時雙寫 | stop → stopped、prefer → preferred | open → opened、visit → visited |
| 不規則 | go → went、buy → bought | 不能由 -ed 規則推導 |
| 不規則但形式不變 | put → put、cut → cut | 形式不變不代表它是規則動詞 |

末尾是「子音—母音—子音」的外觀仍不足以保證雙寫；多音節需注意末音節是否重讀，且 w／x／y 等通常不雙寫。不要由 `stop` 的規則推成 `visit → visitted`。

{% include grammar/simple-past-verb-conversion-practice.html %}

### 不規則動詞分組練習

每組先確認意思，再把「原形／過去式／過去分詞」連在一起記。下面先練過去式；後面的完成式與被動會使用過去分詞，例如 `write／wrote／written`。

#### 日常動作

go → went、eat → ate、drink → drank、take → took。先造一個有明確過去語境的句子，再換主詞練習。

{% include grammar/irregular-past-group-1-practice.html %}

#### 說話、學習與表達

say → said、tell → told、write → wrote、teach → taught。不要把過去式 wrote 當作完成式所需的 written。

{% include grammar/irregular-past-group-2-practice.html %}

#### 移動與狀態變化

come → came、leave → left、stand → stood、feel → felt。state 也可以由一般動詞表達，並非都改成 was／were。

{% include grammar/irregular-past-group-3-practice.html %}

#### 事件與結果

find → found、see → saw、lose → lost、make → made。敘事時依實際先後與語境選時態，不只尋找 yesterday。

{% include grammar/irregular-past-group-4-practice.html %}

#### 容易混淆與形式不變

put、cut 的過去式拼法不變；read 的過去式拼法也相同，但發音和原形不同。需要結合整句時間關係與音訊辨認，不能只看外觀。

{% include grammar/irregular-past-group-5-practice.html %}

### 過去式否定與疑問句

`We went home.` → `We didn't go home.` → `Did we go home?`。didn't 後不能繼續用 went；也不在 was／were 前再加 did。

{% include grammar/simple-past-negative-sentences-practice.html %}

{% include grammar/simple-past-question-sentences-practice.html %}

### 過去進行式：was／were＋V-ing

表示在某個過去時點正在進行的活動，常作敘事背景：`At eight yesterday, I was reviewing the notes.`。搭配另一事件時：`I was cooking when the phone rang.`，cooking 是背景中的活動，rang 是當時發生的事件。

| 目的 | 例句 |
| --- | --- |
| 否定 | I wasn't sleeping at that time. |
| Yes／No 問句 | Were you working when I called? |
| WH 受詞問句 | What were you reading? |
| 同時進行的背景 | While I was cooking, Mina was setting the table. |

when 不只搭過去式，while 也不是看到就必選進行式；要先確定敘事中的時間與事件關係。[British Council：過去式與過去進行式](https://learnenglish.britishcouncil.org/free-resources/grammar/a1-a2/past-continuous-past-simple)

{% include grammar/past-continuous-practice.html %}

## 未來表達、情態助動詞與命令句

### will 與 be going to

| 用法 | 例句 | 關注點 |
| --- | --- | --- |
| 臨時決定、承諾等 | I'll answer the phone. | 此刻作決定或表示意願 |
| 原有意圖或計畫 | We are going to repaint the room. | 已有打算 |
| 預測 | I think it will be useful. | 說話者的預測 |
| 依目前跡象預測 | Look at that glass! It is going to fall. | 可觀察的跡象 |

這些是常見差別，不是每個情境只能用其中一種。已安排的活動還可用現在進行式，時間表常用現在簡單式：`The train leaves at seven.`。[British Council：談論未來](https://learnenglish.britishcouncil.org/free-resources/grammar/english-grammar-reference/talking-about-future)

否定：`will not／won't＋原形`、`am／is／are not going to＋原形`。問句：`Will you join us?`、`Are you going to join us?`；WH 問句如 `When will you arrive?`、`Who will help?`。

{% include grammar/future-practice.html %}

### can／should／must／have to

| 表達 | 常見意思 | 例句 |
| --- | --- | --- |
| can | 能力、許可或請求 | Can you help me? |
| should | 建議 | You should save a copy. |
| must／have to | 義務或必要 | We must wear badges.／We have to register. |
| mustn't | 禁止 | You mustn't share this password. |
| don't have to | 不必，但可以做 | You don't have to print it. |

`mustn't` 和 `don't have to` 的意思不同。must 還可表示推斷，如 `That must be Mina's bag.`，不是所有 must 都是在下命令。can、should、must 後接原形，不加 to，也不因第三人稱單數變成 `can swims`；have to 的形式則會變，如 `She has to leave.`。[British Council：許可與義務](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/modals-permission-obligation)

{% include grammar/modals-practice.html %}

### 命令句與 Let's

`Please open the file.`、`Don't close it yet.` 常省略主詞 you，但不是所有情境都不能出現主詞；例如帶強調的命令有其他形式。初學先掌握原形開頭、`Don't＋原形`，以及 `Let's＋原形` 表示提議一起做。

{% include grammar/imperatives-practice.html %}

## 比較、連接與句子關係

### 比較級與最高級

| 類型 | 比較級 | 最高級 |
| --- | --- | --- |
| 常見短形容詞 | small → smaller | smallest |
| 子音＋y | happy → happier | happiest |
| 符合短母音與字尾條件 | big → bigger | biggest |
| 多數較長形容詞 | more useful | most useful |
| 不規則 | good → better；bad → worse | best；worst |

兩音節形容詞有不同慣例，有些可用兩種形式，例如 politer／more polite；不要只按字母長短決定。一般比較說 `better than`，不寫 `more better`；最高級也不是見到 the 就一定成立。[British Council：比較級與最高級](https://learnenglish.britishcouncil.org/free-resources/grammar/english-grammar-reference/comparative-superlative-adjectives)

`This route is as fast as that one.` 表示同樣快；`less expensive` 表示較不貴。比較的對象與範圍要說清楚，不能只找 than 或 the 猜答案。

{% include grammar/comparatives-superlatives-practice.html %}

### and／but／because／so

`and` 連接並列內容，`but` 表示轉折，`because` 引入原因，`so` 連接結果。比較：

- `We stayed inside because it was raining.`：先結果，後原因。
- `It was raining, so we stayed inside.`：先原因，後結果。
- `Although it was raining, we went out.`：讓步，不是原因。

基本正式寫作避免在同一組關係中寫 `Because ..., so ...` 或 `Although ..., but ...`；選一套清楚的連接方式。連接詞後需要什麼成分也不同，`because＋子句` 與 `because of＋名詞片語` 不能直接互換。

{% include grammar/conjunctions-practice.html %}

## 動名詞與不定詞：先記搭配，再看意思

### 基礎：V-ing、to＋原形與原形

| 用法 | 例句 | 判斷 |
| --- | --- | --- |
| V-ing 當主詞 | Reading helps me relax. | 整個活動作主詞 |
| 特定動詞後用 V-ing | We enjoy cooking. | 記 enjoy doing 的搭配 |
| 介系詞後接動詞時通常用 V-ing | She is interested in drawing. | in 是介系詞 |
| 特定動詞後用 to-infinitive | They decided to leave. | 記 decide to do 的搭配 |
| 表示目的 | I called to confirm the date. | 為了確認 |
| 情態助動詞後用原形 | We can wait. | 不加 to |

常見 `enjoy／finish／avoid／practice＋V-ing`；`want／plan／hope／decide＋to＋原形`。這是動詞搭配，不是「所有動詞後都接 to」或「所有 -ing 都是進行式」。

`to` 也可以是介系詞：`I look forward to meeting you.`、`I am used to working here.`。比較 `I used to work here.` 表示過去習慣，後面是原形；句子外觀接近，結構與意思不同。[Cambridge：不定詞及介系詞後的形式](https://dictionary.cambridge.org/grammar/british-grammar/infinitives-with-and-without-to)

{% include grammar/gerund-infinitive-practice.html %}

> **先試著說，再往下讀。** 你已經能判斷動詞後面該接什麼了。現在試著把「我想去」改成昨天的事，再補上沒去成的原因。到[初級造句實戰]({{ speaking }}#beginner-training){:target="_blank" rel="noopener"}練習替換、擴展與邀約。完成第 12 章後，回到這個分頁從下一節繼續。
{: .prompt-tip }

### 中級延伸：同一動詞換形式，意思可能改變

| 搭配 | 意思 | 對照 |
| --- | --- | --- |
| stop doing | 停止原本的活動 | He stopped checking his phone. |
| stop to do | 停下另一件事，為了做這件事 | He stopped to check his phone. |
| remember doing | 記得曾做過 | I remember locking the door. |
| remember to do | 記得要去做 | Remember to lock the door. |
| try doing | 試用某種方法 | Try restarting the app. |
| try to do | 努力嘗試達成 | I tried to restart it, but it froze. |

不能只靠中文的「停止／記得／嘗試」選形式，要分清楚談的是原活動、目的、回憶，還是待辦事項。[British Council：形式改變與意思](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/verbs-followed-ing-or-infinitive-change-meaning)

{% include grammar/intermediate-gerund-meaning-practice.html %}

## 中級文法學習路線

如果能看懂句子，卻很難自己說出來，可以先用[初級實戰的遮蔽回想]({{ speaking }}#recall){:target="_blank" rel="noopener"}練一輪，再往下讀。

這裡接續前面的單句與動詞搭配；以下各主題都有說明與練習，原先獨立中級文章的學習路線已整合至本篇。條件句與假設放在同章比較，動名詞延伸則和基礎放在一起，避免重複背兩套規則。

| 主題 | 本篇位置 | 學會後能做什麼？ |
| --- | --- | --- |
| 現在完成式 | [完成式與過去式](#完成式與過去式) | 連結過去與現在 |
| 現在完成式 vs 過去式 | [時間框架對照](#完成式與過去式) | 分清已結束時間與目前累計 |
| 過去完成式 | [過去的先後](#過去完成式過去的先後) | 解釋某個過去時點之前的情況 |
| 被動語態 | [被動語態](#被動語態改變句子焦點) | 把焦點放在動作承受者 |
| 動名詞與不定詞延伸 | [動詞搭配與意思](#動名詞與不定詞先記搭配再看意思) | 區別 stop／remember／try |
| 關係子句 | [子句](#子句修飾名詞表達內容與嵌入問題) | 補充人事物資訊 |
| 名詞子句 | [子句](#子句修飾名詞表達內容與嵌入問題) | 將一件事情當句子成分 |
| 間接問句 | [子句](#子句修飾名詞表達內容與嵌入問題) | 禮貌詢問而不重複倒裝 |
| 條件句 | [條件與假設](#條件句與假設語氣一起比較) | 表達規則與可能結果 |
| 假設語氣入門 | [條件與假設](#條件句與假設語氣一起比較) | 談假想與過去遺憾 |
| 分詞形容詞 | [分詞形容詞](#分詞形容詞描述感受與引起感受的特質) | 區分 bored／boring |
| 多詞動詞 | [多詞動詞](#多詞動詞意思與受詞位置) | 正確放置 turn it off 等受詞 |

## 完成式與過去式

### 現在完成式：have／has＋過去分詞

現在完成式把過去的事件或狀態連到現在。常見用途包括截至目前的經驗、目前的結果、仍持續的狀態：

| 目的 | 例句 | 意思 |
| --- | --- | --- |
| 經驗 | Mina has visited Singapore twice. | 截至目前有兩次經驗 |
| 目前結果 | I have misplaced my ticket. | 現在找不到票 |
| 持續到現在 | We have known each other for years. | 現在仍認識 |
| 未結束期間的累計 | We have received five orders so far this week. | 這週尚未結束，目前累計五筆 |

have 搭配 I／you／we／they，has 搭配第三人稱單數；不是主詞複數就把過去分詞也加 s。`for` 常接持續長度，`since` 常接起點：`for three years`、`since 2023`。

否定：`I haven't finished.`；問句：`Has Mina finished?`。`been` 與 `gone` 也有差別：`She has been to Kyoto.` 常談去過的經驗；`She has gone to Kyoto.` 通常表示去了、目前未回到說話者所在處。[British Council：現在完成式](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/present-perfect)

{% include grammar/intermediate-present-perfect-practice.html %}

### 現在完成式與過去式：比較的是時間框架

| 過去式 | 現在完成式 | 差別 |
| --- | --- | --- |
| I sent it yesterday. | I have sent it. | 明確已結束時間 vs 現在已完成的結果 |
| We worked there for two years. | We have worked here for two years. | 過去一段工作 vs 延續到現在 |
| Did you visit the museum on Saturday? | Have you ever visited that museum? | 某次已結束的活動 vs 截至目前的經驗 |

```mermaid
flowchart TD
    A[談過去事件] --> B{放在已結束的時間框架？}
    B -->|是| C[過去式：yesterday／last year]
    B -->|否| D{連到現在的經驗結果或持續狀態？}
    D -->|是| E[現在完成式：have／has 加過去分詞]
    D -->|不確定| F[補足語境再選形式]
```

`today` 或 `this morning` 是否視為已結束，要看當下時間與說話觀點；just、already、yet 也不是跨所有英美用法的唯一答案線索。美式英文在某些近期事件中較常用過去式。先學清楚對照，再接受有依據的變體，不把兩者說成完全可互換。

{% include grammar/intermediate-perfect-past-practice.html %}

## 過去完成式：過去的先後

形式是 `had＋過去分詞`，把參照點放在過去，再說明那之前的情況：`When I reached the platform, the train had left.`。抵達是過去參照點，離站更早。

```mermaid
flowchart LR
    A[更早：列車離站] --> B[較晚：我抵達月台]
    B --> C[現在回述]
    A -.had left.-> B
    B -.reached.-> C
```

| 類型 | 例句 |
| --- | --- |
| 肯定 | The team had checked the file before the call began. |
| 否定 | We hadn't booked a room when we arrived. |
| 問句 | Had you met Mina before that trip? |

不是文章有兩個過去動作，就必須把第一個全部換成過去完成式。`After Mina saved the file, she sent it.` 的 after 已清楚交代順序，過去式可以成立；`had saved` 則更明確回看較早完成的動作。[British Council：過去完成式](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/past-perfect)

{% include grammar/intermediate-past-perfect-practice.html %}

## 被動語態：改變句子焦點

主動句著重執行者：`The technician repaired the laptop.`；被動句把 laptop 放到主詞：`The laptop was repaired by the technician.`。不知道、無須說明或不想強調執行者時，可省略 by 片語。

```mermaid
flowchart TD
    A[主動：技師修好筆電] --> B[原受詞成為新主詞]
    B --> C[依時態選 be]
    C --> D[主要動詞改過去分詞]
    D --> E[被動：筆電被修好]
    E --> F[需要時再加 by 執行者]
```

| 時間或結構 | 被動形式 | 例句 |
| --- | --- | --- |
| 現在簡單式 | am／is／are＋p.p. | Orders are checked daily. |
| 過去簡單式 | was／were＋p.p. | The parcel was delivered yesterday. |
| 未來 | will be＋p.p. | The results will be announced tomorrow. |
| 現在完成式 | have／has been＋p.p. | The invoice has been sent. |
| 情態助動詞 | must／can 等＋be＋p.p. | This form must be signed. |

被動改的是語態，時態仍要保留。`was sent` 不是把 send 隨便變成 `was send`；不及物用法如 arrive 通常不能改成 `was arrived`。有些 be＋p.p. 也可能在語境中作形容詞，要看意思，不只看字尾。[British Council：被動語態](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/passives)

{% include grammar/intermediate-passive-practice.html %}

## 子句：修飾名詞、表達內容與嵌入問題

### 關係子句：說明是哪個人事物

限定關係子句幫助辨認對象：`The colleague who sits beside me is Mina.`。人常用 who／that，事物常用 which／that；whose 表示所屬，後面接名詞，如 `the student whose bag is blue`。

關係詞若在限定子句中當受詞，常可省略：`The book (that) I ordered has arrived.`；當主詞時不能直接刪掉：`The book that arrived today is mine.`。

| 類型 | 例句 | 注意 |
| --- | --- | --- |
| 限定 | The emails that need replies are marked. | 指需要回覆的那些郵件 |
| 非限定 | Mina, who works upstairs, called me. | 逗號補充資訊；不用 that |
| 所屬 | I met a writer whose book won an award. | whose＋名詞 |

非限定子句的關係詞不能像限定受詞關係詞那樣直接省略。也不要重複放受詞：`the book that I bought`，不是 `the book that I bought it`。[British Council：限定關係子句](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/relative-clauses-defining-relative-clauses)

{% include grammar/intermediate-relative-clauses-practice.html %}

### 名詞子句：把一件事情放進句子

名詞子句可以作主詞、受詞或補語：`What Mina said was helpful.`、`I think that the plan is practical.`、`The question is whether we have enough time.`。

that 引入內容時，本身不代替子句內的主詞或受詞；what 常包含「所……的事物」的意思：`I know that she needs help.` 與 `I know what she needs.` 不同，後者 what 是 needs 的受詞。[Cambridge：that 子句](https://dictionary.cambridge.org/grammar/british-grammar/that-clauses)

| 想表達的內容 | 形式 | 例子 |
| --- | --- | --- |
| 一項陳述 | that＋完整子句 | I believe that she is right. |
| 未知的事物或資訊 | what／where／why 等＋子句 | I know where she works. |
| 是否 | whether／部分位置可用 if | I don't know whether she can come. |

whether 與 if 並非所有位置都能互換。例如介系詞後、`whether to do`、某些作主詞或補語的結構，通常用 whether；先掌握常見受詞子句，再擴充其他位置。

{% include grammar/intermediate-noun-clauses-practice.html %}

### 間接問句：內層採陳述語序

把問題放進 `Could you tell me...`、`Do you know...` 或 `I wonder...` 後面，內層通常用「主詞＋動詞」，不再做直接問句的倒裝：

| 直接問句 | 嵌入後 |
| --- | --- |
| Where is the office? | Could you tell me where the office is? |
| What time does the shop close? | Do you know what time the shop closes? |
| Is the office open? | I wonder if／whether the office is open. |
| Who called Mina? | Do you know who called Mina? |

```mermaid
flowchart TD
    A[直接問題] --> B{放進另一個句子？}
    B -->|否| C[直接問句語序]
    B -->|是| D[保留 WH 或補 if／whether]
    D --> E[內層主詞在動詞前]
    E --> F[檢查外層句子的標點]
```

`Could you tell me ...?` 整體是問句；`I wonder ... .` 整體可用句號。間接問句不等於一定把動詞改成過去式；報導過去別人的話時，才另外考慮時態回溯與人稱調整。[Cambridge：轉述問題與語序](https://dictionary.cambridge.org/grammar/british-grammar/indirect-speech-reporting-questions)

{% include grammar/intermediate-indirect-questions-practice.html %}

## 條件句與假設語氣：一起比較

### 條件句：先判斷談規則、可能性，還是假想

| 情境 | 常見基本形式 | 例句 |
| --- | --- | --- |
| 一般規則或習慣 | if＋現在式，現在式 | If I work late, I eat dinner at the office. |
| 未來有可能的條件 | if＋現在式，will＋原形 | If it rains tomorrow, we'll stay inside. |
| 現在或未來的假想 | if＋過去式，would＋原形 | If I had a car, I would drive there. |
| 與過去事實相反 | if＋過去完成式，would have＋p.p. | If I had left earlier, I would have caught the train. |

這些常稱為零、第一、第二、第三條件句，是常見教學模型；真實英文還可用 can、may、might、命令句或混合時間。不要只背編號就忽略語意。

```mermaid
flowchart TD
    A[條件與結果] --> B{談一般規則？}
    B -->|是| C[現在式配現在式]
    B -->|否| D{把未來當成現實可發生的條件？}
    D -->|是| E[if 現在式／結果 will 等]
    D -->|否| F{假想現在／未來，還是回看過去？}
    F -->|現在／未來假想| G[if 過去式／would 原形]
    F -->|過去| H[if had p.p.／would have p.p.]
```

表示一般未來條件時，if 子句通常用現在式，不寫 `If it will rain...`。但 will 在 if 子句中可有意願等其他意思，不能擴大成「if 後永遠沒有 will」。unless 表示「除非／如果不」，也要檢查否定是否讓意思反轉。[British Council：零、第一、第二條件句](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/conditionals-zero-first-second)

{% include grammar/intermediate-conditionals-practice.html %}

### 假設與願望：過去形式不一定指過去時間

`If I had more time now, I would help.` 談現在的假想，不是回憶過去有時間。`If I were you...` 是建議中常見的假設形式；非正式用法也可見 was，不能把所有假設中的 was 都判錯。

`I wish I had more free time.` 表示現在沒有那麼多時間；`I wish I had saved the file.` 表示對過去沒存檔感到遺憾。和 `I hope I can join you tomorrow.` 對未來抱希望的意思不同。

第三條件句的條件與結果都回看過去；混合條件句則可能把過去條件連到現在結果，如 `If I had taken that job, I would live in Taipei now.`。先標出兩部分的時間，再選形式。[British Council：第三與混合條件句](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/conditionals-third-mixed)

{% include grammar/intermediate-hypotheticals-practice.html %}

> **把條件和想法說給對方聽。** 試著分別說「如果他來」和「我不知道他是否會來」。前往[中級語塊實戰]({{ speaking }}#intermediate-training){:target="_blank" rel="noopener"}，練習用子句說明限制、提出備案。完成第 19 章後，回來繼續分詞形容詞。
{: .prompt-tip }

## 分詞形容詞：描述感受與引起感受的特質

| 形式 | 關注點 | 對照 |
| --- | --- | --- |
| bored／interested／frightened | 感受或受到影響的狀態 | I felt bored during the talk. |
| boring／interesting／frightening | 引起感受的特質 | The talk was boring. |

不能簡化成「人一定 -ed，物一定 -ing」：`Mina is interesting.` 描述 Mina 很有趣；`The dog was frightened.` 描述狗害怕。先問要表達感受，還是引起感受的特質。

`The movie is exciting.` 是 be＋形容詞，不因為 exciting 以 -ing 結尾就變成現在進行式；`Mina is watching a movie.` 才是 watching 表達正在進行的活動。[British Council：-ed 與 -ing 形容詞](https://learnenglish.britishcouncil.org/free-resources/grammar/a1-a2/adjectives-ending-ed-ing)

{% include grammar/intermediate-participle-adjectives-practice.html %}

## 多詞動詞：意思與受詞位置

動詞加上小品詞或介系詞後，常形成不能只靠逐字翻譯的搭配。學習時同時記意思、是否需要受詞，以及受詞放哪裡。

| 類型 | 名詞受詞 | 代名詞受詞 |
| --- | --- | --- |
| 可分開的用法 | turn off the light／turn the light off | turn **it** off |
| 可分開的用法 | look up the number／look the number up | look **it** up |
| 不分開的用法 | look after the dog | look after **it** |

可分開的這類結構使用代名詞時，放在動詞與小品詞中間，不寫 `turn off it`。但 `look after` 不拆開，也不寫 `look it after`。同一動詞可能有不同意思或搭配，要按該義項查字典。[British Council：多詞動詞與可分性](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/phrasal-verbs)

{% include grammar/intermediate-phrasal-verbs-practice.html %}

## 三組情境演練：把規則放回完整訊息

想先練口頭回應，可以到[中級生活與工作情境口說]({{ speaking }}#situations){:target="_blank" rel="noopener"}。試著把其中一段錄音整理成下面的短文。

以下是原創練習情境。先自己寫或口說，再開啟參考答案；可用不同字詞，只要時態、指涉與原意一致。這部分不是唯一標準作文，也不計入自動評分。

### 情境一：自我介紹與目前安排

> Hi, I'm Mina. I work as a designer in Taichung. My team usually meets on Mondays. This week, we are preparing a new website. I've worked here since 2023, and I enjoy learning from my colleagues.

介紹分別用了身分、習慣、暫時活動、持續到現在的工作經驗與動詞搭配，而不是整段都選同一時態。

**練習 A：** 把工作換成你自己的職業或學習身分，寫四句，至少包含一個現在簡單式、一個現在進行式。不要公開不想分享的個人資料。

<details><summary>參考答案與自評重點</summary>
<p>I'm a student. I study English after dinner. This week, I'm reviewing relative clauses. I enjoy practising with short examples.</p>
<p>自評：身分用 be；習慣用現在簡單式；本週暫時活動用進行式；enjoy 後接 V-ing。美式 practising 拼作 practicing，兩者皆可。</p>
</details>

**練習 B：** 將 `I've worked here since 2023.` 改成「我在那家公司工作了兩年，但現在已離職」。

<details><summary>參考答案與解析</summary>
<p>I worked at that company for two years, but I don't work there now.</p>
<p>這段工作已放進結束的過去期間，採過去式；for 表示長度，不是看到 for 就一定要用現在完成式。</p>
</details>

### 情境二：行程敘事與先後關係

> Last Saturday, Leo and I took an early train to Tainan. While we were waiting at the station, it started to rain. Luckily, we had packed our umbrellas before leaving home. If it rains on our next trip, we'll visit an indoor museum instead.

敘事用過去式推進事件、過去進行式提供背景、過去完成式回看較早準備，最後切換到下次可能發生的條件。

**練習 A：** 改寫「我到餐廳時，朋友已經點餐了」，並說明兩個動作的先後。

<details><summary>參考答案與解析</summary>
<p>When I arrived at the restaurant, my friend had already ordered.</p>
<p>朋友先點餐，我後抵達。had ordered 連到 arrived 這個過去參照點；不是因為字面有 already 就不看時間框架。</p>
</details>

**練習 B：** 把行程最後一句改成「如果我們昨天早點出發，就會趕上那班車」，語境是實際沒趕上。

<details><summary>參考答案與解析</summary>
<p>If we had left earlier yesterday, we would have caught that train.</p>
<p>兩部分都回看已結束的過去，以第三條件句表達與事實相反的假想。不能只改成 If we leave，否則時間與意思都不同。</p>
</details>

### 情境三：工作郵件中的進度、請求與被動

> Subject: Updated schedule<br>
> Hi Mina,<br>
> I have attached the updated schedule. The meeting has been moved to Thursday. Could you tell me whether you can attend? If you have any questions, please let me know. I look forward to hearing from you.<br>
> Best,<br>
> Leo

`have attached` 交代目前可取得的附件，`has been moved` 強調會議安排的改變；Could you tell me 後面的子句維持陳述語序，look forward to 後的 hearing 是 V-ing。

**練習 A：** 修改錯句：`Could you tell me when does the meeting start?`

<details><summary>參考答案與解析</summary>
<p>Could you tell me when the meeting starts?</p>
<p>外層已是問句，內層 when the meeting starts 不再用 does 倒裝；starts 仍須配合單數主詞。</p>
</details>

**練習 B：** 用被動語態通知「發票已寄出」，並寫一句禮貌請求對方確認收件。

<details><summary>參考答案與解析</summary>
<p>The invoice has been sent. Could you confirm that you have received it?</p>
<p>has been sent 是現在完成被動式；confirm that 後面是完整內容。也可用其他合適請求，但應清楚說明要確認哪一份文件。</p>
</details>

## 常見問題與自我檢查

### 1. 沒有明顯動作，就一定用 be 嗎？

不一定。know、like、need、own 都能作一般動詞表達狀態。先找英文動詞本身；`I know.` 不需要變成 `I am know.`，`I am happy.` 則以 be 連接形容詞。

### 2. 為什麼 Does she work 不是 works？

does 已承擔第三人稱單數的變化，主要動詞回原形。過去問句的 did 也一樣：`Did she go?`，不是 `Did she went?`。

### 3. 所有 WH 問句都要倒裝嗎？

不是。中性的肯定主詞問句如 `Who called?` 不另加 do；受詞問句 `Who did Mina call?` 不同。嵌入另一句的間接問句又採陳述語序，如 `Do you know where Mina works?`。

### 4. its 能像 mine 一樣單獨放句尾嗎？

一般學習先避免，使用 `its＋名詞`，如 its cover；若要表示歸屬，可改用 the dog's 等明確名詞形式。its own 等結構另看語境，不用罕見用法推成普通規則；it's 則是縮寫。

### 5. 名詞可數或不可數，是永遠固定的嗎？

要按意思判斷。paper 作材料與 a paper 作論文不同；work 作工作量與 a work of art 不同。先確定想說的是材料、份數、品種還是作品，再查該義項與搭配。

### 6. some 只能肯定，any 只能否定或問句嗎？

這是入門常見傾向，不是完整限制。邀請可說 `Would you like some tea?`；自由選擇可說 `Choose any seat.`。題目需要語境，不能只看問號。

### 7. 如何知道動詞要不要雙寫最後一個子音？

先確認是過去式或 -ing 的哪個拼字規則，再看短母音、字尾及重音。stop → stopped、prefer → preferred；visit → visited。不是外觀看到 CVC 就全部雙寫，遇到字典與英美變體應個別確認。

### 8. 看到 now、yesterday、since 就能直接選答案嗎？

它們能提供線索，但仍要確認整句時間與意思。`I know the answer now.` 不用進行式；since 也可能出現在過去完成式或表示原因的句子中。線索不能取代句型判斷。

### 9. 現在完成式就是「已經做完」嗎？

它也能描述經驗與持續狀態，如 `I've known Mina for years.`。核心是連到現在的參照；若談某個已結束的過去時間，通常改用過去式。

### 10. to 後面不是永遠接原形嗎？

不定詞標記 to 後接原形，但介系詞 to 後若接動詞，通常使用 V-ing：`look forward to meeting`、`be used to working`。先辨認結構，再選動詞形式。

### 11. mustn't 與 don't have to 都是「不用」嗎？

mustn't 是禁止，don't have to 是沒有必要。`You mustn't enter.` 與 `You don't have to enter.` 對行為的要求不同，尤其在安全或工作指示中要寫清楚。

### 12. 人一定 bored，東西一定 boring 嗎？

要看表達哪個意思。`She is boring.` 表示她讓人感到無趣；`She is bored.` 表示她覺得無聊。動物也能 frightened，不能用人或物直接代替語意判斷。

### 13. 為什麼有些題目接受不只一個答案？

英文可能有地區、語體或語意上合理的變體，如限定關係子句的 who／that，或可分多詞動詞的名詞受詞位置。要分清楚「文法可接受」與「是否符合題目指定意思」，不把偏好當成普遍禁令。

### 14. 英式、美式、音標與電腦發音不一致怎麼辦？

先確認播放的語音與字典口音標示。拼字、詞形與發音都可能有合理變體；本篇以理解與一致使用為目標。瀏覽器語音是練習工具，不能取代實際聆聽多種口音，也不代表某個地區只有一種標準聲音。

### 15. 做完選擇題，如何確認真的會用？

把題目改主詞、改時間、改否定或改問句，再寫一段自己的訊息。能解釋變化、保留意思，並完成前面的自介、行程與郵件，才比只記住某題答案更接近實際使用。

用[每日造句與口說訓練]({{ speaking }}#daily-practice){:target="_blank" rel="noopener"}抽一個新情境，先說再看例答。下次把曾經用過提示的題目挑出來重練。

## 參考資料與後續學習

本文例句、情境與新題為教學改寫；規則與變體對照以下原出版者資料。學習層級是閱讀順序，不代表完成本文就取得特定 CEFR 或考試分數。

- [Cambridge English Grammar Today：文法索引](https://dictionary.cambridge.org/grammar/british-grammar/)
- [British Council LearnEnglish：A1–A2 文法](https://learnenglish.britishcouncil.org/free-resources/grammar/a1-a2)
- [British Council LearnEnglish：B1–B2 文法](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2)
- [Cambridge：所有格形式](https://dictionary.cambridge.org/grammar/british-grammar/pronouns-possessive-my-mine-your-yours-etc)
- [British Council：現在完成式](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/present-perfect)
- [British Council：過去完成式](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/past-perfect)
- [British Council：被動語態](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/passives)
- [British Council：關係子句](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/relative-clauses-defining-relative-clauses)
- [Cambridge：that 子句](https://dictionary.cambridge.org/grammar/british-grammar/that-clauses)
- [Cambridge：轉述問題](https://dictionary.cambridge.org/grammar/british-grammar/indirect-speech-reporting-questions)
- [British Council：條件句](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/conditionals-zero-first-second)
- [British Council：第三與混合條件句](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/conditionals-third-mixed)
- [British Council：動詞形式與意思差異](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/verbs-followed-ing-or-infinitive-change-meaning)
- [British Council：分詞形容詞](https://learnenglish.britishcouncil.org/free-resources/grammar/a1-a2/adjectives-ending-ed-ing)
- [British Council：多詞動詞](https://learnenglish.britishcouncil.org/free-resources/grammar/b1-b2/phrasal-verbs)
