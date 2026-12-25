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

RegressionTests は STA のコンソール実行形式。各コマンドの終了コードが 0 であることを確認する。Isolation.cs が一時領域に実行環境を複製し、子プロセスで架空データとテスト用の設定を使う。SDK 10.0.300 で警告・エラーともに 0、381 件合格（従来 373 件、編集作業ファイルの復元・保全 8 件）。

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

## 3. 保存データの境界条件

[架空例](examples/trial.json) を使う。手順 1 の SaveValidationTests.cs は ProjectStore、隔離した GUI の読み込み、別プロセスの MCP 読み取り・更新を検査する。正式版と編集版の片方だけが不正なケースを入れ替えて試す。GUI では復元の選択にかかわらず読み込みに失敗し、開いていたプロジェクトと両ファイルの内容を維持する。

[スキーマ](save_data.schema.json) の単体検査は PowerShell 7.5 以上で別途実行する。日時の文字列を変換せずに検査するために `-DateKind String` を使用する。PowerShell 7.7 で 13 件合格。

~~~powershell
& .\RegressionTests\SaveSchema.Tests.ps1
~~~

| 先頭ノードまたはその進捗記録の条件 | スキーマとアプリの期待結果 |
| --- | --- |
| ノードの `type` が `UnexpectedNode` | 拒否 |
| `verified-at` が `2024-03-04T01:00:00` または時差が +15:00 | 拒否 |
| 全角空白とタブだけの根拠、25% で空の残件 | 拒否 |
| 未知のキー、残件キーの欠落、配列の中の null 記録 | 拒否 |
| Z または +09:00 付きの検証日時、記録元がない旧記録 | 受理 |
| 100% で空の残件、記録元や履歴自体が null | 受理 |

MCP の record_progress も同じ日時検査を通る。予定のローカル日時には適用しない。スキーマだけでは現在時刻との比較、参照先、依存の循環などを保証できない。format の検査範囲もツールに依存するため、[保存仕様](save_data.md) とアプリでの確認を併用する。

## 4. 実画面の受入項目

自動回帰では実ウィンドウでのクリック、フォーカス、描画やスクロールの体感は確認できない。実画面ではテスト用の実行ファイルと架空ファイルを隔離して使う。確認時は対象コミット・画面倍率・結果を記録する。

- [ ] [初回ガイド](../README.md) の手順でポートをドラッグ接続し、Undo/Redo で依存とガントの予定が戻る。
- [ ] チーム設定で稼働時間と休日を変え、中断期間をまたぐ予定がガントに反映される。
- [ ] 観測所のコピーで全プロジェクトを検索し、未記録と 0% を切り替える。絞り込みで消えた対象から別 ID へ勝手に記録されない。
- [ ] 狭幅・高 DPI・明暗テーマで一覧をスクロールし、キーボードで検索から記録・取消まで進める。入力途中で終了を取り消すと文章が残る。
- [ ] [ローカル MCP](mcp.md) から別タスクに追記し、外部通知から差分を開く。保留で画面は変わらず、明示取り込みで画面の編集と追記が残る。図の倍率・表示位置、ガントの左端、選択を確認する。
- [ ] [共同編集](collaboration.md) の各選択肢を別のコピーで試す。上書き警告、対象外変更がある場合の取り込み拒否、プレビュー中に再更新した場合の中止を確認する。
- [ ] 自動保存後に正式版が変わらないこと、作業再開時の編集版選択、明示保存後の再読込とバックアップを確認する。

### 実画面で確認した範囲（2026-12-25）

Windows の独立した一時ディレクトリへ Release ビルドと架空ファイルを複製し、実際のウィンドウ（観測画像 1266 × 714 px、OS の DPI は変更・確認していない）で操作した。対象は fa796ec と文字色修正 21e438b。実際の作業ファイルおよび他アプリケーションは操作しない。

| 操作 | 結果 |
| --- | --- |
| タスク 2 件を追加し、出力→入力をドラッグ接続、Undo/Redo | 線の消滅と復元、Ready/Pending の変化を確認。予定日時がないため日程の再計算は未確認 |
| 進捗 60%、根拠、残件をフォームで入力して登録 | 詳細と一覧に GUI 記録として表示。残件の部分一致検索で該当タスクのみ表示 |
| 観測所 A/B の全プロジェクト検索、確認状況フィルター | 未記録 B と 0% A を個別に表示。選択対象が消えたときは記録・移動ボタンが無効 |
| 人間側のタスク名を編集し、別プロセスの MCP で別タスクに 35% を追記 | 外部更新ダイアログで独立した追記 1、競合 0。明示取り込み後、タスク名・選択・依存図の表示位置を保持。GUI 60% と MCP 35% を一覧および保存ファイルで確認 |
| 正式保存、バックアップ、別の実行コピーで再読込 | MCP 追記時は正式版ハッシュ不変。GUI から明示保存後、元の正式版とバックアップの SHA-256 が一致、再読込で双方の記録と依存線を確認 |
| ダーク／ライトの進捗欄 | fa796ec で暗い背景上に黒文字となる不具合を再現。21e438b で共通テーマリソースによる修正を確認。未記録案内・記録本文の可読性が回復 |
| 未確定 70% の入力中に終了→取消、入力を保持して戻る→再表示 | 未確定値を保持。取消後、既存の 60% 記録を維持 |
| ガント切替、行選択 | 対象タスク情報との連動を確認。日程のあるデータ、Shift＋ホイールの横スクロール、縦スクロールは未確認 |

以下は実ウィンドウでの追加検証を残す。チーム設定・休日・中断による日程反映、狭幅／高 DPI とキーボード操作一式、ガントのスクロール・予定バー、保留・上書き・拒否・プレビュー中の再更新を含む各競合選択肢、編集版復元の選択。これらは自動試験の合格と実画面の合格を区別する。またライトテーマでガント警告文字の低コントラストを確認した。既定色の修正は下記の自動回帰で確認し、実画面での再確認は残す。
### 既定テーマの警告文字色（2026-12-25）

新規展開される Light テーマと組み込みフォールバックのガント・ステータスバー警告文字を #FF805400 に変更した。ガント通常行でのコントラスト比は 1.97 → 6.59、選択行は 1.62 → 5.40、ステータスバーは 1.67 → 5.59。両既定テーマの該当 3 組がすべて 4.5 以上になることを WPF リソースから検証した。利用者が既に展開または編集したテーマファイルは従来どおり上書きしない。個別の既存 Light テーマを変更する場合はテーマの編集で、ガント・ステータスバーの警告文字色を変更する。実画面での修正後の目視は未実施。
### ガント時間軸と予定バーの自動検証（2026-12-26）

過去の完了タスクだけのプロジェクトで現在日が時間軸から欠落し、現在日へ戻れないことを回帰試験で再現した。現在日を時間軸に含めるよう修正し、表示幅 144、45 日前に完了したタスクでも現在日の全列が表示可能になることを確認した。1 分タスクの実時間幅は 1 日幅 72 で 0.05、2 倍拡大で 0.1。可視バーの最小幅 1 と分離し、隣接タスクの依存線端点が同一時刻に一致することを確認した。拡縮時の基準座標、参加期間外・特別休日の各 1 日の表示区間（1 日幅 50）、見積時間に対応する実時間幅も固定期待値で確認した。これらは ViewModel の自動検証であり、実ウィンドウのホイール操作、描画と視認性は未確認である。

### ガントの狭幅レイアウトとスクロール（2026-12-26）

従来の 3 列固定フィルタではガント領域幅 620 DIP で操作が領域外になった。フィルタの折り返し、選択済みメンバーの独立した横スクロール、ガントの横・縦スクロールバーと「今日へ」を追加した。架空 20 タスク、実 XAML のオフスクリーン測定で 620 / 940 DIP、フィルタ追加ボタンの収まり、時間ヘッダー・行ヘッダー・本体の幅と高さの対応、双方向スクロール位置、ヘッダーと本体の移動座標、現在日への移動時に縦位置を維持することを確認した。12 メンバー中 8 名の絞り込みと特定 1 名のみの解除、スクロール可能なリスト幅も確認した。双方のスクロールバーと現在日コマンドのフォーカス設定・バインドは確認済みだが、実ウィンドウのキーボード入力、つまみのドラッグ、ホイール操作、高 DPI は未確認。

### 編集作業ファイルの復元（2026-12-26）

編集版を指定した場合に正式版と編集版の更新日時を同じパスから表示してしまう問題を修正した。正式版・編集版の情報と版番号を同じ読取トランザクションで取得し、復元しない選択では編集版が上書きされることを明示してキャンセルを既定とした。編集版消失時、復元要求が正式版の読み込みにすり替わる従来の挙動を回帰で再現して修正した。確認後の版変更、編集版だけが存在する場合、編集版なしの読取、明示した復元・正式版選択を架空ファイルの内容と画面の参照で検証。復元時も画面切替前に版を照合する。実ウィンドウでのダイアログ操作は未確認。
