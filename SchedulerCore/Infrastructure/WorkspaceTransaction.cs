namespace SchedulerCore.Infrastructure;

// A snapshot is a short transaction. The lease covers read, validation and replacement.
public sealed class WorkspaceTransaction : IDisposable
{
    private readonly string path;
    private readonly IDisposable lease;
    private readonly string? original;
    private string? draft;

    public WorkspaceTransaction(string formal)
    {
        path = Path.GetFullPath(formal);
        lease = ProjectStore.Lock(path);
        try
        {
            original = ReadIfPresent(path);
            draft = ReadIfPresent(ProjectStore.EditPath(path));
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public string? Draft => draft;
    public string? Original => original;
    public string Revision => ProjectStore.Revision(
        (original == null ? "-" : ProjectStore.Revision(original)) + ":" +
        (draft == null ? "-" : ProjectStore.Revision(draft)));

    private static string? ReadIfPresent(string file) => File.Exists(file) ? File.ReadAllText(file) : null;

    public void EnsureCurrent()
    {
        if (ReadIfPresent(path) != original || ReadIfPresent(ProjectStore.EditPath(path)) != draft)
            throw new IOException("Concurrent edit");
    }

    public void WriteDraft(string json)
    {
        ProjectStore.Read(json);
        EnsureCurrent();
        ProjectStore.Write(ProjectStore.EditPath(path), json);
        draft = json;
    }

    public void Save(string json, int generations)
    {
        ProjectStore.Read(json);
        EnsureCurrent();
        if (original != null && generations > 0)
        {
            for (var i = generations - 1; i > 0; --i)
            {
                var previous = BackupPath(i - 1);
                if (File.Exists(previous)) File.Move(previous, BackupPath(i), true);
            }
            File.Copy(path, BackupPath(0), true);
        }
        EnsureCurrent();
        var previousDraft = draft;
        WriteDraft(json);
        try
        {
            EnsureCurrent();
            ProjectStore.Write(path, json);
        }
        catch
        {
            if (ReadIfPresent(ProjectStore.EditPath(path)) == json)
            {
                if (previousDraft == null) File.Delete(ProjectStore.EditPath(path));
                else ProjectStore.Write(ProjectStore.EditPath(path), previousDraft);
            }
            throw;
        }
    }

    private string BackupPath(int generation) =>
        Path.ChangeExtension(path, generation == 0 ? "backup.json" : $"backup.{generation}.json");

    public void DiscardDraft()
    {
        EnsureCurrent();
        File.Delete(ProjectStore.EditPath(path));
        draft = null;
    }

    public void Dispose() => lease.Dispose();
}
