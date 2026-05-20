using System.Text;
using Wap.Types;

namespace Wap.WABinary;

public class BinaryEncoder
{
    private readonly MemoryStream _stream = new();

    public byte[] Encode(BinaryNode node)
    {
        _stream.SetLength(0);
        WriteNode(node);
        return _stream.ToArray();
    }

    private void WriteNode(BinaryNode node)
    {
        var hasContent = node.Content != null;
        var attrCount = node.Attrs.Count;
        var listSize = 1 + 2 * attrCount + (hasContent ? 1 : 0);

        WriteListStart(listSize);
        WriteString(node.Tag);
        WriteAttributes(node.Attrs);

        if (node.Content is BinaryNodeBytes bytes)
            WriteByteArray(bytes.Data);
        else if (node.Content is BinaryNodeString str)
            WriteString(str.Value);
        else if (node.Content is BinaryNodeList list)
            WriteChildren(list.Nodes);
    }

    private void WriteAttributes(Dictionary<string, string> attrs)
    {
        foreach (var (key, value) in attrs)
        {
            WriteString(key);
            WriteString(value);
        }
    }

    private void WriteChildren(BinaryNode[] children)
    {
        WriteListStart(children.Length);
        foreach (var child in children)
            WriteNode(child);
    }

    private void WriteListStart(int length)
    {
        if (length == 0)
        {
            WriteByte(Constants.ListEmpty);
        }
        else if (length < 256)
        {
            WriteByte(Constants.ListEight);
            WriteByte((byte)length);
        }
        else
        {
            WriteByte(Constants.ListSixteen);
            WriteUint16((ushort)length);
        }
    }

    private void WriteString(string value)
    {
        var tokenIndex = FindTokenIndex(value);
        if (tokenIndex >= 0)
        {
            WriteByte((byte)tokenIndex);
            return;
        }

        if (TryWriteJid(value))
            return;

        if (TryWriteNibble(value))
            return;

        WriteStringRaw(value);
    }

    private bool TryWriteJid(string value)
    {
        var atIndex = value.IndexOf('@');
        if (atIndex < 0) return false;

        var user = value[..atIndex];
        var server = value[(atIndex + 1)..];

        var colonIndex = user.IndexOf(':');
        if (colonIndex >= 0)
        {
            WriteByte(Constants.AdJid);
            var agent = byte.Parse(user[(colonIndex + 1)..]);
            var device = (byte)0;
            WriteByte(agent);
            WriteByte(device);
            WriteString(user[..colonIndex]);
        }
        else
        {
            WriteByte(Constants.JidPair);
            if (string.IsNullOrEmpty(user))
                WriteByte(Constants.ListEmpty);
            else
                WriteString(user);
        }

        WriteString(server);
        return true;
    }

    private bool TryWriteNibble(string value)
    {
        if (value.Length == 0 || value.Length > Constants.PackedMax)
            return false;

        if (IsNibbleEncodable(value))
        {
            WritePackedBytes(value, Constants.Nibble8, Constants.NibbleChars);
            return true;
        }

        if (IsHexEncodable(value))
        {
            WritePackedBytes(value, Constants.Hex8, Constants.HexChars);
            return true;
        }

        return false;
    }

    private void WritePackedBytes(string value, byte tag, char[] charMap)
    {
        WriteByte(tag);
        var roundedLength = (byte)((value.Length + 1) / 2);
        var flag = value.Length % 2 != 0 ? (byte)0x80 : (byte)0;
        WriteByte((byte)(roundedLength | flag));

        for (var i = 0; i < value.Length; i += 2)
        {
            var high = Array.IndexOf(charMap, value[i]);
            var low = i + 1 < value.Length ? Array.IndexOf(charMap, value[i + 1]) : 0;
            WriteByte((byte)((high << 4) | low));
        }
    }

    private void WriteStringRaw(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteByteArray(bytes);
    }

    private void WriteByteArray(byte[] data)
    {
        if (data.Length < 256)
        {
            WriteByte(Constants.Binary8);
            WriteByte((byte)data.Length);
        }
        else if (data.Length < (1 << 20))
        {
            WriteByte(Constants.Binary20);
            WriteByte((byte)((data.Length >> 16) & 0x0F));
            WriteByte((byte)(data.Length >> 8));
            WriteByte((byte)data.Length);
        }
        else
        {
            WriteByte(Constants.Binary32);
            WriteUint32((uint)data.Length);
        }
        _stream.Write(data);
    }

    private void WriteUint16(ushort value)
    {
        WriteByte((byte)(value >> 8));
        WriteByte((byte)value);
    }

    private void WriteUint32(uint value)
    {
        WriteByte((byte)(value >> 24));
        WriteByte((byte)(value >> 16));
        WriteByte((byte)(value >> 8));
        WriteByte((byte)value);
    }

    private void WriteByte(byte b) => _stream.WriteByte(b);

    private static int FindTokenIndex(string value)
    {
        for (var i = 0; i < Constants.SingleByteTokens.Length; i++)
        {
            if (Constants.SingleByteTokens[i] == value)
                return i;
        }
        return -1;
    }

    private static bool IsNibbleEncodable(string value) =>
        value.All(c => c is >= '0' and <= '9' or '-' or '.');

    private static bool IsHexEncodable(string value) =>
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
