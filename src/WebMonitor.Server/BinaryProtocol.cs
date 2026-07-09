using System.Buffers.Binary;
using WebMonitor.Capture;

namespace WebMonitor.Server;

public static class BinaryProtocol
{
    public static ReadOnlyMemory<byte> Pack(EncodedFrame frame)
    {
        var headerSize = 16;
        var buffer = new byte[headerSize + frame.Jpeg.Length];
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(0, 8), frame.Sequence);
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(8, 8), frame.TimestampTicks);
        frame.Jpeg.CopyTo(buffer, headerSize);
        return buffer;
    }
}

