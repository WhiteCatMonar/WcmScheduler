using System.Diagnostics;
using System.IO;

internal static partial class Program
{
    // Both settings managers use the executable directory. Run the whole suite from a fresh copy.
    private static int RunIsolated()
    {
        var source = AppContext.BaseDirectory;
        var config = Directory.GetParent(Path.TrimEndingDirectorySeparator(source))!.Name;
        var server = Path.GetFullPath($"../../../../SchedulerMcp/bin/{config}/net10.0/SchedulerMcp.exe", source);
        var directory = Directory.CreateTempSubdirectory("WcmScheduler-Suite-");
        try
        {
            var target = directory.FullName;
            string[] files = ["RegressionTests.exe", "RegressionTests.dll", "RegressionTests.deps.json",
                "RegressionTests.runtimeconfig.json", "MainApplication.dll", "SchedulerCore.dll",
                "Microsoft.Xaml.Behaviors.dll"];
            foreach (var file in files)
                File.Copy(Path.Combine(source, file), Path.Combine(target, file));
            File.WriteAllText(Path.Combine(target, ".fixture"), "");
            using var child = Process.Start(new ProcessStartInfo(Path.Combine(target, "RegressionTests.exe"))
            {
                WorkingDirectory = target, UseShellExecute = false,
                ArgumentList = { "--isolated", server }
            })!;
            child.WaitForExit();
            if (child.ExitCode != 0) return child.ExitCode;
            Check(Directory.Exists(Path.Combine(target, "Themes")), "theme extraction confined to test directory");
            return 0;
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
