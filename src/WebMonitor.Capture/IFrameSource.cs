namespace WebMonitor.Capture;

public interface IFrameSource : IAsyncDisposable
{
    ValueTask<RawFrame> CaptureAsync(CancellationToken cancellationToken);
    (int width, int height) GetCurrentSize();
}

