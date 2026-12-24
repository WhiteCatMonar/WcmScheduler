using MainApplication.Models.SaveData;
using MainApplication.ViewModels.DependencyEditorModel;
using System.Linq;

namespace MainApplication.Mappers
{
    /// <summary>
    /// 依存関係編集ViewModelと保存データを相互変換するMapper
    /// </summary>
    public static class DependencyEditorMapper
    {
        /// <summary>
        /// 依存関係編集ViewModelを保存データへ変換する
        /// </summary>
        /// <param name="vm">依存関係編集ViewModel</param>
        /// <returns>タスク編集保存データ</returns>
        public static TaskEditorDataModel ToDataModel(DependencyEditorViewModel vm)
        {
            return new TaskEditorDataModel
            {
                Nodes = [.. vm.Nodes.Nodes.Select(NodeMapper.ToDataModel)],
                Connections = [..vm.Connections.Connections.Select(ConnectionMapper.ToDataModel)]
            };
        }

        /// <summary>
        /// 保存データを依存関係編集ViewModelへ変換する
        /// </summary>
        /// <param name="data">タスク編集保存データ</param>
        /// <param name="editor">既存の依存関係編集ViewModel</param>
        public static void LoadInto(TaskEditorDataModel data, DependencyEditorViewModel editor)
        {
            foreach (var nodeData in data.Nodes)
                editor.Nodes.Nodes.Add(NodeMapper.ToViewModel(nodeData, editor));

            foreach (var connData in data.Connections)
            {
                var line = ConnectionMapper.ToViewModel(connData, editor)
                    ?? throw new System.IO.InvalidDataException("接続先のポートが見つかりません。");
                editor.Connections.Connections.Add(line);
            }
        }
    }

}

/* --- End of file --- */
