using System.Text;
using System.Text.Json;
using Larik.Protocol;

namespace Larik.Fixtures;

/// <summary>The same calls on the desktop and in WebAssembly, written out for comparison.</summary>
public static class ProtocolFixtures
{
    private static Guid Id(int n) => new($"00000000-0000-0000-0000-{n:d12}");

    public static string Produce()
    {
        var item = new SyncItem(Id(1), Id(2), 1024.5m, SyncKinds.Document, "Título «1»", "\uFEFFÄ\r\nمرحبا 👩‍👩‍👧\t<&>\n",
            Extra: """{"status":"Draft"}""");
        var mine = item with { Markdown = "start\n" + item.Markdown };
        var theirs = item with { Title = "Renamed", Markdown = item.Markdown + "end\n" };
        var push = new PushRequest(ProtocolVersion.Current, Id(3), [new(Id(4), null, item), new(Id(5), item, mine)]);
        var receipts = new PushResponse([new(Id(4), PushOutcome.Accepted, 1, item)], 1);
        var pull = new PullResponse([new(1, Id(4), Id(6), item)], 1, false);
        var text = new StringBuilder()
            .Append(JsonSerializer.Serialize(push, ProtocolJson.Default.PushRequest)).Append('\n')
            .Append(JsonSerializer.Serialize(receipts, ProtocolJson.Default.PushResponse)).Append('\n')
            .Append(JsonSerializer.Serialize(pull, ProtocolJson.Default.PullResponse)).Append('\n')
            .Append(JsonSerializer.Serialize(ThreeWay.Items(item, mine, theirs).Item!, ProtocolJson.Default.SyncItem)).Append('\n')
            .Append(ThreeWay.Items(item, mine with { Title = "A" }, theirs).Conflict).Append('\n');
        // What is read back is what was written.
        var again = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(push, ProtocolJson.Default.PushRequest), ProtocolJson.Default.PushRequest)!;
        text.Append(again.Operations[1].Base == item).Append('\n');
        return text.ToString();
    }
}
