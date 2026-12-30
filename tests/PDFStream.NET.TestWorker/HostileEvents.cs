using PDFStream.NET.Diagnostics;
using PDFStream.NET.Engine;
using PDFStream.NET.Workers;

namespace PDFStream.NET.TestWorker;

/// <summary>
/// What a hostile worker sends in place of the events and the record of a job. Every text it can put anywhere is
/// <see cref="Marker"/>.
/// </summary>
internal static class HostileEvents
{
    internal const string Marker = "MARKER-7f3a";

    private const int Page = 1;
    private const int Form = 2;
    private const int Call = 3;

    /// <summary>The frames before the reply, by the name of the case. All end in a broken protocol.</summary>
    internal static readonly IReadOnlyDictionary<string, byte[][]> Events = new Dictionary<string, byte[][]>
    {
        ["no such event"] = [Numbers(99, 0, 0, 0)],
        ["event 0"] = [Numbers(0)],
        ["empty event"] = [[]],
        ["page before the first"] = [Painted(page: -1)],
        ["page after the last number"] = [Painted(page: int.MaxValue)],
        ["undefined reason"] = [Painted(reason: 77)],
        ["negative bands"] = [Painted(reason: 1, bands: -1)],
        ["bands of a page without pictures"] = [Painted(bands: 3)],
        ["negative width"] = [Painted(width: -1)],
        ["negative height"] = [Painted(height: -1)],
        ["negative duration"] = [Painted(ticks: -1)],
        ["bytes left over in an event"] = [[.. Painted(), 0]],
        ["event cut short"] = [Painted()[..^1]],
        ["undefined preparation"] = [Numbers(Form, 0, 77, 0)],
        ["preparation of a page without fields"] = [Numbers(Form, 0, (int)PagePreparation.NoFormFields, 0)],
        ["undefined rejection"] = [Numbers(Form, 0, (int)PagePreparation.Copy, 77)],
        ["form page before the first"] = [Numbers(Form, -1, (int)PagePreparation.Copy, 0)],
        ["unknown function"] = [Failed(Marker)],
        ["function of the parent"] = [Failed("CreateProcess")],
        ["function in other letters"] = [Failed("openprinter")],
        ["no function"] = [Failed(null)],
        ["event that is too long"] = [new byte[WorkerEvents.LongestContent + 1]],
        ["flood of pages"] = [.. Enumerable.Repeat(Painted(), 4)],
        ["flood of form pages"] = [.. Enumerable.Repeat(Numbers(Form, 0, (int)PagePreparation.Copy, 0), WorkerEvents.OtherEventsAtFirst + 1)],
        ["flood of failures"] = [.. Enumerable.Repeat(Failed("SaveDC"), WorkerEvents.OtherEventsAtFirst + 1)],
    };

    /// <summary>The replies with a record that is not possible, or that contradicts the result: status, pages, record.</summary>
    internal static readonly IReadOnlyDictionary<string, (PrintStatus Status, int Pages, JobRecord Record)> Records = new Dictionary<string, (PrintStatus, int, JobRecord)>
    {
        ["marker as type"] = (PrintStatus.UnknownError, 0, Record(type: Marker)),
        ["sentence as type"] = (PrintStatus.UnknownError, 0, Record(type: "System.Exception secret text")),
        ["path as type"] = (PrintStatus.UnknownError, 0, Record(type: @"C:\folder")),
        ["very long type"] = (PrintStatus.UnknownError, 0, Record(type: new string('A', WorkerReply.LongestType + 1))),
        ["negative page count"] = (PrintStatus.UnknownError, 0, Record(count: -2)),
        ["negative commands"] = (PrintStatus.UnknownError, 0, Record(commands: -1)),
        ["negative pictures"] = (PrintStatus.UnknownError, 0, Record(pictures: -1)),
        ["undefined copies"] = (PrintStatus.UnknownError, 0, Record(copies: 77)),
        ["negative failed page"] = (PrintStatus.UnknownError, 0, Record(failed: -1)),
        ["failed page after the last"] = (PrintStatus.UnknownError, 0, Record(failed: 4)),
        ["failed page of a success"] = (PrintStatus.Ok, 1, Record(commands: 1, failed: 1)),
        ["success with fewer pages than it says"] = (PrintStatus.Ok, 2, Record(commands: 1)),
        ["success with more pages than it says"] = (PrintStatus.Ok, 1, Record(commands: 1, pictures: 1)),
        ["cancelled with more pages than painted"] = (PrintStatus.Cancelled, 2, Record(commands: 1)),
        ["pages of a PDF without any"] = (PrintStatus.UnknownError, 0, Record(count: 0, commands: 1)),
        ["pages that together overflow"] = (PrintStatus.Ok, 1, Record(commands: int.MaxValue, pictures: int.MaxValue)),
    };

    internal static byte[] Painted(int page = 0, int reason = 0, int bands = 0, int width = 10, int height = 10, long ticks = 1) =>
        [.. Numbers(Page, page, reason, bands, width, height), .. BitConverter.GetBytes(ticks)];

    private static byte[] Failed(string? function)
    {
        var content = new ContentWriter();
        content.Write(Call);
        content.Write(5);
        content.Write(function);
        return content.Content.ToArray();
    }

    private static byte[] Numbers(params int[] numbers) => numbers.SelectMany(BitConverter.GetBytes).ToArray();

    private static JobRecord Record(int count = 3, int commands = 0, int pictures = 0, int copies = 0, int failed = 0, string type = "") =>
        new(count, commands, pictures, (CopyMaker)copies, failed, 0, type);
}
