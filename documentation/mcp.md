# ローカル MCP 接続

## 最初のプロジェクトを用意する

配布版では .NET 10 Desktop Runtime (x64) を導入して GUI を起動し、展開先の mcp/SchedulerMcp.exe を MCP クライアントに指定します。ソースからビルドする場合は Windows と .NET 10 SDK を使用し、リポジトリのルートで次を実行します。

```powershell
dotnet build WcmScheduler.sln -c Release
dotnet run --project RegressionTests -c Release --no-build
.\MainApplication\bin\Release\net10.0-windows\MainApplication.exe
```

GUI を起動せずに確認する場合は [読み取り専用の接続確認](acceptance.md) を使えます。更新を試す場合は [架空データ](examples/trial.json) を空の作業フォルダーにコピーし、次の手順の 2 からコピー先を指定してください。

1. 「チーム内プロジェクト」でプロジェクト名を設定し、「ファイル」から「名前を付けて保存」を選びます。ここでは架空の例として `C:\Schedules\trial.json` に保存します。
2. MCPクライアントのローカルサーバー設定に次の内容を追加します。実行ファイルと正式ファイルの絶対パスを環境に合わせてください。起動引数は既存の正式な `.json` ファイルの絶対パス1個です。`.edit.json` は指定できません。設定の外枠はクライアントによって異なります。
3. クライアントを起動し、まず `list_projects` を呼びます。既存の編集作業ファイルがある場合は利用者に内容と使用可否を確認してから更新してください。

```json
{
  "mcpServers": {
    "wcm-scheduler": {
      "command": "C:\\Git\\WcmScheduler\\SchedulerMcp\\bin\\Release\\net10.0\\SchedulerMcp.exe",
      "args": ["C:\\Schedules\\trial.json"]
    }
  }
}
```

通信は標準入出力の UTF-8 JSON-RPC 2.0 です。メッセージごとに改行します。ネットワーク待受、リポジトリの自動走査、他のアプリへの設定の自動登録は行いません。クライアントは起動時に指定した作業領域を読み書きできるため、信頼できるクライアントだけを接続してください。

## 8つのツール

読み取り専用は `list_projects`、`list_tasks`、`search_tasks` です。ほかの5つは編集版を更新します。

| ツール | 引数と結果 |
| --- | --- |
| list_projects | 引数なし。プロジェクト別の状態件数・直近の検証、メンバー、編集中かどうか、revision を取得 |
| list_tasks | projectId を指定。タスクID、状態、担当者、協力者、前段ID、日時、見積分、最新の検証結果と履歴、作業イベントおよび履歴を取得 |
| search_tasks | 読み取り専用。全体または指定プロジェクトで検索し、最新の進捗・予定状態・対象IDをページ単位で取得 |
| add_project | projectId と name で登録 |
| add_task | projectId、taskId、name で登録 |
| update_task | projectId、taskId に加えて name、assignee、estimate、start、end、predecessors のうち変更する項目を指定 |
| record_progress | projectId、taskId、entryId、percent、verifiedAt、evidence、remaining で検証履歴を追加 |
| record_work_event | projectId、taskId、entryId、actor、state、occurredAt、evidence、remaining、任意のreferenceで観測した作業イベントを追加。検証率・予定状態には影響しない |

更新には直近の読み取りまたは更新結果の `revision` も必要です。プロジェクト・タスク・履歴には呼び出し元で生成した別々のUUIDを使用します。同じ対象には同じIDを再利用します。名前は識別子ではありません。estimate は分、assignee はメンバーID、日時は秒とUTCオフセットを含む ISO 8601（例 `2025-01-15T10:30:00+09:00`）を指定します。日時・担当・見積は null で解除できます。predecessors は同じプロジェクト内の前段タスクID全件で置換します。空配列で全解除、省略で維持します。

### プロジェクト横断の比較

`list_projects` の各要素で、`total`（総数）、`done`（完了）、`inProgress`（進行中）、`pending`（保留）、`ready`（着手可）を比較します。`verifiedTasks` は検証記録のあるタスク数です。`latestVerification` は直近に検証したタスクの `taskId`、`taskName`、`percent`、`verifiedAt`、`remaining` を返します。未記録なら null です。percent はそのタスクの値で、プロジェクト全体の達成率ではありません。

GUIの「進捗一覧」で同じ内容を確認できます。上段でプロジェクトを選ぶと、下段に `list_tasks` に対応する各タスクの状態と検証記録が表示されます。

### タスク検索

`tools/call` の params 例

```json
{"name":"search_tasks","arguments":{"query":"再試験","verification":"Partial","status":"InProgress","pageSize":25}}
```

- 条件はANDで適用する。省略した条件はすべてを対象とする。`projectId` は1プロジェクトに限定するUUID。`query` はプロジェクト名・タスク名・両ID・最新の検証根拠・残件または作業イベントの作業者・状態・根拠・残件・参照に対する大文字小文字を区別しない部分一致。過去の履歴は検索しない。
- `verification` は `Unrecorded`（未記録）、`Partial`（記録あり0～99%）、`Verified`（100%）。`status` は予定から算出した `Ready`、`InProgress`、`Pending`、`Done`。予定が完了でも検証が未記録のことがある。
- `page` は1始まり。`pageSize` は1～100で既定50。結果は保存されたプロジェクト順・タスク順で、`total` は一致件数、`tasks` は該当ページ。最新の検証記録がなければ `progress` は null。作業イベントがあれば `workEvent`、なければ null。各履歴は `list_tasks` で取得する。
- 次のページは条件とページサイズを変えず、`page` に `nextPage`、`revision` と `asOf` に最初の応答値を渡す。`asOf` は予定状態の判定日時（オフセット付き）で、過去の保存版を取得する機能ではない。`nextPage` が null なら終了。更新によって revision が変わると拒否されるため1ページ目から再検索する。

### 通信例

[架空データでの疎通確認](acceptance.md) も利用できます。以下は1行1メッセージです。クライアントは `initialize` の応答を受けて `notifications/initialized` を送ります。通知には応答がありません。

```jsonl
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"trial","version":"1"}}}
{"jsonrpc":"2.0","method":"notifications/initialized"}
{"jsonrpc":"2.0","id":2,"method":"tools/list"}
{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"list_projects","arguments":{}}}
```

`tools/list` は `result.tools` に8件を返します。`tools/call` は `result.isError` が false のとき、`result.content[0].text` に結果のJSON文字列を返します。下の例は架空の検証記録です。各IDと revision を実際の値に置き換え、検証した内容だけを記録します。

```json
{
  "name": "record_progress",
  "arguments": {
    "revision": "<直前の revision>",
    "projectId": "<対象プロジェクトのUUID>",
    "taskId": "<対象タスクのUUID>",
    "entryId": "<この検証記録のUUID>",
    "percent": 60,
    "verifiedAt": "2025-01-15T10:30:00+09:00",
    "evidence": "試験用ビルドで校正テスト3件が成功",
    "remaining": "温度変化後に再測定する"
  }
}
```

上記を `tools/call` の params に指定します。検証日時は必ずオフセット付きで過去または現在にします。根拠にコミットID、実行したテスト、結果などを記録します。100%未満では残件が必須です。サーバーは形式を検証します。テストの実行やコミットの存在確認は記録者が行います。進捗率は確認した達成度であり、従来のタスク状態と完了件数は引き続き終了日時などから算出します。

### 作業イベント（観測記録）

`record_work_event` は作業開始、更新、待機、再開、完了、失敗という観測結果を記録するためのツールで、検証達成率や予定開始・終了時刻、従って予定状態も変更しません。完了イベントを記録してもタスクの検証済み達成率は変わりません。

```json
{
  "name": "record_work_event",
  "arguments": {
    "revision": "<直前の revision>",
    "projectId": "<プロジェクト UUID>",
    "taskId": "<タスク UUID>",
    "entryId": "<この作業イベントの UUID>",
    "actor": "Codex",
    "state": "Started",
    "occurredAt": "2026-01-15T10:30:00+09:00",
    "evidence": "開発チャットを開始した",
    "remaining": "RTLの固定期待値を検証する",
    "reference": "local branch feature/example"
  }
}
```

- state は Started、Updated、Waiting、Resumed、Completed、Failed のいずれか。actor は申告ラベルであり身元の認証ではありません。source はサーバーが MCP を付与し、記録経路を表します。
- 参照は省略または null を指定可能な非空文字列です。自動で開く・実行することはありません。Completed 以外は残件が非空である必要があります。日時は記録者が申告する、オフセット付きの過去または現在です。サーバーが実行時刻・根拠の真偽を証明するものではありません。
- `list_tasks` の `workHistory` は保存順の観測記録、`workEvent` は最も新しい観測日時の記録（同時刻は先に保存した項目）です。どちらも未記録なら null。検証履歴・予定状態とは独立しています。`search_tasks` では最新イベントの `workEvent` だけ返します。
- 同一ID・同一内容かつ同一オフセットの再送は既存記録を変更しません。違う内容や他のタスク・履歴とのID衝突は拒否します。旧版の作業イベントを知らない読取器は新項目を拒否するため、GUIとMCPを同時に更新してください。

## GUI への反映と競合

- MCP は正式ファイルと編集作業ファイルを検証し、更新結果を `trial.edit.json` にだけ書き込みます。起動中のGUIでは外部更新の差分を確認して「外部の記録を取り込む」または「外部版を採用」を選び、タスクを選択して「検証済み進捗・次の作業」や「作業イベント（検証率とは別）」を確認し、「保存」で正式ファイルに反映します。GUIを後から開く場合は編集作業ファイルを復元します。
- 「保留」が既定です。自動保存も止まり、「保存」で再確認できます。「外部版を採用」は画面全体と旧Undo/Redo履歴を置き換えます。「画面で上書き…」は再確認の後、外部の編集版全体を上書きします。
- 「外部の記録を取り込む」は、外部の変更が既存タスクへの追記だけで、対象と基準履歴が一致し、同一IDの内容や追記順に矛盾がない場合に使えます。画面側の編集を保持して編集版だけを書き換え、旧Undo/Redo履歴をリセットします。汎用マージはありません。[競合例](collaboration.md) を参照してください。
- `isError: true`、応答切断、競合時は一覧を再取得し、IDと内容を照合します。古い revision を使った更新は拒否されます。反映済みであれば再送不要です。未反映なら最新の revision と元のIDで再試行します。同じID・内容の追加は重複しません。
- 不正なJSON、必須項目の欠落、未知の項目、参照切れ、循環依存などがあれば更新を止めます。両方のファイルを保全し、保存仕様と照合してください。進捗履歴を維持するため旧版アプリでの再保存は避けてください。

### 記録経路と再送

`list_tasks` の progress と history 内の `source` は登録経路です。GUIからは `GUI`、MCPからはサーバーが `MCP` を付けます。`record_progress` の引数として source を渡すと拒否されます。経路は記録者の身元を証明しません。旧版で作成した経路不明の記録は source を省略します。最新の revision で旧記録と同じ entryId と同内容を再送しても書き換えず、内容が異なれば拒否します。
