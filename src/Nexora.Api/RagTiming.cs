using System.Diagnostics;

namespace Nexora.Api;

internal sealed class RagTiming(HttpResponse response) : IDisposable
{
    private readonly long _started = Stopwatch.GetTimestamp();
    private readonly List<string> _measurements = [];
    private string? _stage;
    private long _stageStarted;

    internal void Start(string stage)
    {
        var now = Stopwatch.GetTimestamp();
        CompleteStage(now);
        _stage = stage;
        _stageStarted = now;
    }

    public void Dispose()
    {
        var now = Stopwatch.GetTimestamp();
        CompleteStage(now);
        Add("api", _started, now);
        response.Headers.Append("Server-Timing", string.Join(", ", _measurements));
    }

    private void CompleteStage(long now)
    {
        if (_stage is not null)
            Add(_stage, _stageStarted, now);
    }

    private void Add(string name, long start, long end) =>
        _measurements.Add(FormattableString.Invariant($"{name};dur={Stopwatch.GetElapsedTime(start, end).TotalMilliseconds:F2}"));
}
