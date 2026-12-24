using System.IO;
using System.Text;

if (args.Length != 1 || !File.Exists(args[0]) || !args[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase)
    || args[0].EndsWith(".edit.json", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Usage: SchedulerMcp.exe <existing formal workspace.json>");
    return 2;
}

Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
var protocol = new Protocol(new Workspace(Path.GetFullPath(args[0])));
while (Console.ReadLine() is { } line)
{
    var response = protocol.Handle(line);
    if (response != null) Console.WriteLine(response);
}
return 0;
