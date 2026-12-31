using MainApplication.ViewModels;
using SchedulerCore.Application;
using SchedulerCore.Models.SaveData;
using System.Text.Json;

internal static partial class Program
{
    private static void OrderAndReferenceTests()
    {
        static Guid Id(int n) => Guid.Parse($"10000000-1111-2222-3333-{n:D12}");
        var project = Id(10);
        var member = Id(20);
        RootSaveDataModel Fixture(string order)
        {
            var root = new RootSaveDataModel();
            root.Members.Add(new() { MemberId = member, PrimaryName = "M" });
            root.Members.Add(new() { MemberId = Id(21), PrimaryName = "M" });
            ProjectChanges.AddProject(root, project, "同名");
            foreach (var letter in order)
            {
                var index = letter - 'A';
                var node = ProjectChanges.CreateTask(Id(index), "同名", index);
                node.Ports[0].Id = Id(30 + 2 * index).ToString();
                node.Ports[1].Id = Id(31 + 2 * index).ToString();
                root.Projects.Single().TaskEditor.Nodes.Add(node);
            }
            return root;
        }

        var baseline = Fixture("ABC");
        IReadOnlyList<WorkspaceChange> Compare(RootSaveDataModel left, RootSaveDataModel right)
        {
            WorkspaceValidator.Validate(baseline);
            WorkspaceValidator.Validate(left);
            WorkspaceValidator.Validate(right);
            return WorkspaceComparison.Compare(baseline, left, right);
        }
        WorkspaceChange Order(string left, string right) =>
            Compare(Fixture(left), Fixture(right)).Single(row => row.Field == "nodes.order");
        static bool Matches(JsonElement value, string ids) => value.EnumerateArray().Select(e => e.GetGuid())
            .SequenceEqual(ids.Select(c => Id(c - 'A')));

        var swap = Order("BAC", "BC");
        Check(swap.Kind == ChangeKind.OrderReview && Matches(swap.Baseline, "ABC") &&
            Matches(swap.Local, "BAC") && Matches(swap.External, "BC"),
            "local swap survives deletion on other side with full order");
        var insertion = Order("ABC", "DABC");
        Check(insertion.Kind == ChangeKind.ExternalOnly && Matches(insertion.External, "DABC") &&
            new PreviewRow(insertion).External.StartsWith($"1. {Id(3)}"),
            "first position of same-name insertion visible");
        Check(Order("AC", "ABC").Kind == ChangeKind.LocalOnly &&
            Matches(Order("AC", "ABC").Baseline, "ABC"), "deleted item has a numbered baseline position");
        Check(Order("BAC", "ACB").Kind == ChangeKind.Conflict &&
            Order("BAC", "BAC").Kind == ChangeKind.SameChange, "different and matching swaps distinguished");
        Check(Order("ADBC", "ABDC").Kind == ChangeKind.Conflict,
            "same new ID inserted in two positions conflicts");
        Check(Order("ADBC", "ABEC").Kind == ChangeKind.OrderReview &&
            Matches(Order("ADBC", "ABEC").External, "ABEC"), "distinct concurrent insertions retain positions");
        Check(Compare(Fixture("ABCD"), Fixture("ABCE")).All(row => row.Kind != ChangeKind.Conflict) &&
            Compare(Fixture("ABCD"), Fixture("ABCD")).All(row => row.Kind == ChangeKind.SameChange),
            "append-only and identical additions do not raise conflicts");

        var assigned = Fixture("ABC");
        var removed = Fixture("ABC");
        removed.Members.RemoveAt(0);
        var group = assigned.Projects.Single();
        group.TaskEditor.Nodes[0].Details.AssigneeMemberId = member;
        group.TaskEditor.Nodes[1].Details.CollaboratorMemberIds.Add(member);
        group.MemberInfo.Add(new() { MemberId = member });
        foreach (var local in new[] { true, false })
        {
            var rows = local ? Compare(assigned, removed) : Compare(removed, assigned);
            foreach (var field in new[] { "assignee-member-id", "collaborator-member-ids", "member-info" })
            {
                var row = rows.Single(r => r.Field == field);
                var display = new PreviewRow(row);
                Check(row.Kind == ChangeKind.Conflict && row.DeletedMembers is [var id] && id == member &&
                    display.Classification == "参照先削除" && display.Notice!.Contains(member.ToString()),
                    "member deletion conflicts with " + field + (local ? " locally" : " externally"));
            }
        }
        var added = Fixture("ABCD");
        added.Projects[0].TaskEditor.Nodes[3].Details.AssigneeMemberId = member;
        Check(Compare(added, removed).Single(r => r.Id == Id(3)).Kind == ChangeKind.Conflict,
            "deleted member referenced by a new task");
        var other = Fixture("ABC");
        other.Projects[0].TaskEditor.Nodes[0].Details.AssigneeMemberId = Id(21);
        Check(!Compare(other, removed).Any(r => r.Kind == ChangeKind.Conflict),
            "same name with different member ID remains valid");
        baseline.Projects[0].TaskEditor.Nodes[0].Details.AssigneeMemberId = member;
        Check(!Compare(baseline, removed).Any(r => r.Kind == ChangeKind.Conflict),
            "unchanged assignment removed together with member is not a new reference");
        var preview = new ExternalUpdatePreview([swap], true);
        Check(preview.Impact.Contains("部分マージ") && preview.Summary.Contains("順序要確認 1"),
            "preview distinguishes order review from mergeability");
    }
}
