using MainApplication.ViewModels;
using System.ComponentModel;
using System.Windows;

namespace MainApplication
{
    /// <summary>
    /// アプリケーションのメインウィンドウ。
    /// SchedulerViewModelを生成し、DataContextとして設定する。
    /// また、保存・読み込みダイアログの表示など、
    /// ViewModelからの依頼(RequestLoad / RequestSaveAs)を受け取って処理する。
    /// </summary>
    public partial class MainWindow : Window
    {
        /* ---------------------------------------------------------
         * プロパティ
         * --------------------------------------------------------- */

        /// <summary>
        /// アプリ全体を統括するSchedulerViewModel。
        /// </summary>
        public SchedulerViewModel SchedulerVM { get; }

        /* ---------------------------------------------------------
         * コンストラクタ
         * --------------------------------------------------------- */

        /// <summary>
        /// MainWindowを初期化し、SchedulerViewModelを生成してDataContextに設定する。
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();

            SchedulerVM = new SchedulerViewModel();
            DataContext = SchedulerVM;
            SchedulerVM.ConfirmExternalReload += ShowExternalUpdate;

            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
        }

        private ExternalDecision ShowExternalUpdate(ExternalUpdatePreview preview)
        {
            var dialog = new Window
            {
                Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Title = "外部更新の確認", Width = 960, Height = 620, MinWidth = 580, MinHeight = 520,
                Content = new Views.ExternalUpdateView { DataContext = preview }
            };
            var decision = ExternalDecision.Defer;
            preview.Decided += choice =>
            {
                if (choice == ExternalDecision.OverwriteDraft && MessageBox.Show(dialog,
                    "外部の変更はすべて失われます。現在の画面で編集作業ファイルを上書きしますか？",
                    "上書きの確認", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return;
                decision = choice;
                dialog.Close();
            };
            dialog.ShowDialog();
            return decision;
        }

        /* ---------------------------------------------------------
         * Loaded(イベント購読の登録)
         * --------------------------------------------------------- */

        /// <summary>
        /// ウィンドウがロードされたタイミングで、
        /// ViewModel → View への依頼イベントを購読する。
        /// </summary>
        /// <param name="sender">イベント発行元。</param>
        /// <param name="e">イベント情報。</param>
        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            SchedulerVM.RequestLoad += OnRequestLoad;
            SchedulerVM.RequestSaveAs += OnRequestSaveAs;
        }

        /* ---------------------------------------------------------
         * ファイル読み込み処理(ViewModelからの依頼)
         * --------------------------------------------------------- */

        /// <summary>
        /// ViewModelから「ファイルを開いてほしい」と依頼されたときに呼ばれる。
        /// OpenFileDialogを表示し、選択されたファイルを読み込む。
        /// </summary>
        private void OnRequestLoad()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "JSON ファイル (*.json)|*.json"
            };

            var pending = SchedulerVM.Overview.Editor;
            if (dialog.ShowDialog() == true && SchedulerVM.PrepareToLeave(AskAboutEntry))
            {
                var current = SchedulerVM.CheckExternalChanges();
                if (!current && !ConfirmConflictRecovery())
                    return;
                SchedulerVM.RefreshDirtyState();
                if (current && SchedulerVM.IsDirty)
                {
                    var choice = MessageBox.Show(this, "現在の変更を保存してから開きますか？\n「いいえ」で未保存の変更を破棄します。",
                        "未保存データの確認", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
                    if (choice == MessageBoxResult.Cancel ||
                        (choice == MessageBoxResult.Yes && !(string.IsNullOrEmpty(SchedulerVM.CurrentFilePath)
                            ? ShowSaveAsDialog() : SchedulerVM.Save())))
                        return;
                }
                var revision = SchedulerVM.InspectRevision(dialog.FileName);
                if (revision == null)
                    return;
                var restoreEditFile = false;
                if (SchedulerVM.HasEditFile(dialog.FileName))
                {
                    var editFilePath = SchedulerVM.GetEditFilePathFor(dialog.FileName);
                    var fileTime = System.IO.File.GetLastWriteTime(dialog.FileName);
                    var editTime = System.IO.File.GetLastWriteTime(editFilePath);
                    var result = MessageBox.Show(
                        this,
                        $"編集作業ファイルが残っています。復元しますか？\n\n正式ファイル: {fileTime:yyyy/MM/dd HH:mm:ss}\n編集作業ファイル: {editTime:yyyy/MM/dd HH:mm:ss}",
                        "編集作業ファイルの確認",
                        MessageBoxButton.YesNoCancel,
                        MessageBoxImage.Question
                    );

                    if (result == MessageBoxResult.Cancel)
                    {
                        return;
                    }

                    restoreEditFile = result == MessageBoxResult.Yes;
                }

                if (!SchedulerVM.LoadFromFile(dialog.FileName, restoreEditFile, revision, pending))
                {
                    MessageBox.Show(
                        this,
                        "ファイルの読み込みに失敗しました。",
                        "読み込みエラー",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error
                    );
                }
            }
        }

        // 外部の正式保存・ドラフト削除は統合できないため、画面を別名で保全するか、
        // 画面だけを破棄する。外部ファイルに対する保存や削除をここでは行わない。
        private bool ConfirmConflictRecovery()
        {
            if (!SchedulerVM.RequiresConflictRecovery)
                return false;
            var choice = MessageBox.Show(this,
                "別の編集者が保存内容を更新したため、自動保存を保留しています。\n"
                + "「はい」で現在の画面を別名保存し、「いいえ」でこの画面の変更だけを破棄します。\n"
                + "外部のファイルは変更しません。",
                "共同編集の競合", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
            return choice == MessageBoxResult.No ||
                (choice == MessageBoxResult.Yes && ShowSaveAsDialog());
        }

        /* ---------------------------------------------------------
         * 名前を付けて保存(ViewModelからの依頼)
         * --------------------------------------------------------- */

        /// <summary>
        /// ViewModelから「名前を付けて保存してほしい」と依頼されたときに呼ばれる。
        /// </summary>
        private void OnRequestSaveAs()
        {
            ShowSaveAsDialog();
        }

        /// <summary>
        /// SaveFileDialogを表示し、選択されたパスに保存する。
        /// </summary>
        /// <returns>保存に成功した場合はtrue。</returns>
        private bool ShowSaveAsDialog()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "JSON ファイル (*.json)|*.json"
            };

            if (dialog.ShowDialog() == true)
            {
                return SchedulerVM.SaveAs(dialog.FileName);
            }

            return false;
        }

        private PendingEntryChoice AskAboutEntry(string target)
        {
            return MessageBox.Show(this,
                $"{target}\n未記録の進捗があります。\n\n" +
                "「はい」で記録を追加し、通常の保存確認に進みます。\n" +
                "「いいえ」でファイルの切り替えまたは終了時に入力を破棄します。\n" +
                "「キャンセル」で入力を続けます。",
                "進捗の記録", MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) switch
            {
                MessageBoxResult.Yes => PendingEntryChoice.Record,
                MessageBoxResult.No => PendingEntryChoice.Discard,
                _ => PendingEntryChoice.ContinueEditing
            };
        }

        /// <summary>
        /// ウィンドウ終了時に未保存データがある場合は確認する。
        /// </summary>
        /// <param name="sender">イベント発行元。</param>
        /// <param name="e">終了イベント情報。</param>
        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (!SchedulerVM.PrepareToLeave(AskAboutEntry))
            {
                e.Cancel = true;
                return;
            }

            if (!SchedulerVM.CheckExternalChanges())
            {
                e.Cancel = !ConfirmConflictRecovery();
                return;
            }
            SchedulerVM.RefreshDirtyState();
            if (!SchedulerVM.IsDirty)
            {
                SchedulerVM.DeleteEditFileIfClean();
                return;
            }

            var result = MessageBox.Show(
                this,
                "未保存の変更があります。保存して終了しますか？",
                "未保存データの確認",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning
            );

            if (result == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
                return;
            }

            if (result == MessageBoxResult.No)
            {
                SchedulerVM.DiscardEditFile();
                return;
            }

            var saved = !string.IsNullOrEmpty(SchedulerVM.CurrentFilePath)
                ? SchedulerVM.Save()
                : ShowSaveAsDialog();

            if (saved)
            {
                SchedulerVM.DeleteEditFileIfClean();
                return;
            }

            MessageBox.Show(
                this,
                "保存に失敗したため、終了を中止しました。",
                "保存エラー",
                MessageBoxButton.OK,
                MessageBoxImage.Error
            );
            e.Cancel = true;
        }
    }
}

/* --- End of file --- */
