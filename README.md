# WcmScheduler

タスクをノードでつないで予定をガントチャートで確認し、検証結果を根拠・残件と一緒に記録する Windows アプリです。人は WPF 画面から、AI はローカルの MCP サーバーから同じ作業ファイルを扱えます。GUI 単独でも使えます。

## 配布版を使う（Windows x64）

1. 最新の .NET 10 **Desktop Runtime（x64）** を [Microsoft の公式ページ](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0) から導入します。SDK は不要です。
2. ZIP を書き込み可能なフォルダーに展開します。GUI と MCP を同じリリースの組として使ってください。旧版上への上書きは避け、既存データは別途バックアップします。
3. 展開したフォルダーの `gui/MainApplication.exe` から起動します。設定とテーマは実行ファイルの近くに作成されます。
4. MCP を使う場合は `mcp/SchedulerMcp.exe` をローカルクライアントに登録し、既存の正式 JSON の絶対パスを起動引数に指定します。[接続手順](documentation/mcp.md) を参照してください。
5. 架空データを試すなら `documentation/examples/trial.json` を別のフォルダーにコピーしてから開きます。実データは付属しません。


## ソースから初めて使う

Windows と .NET 10 SDK を用意し、リポジトリのルートで PowerShell を開きます。

```powershell
dotnet build WcmScheduler.sln -c Release
dotnet run --project MainApplication -c Release --no-build
```

1. 「チーム内プロジェクト」で「タスク追加」を2回押し、ノードを選んで「準備」「確認」と名付けます。「準備」の出力から「確認」の入力へドラッグします。
2. 「ファイル」→「名前を付けて保存」で、書き込み可能な新しい場所に `trial.json` を保存します。1ファイルに複数プロジェクトを登録できます。
3. 「準備」の詳細から「進捗を記録」を開き、達成率、確認した根拠、残件、検証日時を入力して「記録を追加」を押します。100%未満では残件が必要です。
4. 「進捗一覧」で最新の記録を確認します。「全プロジェクト」をオンにするとプロジェクト横断で検索できます。「ファイル」→「保存」で正式ファイルを更新します。

**予定上の完了と検証100%は別の指標です。** 未記録と記録済みの0%も区別します。自動保存と MCP の書き込み先は `trial.edit.json` です。競合で迷ったら「保留」を選び、差分を確認してください。

## 目的別ガイド

- [変更履歴](CHANGELOG.md)
- [貢献・開発運用](CONTRIBUTING.md)

- [画面の操作とショートカット](documentation/operation_manual.adoc)
- [共同編集と外部の進捗だけを取り込む条件](documentation/collaboration.md)
- [ローカル MCP の設定・8ツール・通信例](documentation/mcp.md)
- [責務と依存方向](documentation/architecture.md)
- [クリーンビルド、隔離回帰、実画面の受入チェック](documentation/acceptance.md)
- [保存データ仕様](documentation/save_data.md) と [JSON Schema](documentation/save_data.schema.json)

<details>
<summary>MainApplication の主なファイル</summary>

```plaintext
📂 MainApplication
├── 📂 Helpers
│   └── 📄 VisualTreeUtils.cs                          # WPFのVisualTreeを探索・操作するユーティリティ
│
├── 📂 Infrastructure
│   ├── 📄 FileService.cs                              # ファイル読込・保存
│   └── 📄 IFileService.cs                             # ファイル読込・保存のインターフェース
│
├── 📂 Mappers
│   ├── 📄 ConnectionMapper.cs                         # 接続線情報のViewModel⇔Model相互変換
│   ├── 📄 DependencyEditorMapper.cs                   # 依存関係編集機能のViewModel⇔Model相互変換
│   └── 📄 NodeMapper.cs                               # ノード情報のViewModel⇔Model相互変換
│
├── 📂 Models
│   └── 📂 Settings                                    # 設定関連のモデル
│       ├── 📄 AppSettingsModel.cs                     # アプリケーション設定情報
│       └── 📄 ThemeSettingModel.cs                    # テーマ設定情報
│
├── 📂 Themes                                          # テーマ関連リソース
│   ├── 📂 schema                                      # JSONスキーマ
│   │   └── 📄 ThemeSchema.json                        # テーマ設定JSONのスキーマ
│   ├── 📄 Dark.json                                   # ダークモード向けデフォルトテーマ
│   └── 📄 Light.json                                  # ライトモード向けデフォルトテーマ
│
├── 📂 ViewModels
│   ├── 📂 Actions                                     # Undo/Redo用の操作履歴アクション
│   │   ├── 📄 AddConnectionAction.cs                  # Undo/Redoアクション：接続線追加
│   │   ├── 📄 AddNodeAction.cs                        # Undo/Redoアクション：ノード追加
│   │   ├── 📄 AddSuspensionPeriodAction.cs            # Undo/Redoアクション：中断期間追加
│   │   ├── 📄 DeleteConnectionAction.cs               # Undo/Redoアクション：接続線削除
│   │   ├── 📄 DeleteNodeAction.cs                     # Undo/Redoアクション：ノード削除
│   │   ├── 📄 DeleteSuspensionPeriodAction.cs         # Undo/Redoアクション：中断期間削除
│   │   ├── 📄 EditNodeDetailPropertyAction.cs         # Undo/Redoアクション：ノード詳細プロパティ編集
│   │   ├── 📄 EditSuspensionPeriodPropertyAction.cs   # Undo/Redoアクション：中断期間プロパティ編集
│   │   └── 📄 MoveNodeAction.cs                       # Undo/Redoアクション：ノード移動
│   │
│   ├── 📂 Converters                                  # XAMLバインディング用コンバータ
│   │   ├── 📄 BoolToVisibilityConverter.cs            # bool            → Visibility
│   │   ├── 📄 DateTimeDisplayConverter.cs             # DateTime?       → 表示文字列
│   │   └── 📄 DisplayNameConverter.cs                 # DisplayName属性 → 表示名
│   │
│   ├── 📂 Core                                        # 基盤ロジック(UI非依存)
│   │   ├── 📄 AppSettingsManager.cs                   # アプリケーション設定の読込・保存
│   │   ├── 📄 EditableField.cs                        # 編集フィールドの共通ロジック(遅延コミット)
│   │   ├── 📄 GridManager.cs                          # 論理座標系・ズーム・パン管理
│   │   ├── 📄 PointEx.cs                              # 座標計算用Point型拡張
│   │   ├── 📄 RelayCommand.cs                         # ICommand実装(MVVMの基本)
│   │   ├── 📄 TabInfo.cs                              # タブ管理用情報
│   │   ├── 📄 ThemeManager.cs                         # テーマ設定管理
│   │   ├── 📄 UndoRedoManager.cs                      # Undo/Redo管理
│   │   └── 📄 ViewModelBase.cs                        # ViewModelの基底クラス
│   │
│   ├── 📂 ProjectModel                                # プロジェクト共通の状態管理
│   │   ├── 📄 ProjectViewModel.cs                     # 1つのプロジェクト全体の管理
│   │   ├── 📄 TaskDetailViewModel.cs                  # タスク詳細情報(編集可能プロパティ)
│   │   └── 📄 SuspensionPeriodViewModel.cs            # タスク中断期間の状態・編集ロジック
│   │
│   ├── 📂 DependencyEditorModel                       # 依存関係編集面のViewModel
│   │   ├── 📄 DependencyEditorViewModel.cs            # 依存関係編集面全体の状態管理(ズーム・パン・Undo/Redo)
│   │   ├── 📄 TaskNodeCollectionViewModel.cs          # タスクノード一覧管理(生成・削除・選択)
│   │   ├── 📄 TaskNodeViewModel.cs                    # 依存関係編集面上のタスクノード
│   │   ├── 📄 ConnectionCollectionViewModel.cs        # 接続線の一覧管理
│   │   ├── 📄 ConnectionViewModel.cs                  # 接続線1本の状態
│   │   ├── 📄 LineViewModel.cs                        # 線分の描画情報(接続線の補助)
│   │   └── 📄 PortViewModel.cs                        # ポート(入出力端子)の状態
│   │
│   ├── 📂 GanttChartModel                             # プロジェクトスケジュール画面のViewModel
│   │   ├── 📄 GanttChartService.cs                    # 予定期間算定・表示用データ生成
│   │   ├── 📄 GanttChartViewModel.cs                  # ガントチャート全体の状態管理
│   │   ├── 📄 GanttDependencyLineViewModel.cs         # タスク依存関係線の描画情報
│   │   ├── 📄 GanttSuspensionItemViewModel.cs         # 中断期間表示情報
│   │   ├── 📄 GanttTaskItemViewModel.cs               # ガントチャート上のタスク1件の状態
│   │   └── 📄 GanttTimelineDayViewModel.cs            # 時間軸の日付単位表示情報
│   │
│   ├── 📂 Service
│   │   ├── 📄 ColorPickerService.cs                   # 色編集ダイアログを開くサービス(UI呼び出し)
│   │   ├── 📄 DateTimeEditorService.cs                # 日時編集ダイアログを開くサービス(UI呼び出し)
│   │   ├── 📄 IColorPickerService.cs                  # 色編集サービスのインターフェース
│   │   └── 📄 IDateTimeEditorService.cs               # 日時編集サービスのインターフェース
│   │
│   ├── 📂 StatusBarModel                              # ステータスバー表示用ViewModel
│   │   └── 📄 StatusBarViewModel.cs                   # アプリケーション共通ステータスバーの状態管理
│   │
│   ├── 📂 ThemeModel
│   │   ├── 📄 ThemeMenuItemViewModel.cs               # テーマ関連メニューの1項目
│   │   └── 📄 ThemeSettingViewModel.cs                # テーマ編集画面のViewModel
│   │
│   ├── 📂 TeamModel
│   │   ├── 📄 CollaboratorSelectionViewModel.cs       # 作業協力者選択行
│   │   ├── 📄 CollaboratorOptionViewModel.cs          # 作業協力者選択肢
│   │   ├── 📄 MemberOptionViewModel.cs                # メンバー選択肢
│   │   ├── 📄 MemberWorkCalendarDayViewModel.cs       # メンバー作業可能時間カレンダーの日付単位表示
│   │   ├── 📄 ProjectMemberParticipationViewModel.cs  # プロジェクト別メンバー参加期間
│   │   ├── 📄 ProjectMemberWorkTimeViewModel.cs       # プロジェクト別日付別作業可能時間
│   │   ├── 📄 TeamMemberViewModel.cs                  # チームメンバー
│   │   └── 📄 TeamSettingsViewModel.cs                # チーム設定画面のViewModel
│   │
│   ├── 📄 ColorPickerViewModel.cs                     # 色編集ダイアログのViewModel(UI入力ロジック)
│   ├── 📄 DateTimeEditorViewModel.cs                  # 日時編集ダイアログのViewModel(UI入力ロジック)
│   ├── 📄 ProgressOverviewViewModel.cs               # 進捗一覧と横断検索
│   ├── 📄 ProgressEntryEditorViewModel.cs            # 検証記録の入力
│   ├── 📄 WorkspaceNavigation.cs                     # 外部更新後の作業位置の復元
│   ├── 📄 SchedulerViewModel.cs                       # アプリケーション全体の状態管理
│   └── 📄 TeamProjectsViewModel.cs                    # チーム内の複数のプロジェクトの管理
│
├── 📂 Views
│   ├── 📂 Behaviors                                   # XAMLの動作拡張
│   │   ├── 📄 ListBoxAutoScrollBehavior.cs            # ListBoxの自動スクロール
│   │   └── 📄 ListBoxItemDoubleClickBehavior.cs       # ダブルクリック動作
│   │
│   ├── 📂 ProjectEditor                               # プロジェクト編集画面の共通UI
│   │   ├── 📂 Sidebar
│   │   │   ├── 📄 TaskDetailControl.xaml              # 選択タスク詳細(プロパティ編集)
│   │   │   ├── 📄 TaskDetailControl.xaml.cs
│   │   │   ├── 📄 TaskDetailTemplateSelector.cs       # 選択タスク詳細のテンプレート切り替え
│   │   │   ├── 📄 HistoryControl.xaml                 # Undo/Redo履歴表示
│   │   │   └── 📄 HistoryControl.xaml.cs
│   │   ├── 📂 DependencyEditor
│   │   │   ├── 📄 DependencyEditorView.xaml           # 依存関係編集面
│   │   │   ├── 📄 DependencyEditorView.xaml.cs
│   │   │   ├── 📄 TaskNodeCollectionControl.xaml      # タスクノード一覧管理
│   │   │   ├── 📄 TaskNodeCollectionControl.xaml.cs
│   │   │   ├── 📄 TaskNodeControl.xaml                # タスクノードの見た目
│   │   │   ├── 📄 TaskNodeControl.xaml.cs
│   │   │   ├── 📄 ConnectionCollectionControl.xaml    # 接続線一覧管理
│   │   │   ├── 📄 ConnectionCollectionControl.xaml.cs
│   │   │   ├── 📄 ConnectionControl.xaml              # 接続線の見た目
│   │   │   ├── 📄 ConnectionControl.xaml.cs
│   │   │   ├── 📄 GridControl.xaml                    # グリッド・原点軸の見た目
│   │   │   ├── 📄 GridControl.xaml.cs
│   │   │   ├── 📄 PortControl.xaml                    # ポートの見た目
│   │   │   └── 📄 PortControl.xaml.cs
│   │   └── 📂 GanttChart
│   │       ├── 📄 GanttChartView.xaml                 # プロジェクトスケジュール面
│   │       └── 📄 GanttChartView.xaml.cs
│   │
│   ├── 📄 ColorPickerWindow.xaml                      # 色編集ダイアログ(View)
│   ├── 📄 ColorPickerWindow.xaml.cs
│   ├── 📄 DateTimeEditorWindow.xaml                   # 日時編集ダイアログ(View)
│   ├── 📄 DateTimeEditorWindow.xaml.cs
│   ├── 📄 ProgressOverviewView.xaml                  # 進捗一覧
│   ├── 📄 ExternalUpdateView.xaml                    # 外部更新の差分確認
│   ├── 📄 ProjectView.xaml                            # プロジェクト単体情報
│   ├── 📄 ProjectView.xaml.cs
│   ├── 📄 TeamProjectsView.xaml                       # チーム内プロジェクト情報(複数のプロジェクトの管理用View)
│   ├── 📄 TeamProjectsView.xaml.cs
│   ├── 📄 TeamSettingsView.xaml                       # チーム設定View
│   ├── 📄 TeamSettingsView.xaml.cs
│   ├── 📄 ThemeSettingWindow.xaml                     # テーマ編集ウィンドウ(View)
│   └── 📄 ThemeSettingWindow.xaml.cs
│
├── 📄 App.xaml                                        # アプリケーション定義
├── 📄 App.xaml.cs
├── 📄 AssemblyInfo.cs                                 # アセンブリ情報
├── 📄 MainApplication.csproj                          # プロジェクトファイル
├── 📄 MainWindow.xaml                                 # メインウィンドウ
└── 📄 MainWindow.xaml.cs
```

</details>

## タスクエディタ仕様

タスクエディタの構成、主要クラス、依存関係図は以下にまとめています。

- [タスクエディタ仕様](documentation/task_editor_spec.md)

## 操作マニュアル

WcmScheduler の基本操作と、AIツールから保存ファイルを編集するための手順は以下にまとめています。

- [操作マニュアル](documentation/operation_manual.adoc)
- [ローカル MCP 接続と操作](documentation/mcp.md)

## メンバー管理仕様

メンバー管理、タスク担当者、作業協力者、日次作業可能時間設定に関する仕様は以下にまとめています。

- [メンバー管理仕様](documentation/member_manager.md)

## ガントチャート仕様

プロジェクトスケジュール、チームスケジュール、予定期間算定、依存関係表示に関する仕様は以下にまとめています。

- [ガントチャート仕様](documentation/gantt_chart.md)

## ステータスバー仕様

アプリケーション全体の状態表示、処理進捗、キュー表示、プロジェクト進捗表示に関する仕様は以下にまとめています。

- [ステータスバー仕様](documentation/status_bar.md)

## 保存データ仕様

保存ファイルのJSON構造は以下にまとめています。

- [保存データ仕様](documentation/save_data.md)
