namespace MainApplication.ViewModels;

/// <summary>読み込み確認で提示する正式版・編集版の情報。</summary>
public sealed record WorkspaceOpenInspection(
    string FormalPath, string DraftPath, DateTime FormalLastWriteTime,
    DateTime? DraftLastWriteTime, string Revision)
{
    public bool HasDraft => DraftLastWriteTime.HasValue;

    public string RestorePrompt => $"正式ファイル: {FormalLastWriteTime:yyyy/MM/dd HH:mm:ss}\n" +
        $"編集作業ファイル: {DraftLastWriteTime:yyyy/MM/dd HH:mm:ss}\n\n" +
        "「はい」で編集作業ファイルを復元します。\n" +
        "「いいえ」で編集作業ファイルを正式ファイルの内容で上書きします。\n" +
        "「キャンセル」で両ファイルを変更せず、開く操作を中止します。";
}
