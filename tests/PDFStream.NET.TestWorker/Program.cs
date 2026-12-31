using System.Diagnostics;
using PDFStream.NET;
using PDFStream.NET.Workers;

namespace PDFStream.NET.TestWorker;

/// <summary>
/// The worker program of the tests. What it does depends on the name of its .exe, so every test chooses for itself, with
/// nothing in the library or in the environment that other tests would see: a copy named
/// <c>PDFStream.NET.TestWorker.Crashes.exe</c> plays the worker <see cref="Behaviour.Crashes"/>. Every copy runs the same
/// .dll, whose name is written inside the .exe.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        string own = typeof(Program).Assembly.GetName().Name!;
        string name = Path.GetFileNameWithoutExtension(Environment.ProcessPath)!;
        if (name.StartsWith(own + ".", StringComparison.OrdinalIgnoreCase))
        {
            return BadWorker.Run(Enum.Parse<Behaviour>(name[(own.Length + 1)..], ignoreCase: true), args);
        }

        if (PdfPrintWorker.TryRun(args, out int code))
        {
            return code;
        }

        return args switch
        {
            ["print", string pdf, string output] => Print(pdf, output),
            ["handles", string pdf, string jobs] => CountHandles(pdf, int.Parse(jobs)),
            ["hang", string worker] => PrintInHangingWorker(worker),
            _ => 2,
        };
    }

    /// <summary>Prints a file through this program itself and writes the result, one value on each line.</summary>
    private static int Print(string pdf, string output)
    {
        PrintResult result = PdfPrinter.Print(pdf, new PrintOptions { PrinterName = "Microsoft Print to PDF", OutputFile = output, Worker = new PrintWorkerOptions() });
        Console.WriteLine(result.Status);
        Console.WriteLine(result.PagesPrinted);
        Console.WriteLine(result.Details);
        return 0;
    }

    /// <summary>Starts a job that never ends, and writes the process id of its worker.</summary>
    private static int PrintInHangingWorker(string worker)
    {
        int id = 0;
        PdfPrinter.Print(
            [1],
            new PrintOptions { PrinterName = "Not installed", Worker = new PrintWorkerOptions { ExecutablePath = worker } },
            new WorkerTiming { Created = (created, _) => id = created, Sending = () => Console.WriteLine(id) });
        return 0;
    }

    /// <summary>
    /// Runs jobs that end in a result of the worker, and jobs whose worker has to be ended, and writes how many handles this
    /// program has after the first few and after all of them. Nothing else runs here, unlike in the test process.
    /// </summary>
    private static int CountHandles(string pdf, int jobs)
    {
        var normal = new PrintOptions { PrinterName = "Not installed", Worker = new PrintWorkerOptions() };
        var ended = new PrintOptions { PrinterName = "Not installed", Worker = new PrintWorkerOptions { Timeout = TimeSpan.FromMilliseconds(1) } };
        for (int job = 0; job < jobs; job++)
        {
            if (job == 10)
            {
                Console.WriteLine(Handles());
            }

            PrintStatus status = PdfPrinter.Print(pdf, job % 2 == 0 ? normal : ended).Status;
            if (status is not (PrintStatus.PrinterNotFound or PrintStatus.TimedOut))
            {
                Console.WriteLine(status);
                return 1;
            }
        }

        Console.WriteLine(Handles());
        return 0;
    }

    private static int Handles()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var self = Process.GetCurrentProcess();
        return self.HandleCount;
    }
}
