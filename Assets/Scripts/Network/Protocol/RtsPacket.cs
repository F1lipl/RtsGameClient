using System;

[Flags]
public enum RtsPacketFlags : ushort
{
    None = 0,
    Compressed = 1 << 0,
    CompressionLz4 = 1 << 1,
    CompressionZstd = 2 << 1,
    CompressionGzip = 3 << 1,
}

public struct RtsPacketHeader
{
    public ushort Magic;
    public ushort MessageId;
    public ushort Flags;
    public uint BodyLength;

    public int PacketLength
    {
        get { return RtsPacketCodec.HeaderLength + (int)BodyLength; }
    }
}

public struct RtsPacket
{
    public RtsPacketHeader Header;
    public byte[] Body;

    public RtsMessageId MessageId
    {
        get { return (RtsMessageId)Header.MessageId; }
    }

    public RtsPacketFlags Flags
    {
        get { return (RtsPacketFlags)Header.Flags; }
    }
}

public static class RtsPacketCodec
{
    public const ushort Magic = 0x5254;
    public const int MagicOffset = 0;
    public const int MessageIdOffset = 2;
    public const int FlagsOffset = 4;
    public const int BodyLengthOffset = 6;
    public const int HeaderLength = 10;
    public const int MaxBodyLength = 64 * 1024;

    private static readonly byte[] EmptyBody = new byte[0];

    public static byte[] Encode(RtsMessageId messageId, byte[] body, RtsPacketFlags flags = RtsPacketFlags.None)
    {
        return Encode((ushort)messageId, body, (ushort)flags);
    }

    public static byte[] Encode(ushort messageId, byte[] body, ushort flags = 0)
    {
        if (body == null)
            body = EmptyBody;

        if (body.Length > MaxBodyLength)
            throw new ArgumentOutOfRangeException("body", "packet body is larger than MaxBodyLength");

        byte[] packet = new byte[HeaderLength + body.Length];
        WriteUInt16(packet, MagicOffset, Magic);
        WriteUInt16(packet, MessageIdOffset, messageId);
        WriteUInt16(packet, FlagsOffset, flags);
        WriteUInt32(packet, BodyLengthOffset, (uint)body.Length);

        if (body.Length > 0)
            Buffer.BlockCopy(body, 0, packet, HeaderLength, body.Length);

        return packet;
    }

    public static bool TryDecodeHeader(byte[] buffer, int offset, int available, out RtsPacketHeader header)
    {
        header = default(RtsPacketHeader);

        if (!CanRead(buffer, offset, available, HeaderLength))
            return false;

        ushort magic = ReadUInt16(buffer, offset + MagicOffset);
        if (magic != Magic)
            return false;

        uint bodyLength = ReadUInt32(buffer, offset + BodyLengthOffset);
        if (bodyLength > MaxBodyLength)
            return false;

        header = new RtsPacketHeader
        {
            Magic = magic,
            MessageId = ReadUInt16(buffer, offset + MessageIdOffset),
            Flags = ReadUInt16(buffer, offset + FlagsOffset),
            BodyLength = bodyLength
        };

        return true;
    }

    public static bool TryDecodePacket(byte[] buffer, int offset, int available, out RtsPacket packet, out int consumed)
    {
        packet = default(RtsPacket);
        consumed = 0;

        RtsPacketHeader header;
        if (!TryDecodeHeader(buffer, offset, available, out header))
            return false;

        int packetLength = header.PacketLength;
        if (!CanRead(buffer, offset, available, packetLength))
            return false;

        byte[] body = EmptyBody;
        if (header.BodyLength > 0)
        {
            body = new byte[(int)header.BodyLength];
            Buffer.BlockCopy(buffer, offset + HeaderLength, body, 0, (int)header.BodyLength);
        }

        packet = new RtsPacket
        {
            Header = header,
            Body = body
        };
        consumed = packetLength;
        return true;
    }

    private static bool CanRead(byte[] buffer, int offset, int available, int required)
    {
        if (buffer == null || offset < 0 || available < 0 || required < 0)
            return false;

        if (offset > buffer.Length)
            return false;

        if (available > buffer.Length - offset)
            return false;

        return available >= required;
    }

    private static ushort ReadUInt16(byte[] buffer, int offset)
    {
        return (ushort)((buffer[offset] << 8) | buffer[offset + 1]);
    }

    private static uint ReadUInt32(byte[] buffer, int offset)
    {
        return ((uint)buffer[offset] << 24) |
               ((uint)buffer[offset + 1] << 16) |
               ((uint)buffer[offset + 2] << 8) |
               buffer[offset + 3];
    }

    private static void WriteUInt16(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)(value >> 8);
        buffer[offset + 1] = (byte)value;
    }

    private static void WriteUInt32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }
}
