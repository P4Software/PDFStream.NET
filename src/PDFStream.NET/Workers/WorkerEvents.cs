using System.Drawing;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;

namespace PDFStream.NET.Workers;

/// <summary>What the parent wants to hear about a job besides its result. The numbers are part of the protocol.</summary>
[Flags]
internal enum WantedEvents
{
    /// <summary>Nothing: nobody listens to the events of the job.</summary>
    None = 0,

    /// <summary>The record of the job, with the reply.</summary>
    Record = 1,

    /// <summary>Windows functions that fail, as they do.</summary>
    Failures = 2,

    /// <summary>What happens to single pages, as it happens.</summary>
    Pages = 4,
}

/// <summary>
/// Turns what happens during a job in a worker into frames, and those into events in the program that prints. The content
/// of such a frame is a number for the kind, then the values in the order of <see cref="IJobEvents"/>.
/// </summary>
internal static class WorkerEvents
{
    /// <summary>The longest content of a frame: more than the longest honest one, which has seven numbers.</summary>
    internal const int LongestContent = 256;

    /// <summary>
    /// The most pages the events of a job can be about when <see cref="PrintOptions.MaxPagesPerJob"/> sets no limit. It is
    /// 20,000 reams of paper, so no job comes near it. The flood of a hostile worker stops there.
    /// </summary>
    internal const int MostPages = 10_000_000;

    /// <summary>
    /// How many events that are not about a finished page may come, before the first page and more with each one. An honest
    /// job has three before its first page at most (looking at the queue), and three with a page (its fields were
    /// prepared, prepared again, a drawing function failed).
    /// </summary>
    internal const int OtherEventsAtFirst = 100;

    /// <inheritdoc cref="OtherEventsAtFirst"/>
    internal const int OtherEventsPerPage = 10;

    private enum Kind
    {
        PagePainted = 1,
        FormPagePrepared = 2,
        WindowsCallFailed = 3,
    }

    /// <summary>What to ask a worker for, given the report of the job in this process.</summary>
    internal static WantedEvents WantedFor(JobReport? report) =>
        report is null
            ? WantedEvents.None
            : WantedEvents.Record
                | (report.Events.WantsFailures ? WantedEvents.Failures : WantedEvents.None)
                | (report.Events.WantsPages ? WantedEvents.Pages : WantedEvents.None);

    /// <summary>
    /// The worker's side: sends everything at once and before the job goes on, so that it has arrived when the next page
    /// ends the process. It must be used by one thread at a time, and only until the reply is sent.
    /// </summary>
    internal sealed class Sender(Stream channel, WantedEvents wanted) : IJobEvents
    {
        private bool _broken;

        /// <inheritdoc/>
        public bool WantsFailures => wanted.HasFlag(WantedEvents.Failures);

        /// <inheritdoc/>
        public bool WantsPages => wanted.HasFlag(WantedEvents.Pages);

        /// <inheritdoc/>
        public void PagePainted(long job, int pageIndex, PictureReason why, int bands, Size size, TimeSpan duration)
        {
            if (WantsPages)
            {
                ContentWriter content = Begin(Kind.PagePainted);
                content.Write(pageIndex);
                content.Write((int)why);
                content.Write(bands);
                content.Write(size.Width);
                content.Write(size.Height);
                content.Write(duration.Ticks);
                Send(content);
            }
        }

        /// <inheritdoc/>
        public void FormPagePrepared(long job, int pageIndex, PagePreparation how, CopyRejection why)
        {
            if (WantsPages)
            {
                ContentWriter content = Begin(Kind.FormPagePrepared);
                content.Write(pageIndex);
                content.Write((int)how);
                content.Write((int)why);
                Send(content);
            }
        }

        /// <inheritdoc/>
        public void WindowsCallFailed(long job, WindowsCallFailure failure)
        {
            if (WantsFailures)
            {
                ContentWriter content = Begin(Kind.WindowsCallFailed);
                content.Write(failure.ErrorCode);
                content.Write(failure.Call);
                Send(content);
            }
        }

        private static ContentWriter Begin(Kind kind)
        {
            var content = new ContentWriter();
            content.Write((int)kind);
            return content;
        }

        private void Send(ContentWriter content)
        {
            if (_broken)
            {
                return;
            }

            try
            {
                WorkerFrame.Write(channel, FrameType.Event, content.Content.Span);
            }
            catch (Exception)
            {
                // Normally the parent is gone, which cancels the job as well. An event must never make a job fail.
                _broken = true;
            }
        }
    }

    /// <summary>
    /// The parent's side: checks what came from the worker, which is not trusted, and raises it as the event of the job in
    /// this process. An event is raised before the next frame is read, so however many come, they take no memory.
    /// </summary>
    internal sealed class Receiver(JobReport? report, int maxPages)
    {
        private readonly WantedEvents _wanted = WantedFor(report);
        private readonly long _mostPages = maxPages > 0 ? maxPages : MostPages;
        private long _pages;
        private long _others;

        /// <summary>What the worker is asked for. It stays as it is for the whole job.</summary>
        internal WantedEvents Wanted => _wanted;

        /// <summary>Raises the event in a frame.</summary>
        /// <exception cref="WorkerProtocolException">It is not an event a job can have, or nobody asked for it.</exception>
        internal void Raise(byte[] content)
        {
            var reader = new ContentReader(content);
            int kind = reader.ReadInt32();
            if (!_wanted.HasFlag((Kind)kind == Kind.WindowsCallFailed ? WantedEvents.Failures : WantedEvents.Pages))
            {
                throw new WorkerProtocolException("It is an event that nobody asked for.");
            }

            switch ((Kind)kind)
            {
                case Kind.PagePainted:
                    int pageIndex = PageIndex(reader.ReadInt32());
                    PictureReason reason = Defined((PictureReason)reader.ReadInt32());
                    int bands = NotNegative(reader.ReadInt32());
                    var size = new Size(NotNegative(reader.ReadInt32()), NotNegative(reader.ReadInt32()));
                    long ticks = reader.ReadInt64();
                    Expect(ticks >= 0, "duration");
                    Expect(reason != PictureReason.None || bands == 0, "number of pictures");
                    reader.ExpectEnd();
                    Count(ref _pages, _mostPages);
                    report!.PagePainted(pageIndex, reason, bands, size, TimeSpan.FromTicks(ticks));
                    break;

                case Kind.FormPagePrepared:
                    int formPage = PageIndex(reader.ReadInt32());
                    PagePreparation how = Defined((PagePreparation)reader.ReadInt32());
                    CopyRejection why = Defined((CopyRejection)reader.ReadInt32());
                    Expect(how != PagePreparation.NoFormFields, "preparation");
                    reader.ExpectEnd();
                    Count(ref _others, OtherEventsAtFirst + (OtherEventsPerPage * _pages));
                    report!.FormPagePrepared(formPage, how, why);
                    break;

                case Kind.WindowsCallFailed:
                    int errorCode = reader.ReadInt32();
                    string? call = reader.ReadText();
                    int known = Array.IndexOf(WindowsCallFailure.WhilePrinting, call);
                    Expect(known >= 0, "Windows function");
                    reader.ExpectEnd();
                    Count(ref _others, OtherEventsAtFirst + (OtherEventsPerPage * _pages));
                    report!.WindowsCallFailed(new WindowsCallFailure(WindowsCallFailure.WhilePrinting[known], errorCode));
                    break;

                default:
                    throw new WorkerProtocolException($"There is no event of kind {kind}.");
            }
        }

        private static void Count(ref long events, long most)
        {
            if (++events > most)
            {
                throw new WorkerProtocolException($"More than {most} events of one sort came, which is more than the job can have.");
            }
        }

        private static int PageIndex(int value)
        {
            // The event counts pages from 1.
            Expect(value is >= 0 and < int.MaxValue, "page");
            return value;
        }

        private static int NotNegative(int value)
        {
            Expect(value >= 0, "size or number of pictures");
            return value;
        }

        private static T Defined<T>(T value)
            where T : struct, Enum
        {
            Expect(Enum.IsDefined(value), typeof(T).Name);
            return value;
        }

        private static void Expect(bool valid, string what)
        {
            // What it was instead is not repeated: it can be a text.
            if (!valid)
            {
                throw new WorkerProtocolException($"An event has a wrong value: {what}.");
            }
        }
    }
}
