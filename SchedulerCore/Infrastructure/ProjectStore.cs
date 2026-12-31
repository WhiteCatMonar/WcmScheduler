using SchedulerCore.Application;
using SchedulerCore.Models.SaveData;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SchedulerCore.Infrastructure;

public static class ProjectStore
{
    public static string Revision(string json) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

    public static IDisposable Lock(string formalPath)
    {
        var mutex = new Mutex(false, "WcmScheduler-" + Revision(Path.GetFullPath(formalPath).ToUpperInvariant()));
        try
        {
            if (mutex.WaitOne(0))
                return new Lease(mutex);
        }
        catch (AbandonedMutexException) { return new Lease(mutex); }
        mutex.Dispose();
        throw new IOException("Workspace busy. Retry after reading the latest revision.");
    }

    private sealed class Lease(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    public static string EditPath(string formal) => Path.ChangeExtension(formal, "edit.json");

    public static void Write(string path, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temp, json, Encoding.UTF8);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private static readonly JsonSerializerOptions Strict = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { info =>
            {
                foreach (var property in info.Properties)
                {
                    property.IsRequired = !(info.Type == typeof(NodeDetailsDataModel) && property.Name is "progress-history" or "work-history") &&
                        !(info.Type == typeof(ProgressEntry) && property.Name == "source") &&
                        !(info.Type == typeof(WorkEventEntry) && property.Name == "reference");
                    if ((info.Type == typeof(ProgressEntry) && property.Name == "verified-at") ||
                        (info.Type == typeof(WorkEventEntry) && property.Name == "occurred-at"))
                        property.CustomConverter = new OffsetTimestampConverter();
                }
            } }
        }
    };

    public static RootSaveDataModel Read(string json)
    {
        var root = JsonSerializer.Deserialize<RootSaveDataModel>(json, Strict)
                   ?? throw new InvalidDataException("Empty workspace");
        WorkspaceValidator.Validate(root);
        return root;
    }
}
