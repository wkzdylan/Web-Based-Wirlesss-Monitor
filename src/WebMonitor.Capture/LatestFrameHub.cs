using System.Threading.Channels;

namespace WebMonitor.Capture;

public sealed class LatestFrameHub
{
    private readonly object _gate = new();
    private EncodedFrame? _latest;
    private long _sequence;
    private readonly List<Channel<long>> _subscribers = new();

    public EncodedFrame? GetLatest()
    {
        lock (_gate)
            return _latest;
    }

    public void Publish(RawFrame raw, byte[] jpeg)
    {
        Channel<long>[] subs;
        EncodedFrame frame;

        lock (_gate)
        {
            var seq = Interlocked.Increment(ref _sequence);
            frame = new EncodedFrame(raw.Width, raw.Height, raw.TimestampTicks, seq, jpeg);
            _latest = frame;
            subs = _subscribers.ToArray();
        }

        foreach (var ch in subs)
            ch.Writer.TryWrite(frame.Sequence);
    }

    public ChannelReader<long> Subscribe()
    {
        var ch = Channel.CreateUnbounded<long>(new UnboundedChannelOptions
        {
            AllowSynchronousContinuations = true,
            SingleReader = true,
            SingleWriter = false
        });

        lock (_gate)
            _subscribers.Add(ch);

        return ch.Reader;
    }

    public void Unsubscribe(ChannelReader<long> reader)
    {
        lock (_gate)
        {
            var found = _subscribers.FirstOrDefault(c => c.Reader == reader);
            if (found is null)
                return;
            _subscribers.Remove(found);
            found.Writer.TryComplete();
        }
    }
}

