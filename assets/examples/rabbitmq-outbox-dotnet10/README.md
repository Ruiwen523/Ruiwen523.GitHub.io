# .NET 10 × RabbitMQ 訂單通知與 SQL Server Outbox

訂單 API 在一筆 SQL Server 交易中保存訂單與待發事件。Outbox Worker 發布至 RabbitMQ，通知 Worker 提交去重與通知紀錄後才 ACK。樣本的通知為 SQL Server 資料列，方便驗證一次有效通知。

## 啟動範例

準備可執行 Linux x64 容器的 Docker Engine、Docker Compose 與 PowerShell 7。在 `compose.yaml` 所在目錄輸入兩組獨立的演練密碼。SQL Server 請使用符合複雜度政策的密碼。

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host -Prompt '輸入 SQL Server 演練密碼' -MaskInput
$env:RABBITMQ_PASSWORD = Read-Host -Prompt '輸入 RabbitMQ 演練密碼' -MaskInput
docker compose up -d --build --wait --wait-timeout 120
docker compose ps
```

訂單 API 使用 `http://127.0.0.1:5111`，RabbitMQ Management 使用 `http://127.0.0.1:15673`。Management 的示範帳號為 `lab`，密碼使用上面輸入的 RabbitMQ 密碼。SQL Server 和 AMQP 入口供容器網路使用。範例僅用合成的訂單、事件 ID 與通知紀錄。

## 手動建立訂單

```powershell
$base = 'http://127.0.0.1:5111'
$order = Invoke-RestMethod -Uri "$base/orders" -Method Post -ContentType application/json -Body '{"scenario":"normal"}'
Invoke-RestMethod "$base/orders/$($order.orderId)"
```

正常時，查詢結果會逐步更新為 `outboxStatus = Sent`、`deliveries = 1`、`notifications = 1`。其他演練情境分別為 `duplicate`、`transient`、`permanent`。

## 跑完驗收

```powershell
pwsh -NoProfile -File ./Test-OrderFlow.ps1
```

腳本會在這個 Compose 專案停止並重新啟動 RabbitMQ，檢查中斷期間訂單仍能保存、恢復後補送。它也會驗證同一事件重複投遞、TTL 重試，以及到達 `orders.notify.dlq` 的實際事件。驗收期間請讓這套環境專供測試使用。

驗收結束可用 `docker compose down`。具名 volume 會保存本次練習資料，重啟時沿用初始化的密碼。分享畫面時使用 `docker compose ps` 與驗收輸出，保留環境變數的私密性。
