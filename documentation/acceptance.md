# Release 版の受入確認

## 1. クリーンな状態からの自動回帰

Windows、.NET 10 SDK、PowerShell 7 を使う。空の出力先から確認するには新しい作業ツリーを用意し、ルートで実行する。GUI の起動や MCP クライアントへの登録は不要。

~~~powershell
dotnet restore WcmScheduler.sln
if ($LASTEXITCODE -ne 0) { throw "restore failed" }
dotnet build WcmScheduler.sln -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw "build failed" }
dotnet run --project RegressionTests -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw "tests failed" }
~~~

RegressionTests は STA のコンソール実行形式。各コマンドの終了コードが 0 であることを確認する。Isolation.cs が一時領域に実行環境を複製し、子プロセスで架空データとテスト用の設定を使う。基準版 `70ead92` では SDK 10.0.300 で警告・エラーともに 0、306 件合格。

| 自動確認の範囲 | RegressionTests 内の主な確認先 |
| --- | --- |
| 依存・日程、保存・再読込、正式版と編集版の競合 | Program.cs、BoundaryTests.cs、ConcurrentFormalTests.cs |
| 進捗入力、未確定入力の保護、Undo/Redo | EntryTests.cs、EntryTransitionTests.cs |
| 3者比較、参照・順序の競合、追記取り込みの成否 | PreviewTests.cs、OrderAndReferenceTests.cs、ProgressImportTests.cs |
| 画面の選択復元、オフスクリーンの WPF レイアウトとコマンド | NavigationTests.cs、PresentationTests.cs |
| 別プロセスの stdio、1,000 件の検索、GUI と MCP の照合 | McpTests.cs、TaskSearchTests.cs |

## 2. 読み取り専用の接続確認

ビルド後に同じ場所で実行する。[架空の観測所 A・B](examples/trial.json) に同名の「検査」がある。A は検証済み 0%、B は未記録。[送信例](examples/read-only.jsonl) は初期化、初期化完了通知、ツール一覧、プロジェクト一覧、記録あり 100% 未満の検索の順。通知には応答がない。7 ツール、2 プロジェクト、A の 1 件だけが返り、版とファイルが変化しなければ合格。

~~~powershell
$server = '.\SchedulerMcp\bin\Release\net10.0\SchedulerMcp.exe'
$trial = (Resolve-Path '.\documentation\examples\trial.json').Path
$requests = '.\documentation\examples\read-only.jsonl'
$before = (Get-FileHash $trial).Hash
$draft = [IO.Path]::ChangeExtension($trial, 'edit.json')
if (Test-Path $draft) { throw 'Use a clean copy of the example' }
$replies = @(Get-Content $requests -Encoding utf8 | & $server $trial |
    ForEach-Object { $_ | ConvertFrom-Json })
if ($LASTEXITCODE -ne 0 -or ($replies.id -join ',') -ne '1,2,3,4' -or
    $replies[1].result.tools.Count -ne 7 -or
    $replies[2].result.isError -ne $false -or $replies[3].result.isError -ne $false) {
    throw 'MCP request failed'
}
$workspace = $replies[2].result.content[0].text | ConvertFrom-Json
$matches = $replies[3].result.content[0].text | ConvertFrom-Json
if ($workspace.projects.Count -ne 2 -or $matches.total -ne 1 -or
    $matches.tasks[0].taskId -ne 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa' -or
    $matches.tasks[0].progress.percent -ne 0 -or $matches.revision -ne $workspace.revision -or
    (Test-Path $draft) -or (Get-FileHash $trial).Hash -ne $before) {
    throw 'Unexpected result or file change'
}
'PASS read-only MCP sample'
~~~

## 3. 保存データ検査の境界

[スキーマ](save_data.schema.json) とアプリの検査は範囲が異なる。以下は基準版の実測で、推奨入力は [保存仕様](save_data.md) に従う。再現には毎回 trial.json を新しい一時フォルダーにコピーし、先頭プロジェクトの `task-editor.nodes[0]` で表の変更を一つだけ行う。記録はこのノードの `details.progress-history[0]` を指す。上の接続確認後、次のコマンドで各コピーの結果を見る。

~~~powershell
$copy = Read-Host '変更したコピーの絶対パス'
Get-Content $copy -Raw | Test-Json -SchemaFile .\documentation\save_data.schema.json
Get-Content $requests -Encoding utf8 | & $server $copy
~~~

| 変更 | PowerShell 7.7 の Test-Json | Release 版での読み込み |
| --- | --- | --- |
| ノードの `type` を `UnexpectedNode` にする | 拒否 | 一覧・検索とも成功。WorkspaceValidator はノード種別を制限していない |
| 記録の `verified-at` を `2024-03-04T01:00:00` にする | 通過 | 検索結果は検査環境で末尾が `+09:00`。保存データの読込時に環境の時差が補われる。MCP の record_progress ではオフセット省略を拒否する |
| 記録の `percent` を 25、`remaining` を空文字にする | 通過 | ProgressRules が拒否し、一覧・検索とも `Invalid progress evidence` |

先頭 2 件は入力経路による検査の差として残る。日時には必ず Z または時差を付ける。JSON Schema の format の扱いは検査ツールにも依存する。

## 4. 実画面の受入項目（未実施）

自動回帰では実ウィンドウでのクリック、フォーカス、描画やスクロールの体感は確認できない。承認後にテスト用環境で、操作ごとに新しい架空ファイルを使う。確認時は対象コミット・画面倍率・結果を記録する。

- [ ] [初回ガイド](../README.md) の手順でポートをドラッグ接続し、Undo/Redo で依存とガントの予定が戻る。
- [ ] チーム設定で稼働時間と休日を変え、中断期間をまたぐ予定がガントに反映される。
- [ ] 観測所のコピーで全プロジェクトを検索し、未記録と 0% を切り替える。絞り込みで消えた対象から別 ID へ勝手に記録されない。
- [ ] 狭幅・高 DPI・明暗テーマで一覧をスクロールし、キーボードで検索から記録・取消まで進める。入力途中で終了を取り消すと文章が残る。
- [ ] [ローカル MCP](mcp.md) から別タスクに追記し、外部通知から差分を開く。保留で画面は変わらず、明示取り込みで画面の編集と追記が残る。図の倍率・表示位置、ガントの左端、選択を確認する。
- [ ] [共同編集](collaboration.md) の各選択肢を別のコピーで試す。上書き警告、対象外変更がある場合の取り込み拒否、プレビュー中に再更新した場合の中止を確認する。
- [ ] 自動保存後に正式版が変わらないこと、作業再開時の編集版選択、明示保存後の再読込とバックアップを確認する。
