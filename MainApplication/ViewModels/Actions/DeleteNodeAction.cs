using MainApplication.ViewModels.Core;
using MainApplication.ViewModels.DependencyEditorModel;
using MainApplication.ViewModels.ProjectModel;
using System.Collections.ObjectModel;

namespace MainApplication.ViewModels.Actions
{
    public class DeleteNodeAction : IUndoableAction
    {
        /* ---------------------------------------------------------
         * アクションのメタ情報
         * --------------------------------------------------------- */

        /// <summary>
        /// アクション種別(識別用)
        /// </summary>
        public string ActionType => "DeleteNode";

        /// <summary>
        /// アクションの説明(UI表示用)
        /// </summary>
        public string Description => "タスクを削除";

        /* ---------------------------------------------------------
         * フィールド
         * --------------------------------------------------------- */

        private readonly ObservableCollection<TaskNodeViewModel> _nodes;
        private readonly TaskNodeViewModel _node;
        private readonly int _index;
        private readonly ObservableCollection<ConnectionViewModel> _lines;
        private readonly (ConnectionViewModel line, int index)[] _removed;
        
        /* ---------------------------------------------------------
         * コンストラクタ
         * --------------------------------------------------------- */

        /// <summary>
        /// ノード削除アクションを生成する
        /// </summary>
        public DeleteNodeAction(ObservableCollection<TaskNodeViewModel> nodes, TaskNodeViewModel node,
                                ObservableCollection<ConnectionViewModel> lines)
        {
            _index = nodes.IndexOf(node);
            _lines = lines;
            var ports = node.AllPorts.ToHashSet();
            _removed = lines.Select((line, index) => (line, index))
                .Where(item => ports.Contains(item.line.FromPort) || ports.Contains(item.line.ToPort))
                .ToArray();
            _nodes = nodes;
            _node = node;
        }

        /* ---------------------------------------------------------
         * Undo 処理
         * --------------------------------------------------------- */

        /// <summary>
        /// ノードを復元し、削除操作を取り消す
        /// </summary>
        public void Undo()
        {
            _nodes.Insert(_index, _node);
            foreach (var (line, index) in _removed)
                _lines.Insert(index, line);
        }

        /* ---------------------------------------------------------
         * Redo 処理
         * --------------------------------------------------------- */

        /// <summary>
        /// ノードを再度削除する
        /// </summary>
        public void Redo()
        {
            foreach (var (line, _) in _removed)
                _lines.Remove(line);
            _nodes.Remove(_node);
        }
    }
}

/* --- End of file --- */
