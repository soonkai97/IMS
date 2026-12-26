using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace Ims.Api.Tests.Support;

/// <summary>Keeps what the host logs. Register it as <see cref="ILogEventSink"/> on a test host: the logging set-up reads its sinks from the services.</summary>
public sealed class LogEvents : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyList<LogEvent> Errors => [.. _events.Where(e => e.Level >= LogEventLevel.Error)];

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

    /// <summary>The status in the request line of <paramref name="path"/>; the line is written when the request has ended, also when nobody waits for the answer any more.</summary>
    public async Task<int> StatusOfAsync(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var line = _events.FirstOrDefault(e => e.Properties.ContainsKey("StatusCode") && e.Properties.TryGetValue("RequestPath", out var p) && p is ScalarValue { Value: string v } && v == path);
            if (line?.Properties["StatusCode"] is ScalarValue { Value: int status }) return status;
            await Task.Delay(50);
        }
        throw new TimeoutException($"No request line for {path}.");
    }
}
