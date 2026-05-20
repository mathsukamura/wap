namespace Wap.Types;

public class BinaryNode
{
    public string Tag { get; set; } = string.Empty;
    public Dictionary<string, string> Attrs { get; set; } = new();
    public BinaryNodeContent? Content { get; set; }

    public string? GetAttr(string key) =>
        Attrs.TryGetValue(key, out var value) ? value : null;

    public BinaryNode? FindChild(string tag) =>
        Children?.FirstOrDefault(c => c.Tag == tag);

    public IEnumerable<BinaryNode> FindChildren(string tag) =>
        Children?.Where(c => c.Tag == tag) ?? [];

    public BinaryNode[] Children =>
        Content is BinaryNodeList list ? list.Nodes : [];

    public byte[]? ContentBytes =>
        Content is BinaryNodeBytes bytes ? bytes.Data : null;
}

public abstract class BinaryNodeContent;

public class BinaryNodeBytes(byte[] data) : BinaryNodeContent
{
    public byte[] Data { get; } = data;
}

public class BinaryNodeList(BinaryNode[] nodes) : BinaryNodeContent
{
    public BinaryNode[] Nodes { get; } = nodes;
}

public class BinaryNodeString(string value) : BinaryNodeContent
{
    public string Value { get; } = value;
}
