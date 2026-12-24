using MainApplication.ViewModels.Actions;
using MainApplication.ViewModels.Core;
using MainApplication.ViewModels.DependencyEditorModel;
using MainApplication.ViewModels.ProjectModel;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;

namespace MainApplication.ViewModels.DependencyEditorModel
{
    /// <summary>
    /// ノード一覧の管理、選択状態、追加・削除・移動操作、
    /// Undo/Redo連携を担当するViewModel。
    /// </summary>
    public class TaskNodeCollectionViewModel : ViewModelBase
    {
        /* ---------------------------------------------------------
         * フィールド
         * --------------------------------------------------------- */

        private readonly UndoRedoManager _undoRedo;
        private readonly DependencyEditorViewModel _editor;

        /* ---------------------------------------------------------
         * コンストラクタ
         * --------------------------------------------------------- */

        /// <summary>
        /// ノード管理ViewModelを生成する。
        /// </summary>
        public TaskNodeCollectionViewModel(UndoRedoManager undoRedo, DependencyEditorViewModel editor)
        {
            _undoRedo = undoRedo ?? throw new ArgumentNullException(nameof(undoRedo));
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));

            AddNodeCommand = new RelayCommand(AddNode);
            DeleteSelectedNodeCommand = new RelayCommand(DeleteSelectedNode, () => SelectedNode != null);
        }

        /* ---------------------------------------------------------
         * ノード一覧
         * --------------------------------------------------------- */

        /// <summary>
        /// すべてのノードを保持するコレクション。
        /// </summary>
        public ObservableCollection<TaskNodeViewModel> Nodes { get; } = [];

        /// <summary>
        /// すべてのノードのポート位置を更新する。
        /// </summary>
        public void UpdateAllNodes()
        {
            foreach (var n in Nodes)
            {
                n.UpdateAllPortPositions();
            }
        }

        /* ---------------------------------------------------------
         * 選択管理
         * --------------------------------------------------------- */

        private TaskNodeViewModel? _selectedNode;
        
        /// <summary>
        /// 現在選択されているノード。
        /// </summary>
        public TaskNodeViewModel? SelectedNode
        {
            get => _selectedNode;
            set => SetProperty(
                ref _selectedNode,
                value,
                CreateHooksFromValue(
                    value,
                    pre: (oldNode, newNode) => oldNode?.IsSelected = false,
                    post: (oldNode, newNode) => newNode?.IsSelected = true
                )
            );
        }

        /// <summary>
        /// ノードを選択する。
        /// </summary>
        public void SelectNode(TaskNodeViewModel node)
        {
            SelectedNode = node;
        }

        /// <summary>
        /// 選択状態を解除する。
        /// </summary>
        public void UnselectNode()
        {
            SelectedNode = null;
            foreach (var node in Nodes)
            {
                node.IsSelected = false;
            }
        }

        /* ---------------------------------------------------------
         * ノード追加・削除
         * --------------------------------------------------------- */

        /// <summary>ノード追加コマンド</summary>
        public ICommand AddNodeCommand { get; }

        /// <summary>
        /// 新しいノードを作成し、初期位置に配置して追加する。
        /// </summary>
        public void AddNode()
        {
            var node = CreateDefaultNode();
            var action = new AddNodeAction(Nodes, node);
            _undoRedo.Execute(action);

            SelectedNode = node;
        }

        /// <summary>
        /// デフォルト構成のノードを生成する。
        /// 入出力ポートを1つずつ持つ。
        /// </summary>
        private TaskNodeViewModel CreateDefaultNode()
        {
            var data = SchedulerCore.Application.ProjectChanges.CreateTask(Guid.NewGuid(), "(New Task)", Nodes.Count);
            return Mappers.NodeMapper.ToViewModel(data, _editor);
        }

        /// <summary>選択中ノード削除コマンド</summary>
        public ICommand DeleteSelectedNodeCommand { get; }

        /// <summary>
        /// 選択中のノードを削除する。
        /// </summary>
        private void DeleteSelectedNode()
        {
            if (SelectedNode != null)
            {
                var action = new DeleteNodeAction(Nodes, SelectedNode, _editor.Connections.Connections);
                _undoRedo.Execute(action);
                SelectedNode = null;
            }
        }

        /* ---------------------------------------------------------
         * ノード移動
         * --------------------------------------------------------- */

        /// <summary>
        /// ノードの位置を更新する(Undo/Redoなし)。
        /// </summary>
        public void UpdateNodePosition(TaskNodeViewModel node, Point newPosition)
        {
            node.Position = newPosition;
        }

        /// <summary>
        /// ノードを移動し、Undo/Redo対応のアクションとして記録する。
        /// </summary>
        public void MoveNode(TaskNodeViewModel node, Point oldPosition, Point newPosition)
        {
            if (!oldPosition.Equals(newPosition))
            {
                var action = new MoveNodeAction(node, oldPosition, newPosition);
                _undoRedo.Execute(action);
            }
        }
    }
}

/* --- End of file --- */
