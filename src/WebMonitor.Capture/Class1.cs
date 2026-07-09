namespace WebMonitor.Capture;

public readonly record struct RawFrame(
    int Width,
    int Height,
    int Stride,
    long TimestampTicks,
    byte[] Bgra32);

public readonly record struct EncodedFrame(
    int Width,
    int Height,
    long TimestampTicks,
    long Sequence,
    byte[] Jpeg);
