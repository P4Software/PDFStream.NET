using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.TestWorker;
using PDFStream.NET.Workers;
using Xunit;

namespace PDFStream.NET.Tests.Workers;

/// <summary>What goes over the channel, and the structures Windows gets.</summary>
public sealed class WorkerProtocolTests
{
    /// <summary>
    /// Every option reaches the worker. The test goes through the properties of the class, so an option added later fails
    /// here until it is sent as well.
    /// </summary>
    [Fact]
    public void Every_option_arrives_unchanged()
    {
        var options = new PrintOptions
        {
            PrinterName = "Impresora ñ 測試",
            DocumentName = "half a surrogate pair: \ud83d, and a null: \0",
            Password = " password ",
            Pages = "1-3",
            Copies = 7,
            Duplex = Enum.GetValues<DuplexMode>()[^1],
            Color = false,
            Scale = Enum.GetValues<ScaleMode>()[^1],
            PaperSource = "Tray",
            OutputFile = @" folder\file.pdf",
            MaxPdfBytes = long.MaxValue,
            MaxPagesPerJob = int.MaxValue,
            Worker = new PrintWorkerOptions(),
        };

        WorkerRequest arrived = WorkerRequest.Read(new WorkerRequest(options, "es-PA", "de-DE", WantedEvents.Record | WantedEvents.Pages).Write().ToArray());

        Assert.Equal(("es-PA", "de-DE"), (arrived.UICulture, arrived.Culture));
        Assert.Equal(WantedEvents.Record | WantedEvents.Pages, arrived.Wanted);
        Assert.Equal(Path.GetFullPath(@"folder\file.pdf"), arrived.Options.OutputFileFullPath);
        Assert.Null(arrived.Options.Worker);
        var unset = new PrintOptions();
        Assert.All(typeof(PrintOptions).GetProperties().Where(p => p.Name != nameof(PrintOptions.Worker)), property =>
        {
            object? sent = property.GetValue(options);
            Assert.True(!Equals(sent, property.GetValue(unset)), $"{property.Name} has its default value here, so the test would not notice that it is missing.");
            Assert.Equal((property.Name, sent), (property.Name, property.GetValue(arrived.Options)));
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_colour_setting_and_missing_text_arrives(bool? color)
    {
        PrintOptions arrived = WorkerRequest.Read(WorkerRequest.Of(new PrintOptions { PrinterName = "P", Color = color, OutputFile = " " }, WantedEvents.None).Write().ToArray()).Options;

        Assert.Equal(color, arrived.Color);
        Assert.Null(arrived.Password);
        Assert.Null(arrived.OutputFileFullPath);
    }

    /// <summary>Any bytes at all give a result a job can have or the one exception the caller expects.</summary>
    [Fact]
    public void Random_replies_never_do_anything_else_than_fail()
    {
        var random = new Random(20261229);
        byte[] good = WorkerReply.Write(PrintResult.Failure(PrintStatus.UnknownError, "message", details: "details"), new JobRecord(3, 1, 1, CopyMaker.Driver, 2, -5, "System.Exception")).ToArray();
        for (int round = 0; round < 20_000; round++)
        {
            byte[] bytes = round % 2 == 0 ? new byte[random.Next(64)] : [.. good];
            if (round % 2 == 0)
            {
                random.NextBytes(bytes);
            }
            else
            {
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            }

            try
            {
                PrintResult result = WorkerReply.Read(bytes, maxPages: 5, hasRecord: true, out JobRecord? record);
                Assert.True(Enum.IsDefined(result.Status) && result.PagesPrinted is >= 0 and <= 5);
                Assert.True(record is { PageCount: >= -1, PagesAsCommands: >= 0, PagesAsPictures: >= 0, FailedPage: >= 0 } job && Enum.IsDefined(job.CopiesMadeBy) && !job.FailureType.Contains(' '));
            }
            catch (WorkerProtocolException)
            {
                // The expected failure.
            }
        }
    }

    [Fact]
    public void A_result_survives_the_channel()
    {
        PrintResult cancelled = WorkerReply.Read(WorkerReply.Write(PrintResult.Failure(PrintStatus.Cancelled, pagesPrinted: 4), null).ToArray(), 0, hasRecord: false, out _);
        PrintResult long_ = WorkerReply.Read(WorkerReply.Write(PrintResult.Failure(PrintStatus.UnknownError, "m", details: new string('d', WorkerReply.LongestDetails + 1)), null).ToArray(), 0, hasRecord: false, out _);

        Assert.Equal((PrintStatus.Cancelled, 4, Messages.Cancelled()), (cancelled.Status, cancelled.PagesPrinted, cancelled.Message));
        Assert.Equal(WorkerReply.LongestDetails, long_.Details!.Length);
    }

    /// <summary>
    /// The longest texts and the largest numbers fit into the frame, an HRESULT stays negative, and a generic type loses
    /// its arguments instead of the job its result.
    /// </summary>
    [Fact]
    public void A_record_survives_the_channel()
    {
        var sent = new JobRecord(int.MaxValue, int.MaxValue, 0, CopyMaker.Library, int.MaxValue, unchecked((int)0x80004005), typeof(GenericException<int>).FullName!);
        PrintResult result = PrintResult.Failure(PrintStatus.UnknownError, new string('m', WorkerReply.LongestMessage), details: new string('d', WorkerReply.LongestDetails));

        WorkerReply.Read(WorkerReply.Write(result, sent).ToArray(), 0, hasRecord: true, out JobRecord? arrived);

        Assert.Equal(sent with { FailureType = "PDFStream.NET.Tests.Workers.WorkerProtocolTests+GenericException`1" }, arrived);
        byte[] longest = WorkerReply.Write(result, sent with { FailureType = new string('T', WorkerReply.LongestType + 9) }).ToArray();
        Assert.Equal(WorkerReply.LongestContent, longest.Length);
        Assert.Throws<WorkerProtocolException>(() => WorkerReply.Read(longest, 0, hasRecord: false, out _));
        Assert.Throws<WorkerProtocolException>(() => WorkerReply.Read(WorkerReply.Write(result, null).ToArray(), 0, hasRecord: true, out _));
    }

    /// <summary>What is reported in a worker arrives in the program that prints as it was, with the number of its job.</summary>
    [Fact]
    public async Task Events_survive_the_channel_and_only_the_wanted_ones_are_sent()
    {
        void Report(IJobEvents events, long job)
        {
            events.PagePainted(job, 0, PictureReason.None, 0, new Size(4961, 7016), TimeSpan.FromTicks(12345));
            events.FormPagePrepared(job, 6, PagePreparation.PrivateCopy, CopyRejection.LooksDifferent);
            events.PagePainted(job, int.MaxValue - 1, PictureReason.NoMemoryForBitmaps, 9, new Size(int.MaxValue, 0), TimeSpan.MaxValue);
            Array.ForEach(WindowsCallFailure.WhilePrinting, name => events.WindowsCallFailed(job, new WindowsCallFailure(name, -5)));
        }

        foreach (WantedEvents wanted in new[] { WantedEvents.Record, WantedEvents.Record | WantedEvents.Failures, WantedEvents.Record | WantedEvents.Pages, WantedEvents.Record | WantedEvents.Failures | WantedEvents.Pages })
        {
            var expected = new RecordingEvents(wanted);
            var actual = new RecordingEvents(wanted);
            var channel = new MemoryStream();
            Report(expected, 42);
            Report(new WorkerEvents.Sender(channel, wanted), 0);
            var receiver = new WorkerEvents.Receiver(new JobReport(42, actual), 0);
            Assert.Equal(wanted, receiver.Wanted);

            channel.Position = 0;
            while (channel.Position < channel.Length)
            {
                receiver.Raise((await WorkerFrame.ReadAsync(channel, FrameType.Event, TestContext.Current.CancellationToken)).Content);
            }

            Assert.Equal(expected.Seen, actual.Seen);
            Assert.Equal((wanted.HasFlag(WantedEvents.Failures) ? WindowsCallFailure.WhilePrinting.Length : 0) + (wanted.HasFlag(WantedEvents.Pages) ? 3 : 0), actual.Seen.Count);
        }
    }

    /// <summary>Any bytes at all in the place of an event raise one that a job can have, or end in the one exception.</summary>
    [Fact]
    public void Random_events_never_do_anything_else_than_fail()
    {
        var random = new Random(20261229);
        var events = new RecordingEvents(WantedEvents.Record | WantedEvents.Failures | WantedEvents.Pages);
        for (int round = 0; round < 20_000; round++)
        {
            byte[] bytes = HostileEvents.Painted();
            bytes[0] = (byte)random.Next(5);
            for (int change = 0; change < random.Next(4); change++)
            {
                bytes[random.Next(4, bytes.Length)] = (byte)random.Next(256);
            }

            try
            {
                new WorkerEvents.Receiver(new JobReport(1, events), 0).Raise(random.Next(4) == 0 ? bytes[..random.Next(bytes.Length)] : bytes);
            }
            catch (WorkerProtocolException)
            {
                // The expected failure.
            }
        }

        // The events check themselves as they are recorded.
        Assert.NotEmpty(events.Seen);
    }

    /// <summary>The limits grow with the pages, so that an honest job of any length stays below them.</summary>
    [Fact]
    public async Task A_long_job_with_form_fields_stays_below_the_limits()
    {
        var channel = new MemoryStream();
        var receiver = new WorkerEvents.Receiver(new JobReport(1, new RecordingEvents(WantedEvents.Pages)), maxPages: 2000);
        var sender = new WorkerEvents.Sender(channel, receiver.Wanted);
        for (int page = 0; page < 2000; page++)
        {
            sender.FormPagePrepared(0, page, PagePreparation.Copy, CopyRejection.None);
            sender.FormPagePrepared(0, page, PagePreparation.PrivateCopy, CopyRejection.LooksDifferent);
            sender.PagePainted(0, page, PictureReason.None, 0, new Size(1, 1), TimeSpan.Zero);
        }

        channel.Position = 0;
        while (channel.Position < channel.Length)
        {
            receiver.Raise((await WorkerFrame.ReadAsync(channel, FrameType.Event, TestContext.Current.CancellationToken)).Content);
        }
    }

    /// <summary>A length is refused before memory is taken for it, whatever the type.</summary>
    [Theory]
    [InlineData(1, 257)]
    [InlineData(2, (64 * 1024 * 1024) + 1)]
    [InlineData(4, 1)]
    [InlineData(5, WorkerReply.LongestContent + 1)]
    [InlineData(5, -1)]
    [InlineData(3, -1)]
    [InlineData(6, WorkerEvents.LongestContent + 1)]
    [InlineData(6, -1)]
    [InlineData(7, 5)]
    [InlineData(7, -1)]
    public async Task A_frame_that_claims_too_much_is_refused(byte type, int length)
    {
        var channel = new MemoryStream([type, .. BitConverter.GetBytes(length)]);

        await Assert.ThrowsAsync<WorkerProtocolException>(() => WorkerFrame.ReadAsync(channel, (FrameType)type, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The sizes the C declarations on learn.microsoft.com have with the packing of the Windows SDK. A wrong field would
    /// make Windows read a limit from the wrong place.
    /// </summary>
    [Fact]
    public void The_structures_have_the_size_Windows_expects()
    {
        bool is64Bit = Environment.Is64BitProcess;

        Assert.Equal(is64Bit ? 104 : 68, Marshal.SizeOf<WorkerNative.StartupInfo>());
        Assert.Equal(is64Bit ? 24 : 16, Marshal.SizeOf<WorkerNative.ProcessInformation>());
        Assert.Equal(is64Bit ? 64 : 48, Marshal.SizeOf<WorkerNative.BasicLimitInformation>());
        Assert.Equal(48, Marshal.SizeOf<WorkerNative.IoCounters>());
        Assert.Equal(is64Bit ? 144 : 112, Marshal.SizeOf<WorkerNative.ExtendedLimitInformation>());
        Assert.Equal(is64Bit ? 112 : 96, (int)Marshal.OffsetOf<WorkerNative.ExtendedLimitInformation>(nameof(WorkerNative.ExtendedLimitInformation.ProcessMemoryLimit)));
    }

    /// <summary>Every native function of the worker code reports its error, or a failure would be described with a stale one.</summary>
    [Fact]
    public void Every_function_keeps_the_error_code()
    {
        MethodInfo[] imports = typeof(WorkerNative).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(m => m.GetCustomAttribute<DllImportAttribute>() is not null).ToArray();

        Assert.NotEmpty(imports);
        Assert.All(imports, import => Assert.True(import.GetCustomAttribute<DllImportAttribute>()!.SetLastError, import.Name));
    }

    private sealed class GenericException<T> : Exception;

    /// <summary>Keeps the events as text, and checks that each of them is one a job can have.</summary>
    private sealed class RecordingEvents(WantedEvents wanted) : IJobEvents
    {
        public List<string> Seen { get; } = [];

        public bool WantsFailures => wanted.HasFlag(WantedEvents.Failures);

        public bool WantsPages => wanted.HasFlag(WantedEvents.Pages);

        public void PagePainted(long job, int pageIndex, PictureReason why, int bands, Size size, TimeSpan duration)
        {
            Assert.True(pageIndex is >= 0 and < int.MaxValue && bands >= 0 && size is { Width: >= 0, Height: >= 0 } && duration >= TimeSpan.Zero && Enum.IsDefined(why));
            Add(WantsPages, $"{job} {pageIndex} {why} {bands} {size} {duration}");
        }

        public void FormPagePrepared(long job, int pageIndex, PagePreparation how, CopyRejection why)
        {
            Assert.True(pageIndex is >= 0 and < int.MaxValue && Enum.IsDefined(how) && Enum.IsDefined(why));
            Add(WantsPages, $"{job} {pageIndex} {how} {why}");
        }

        public void WindowsCallFailed(long job, WindowsCallFailure failure)
        {
            Assert.Contains(failure.Call, WindowsCallFailure.WhilePrinting);
            Add(WantsFailures, $"{job} {failure}");
        }

        private void Add(bool wants, string text)
        {
            if (wants)
            {
                Seen.Add(text);
            }
        }
    }
}
