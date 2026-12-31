using MainApplication.ViewModels.Actions;
using MainApplication.ViewModels.DependencyEditorModel;
using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using MainApplication.ViewModels.Core;
using MainApplication.ViewModels.SettingsModel;
using MainApplication.ViewModels.StatusBarModel;
using MainApplication.ViewModels.TeamModel;
using MainApplication.ViewModels.ThemeModel;
using MainApplication.Views;
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows.Input;
using System.Windows.Threading;

namespace MainApplication.ViewModels
{
    /// <summary>
    /// アプリケーション全体の状態を管理するViewModel。
    /// タブ管理、保存・読み込み、子ViewModelの生成などを担当する。
    /// </summary>
    public class SchedulerViewModel: ViewModelBase
    {
        /* ---------------------------------------------------------
         * チーム内プロジェクト管理
         * --------------------------------------------------------- */

        public TeamProjectsViewModel TeamProjects { get; private set; }

        /// <summary>
        /// チーム設定。
        /// </summary>
        public TeamSettingsViewModel TeamSettings { get; private set; }

        /// <summary>
        /// 共通ステータスバー。
        /// </summary>
        public StatusBarViewModel StatusBar { get; }

        /* ---------------------------------------------------------
         * 保存・読み込み関連定義
         * --------------------------------------------------------- */

        private readonly IJsonSerializerService _jsonSerializer;
        private string? _formalContents;
        private readonly DispatcherTimer _dirtyRefreshTimer;
        private string? _savedSnapshotJson;
        private string? _lastAutoSavedSnapshotJson;
        private bool _isDirty;

        /// <summary>ファイル読み込みコマンド</summary>
        public ICommand LoadCommand { get; }

        /// <summary>上書き保存コマンド</summary>
        public ICommand SaveCommand { get; }

        /// <summary>別名保存コマンド</summary>
        public ICommand SaveAsCommand { get; }

        private string? _currentFilePath;
        private string? _currentEditFilePath;
        private static readonly string ProductVersion = GetProductVersion();

        /// <summary>
        /// 現在読み込んでいる保存ファイルパス。
        /// </summary>
        public string? CurrentFilePath => _currentFilePath;

        /// <summary>
        /// 現在使用している編集作業ファイルパス。
        /// </summary>
        public string? CurrentEditFilePath => _currentEditFilePath;

        /// <summary>
        /// 現在の状態が保存済みスナップショットから変更されているかどうか。
        /// </summary>
        public bool IsDirty
        {
            get => _isDirty;
            private set => SetProperty(
                ref _isDirty,
                value,
                [nameof(WindowTitle)],
                CreateHooksFromValue(
                    value,
                    chain: UpdateStatusBarState
                )
            );
        }

        /// <summary>
        /// メインウィンドウタイトル。
        /// </summary>
        public string WindowTitle => IsDirty ? $"WcmScheduler {ProductVersion} *" : $"WcmScheduler {ProductVersion}";

        /* ---------------------------------------------------------
         * テーマ管理
         * --------------------------------------------------------- */

        /// <summary>テーマ関連メニュー一覧</summary>
        public ObservableCollection<ThemeMenuItemViewModel> ThemeMenuItems { get; set; }

        /// <summary>テーマ編集コマンド</summary>
        public ICommand OpenThemeEditorCommand { get; }

        /// <summary>アプリケーション設定編集コマンド</summary>
        public ICommand OpenApplicationSettingsCommand { get; }

        public void RefreshThemeMenuItems()
        {
            ThemeMenuItems.Clear();

            foreach (var theme in ThemeManager.LoadedThemes)
            {
                ThemeMenuItems.Add(
                    CreateThemeMenuItem(theme)
                );
            }
        }

        /// <summary>
        /// テーマ一覧メニュー項目を生成する。
        /// </summary>
        /// <param name="theme">対象テーマ。</param>
        /// <returns>テーマメニュー項目。</returns>
        private ThemeMenuItemViewModel CreateThemeMenuItem(Models.Settings.ThemeSettingModel theme)
        {
            return new ThemeMenuItemViewModel(
                theme.Name,
                ThemeManager.CurrentTheme.Name == theme.Name,
                () =>
                {
                    ThemeManager.ApplyTheme(theme);
                    RefreshThemeMenuItems();
                }
            );
        }

        /* ---------------------------------------------------------
         * タブ管理
         * --------------------------------------------------------- */

        /// <summary>
        /// 表示中のタブ一覧
        /// </summary>
        public ObservableCollection<object> Tabs { get; }
        public ProgressOverviewViewModel Overview { get; }
        public ICommand RecordTaskProgressCommand { get; }

        private object? _selectedTab;

        /// <summary>
        /// 現在選択されているタブ
        /// </summary>
        public object? SelectedTab
        {
            get => _selectedTab;
            set => SetProperty(
                ref _selectedTab,
                value,
                CreateHooksFromValue(
                    value,
                    chain: () =>
                    {
                        if (SelectedTab is TabInfo { Content: ProgressOverviewViewModel overview })
                            overview.Refresh();
                        StatusBar.ResetToIdle();
                        UpdateStatusBarState();
                    }
                )
            );
        }

        /* ---------------------------------------------------------
         * コンストラクタ
         * --------------------------------------------------------- */

        /// <summary>
        /// SchedulerViewModelを生成し、子ViewModelやサービスを初期化する。
        /// </summary>
        public SchedulerViewModel()
        {
            /* サービス */
            _jsonSerializer = new JsonSerializerService();
            StatusBar = new StatusBarViewModel();

            /* 子となるViewModelの生成 */
            var teamMembers = new ObservableCollection<TeamMemberViewModel>();
            var specialHolidays = new ObservableCollection<DateOnly>();
            TeamProjects = new TeamProjectsViewModel(teamMembers, specialHolidays, StatusBar);
            TeamSettings = new TeamSettingsViewModel(TeamProjects, teamMembers, specialHolidays);
            TeamProjects.SetMemberAvailabilityProvider(TeamSettings);
            Overview = new ProgressOverviewViewModel(ToRootDataModel, NavigateFromOverview, CreateProgressEditor);

            /* タブ管理 */
            var teamTab = new TabInfo("チーム内プロジェクト", TeamProjects);
            var teamSettingsTab = new TabInfo("チーム設定", TeamSettings);
            Tabs = new ObservableCollection<object>
            {
                teamTab,
                teamSettingsTab,
                new TabInfo("進捗一覧", Overview)
            };

            SelectedTab = teamTab;

            /* コマンド */
            RecordTaskProgressCommand = new RelayCommand<TaskNodeViewModel>(OpenProgressForTask,
                node => node != null && TeamProjects.SelectedProject?.DependencyEditor.Nodes.Nodes.Contains(node) == true);
            LoadCommand = new RelayCommand(() => RequestLoad?.Invoke());
            SaveCommand = new RelayCommand(() => Save());
            SaveAsCommand = new RelayCommand(() => RequestSaveAs?.Invoke());
            ThemeMenuItems = new ObservableCollection<ThemeMenuItemViewModel>(
                ThemeManager.LoadedThemes.Select(CreateThemeMenuItem)
            );
            OpenThemeEditorCommand = new RelayCommand(() =>
            {
                var vm = new ThemeSettingViewModel(ThemeManager.CurrentTheme);
                vm.ThemeSaved += () =>
                {
                    RefreshThemeMenuItems();
                };
                var win = new ThemeSettingWindow { DataContext = vm };
                win.ShowDialog();
            });
            OpenApplicationSettingsCommand = new RelayCommand(OpenApplicationSettings);

            _savedSnapshotJson = CreateCurrentSnapshot();
            UpdateStatusBarState();
            _dirtyRefreshTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _dirtyRefreshTimer.Tick += (sender, args) => RefreshDirtyStateAndAutoSave();
            _dirtyRefreshTimer.Start();
        }

        private ProgressEntryEditorViewModel CreateProgressEditor(ProjectSummary summary, TaskSummary task, Action close)
        {
            var project = TeamProjects.Projects.Single(p => p.ProjectId == summary.ProjectId);
            var editor = project.DependencyEditor;
            var taskId = Guid.Parse(task.TaskId);
            var node = editor.Nodes.Nodes.Single(n => n.NodeGuid == taskId);
            var target = $"{summary.Name}  /  {task.Name}  ({taskId})";

            string? Reselect()
            {
                Overview.Refresh();
                var latest = Overview.Projects.FirstOrDefault(p => p.ProjectId == summary.ProjectId);
                if (latest == null) return null;
                var row = Overview.RevealTask(summary.ProjectId, taskId);
                if (row == null) return null;
                project = TeamProjects.Projects.Single(p => p.ProjectId == latest.ProjectId);
                editor = project.DependencyEditor;
                node = editor.Nodes.Nodes.Single(n => n.NodeGuid == taskId);
                return $"{latest.Name}  /  {row.Item.Name}  ({taskId})";
            }

            string? Submit(ProgressEntry entry)
            {
                if (!CheckExternalChanges())
                    return "外部更新の確認が必要です。確認後にもう一度追加してください。";

                // Reload replaces the project even if its ID is unchanged.
                if (!TeamProjects.Projects.Contains(project) || !editor.Nodes.Nodes.Contains(node))
                {
                    Overview.Editor?.InvalidateTarget();
                    return "対象を再確認してください。";
                }

                try
                {
                    var candidate = ToRootDataModel();
                    var history = ProjectProgress.Record(candidate, project.ProjectId, taskId, entry);
                    editor.UndoRedo.Execute(new RecordProgressAction(node.Detail, history));
                    RefreshDirtyState();
                    return null;
                }
                catch (InvalidDataException ex)
                {
                    return ex.Message;
                }
            }

            return new ProgressEntryEditorViewModel(target, Submit, Reselect, close);
        }

        // 破棄の確定は読み込み成功時またはウィンドウ終了時まで延期する。
        public bool PrepareToLeave(Func<string, PendingEntryChoice> ask)
        {
            if (Overview.Editor is not { HasInput: true } pending) return true;
            var choice = ask(pending.Target);
            if (choice == PendingEntryChoice.Discard) return true;
            SelectedTab = Tabs.OfType<TabInfo>().Single(tab => tab.Content == Overview);
            if (choice == PendingEntryChoice.Record)
                pending.ConfirmCommand.Execute(null);
            return Overview.Editor == null;
        }

        private void OpenProgressForTask(TaskNodeViewModel? node)
        {
            var project = TeamProjects.SelectedProject;
            if (node == null || project == null || !project.DependencyEditor.Nodes.Nodes.Contains(node)) return;

            var projectId = project.ProjectId;
            if (project.SelectedEditorTabIndex == 1)
                project.GanttChart.KeepViewport = true;
            SelectedTab = Tabs.OfType<TabInfo>().Single(t => t.Content == Overview);
            Overview.StartFromTask(projectId, node.NodeGuid, () =>
            {
                // Do not reselect by name or center the canvas when returning.
                if (TeamProjects.Projects.Any(p => p.ProjectId == projectId))
                    NavigateFromOverview(projectId, null);
                else
                    StatusBar.FailOperation("元のプロジェクトが削除されました。進捗一覧から選び直してください。");
            });
        }

        private void NavigateFromOverview(Guid projectId, Guid? taskId)
        {
            var project = TeamProjects.Projects.FirstOrDefault(p => p.ProjectId == projectId);
            if (project == null) return;
            SelectedTab = Tabs[0];
            TeamProjects.SelectedTab = TeamProjects.Tabs.Single(tab => tab.Content == project);
            if (taskId != null && project.DependencyEditor.Nodes.Nodes.FirstOrDefault(n => n.NodeGuid == taskId) is { } node)
                project.ShowTaskInDependencyEditor(node);
            UpdateStatusBarState();
        }

        /// <summary>
        /// ステータスバーに保存状態とプロジェクト進捗を反映する。
        /// </summary>
        private void UpdateStatusBarState()
        {
            StatusBar.UpdateSaveState(IsDirty, CurrentFilePath);
            StatusBar.UpdateProjectProgress(TeamProjects.SelectedProject);
        }

        /// <summary>
        /// アプリケーション設定ウィンドウを開く。
        /// </summary>
        private void OpenApplicationSettings()
        {
            var viewModel = new ApplicationSettingsViewModel(AppSettingsManager.Current);
            var window = new ApplicationSettingsWindow
            {
                DataContext = viewModel,
                Owner = System.Windows.Application.Current.Windows.OfType<System.Windows.Window>().FirstOrDefault(window => window.IsActive)
            };

            window.ShowDialog();
        }

        /* ---------------------------------------------------------
         * 読み込み処理
         * --------------------------------------------------------- */
        
        /// <summary>
        /// 指定ファイルからデータを読み込み、ViewModelに適用する。
        /// </summary>
        /// <param name="path">読み込み対象の正式保存ファイルパス。</param>
        /// <param name="restoreEditFile">既存の編集作業ファイルを復元するかどうか。</param>
        /// <returns>読み込みに成功した場合はtrue。</returns>
        public bool LoadFromFile(string path, bool restoreEditFile = false, string? expectedDraftRevision = null,
            ProgressEntryEditorViewModel? discardOnSuccess = null)
        {
            if (Overview.Editor is { HasInput: true } pending && pending != discardOnSuccess)
                return false;
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            try
            {
                var formalPath = GetFormalFilePath(path);
                var editPath = GetEditFilePath(formalPath);
                using var transaction = new WorkspaceTransaction(formalPath);
                if (expectedDraftRevision != null && expectedDraftRevision != transaction.Revision)
                    throw new IOException("確認中にファイルが更新されました。再度開いてください。");
                var original = transaction.Original ?? throw new FileNotFoundException();
                var formalRoot = ProjectStore.Read(original);
                var draft = transaction.Draft == null ? null : ProjectStore.Read(transaction.Draft);
                if (restoreEditFile && draft == null)
                    throw new IOException("復元する編集作業ファイルが見つかりません。再度開いてください。");
                var restoring = restoreEditFile;
                var json = restoring ? transaction.Draft! : original;
                var root = restoring ? draft! : formalRoot;
                ApplyRootDataModel(root, () =>
                {
                    if (restoring)
                        transaction.EnsureCurrent();
                    else
                        transaction.WriteDraft(json);
                });

                _formalContents = original;
                _currentFilePath = formalPath;
                _currentEditFilePath = editPath;
                _savedSnapshotJson = _jsonSerializer.Serialize(formalRoot);
                _lastAutoSavedSnapshotJson = CreateCurrentSnapshot();
                if (!restoring)
                    _savedSnapshotJson = _lastAutoSavedSnapshotJson;
                _editContents = json;
                _deferredContents = null;
                RequiresConflictRecovery = false;
                OnPropertyChangedA(nameof(CurrentFilePath));
                OnPropertyChangedA(nameof(CurrentEditFilePath));
                RefreshDirtyState();
                UpdateStatusBarState();
                Overview.ResetForFile();
                return true;
            }
            catch (Exception ex)
            {
                StatusBar.FailOperation(ex.Message);
                return false;
            }
        }

        /// <summary>
        /// RootSaveDataModelを各ViewModelに適用する。
        /// </summary>
        private void ApplyRootDataModel(RootSaveDataModel root, Action beforeSwap, string? expectedSnapshot = null,
            bool preserveNavigation = false)
        {
            var members = new ObservableCollection<TeamMemberViewModel>();
            var holidays = new ObservableCollection<DateOnly>();
            var projects = new TeamProjectsViewModel(members, holidays, StatusBar);
            var settings = new TeamSettingsViewModel(projects, members, holidays);
            projects.SetMemberAvailabilityProvider(settings);
            var previousPage = (SelectedTab as TabInfo)?.Content;
            var missingProject = false;
            try
            {
                settings.LoadFromDataModels(root.Members, root.Projects, root.SpecialHolidays);
                projects.LoadFromDataModels(root.Projects);
                if (preserveNavigation)
                    missingProject = !WorkspaceNavigation.Restore(TeamProjects, TeamSettings, projects, settings);
                if (expectedSnapshot != null && _jsonSerializer.Serialize(Snapshot(projects, settings)) != expectedSnapshot)
                    throw new InvalidDataException("取り込み後の画面で保存内容を再現できないため、中止しました。");
                beforeSwap();
            }
            catch
            {
                foreach (var project in projects.Projects)
                    project.DependencyEditor.StopStatusTimer();
                throw;
            }

            foreach (var project in TeamProjects.Projects)
                project.DependencyEditor.StopStatusTimer();
            TeamProjects = projects;
            TeamSettings = settings;
            Tabs[0] = new TabInfo("チーム内プロジェクト", projects);
            Tabs[1] = new TabInfo("チーム設定", settings);
            var refreshOverview = SelectedTab == Tabs[2];
            SelectedTab = !preserveNavigation ? Tabs[0] : previousPage switch
            {
                TeamSettingsViewModel => Tabs[1],
                ProgressOverviewViewModel => Tabs[2],
                _ => missingProject ? Tabs[2] : Tabs[0]
            };
            if (preserveNavigation)
            {
                if (refreshOverview || SelectedTab != Tabs[2]) Overview.Refresh();
                if (missingProject && previousPage is TeamProjectsViewModel)
                {
                    Overview.SelectedProject = null;
                    StatusBar.FailOperation("選択していたプロジェクトが削除されました。進捗一覧から選び直してください。");
                }
            }
            OnPropertyChangedA(nameof(TeamProjects));
            OnPropertyChangedA(nameof(TeamSettings));
        }


        /* ---------------------------------------------------------
         * 保存処理
         * --------------------------------------------------------- */

        /// <summary>
        /// 現在のファイルに上書き保存する。
        /// パスが未設定の場合はSaveAsを要求する。
        /// </summary>
        public bool Save()
        {
            if (string.IsNullOrEmpty(_currentFilePath))
            {
                RequestSaveAs?.Invoke();
                return false;
            }

            return SaveAs(_currentFilePath);
        }

        /// <summary>
        /// 指定パスに保存する。
        /// </summary>
        public bool SaveAs(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            if (SaveToFile(path))
                return true;
            return false;
        }

        /// <summary>
        /// 実際の保存処理(ファイル書き込み)
        /// </summary>
        private bool SaveToFile(string path)
        {
            try
            {
                var formalPath = GetFormalFilePath(path);
                var editPath = GetEditFilePath(formalPath);
                var current = string.Equals(editPath, _currentEditFilePath, StringComparison.OrdinalIgnoreCase);
                if (current && !CheckExternalChanges())
                    return false;

                using var transaction = new WorkspaceTransaction(formalPath);
                if (current && transaction.Original != _formalContents)
                {
                    ReportFormalConflict();
                    return false;
                }
                if (current && transaction.Draft == null && _editContents != null)
                {
                    ReportDraftDeleted();
                    return false;
                }
                if (current ? transaction.Draft != _editContents : transaction.Draft != null)
                    throw new IOException("編集作業ファイルが変更されています。");
                var json = CreateCurrentSnapshot();
                transaction.Save(json, AppSettingsManager.Current.AutoBackupGenerationCount);
                _formalContents = json;
                _editContents = json;
                _deferredContents = null;
                RequiresConflictRecovery = false;
                _currentFilePath = formalPath;
                _currentEditFilePath = editPath;
                _savedSnapshotJson = json;
                _lastAutoSavedSnapshotJson = json;
                OnPropertyChangedA(nameof(CurrentFilePath));
                OnPropertyChangedA(nameof(CurrentEditFilePath));
                RefreshDirtyState();
                UpdateStatusBarState();
                return true;
            }
            catch (Exception ex)
            {
                StatusBar.FailOperation(ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 現在の保存データと保存済みスナップショットを比較し、ダーティ状態を更新する。
        /// </summary>
        public void RefreshDirtyState()
        {
            var currentSnapshot = CreateCurrentSnapshot();
            IsDirty = currentSnapshot != _savedSnapshotJson;
            UpdateStatusBarState();
        }

        /// <summary>
        /// ダーティ状態を更新し、編集作業ファイルへ自動保存する。
        /// </summary>
        public void RefreshDirtyStateAndAutoSave()
        {
            var currentSnapshot = CreateCurrentSnapshot();
            IsDirty = currentSnapshot != _savedSnapshotJson;
            UpdateStatusBarState();
            if (string.IsNullOrEmpty(_currentEditFilePath))
            {
                return;
            }

            if (!CheckExternalChanges(automatic: true) || currentSnapshot == _lastAutoSavedSnapshotJson)
                return;

            try
            {
                using var transaction = new WorkspaceTransaction(_currentFilePath!);
                if (transaction.Original != _formalContents)
                {
                    ReportFormalConflict();
                    return;
                }
                if (transaction.Draft != _editContents)
                {
                    if (transaction.Draft == null)
                        ReportDraftDeleted();
                    else
                        StatusBar.FailOperation("編集中のファイルが変更されました。自動保存を保留しました。");
                    return;
                }
                transaction.WriteDraft(currentSnapshot);
                _editContents = _lastAutoSavedSnapshotJson = currentSnapshot;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or FormatException)
            {
                StatusBar.FailOperation("自動保存に失敗しました。保存先を確認してください。");
            }
        }

        /// <summary>
        /// 非ダーティ状態の場合に編集作業ファイルを削除する。
        /// </summary>
        public void DeleteEditFileIfClean()
        {
            RefreshDirtyState();
            if (IsDirty)
            {
                return;
            }

            DeleteEditFile();
        }

        /// <summary>
        /// 編集作業ファイルを破棄する。
        /// </summary>
        public void DiscardEditFile()
        {
            DeleteEditFile();
            _lastAutoSavedSnapshotJson = _savedSnapshotJson;
            RefreshDirtyState();
        }


        // パスの正規化と版の確認は同じ読み取りトランザクションで行う。
        public WorkspaceOpenInspection? InspectOpen(string path)
        {
            try
            {
                var formalPath = Path.GetFullPath(GetFormalFilePath(path));
                using var transaction = new WorkspaceTransaction(formalPath);
                if (transaction.Original == null)
                    throw new FileNotFoundException("正式ファイルが見つかりません。", formalPath);
                var formalTime = File.GetLastWriteTime(formalPath);
                var draftPath = GetEditFilePath(formalPath);
                DateTime? draftTime = transaction.Draft == null ? null : File.GetLastWriteTime(draftPath);
                transaction.EnsureCurrent();
                return new(formalPath, draftPath, formalTime, draftTime, transaction.Revision);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                StatusBar.FailOperation(ex.Message);
                return null;
            }
        }

        public string? InspectRevision(string path) => InspectOpen(path)?.Revision;

        /// <summary>
        /// 指定保存ファイルに対応する編集作業ファイルのパスを取得する。
        /// </summary>
        /// <param name="path">正式保存ファイルパス。</param>
        /// <returns>編集作業ファイルパス。</returns>
        public string GetEditFilePathFor(string path)
        {
            return GetEditFilePath(GetFormalFilePath(path));
        }

        /// <summary>
        /// 現在の保存データスナップショットを作成する。
        /// </summary>
        /// <returns>保存データJSON。</returns>
        private string CreateCurrentSnapshot()
        {
            var root = ToRootDataModel();
            return _jsonSerializer.Serialize(root);
        }

        private string? _editContents;
        private string? _deferredContents;
        private bool _checking;
        public bool RequiresConflictRecovery { get; private set; }
        public event Func<ExternalUpdatePreview, ExternalDecision>? ConfirmExternalReload;

        // 確認ダイアログ中のタイマー再入と、保留中の自動上書きを防ぐ。
        public bool CheckExternalChanges(bool automatic = false)
        {
            if (_checking)
                return false;
            RequiresConflictRecovery = false;
            if (_currentEditFilePath == null)
                return true;

            _checking = true;
            try
            {
                string? disk;
                using (var snapshot = new WorkspaceTransaction(_currentFilePath!))
                {
                    if (snapshot.Original != _formalContents)
                    {
                        ReportFormalConflict();
                        return false;
                    }
                    disk = snapshot.Draft;
                }
                if (disk == _editContents)
                {
                    _deferredContents = null;
                    return true;
                }
                if (disk == null)
                {
                    ReportDraftDeleted();
                    return false;
                }
                if (automatic && disk == _deferredContents)
                    return false;

                _deferredContents = disk;
                RefreshDirtyState();
                // Build the comparison after releasing the read lock. The decision
                // applies only to these exact screen and disk snapshots.
                var path = _currentFilePath!;
                var formal = _formalContents;
                var accepted = _editContents;
                var screen = CreateCurrentSnapshot();
                RootSaveDataModel? external = null;
                ProgressImportPlan? import = null;
                ExternalUpdatePreview preview;
                try
                {
                    external = ProjectStore.Read(disk);
                    var baseline = ProjectStore.Read(accepted ?? formal!);
                    var local = ProjectStore.Read(screen);
                    var changes = WorkspaceComparison.Compare(baseline, local, external);
                    import = ProgressImport.Plan(baseline, local, external);
                    preview = new ExternalUpdatePreview(changes, IsDirty, import: import);
                }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException or FormatException)
                {
                    preview = new ExternalUpdatePreview([], IsDirty,
                        "未対応の項目または不正なデータのため比較・外部版の採用ができません。 " + ex.Message);
                }

                var decision = ConfirmExternalReload?.Invoke(preview) ?? ExternalDecision.Defer;
                if (decision == ExternalDecision.AcceptExternal && !preview.CanAcceptExternal) return false;
                if (decision == ExternalDecision.ImportProgress && !preview.CanImport) return false;
                if (path != _currentFilePath || formal != _formalContents || accepted != _editContents)
                    return false;
                using var transaction = new WorkspaceTransaction(path);
                if (transaction.Original != formal)
                {
                    ReportFormalConflict();
                    return false;
                }
                if (decision == ExternalDecision.Defer || disk != transaction.Draft || screen != CreateCurrentSnapshot())
                    return false;
                if (decision is ExternalDecision.AcceptExternal or ExternalDecision.ImportProgress)
                {
                    if (decision == ExternalDecision.ImportProgress)
                    {
                        var candidate = import!.Candidate!;
                        disk = _jsonSerializer.Serialize(candidate);
                        // Stage all replacement VMs before committing the draft. A failed
                        // write leaves the current editor, its input and undo stack alive.
                        ApplyRootDataModel(candidate, () => transaction.WriteDraft(disk), disk, preserveNavigation: true);
                    }
                    else
                        ApplyRootDataModel(external!, transaction.EnsureCurrent, preserveNavigation: true);
                    Overview.Editor?.InvalidateTarget();
                    _lastAutoSavedSnapshotJson = CreateCurrentSnapshot();
                    RefreshDirtyState();
                }
                else if (decision == ExternalDecision.OverwriteDraft)
                {
                    disk = screen;
                    transaction.WriteDraft(disk);
                    _lastAutoSavedSnapshotJson = disk;
                }
                else return false;
                _editContents = disk;
                _deferredContents = null;
                // Stop an enclosing save/close operation after replacing its screen.
                return !automatic && decision != ExternalDecision.ImportProgress;
            }
            catch (Exception ex)
            {
                StatusBar.FailOperation("外部更新の反映を中止しました。 " + ex.Message);
                return false;
            }
            finally
            {
                _checking = false;
            }
        }

        private void ReportFormalConflict()
        {
            RequiresConflictRecovery = true;
            StatusBar.FailOperation("正式ファイルが外部で更新されました。自動保存を保留しました。再度開くか別名で保存してください。");
        }

        private void ReportDraftDeleted()
        {
            RequiresConflictRecovery = true;
            StatusBar.FailOperation("編集作業ファイルが外部で削除されました。自動保存を保留しました。再度開くか別名で保存してください。");
        }

        /// <summary>
        /// 自分の版と一致する編集作業ファイルだけを削除する。
        /// </summary>
        private void DeleteEditFile()
        {
            if (string.IsNullOrEmpty(_currentEditFilePath))
            {
                return;
            }

            try
            {
                using var transaction = new WorkspaceTransaction(_currentFilePath!);
                if (transaction.Original != _formalContents)
                {
                    ReportFormalConflict();
                    return;
                }
                if (transaction.Draft == _editContents)
                {
                    transaction.DiscardDraft();
                    _editContents = null;
                    _deferredContents = null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or FormatException)
            {
                StatusBar.FailOperation("編集作業ファイルを保持しました。");
            }
        }

        /// <summary>
        /// 正式保存ファイルパスを取得する。
        /// </summary>
        /// <param name="path">保存ファイルパス。</param>
        /// <returns>正式保存ファイルパス。</returns>
        private static string GetFormalFilePath(string path)
        {
            var directory = Path.GetDirectoryName(path) ?? string.Empty;
            var fileName = Path.GetFileName(path);
            if (fileName.EndsWith(".edit.json", StringComparison.OrdinalIgnoreCase))
            {
                fileName = fileName[..^".edit.json".Length] + ".json";
            }

            return Path.Combine(directory, fileName);
        }

        /// <summary>
        /// 表示用の製品バージョンを取得する
        /// </summary>
        /// <returns>製品バージョン</returns>
        private static string GetProductVersion()
        {
            return typeof(SchedulerViewModel).Assembly
                                             .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                                             ?.InformationalVersion
                   ?? "0.0.0";
        }

        /// <summary>
        /// 編集作業ファイルパスを取得する。
        /// </summary>
        /// <param name="formalPath">正式保存ファイルパス。</param>
        /// <returns>編集作業ファイルパス。</returns>
        private static string GetEditFilePath(string formalPath)
        {
            return ProjectStore.EditPath(formalPath);
        }

        /* ---------------------------------------------------------
         * RootSaveDataの構築
         * --------------------------------------------------------- */

        /// <summary>
        /// 現在の状態をRootSaveDataModelに変換する。
        /// </summary>
        private RootSaveDataModel ToRootDataModel() => Snapshot(TeamProjects, TeamSettings);

        private static RootSaveDataModel Snapshot(TeamProjectsViewModel projects, TeamSettingsViewModel settings)
        {
            return new RootSaveDataModel()
            {
                Members = settings.ToMemberDataModels(),
                SpecialHolidays = settings.ToSpecialHolidayDataModels(),
                Projects =
                [
                    ..
                    projects.Projects.Select(project =>
                    {
                        project.DependencyEditor.SaveToTaskEditorDataModel(out var taskEditor);
                        return new ProjectDataModel
                        {
                            ProjectId = project.ProjectId,
                            ProjectName = project.ProjectName,
                            TaskEditor = taskEditor,
                            MemberInfo = settings.ToProjectMemberInfoDataModels(project.ProjectId)
                        };
                    })
                ]
            };
        }


        /* ---------------------------------------------------------
         * ViewModel → Viewへの依頼イベント
         * --------------------------------------------------------- */
        
        /// <summary>
        /// Viewに「ファイルを開くダイアログを表示してほしい」と依頼するイベント
        /// </summary>
        public event Action? RequestLoad;

        /// <summary>
        /// Viewに「名前を付けて保存ダイアログを表示してほしい」と依頼するイベント
        /// </summary>
        public event Action? RequestSaveAs;
    }
}

/* --- End of file --- */
