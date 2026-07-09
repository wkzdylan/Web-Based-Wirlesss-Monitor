using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace WebMonitor.Server;

public static class MdnsPacket
{
    public readonly record struct ParsedQuery(IReadOnlyList<string> Names);

    public static ParsedQuery? TryParseQuery(byte[] data)
    {
        if (data.Length < 12)
            return null;

        var flags = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(2, 2));
        var isResponse = (flags & 0x8000) != 0;
        if (isResponse)
            return null;

        var qdCount = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4, 2));
        if (qdCount == 0)
            return null;

        var offset = 12;
        var names = new List<string>();
        for (var i = 0; i < qdCount; i++)
        {
            var name = ReadName(data, ref offset);
            if (name is null)
                return null;
            names.Add(name);
            if (offset + 4 > data.Length)
                return null;
            offset += 4;
        }

        return new ParsedQuery(names);
    }

    public static byte[] BuildAnnouncement(
        string hostName,
        string httpService,
        string httpInstance,
        string wmService,
        string wmInstance,
        ushort port,
        IPAddress ipv4)
    {
        return BuildResponse(hostName, httpService, httpInstance, wmService, wmInstance, port, ipv4);
    }

    public static byte[] BuildResponse(
        string hostName,
        string httpService,
        string httpInstance,
        string wmService,
        string wmInstance,
        ushort port,
        IPAddress ipv4)
    {
        var w = new DnsWriter();
        w.WriteHeaderResponse();

        w.WritePtrRecord(httpService, httpInstance, ttlSeconds: 120);
        w.WritePtrRecord(wmService, wmInstance, ttlSeconds: 120);

        w.WriteSrvRecord(httpInstance, port, hostName, ttlSeconds: 120);
        w.WriteTxtRecord(httpInstance, ["path=/"], ttlSeconds: 120);

        w.WriteSrvRecord(wmInstance, port, hostName, ttlSeconds: 120);
        w.WriteTxtRecord(wmInstance, ["path=/"], ttlSeconds: 120);

        w.WriteARecord(hostName, ipv4, ttlSeconds: 120);

        return w.ToArray();
    }

    private static string? ReadName(byte[] data, ref int offset)
    {
        var labels = new List<string>();
        var jumped = false;
        var jumpOffset = 0;

        while (offset < data.Length)
        {
            var len = data[offset++];
            if (len == 0)
                break;

            if ((len & 0xC0) == 0xC0)
            {
                if (offset >= data.Length)
                    return null;
                var ptr = ((len & 0x3F) << 8) | data[offset++];
                if (!jumped)
                {
                    jumped = true;
                    jumpOffset = offset;
                }
                offset = ptr;
                continue;
            }

            if (offset + len > data.Length)
                return null;
            labels.Add(Encoding.ASCII.GetString(data, offset, len));
            offset += len;
        }

        if (jumped)
            offset = jumpOffset;

        return string.Join(".", labels);
    }

    private sealed class DnsWriter
    {
        private readonly MemoryStream _ms = new();
        private int _answerCount;

        public void WriteHeaderResponse()
        {
            var header = new byte[12];
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(0, 2), 0);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2, 2), 0x8400);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4, 2), 0);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6, 2), 0);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8, 2), 0);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10, 2), 0);
            _ms.Write(header);
        }

        public void WritePtrRecord(string name, string instance, int ttlSeconds)
        {
            WriteName(name);
            WriteU16(12);
            WriteU16(1);
            WriteU32((uint)ttlSeconds);
            using var tmp = new MemoryStream();
            var before = _ms.Position;
            _ms.Write([0, 0], 0, 2);
            var rdStart = _ms.Position;
            WriteName(instance);
            var rdLen = (ushort)(_ms.Position - rdStart);
            _ms.Position = before;
            WriteU16(rdLen);
            _ms.Position = _ms.Length;
            _answerCount++;
            PatchAnswerCount();
        }

        public void WriteSrvRecord(string name, ushort port, string target, int ttlSeconds)
        {
            WriteName(name);
            WriteU16(33);
            WriteU16(0x8001);
            WriteU32((uint)ttlSeconds);
            var before = _ms.Position;
            _ms.Write([0, 0], 0, 2);
            var rdStart = _ms.Position;
            WriteU16(0);
            WriteU16(0);
            WriteU16(port);
            WriteName(target);
            var rdLen = (ushort)(_ms.Position - rdStart);
            _ms.Position = before;
            WriteU16(rdLen);
            _ms.Position = _ms.Length;
            _answerCount++;
            PatchAnswerCount();
        }

        public void WriteTxtRecord(string name, string[] txt, int ttlSeconds)
        {
            WriteName(name);
            WriteU16(16);
            WriteU16(0x8001);
            WriteU32((uint)ttlSeconds);
            var before = _ms.Position;
            _ms.Write([0, 0], 0, 2);
            var rdStart = _ms.Position;
            foreach (var s in txt)
            {
                var b = Encoding.UTF8.GetBytes(s);
                _ms.WriteByte((byte)Math.Clamp(b.Length, 0, 255));
                _ms.Write(b, 0, Math.Min(255, b.Length));
            }
            var rdLen = (ushort)(_ms.Position - rdStart);
            _ms.Position = before;
            WriteU16(rdLen);
            _ms.Position = _ms.Length;
            _answerCount++;
            PatchAnswerCount();
        }

        public void WriteARecord(string name, IPAddress ipv4, int ttlSeconds)
        {
            var bytes = ipv4.GetAddressBytes();
            if (bytes.Length != 4)
                return;

            WriteName(name);
            WriteU16(1);
            WriteU16(0x8001);
            WriteU32((uint)ttlSeconds);
            WriteU16(4);
            _ms.Write(bytes, 0, 4);
            _answerCount++;
            PatchAnswerCount();
        }

        public byte[] ToArray() => _ms.ToArray();

        private void PatchAnswerCount()
        {
            var pos = _ms.Position;
            _ms.Position = 6;
            WriteU16((ushort)_answerCount);
            _ms.Position = pos;
        }

        private void WriteName(string dotted)
        {
            var parts = dotted.Split('.', StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in parts)
            {
                var b = Encoding.ASCII.GetBytes(p);
                _ms.WriteByte((byte)Math.Clamp(b.Length, 0, 63));
                _ms.Write(b, 0, Math.Min(63, b.Length));
            }
            _ms.WriteByte(0);
        }

        private void WriteU16(ushort v)
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(b, v);
            _ms.Write(b);
        }

        private void WriteU32(uint v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, v);
            _ms.Write(b);
        }
    }
}

