namespace WebMonitor.Input;

public sealed record PointerEvent(
    string Type,
    double X,
    double Y,
    int Button,
    long ClientTimestampMs);
