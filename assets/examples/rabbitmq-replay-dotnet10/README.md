# .NET 10 × RabbitMQ 死信重放與多 AP 範例

以 SQL Server 保存訂單、Outbox 派送工作、死信和通知。先在一組 API、發布端與消費端跑完歸檔、修復與重放，再用 Compose 的 `multi` profile 加入 B 組。

## 啟動單一執行個體

需要 Docker Engine 的 Linux x64 容器、Docker Compose 與 PowerShell 7.2 以上。在 `compose.yaml` 所在的目錄輸入本機演練密碼。SQL Server 使用 Developer 映像，SQL Server 與 RabbitMQ 的連線都在 Compose 網路內。

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host -Prompt '輸入 SQL Server 演練密碼' -MaskInput
$env:RABBITMQ_PASSWORD = Read-Host -Prompt '輸入 RabbitMQ 演練密碼' -MaskInput
docker compose up -d --build --wait --wait-timeout 120
docker compose ps
```

| 服務 | 本機入口或用途 |
| --- | --- |
| `order-api-a` | `http://127.0.0.1:5121` |
| `outbox-a`、`consumer-a` | 發布和處理同一事件。 |
| `archive-worker` | 死信寫入 SQL Server 後才 ACK。 |
| `order-api-b`、`outbox-b`、`consumer-b` | `multi` profile 啟用。API B 為 `http://127.0.0.1:5122`。 |

## 送單與重放

```powershell
$api = 'http://127.0.0.1:5121'
$headers = @{ 'Idempotency-Key' = [guid]::NewGuid().ToString('D') }
$order = Invoke-RestMethod -Uri "$api/orders" -Method Post -Headers $headers `
  -ContentType 'application/json' -Body '{"scenario":"missing-template"}'
Invoke-RestMethod "$api/orders/$($order.orderId)"
```

等待 `deadLetters = 1`、`failureReason = template_missing` 後修復範例的範本狀態，再提交重放要求。

```powershell
Invoke-RestMethod "$api/ops/orders/$($order.orderId)/repair" -Method Post
$replay = @{ replayId = [guid]::NewGuid().ToString('D') } | ConvertTo-Json -Compress
Invoke-RestMethod "$api/ops/dead-letters/$($order.eventId)/replays" -Method Post `
  -ContentType 'application/json' -Body $replay
Invoke-RestMethod "$api/orders/$($order.orderId)"
```

處理完成時應可看到 `replayDispatches = 1`、`replayStatus = Sent`、`notifications = 1`。重送同一份 `$replay` 可核對原本的 `replayId`。

## 驗收單一執行個體與多 AP

```powershell
pwsh -NoProfile -File ./Test-ReplayFlow.ps1
```

從基本配置啟動後執行腳本。它先驗證歸檔、修復與重放，再啟用 `multi` profile。後續會從 A、B 競爭提交訂單和重放，並在可觀察的故障點強制停止演練 Worker 檢查接手。讓該 Compose 專案專供驗收使用，保留原本的密碼環境變數。

停止服務時使用 `docker compose --profile multi down`。具名 volume 保存 SQL Server 與 RabbitMQ 的演練資料，再次啟動同一個專案時沿用原密碼。範例中的修復、重放和故障點端點供本機演練。
