using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using Xunit;

namespace PDFStream.NET.Tests.Diagnostics;

/// <summary>One event as a listener got it.</summary>
/// <param name="Id">The event's number.</param>
/// <param name="Name">The event's name.</param>
/// <param name="Level">The event's level.</param>
/// <param name="Payload">The values by name.</param>
/// <param name="Text">Everything of the event that is text: the values, their names, the event's name and its message.</param>
internal sealed record RecordedEvent(int Id, string? Name, EventLevel Level, IReadOnlyDictionary<string, object?> Payload, IReadOnlyList<string> Text)
{
    /// <summary>A value of the payload.</summary>
    public object? this[string name] => Payload[name];
}

/// <summary>
/// Listens to the library's events in the test process and gives a test those of its own jobs. The listener hears every
/// print in the process, and tests run in parallel; an event is raised on the thread that prints, so the thread says
/// which test it belongs to.
/// </summary>
internal sealed class DiagnosticListener : EventListener
{
    // Field initialisers run before the base constructor, which already calls the methods below.
    private readonly ConcurrentQueue<(int Thread, RecordedEvent Event)> _events = new();
    private volatile bool _insideTheLock;

    /// <summary>Starts listening, with every keyword.</summary>
    /// <param name="level">The most detailed level to listen to.</param>
    public DiagnosticListener(EventLevel level = EventLevel.Verbose) => EnableEvents(PdfStreamEventSource.Log, level, EventKeywords.All);

    /// <summary>Runs something on this thread and returns the events it raised, in order.</summary>
    public IReadOnlyList<RecordedEvent> Record(Action action)
    {
        int thread = Environment.CurrentManagedThreadId;
        int before = _events.Count(entry => entry.Thread == thread);
        action();
        RecordedEvent[] events = _events.Where(entry => entry.Thread == thread).Skip(before).Select(entry => entry.Event).ToArray();

        Assert.False(_insideTheLock, "An event was raised while the PDFium lock was held, so a slow listener would stop every other print.");

        // EventSource reports its own mistakes, such as a payload that does not fit the event, as event 0.
        Assert.DoesNotContain(events, recorded => recorded.Id == 0);
        return events;
    }

    /// <inheritdoc/>
    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventSource.Name != PdfStreamEventSource.SourceName)
        {
            return;
        }

        _insideTheLock |= Monitor.IsEntered(PdfiumLibrary.Sync);
        string[] names = eventData.PayloadNames?.ToArray() ?? [];
        object?[] values = eventData.Payload?.ToArray() ?? [];
        var payload = new Dictionary<string, object?>();
        for (int i = 0; i < names.Length; i++)
        {
            payload.Add(names[i], values[i]);
        }

        string[] text = [.. values.Select(value => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty), .. names, eventData.EventName ?? string.Empty, eventData.Message ?? string.Empty];
        _events.Enqueue((Environment.CurrentManagedThreadId, new RecordedEvent(eventData.EventId, eventData.EventName, eventData.Level, payload, text)));
    }
}
