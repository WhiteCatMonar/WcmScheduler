using SchedulerCore.Models.SaveData;

namespace SchedulerCore.Infrastructure;

public sealed class WorkspaceSession : IDisposable
{
    private readonly WorkspaceTransaction transaction;
    private readonly JsonSerializerService serializer = new();
    private readonly string before;
    public RootSaveDataModel Data { get; }
    public string Revision => transaction.Revision;
    public bool HasDraft => transaction.Draft != null;

    public WorkspaceSession(string path)
    {
        transaction = new WorkspaceTransaction(path);
        try
        {
            var formal = ProjectStore.Read(transaction.Original ?? throw new FileNotFoundException());
            Data = transaction.Draft == null ? formal : ProjectStore.Read(transaction.Draft);
            before = serializer.Serialize(Data);
        }
        catch
        {
            transaction.Dispose();
            throw;
        }
    }

    public bool Commit(string expectedRevision)
    {
        if (Revision != expectedRevision)
            throw new InvalidOperationException("Stale revision. Read again before writing.");
        var updated = serializer.Serialize(Data);
        if (updated == before) return false;
        transaction.WriteDraft(updated);
        return true;
    }

    public void Dispose() => transaction.Dispose();
}
