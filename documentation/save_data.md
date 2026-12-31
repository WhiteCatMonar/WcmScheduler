# 保存データ仕様

このドキュメントは、WcmScheduler の保存ファイルJSON構造について整理したものです。
JSONキーは kebab-case を基本とします。
JSONファイルは UTF-8 で保存します。
整形時のインデントは2スペースとし、日本語文字列は `\uXXXX` 形式へエスケープせず、そのまま保存します。

JSON Schema は以下に定義します。

- [保存データJSON Schema](save_data.schema.json)

## 概要

保存ファイルは、プロジェクト一覧、チームメンバー一覧、特別休日一覧を1つのJSONとして保持します。

チームメンバーはチーム全体のマスタ情報として `members` に保存します。
タスク編集データ、メンバー別のプロジェクト参加期間、メンバー別の日付単位作業可能時間は、プロジェクト固有の情報として `projects` の各要素に保存します。

## 編集作業ファイル

同じ場所にある `project.json`（正式版）、`project.edit.json`（編集版）、`project.backup.json`（直前の正式版）を区別します。GUI と [ローカル MCP](mcp.md) には正式版のパスを指定します。外部スクリプトで編集版を直接置換すると排他と版の検査が働きません。

| 操作 | 編集版 | 正式版 |
| --- | --- | --- |
| GUI で読み込み | 既存の編集版を復元するか、正式版から作り直すかを選択。編集版がなければ正式版を複製 | 読み取り |
| GUI の自動保存 | 保存先があり、外部変更がなく、前回から変わった画面の保存対象を反映 | 変更なし |
| MCP の読み取り | あれば編集版を参照。なければ正式版を参照し、編集版を新規作成しない | 読み取り |
| MCP の更新 | 同じ revision で検証に成功し、内容が変わった場合だけ書き込み | 変更なし |
| 外部の記録を取り込む | 画面の変更と条件を満たす外部の追記を一括反映 | 変更なし |
| GUI の正式保存 | 検証済みの画面内容を反映 | バックアップ設定に従い保存前の正式版をコピーし、画面内容を反映 |

### 未保存状態と終了

GUI は現在の保存対象をシリアライズしたスナップショットと、正式版に対応する基準スナップショットを比較します。編集版への自動保存だけでは未保存状態は解除されません。Undo/Redo で基準と同じ状態に戻れば解除されます。検索条件、選択、図の表示位置や未記録フォームは比較対象外です。未記録の入力がある場合は、終了やファイル切り替えの際に別途確認します。

未保存の変更があれば終了時に保存・破棄・キャンセルを選べます。通常の終了時は、自分が最後に同期した編集版と一致し、正式版も変わっていないことを確認してから編集版を削除します。開くファイルを切り替える場合は、前の編集版が残ることがあります。

### 復元と競合

読み込み時の復元確認には正式版と編集版の時刻が表示されます。復元するかどうかにかかわらず、正式版と既存の編集版を検査します。どちらかが不正なら読み込みを中止し、両ファイルを維持します。調査するファイルは別の場所に保全してください。双方が有効で復元を断った場合のみ、既存の編集版を正式版の内容で置き換えます。

同期後に編集版が変わると、GUI は同期済みの基準版・画面・外部版を比較します。既定の「保留」では自動保存も止まります。既存タスクへの進捗の末尾追記のみ、両側の記録順を保てる場合に限り、明示的に取り込めます。[採用・上書き・取り込みの違い](collaboration.md) を確認してください。正式版の外部変更や編集版の外部削除を検出した場合、古い画面から元の編集版を再生成しません。

### バックアップと保存失敗

「ツール」→「設定」のバックアップ世代数（`auto-backup-generation-count`）が0ならバックアップは作りません。複数世代は `project.backup.json`、`project.backup.1.json`、`project.backup.2.json` の順に古くなります。

`WorkspaceTransaction.Save` は各ファイルを同じディレクトリの一時ファイルから個別に置換します。正式版の置換に失敗すると、書いた編集版が変更されていない場合に以前の編集版への復旧を試みます。バックアップ世代の移動を含む一連の処理全体には原子性がありません。中断後は両ファイルとバックアップを確認してください。

## スキーマの読み方

[JSON Schema](save_data.schema.json) は保存形式の構造を示します。読み込み実装はスキーマファイルを実行せず、`ProjectStore.Read` と `WorkspaceValidator` による検査を行います。未知のキーと重複キーを避け、任意の `progress-history` と各記録の `source` 以外は、値が null の場合もキーを含めます。

プロジェクト、メンバー、ノード、ポート、接続、進捗記録のIDには、ファイル全体で重複しない空でないUUIDを使います。参照先の存在、循環の有無、検証日時が未来でないことなどはスキーマだけでは判定できません。以下の項目別の例は断片です。ファイルとして利用する場合は末尾の全体例を参照してください。

## ルート

ルートオブジェクトは以下の項目を持ちます。

| キー | 型 | 内容 |
| --- | --- | --- |
| `projects` | array | プロジェクト一覧 |
| `members` | array | チームメンバー一覧 |
| `special-holidays` | array | 特別休日一覧 |

```json
{
  "projects": [],
  "members": [],
  "special-holidays": []
}
```

## プロジェクト

`projects` の各要素は、プロジェクト1件分のデータを表します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `project-id` | string | プロジェクトID |
| `project-name` | string/null | プロジェクト名 |
| `task-editor` | object | タスク編集データ |
| `member-info` | array | プロジェクト内メンバー情報一覧 |

ガントチャートはタスク・依存関係・メンバーの設定から構成されます。`gantt-chart` キーはありません。

```json
{
  "project-id": "11111111-1111-1111-1111-111111111111",
  "project-name": "New Project",
  "task-editor": { "nodes": [], "connections": [] },
  "member-info": []
}
```

## タスク編集データ

`task-editor` はタスクノードと接続線を保存します。
対象プロジェクトは親要素の `project-id` によって識別します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `nodes` | array | ノード一覧 |
| `connections` | array | ノード間接続一覧 |

```json
{
  "nodes": [],
  "connections": []
}
```

## ノード

`nodes` の各要素は、タスクノード1件を表します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `id` | string | ノードID |
| `type` | string | ノード種別。`TaskNode` のみ有効 |
| `position` | object | ノード座標 |
| `details` | object | タスク詳細 |
| `ports` | array | 入出力ポート一覧 |

```json
{
  "id": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  "type": "TaskNode",
  "position": {
    "x": 0,
    "y": 0
  },
  "details": {
    "task-name": "Task",
    "person": null,
    "assignee-member-id": null,
    "collaborator-member-ids": [],
    "start-date-time": null,
    "end-date-time": null,
    "work-estimate-minutes": null,
    "suspension-periods": [],
    "comment": ""
  },
  "ports": []
}
```

## 座標

`position` はノードのキャンバス上の位置を表します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `x` | number | X座標 |
| `y` | number | Y座標 |

## タスク詳細

`details` はタスクの詳細情報を保持します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `task-name` | string/null | タスク名 |
| `person` | string/null | 旧形式の担当者名。読み込み時の互換用途 |
| `assignee-member-id` | string/null | 担当者メンバーID |
| `collaborator-member-ids` | array | 作業協力者メンバーID一覧 |
| `start-date-time` | string/null | 開始日時 |
| `end-date-time` | string/null | 終了日時 |
| `work-estimate-minutes` | integer/null | 作業見積時間。単位は分 |
| `suspension-periods` | array | 中断期間一覧 |
| `progress-history` | array または null | 検証済み進捗の履歴。未記録なら省略可 |
| `comment` | string/null | コメント |

日時は `System.Text.Json` の標準形式で保存します。

```json
{
  "task-name": "Task",
  "person": null,
  "assignee-member-id": null,
  "collaborator-member-ids": [],
  "start-date-time": "2026-04-28T09:00:00",
  "end-date-time": "2026-04-28T18:00:00",
  "work-estimate-minutes": 480,
  "suspension-periods": [],
  "comment": ""
}
```

## 中断期間

`suspension-periods` の各要素は、タスクの中断期間1件を表します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `start-date-time` | string/null | 中断開始日時 |
| `end-date-time` | string/null | 中断終了日時 |

```json
{
  "start-date-time": "2026-04-28T12:00:00",
  "end-date-time": "2026-04-28T13:00:00"
}
```

## ポート

`ports` の各要素は、ノードが持つ入出力ポート1件を表します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `id` | string | ポートID |
| `name` | string | ポート名 |
| `type` | string | ポート種別 |

```json
{
  "id": "aaaaaaaa-0001-0000-0000-000000000000",
  "name": "Input",
  "type": "Input"
}
```

## 接続

`connections` の各要素は、ポート間接続1件を表します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `id` | string | 接続ID |
| `from-port-id` | string | 接続元ポートID |
| `to-port-id` | string | 接続先ポートID |

```json
{
  "id": "cccccccc-cccc-cccc-cccc-cccccccccccc",
  "from-port-id": "aaaaaaaa-0002-0000-0000-000000000000",
  "to-port-id": "bbbbbbbb-0001-0000-0000-000000000000"
}
```

## メンバー

`members` の各要素は、チームメンバー1件を表します。
配列順序はUI上の表示順として保存します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `member-id` | string | メンバーID |
| `primary-name` | string/null | メンバー名の主名 |
| `secondary-name` | string/null | メンバー名の副名 |
| `sunday-work-time-minutes` | integer | 日曜日のデフォルト作業可能時間 |
| `monday-work-time-minutes` | integer | 月曜日のデフォルト作業可能時間 |
| `tuesday-work-time-minutes` | integer | 火曜日のデフォルト作業可能時間 |
| `wednesday-work-time-minutes` | integer | 水曜日のデフォルト作業可能時間 |
| `thursday-work-time-minutes` | integer | 木曜日のデフォルト作業可能時間 |
| `friday-work-time-minutes` | integer | 金曜日のデフォルト作業可能時間 |
| `saturday-work-time-minutes` | integer | 土曜日のデフォルト作業可能時間 |
| `special-holiday-work-time-minutes` | integer | 特別休日のデフォルト作業可能時間 |

作業可能時間の単位は分です。

```json
{
  "member-id": "22222222-2222-2222-2222-222222222222",
  "primary-name": "Alex",
  "secondary-name": "",
  "sunday-work-time-minutes": 0,
  "monday-work-time-minutes": 480,
  "tuesday-work-time-minutes": 480,
  "wednesday-work-time-minutes": 480,
  "thursday-work-time-minutes": 480,
  "friday-work-time-minutes": 480,
  "saturday-work-time-minutes": 0,
  "special-holiday-work-time-minutes": 0
}
```

## 特別休日

`special-holidays` は、チーム全体で共有する特別休日の日付一覧を表します。
祝日など、土曜日または日曜日以外に休日扱いしたい日付を保存します。

日付は `DateOnly` の標準形式で保存します。

```json
[
  "2026-05-04",
  "2026-05-05"
]
```

## プロジェクト内メンバー情報

`member-info` の各要素は、プロジェクト内におけるメンバー1件分の設定を表します。
対象プロジェクトは親要素の `project-id` によって識別します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `member-id` | string | 対象メンバーID |
| `participation-start-date` | string/null | 参加開始日 |
| `participation-end-date` | string/null | 参加終了日 |
| `work-times` | array | 日付別の作業可能時間上書き値 |

日付は `DateOnly` の標準形式で保存します。

```json
{
  "member-id": "22222222-2222-2222-2222-222222222222",
  "participation-start-date": "2026-04-01",
  "participation-end-date": null,
  "work-times": []
}
```

## 作業可能時間上書き

`work-times` の各要素は、プロジェクト内メンバーの日付単位作業可能時間上書き値を表します。
対象メンバーは親要素の `member-id` によって識別します。
未入力の日付は、メンバーの曜日別デフォルト作業可能時間を使用します。
対象日が特別休日の場合は、メンバーの特別休日デフォルト作業可能時間を使用します。

| キー | 型 | 内容 |
| --- | --- | --- |
| `work-date` | string | 対象日 |
| `work-time-minutes` | integer | 作業可能時間。単位は分 |

```json
{
  "work-date": "2026-04-28",
  "work-time-minutes": 420
}
```

## JSON全体例

以下は、保存ファイル構造を網羅した例です。
`projects` の各要素が、タスク編集データとプロジェクト内メンバー情報を内包します。

```json
{
  "projects": [
    {
      "project-id": "11111111-1111-1111-1111-111111111111",
      "project-name": "New Project",
      "task-editor": {
        "nodes": [
          {
            "id": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
            "type": "TaskNode",
            "position": {
              "x": 120,
              "y": 80
            },
            "details": {
              "task-name": "Requirement Review",
              "person": null,
              "assignee-member-id": "22222222-2222-2222-2222-222222222222",
              "collaborator-member-ids": [
                "33333333-3333-3333-3333-333333333333"
              ],
              "start-date-time": "2026-04-28T09:00:00",
              "end-date-time": "2026-04-28T18:00:00",
              "work-estimate-minutes": 480,
              "suspension-periods": [
                {
                  "start-date-time": "2026-04-28T12:00:00",
                  "end-date-time": "2026-04-28T13:00:00"
                }
              ],
              "progress-history": [
                {
                  "id": "dddddddd-dddd-dddd-dddd-dddddddddddd",
                  "percent": 25,
                  "verified-at": "2024-03-04T01:00:00Z",
                  "evidence": "架空の試験で4項目中1項目を確認",
                  "remaining": "残り3項目を確認",
                  "source": "GUI"
                }
              ],
              "comment": "Initial review task"
            },
            "ports": [
              {
                "id": "aaaaaaaa-0001-0000-0000-000000000000",
                "name": "Input",
                "type": "Input"
              },
              {
                "id": "aaaaaaaa-0002-0000-0000-000000000000",
                "name": "Output",
                "type": "Output"
              }
            ]
          },
          {
            "id": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
            "type": "TaskNode",
            "position": {
              "x": 420,
              "y": 220
            },
            "details": {
              "task-name": "Implementation",
              "person": null,
              "assignee-member-id": "33333333-3333-3333-3333-333333333333",
              "collaborator-member-ids": [],
              "start-date-time": null,
              "end-date-time": null,
              "work-estimate-minutes": 900,
              "suspension-periods": [],
              "comment": ""
            },
            "ports": [
              {
                "id": "bbbbbbbb-0001-0000-0000-000000000000",
                "name": "Input",
                "type": "Input"
              },
              {
                "id": "bbbbbbbb-0002-0000-0000-000000000000",
                "name": "Output",
                "type": "Output"
              }
            ]
          }
        ],
        "connections": [
          {
            "id": "cccccccc-cccc-cccc-cccc-cccccccccccc",
            "from-port-id": "aaaaaaaa-0002-0000-0000-000000000000",
            "to-port-id": "bbbbbbbb-0001-0000-0000-000000000000"
          }
        ]
      },
      "member-info": [
        {
          "member-id": "22222222-2222-2222-2222-222222222222",
          "participation-start-date": "2026-04-01",
          "participation-end-date": null,
          "work-times": [
            {
              "work-date": "2026-04-29",
              "work-time-minutes": 420
            }
          ]
        },
        {
          "member-id": "33333333-3333-3333-3333-333333333333",
          "participation-start-date": "2026-04-15",
          "participation-end-date": "2026-05-31",
          "work-times": []
        }
      ]
    },
    {
      "project-id": "44444444-4444-4444-4444-444444444444",
      "project-name": "Another Project",
      "task-editor": {
        "nodes": [],
        "connections": []
      },
      "member-info": []
    }
  ],
  "members": [
    {
      "member-id": "22222222-2222-2222-2222-222222222222",
      "primary-name": "Alex",
      "secondary-name": "",
      "sunday-work-time-minutes": 0,
      "monday-work-time-minutes": 480,
      "tuesday-work-time-minutes": 480,
      "wednesday-work-time-minutes": 480,
      "thursday-work-time-minutes": 480,
      "friday-work-time-minutes": 480,
      "saturday-work-time-minutes": 0,
      "special-holiday-work-time-minutes": 0
    },
    {
      "member-id": "33333333-3333-3333-3333-333333333333",
      "primary-name": "Bob",
      "secondary-name": "",
      "sunday-work-time-minutes": 0,
      "monday-work-time-minutes": 360,
      "tuesday-work-time-minutes": 360,
      "wednesday-work-time-minutes": 360,
      "thursday-work-time-minutes": 360,
      "friday-work-time-minutes": 360,
      "saturday-work-time-minutes": 0,
      "special-holiday-work-time-minutes": 0
    }
  ],
  "special-holidays": [
    "2026-05-04",
    "2026-05-05"
  ]
}
```

## 補足

- `members` はチーム全体のメンバーマスタです。
- `member-info` は、親プロジェクトに属するメンバー設定として扱います。
- `work-times` は、親の `member-id` に属する日付別上書き値として扱います。
- `task-editor` は親プロジェクトに属するため、内部には `project-id` を持ちません。
- 表示位置や検索条件はJSONに保存しません。

## 検証済み進捗

各ノードの `details` に省略可能な `progress-history` 配列を保存します。各要素は一意な `id`（UUID）、`percent`（0～100の整数）、`verified-at`（秒までの日時に Z または ±HH:mm が必須。秒の小数部は任意）、`evidence`（根拠）、`remaining`（残件）を持ちます。`remaining` キーは100%でも必須です。100%のときだけ空文字列を指定できます。`evidence` は常に空白以外の文字を含めます。検証日時が最も新しい記録を採用し、同時刻なら保存順で先のものを選びます。タスク状態の算出とステータスバーの完了件数には影響しません。

[ローカル MCP](mcp.md) は編集作業ファイルだけを更新します。正式ファイルへの反映はGUIで確認して保存します。

各履歴の省略可能な `source` は記録経路を表します。進捗一覧からの追加は `GUI`、サーバー経由の追加は `MCP`、従来の記録で項目がない場合は「不明」と表示します。経路は認証済みの記録者や人間・AIの識別情報を示しません。旧記録を再保存しても経路を補完しません。`source` と `progress-history` は省略も null も読み取れます。履歴配列の個々の要素に null は指定できません。予定の開始・終了日時は従来どおり時差を省略できます。

### 作業観測履歴

`details.work-history` は省略可能な配列（null も可）で、作業の観測イベントを保存順で保持します。項目は id、actor、state、occurred-at、evidence、remaining、source および任意の reference です。追記専用の記録であり、検証済み `progress-history` やスケジュール状態に影響しません。IDは検証履歴や他の保存オブジェクトとも重複できません。外部追記取り込みでは、作業観測履歴と検証履歴の各基準プレフィックス・内容・順序を独立に検査し、両方の取り込みを一括確定します。旧ファイルでは新項目を省略したまま読めますが、新項目のあるファイルは旧版を使った読み書きを避けてください。
