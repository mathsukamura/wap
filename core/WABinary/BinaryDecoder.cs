using System.Text;
using Wap.Types;

namespace Wap.WABinary;

public class BinaryDecoder
{
    private byte[] _data = [];
    private int _position;

    public BinaryNode Decode(byte[] data)
    {
        _data = data;
        _position = 0;
        return ReadNode();
    }

    private BinaryNode ReadNode()
    {
        var listSize = ReadListSize();
        if (listSize == 0)
            throw new InvalidOperationException("Empty node");

        var tag = ReadString();
        var attrs = ReadAttributes((listSize - 1) >> 1);
        var hasContent = listSize % 2 == 0;

        BinaryNodeContent? content = null;
        if (hasContent)
            content = ReadContent();

        return new BinaryNode
        {
            Tag = tag,
            Attrs = attrs,
            Content = content
        };
    }

    private BinaryNodeContent ReadContent()
    {
        var tag = PeekByte();

        if (tag is Constants.ListEight or Constants.ListSixteen)
            return new BinaryNodeList(ReadNodeList());

        if (tag is Constants.Binary8 or Constants.Binary20 or Constants.Binary32)
            return new BinaryNodeBytes(ReadBytes());

        return new BinaryNodeString(ReadString());
    }

    private BinaryNode[] ReadNodeList()
    {
        var size = ReadListSize();
        var nodes = new BinaryNode[size];
        for (var i = 0; i < size; i++)
            nodes[i] = ReadNode();
        return nodes;
    }

    private Dictionary<string, string> ReadAttributes(int count)
    {
        var attrs = new Dictionary<string, string>(count);
        for (var i = 0; i < count; i++)
        {
            var key = ReadString();
            var value = ReadString();
            attrs[key] = value;
        }
        return attrs;
    }

    private string ReadString()
    {
        var tag = ReadByte();
        return ReadStringFromTag(tag);
    }

    private string ReadStringFromTag(byte tag)
    {
        if (tag < Constants.SingleByteTokens.Length && tag >= 3)
            return Constants.SingleByteTokens[tag];

        return tag switch
        {
            Constants.Dictionary0 => Constants.SingleByteTokens[ReadByte()],
            Constants.Dictionary1 => ReadDoubleDictString(1),
            Constants.Dictionary2 => ReadDoubleDictString(2),
            Constants.Dictionary3 => ReadDoubleDictString(3),
            Constants.ListEmpty => "",
            Constants.Binary8 => ReadStringFromBytes(ReadByte()),
            Constants.Binary20 => ReadStringFromBytes(ReadInt20()),
            Constants.Binary32 => ReadStringFromBytes((int)ReadUint32()),
            Constants.JidPair => ReadJidPair(),
            Constants.AdJid => ReadAdJid(),
            Constants.Nibble8 => ReadPackedString(Constants.NibbleChars),
            Constants.Hex8 => ReadPackedString(Constants.HexChars),
            _ => throw new InvalidOperationException($"Unknown string tag: {tag}")
        };
    }

    private string ReadDoubleDictString(int tableIndex)
    {
        var idx = ReadByte();
        var table = tableIndex switch
        {
            1 => Constants.DictionaryTokens1,
            2 => Constants.DictionaryTokens2,
            3 => Constants.DictionaryTokens3,
            _ => null
        };
        return table != null && idx < table.Length ? table[idx] : $"dict:{tableIndex}:{idx}";
    }

    private string ReadJidPair()
    {
        var user = ReadString();
        var server = ReadString();
        return string.IsNullOrEmpty(user) ? $"@{server}" : $"{user}@{server}";
    }

    private string ReadAdJid()
    {
        var agent = ReadByte();
        var device = ReadByte();
        var user = ReadString();
        return $"{user}:{agent}@s.whatsapp.net";
    }

    private string ReadPackedString(char[] charMap)
    {
        var startByte = ReadByte();
        var sb = new StringBuilder();
        var nibbleCount = (startByte & 0x7F) * 2;
        var isOdd = (startByte & 0x80) != 0;

        for (var i = 0; i < nibbleCount; i++)
        {
            var byteVal = PeekByteAt(_position + i / 2);
            var nibble = (i % 2 == 0) ? (byteVal >> 4) : (byteVal & 0x0F);

            if (isOdd && i == nibbleCount - 1)
                break;

            sb.Append(charMap[nibble]);
        }

        _position += (nibbleCount + 1) / 2;
        return sb.ToString();
    }

    private string ReadStringFromBytes(int length) =>
        Encoding.UTF8.GetString(ReadRawBytes(length));

    private byte[] ReadBytes()
    {
        var tag = ReadByte();
        var length = tag switch
        {
            Constants.Binary8 => ReadByte(),
            Constants.Binary20 => ReadInt20(),
            Constants.Binary32 => (int)ReadUint32(),
            _ => throw new InvalidOperationException($"Unknown binary tag: {tag}")
        };
        return ReadRawBytes(length);
    }

    private int ReadListSize()
    {
        var tag = ReadByte();
        return tag switch
        {
            Constants.ListEmpty => 0,
            Constants.ListEight => ReadByte(),
            Constants.ListSixteen => (ReadByte() << 8) | ReadByte(),
            _ => throw new InvalidOperationException($"Unknown list tag: {tag}")
        };
    }

    private int ReadInt20() =>
        ((ReadByte() & 0x0F) << 16) | (ReadByte() << 8) | ReadByte();

    private uint ReadUint32() =>
        (uint)((ReadByte() << 24) | (ReadByte() << 16) | (ReadByte() << 8) | ReadByte());

    private byte ReadByte() => _data[_position++];

    private byte PeekByte() => _data[_position];

    private byte PeekByteAt(int pos) => _data[pos];

    private byte[] ReadRawBytes(int length)
    {
        var result = _data[_position..(_position + length)];
        _position += length;
        return result;
    }
}
