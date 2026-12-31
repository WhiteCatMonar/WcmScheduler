using Microsoft.Win32;
using System.IO;

namespace MainApplication.Views;

/// <summary>
/// スケジュールのファイル選択ダイアログ。現在の作業フォルダーを初期表示する。
/// </summary>
public static class WorkspaceFileDialogs
{
    private const string Filter = "JSON ファイル (*.json)|*.json";

    public static OpenFileDialog Open(string? currentFilePath) =>
        new() { Filter = Filter, InitialDirectory = InitialDirectory(currentFilePath) };

    public static SaveFileDialog SaveAs(string? currentFilePath) =>
        new() { Filter = Filter, InitialDirectory = InitialDirectory(currentFilePath) };

    private static string InitialDirectory(string? currentFilePath)
    {
        if (string.IsNullOrWhiteSpace(currentFilePath) || !Path.IsPathFullyQualified(currentFilePath))
            return string.Empty;
        var directory = Path.GetDirectoryName(currentFilePath);
        return Directory.Exists(directory) ? directory! : string.Empty;
    }
}
