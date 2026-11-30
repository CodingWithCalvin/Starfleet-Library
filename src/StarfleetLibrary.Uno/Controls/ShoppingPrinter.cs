using StarfleetLibrary.Core;
#if !__IOS__
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
#endif

namespace StarfleetLibrary.Controls;

public static class ShoppingPrinter
{
    private static bool presenting;
    public static async Task ShowAsync(ShoppingPrintDocument document)
    {
        if (presenting) return;
        presenting = true;
        try
        {
#if __IOS__
            if (!UIKit.UIPrintInteractionController.PrintingAvailable) throw new InvalidOperationException("Printing is unavailable on this device.");
            var printer = UIKit.UIPrintInteractionController.SharedPrintController;
            using var info = UIKit.UIPrintInfo.PrintInfo;
            info.JobName = "Starfleet Library · " + document.Title;
            info.OutputType = UIKit.UIPrintInfoOutputType.General;
            using var formatter = new UIKit.UIMarkupTextPrintFormatter(document.ToHtml(false));
            printer.PrintInfo = info; printer.PrintFormatter = formatter;
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                if (!printer.Present(true, (_, _, error) =>
                    { if (error is not null) completion.TrySetException(new InvalidOperationException(error.LocalizedDescription)); else completion.TrySetResult(); }))
                    throw new InvalidOperationException("Could not open print preview.");
                await completion.Task;
            }
            finally { printer.PrintFormatter = null!; } // UIKit accepts nil; release the snapshot when the sheet closes.
#else
            var browser = DefaultBrowserExecutable();
            var folder = Path.Combine(Path.GetTempPath(), "StarfleetLibrary-Print");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"Starfleet-Library-{Guid.NewGuid():N}.html");
            await File.WriteAllTextAsync(path, document.ToHtml());
            var start = new ProcessStartInfo(browser) { UseShellExecute = false };
            start.ArgumentList.Add(new Uri(path).AbsoluteUri);
            using var process = Process.Start(start);
            if (process is null) throw new InvalidOperationException("Could not open the printable page in your default browser.");
#endif
        }
        finally { presenting = false; }
    }

#if !__IOS__
    private static string DefaultBrowserExecutable()
    {
        // Resolve web links, since the .html file association can point to a code editor.
        const uint isProtocol = 0x1000; // ASSOCF_IS_PROTOCOL uses the current user's defaults.
        const uint executable = 2; // ASSOCSTR_EXECUTABLE avoids parsing a shell command line.
        foreach (var scheme in new[] { "https", "http" })
        {
            uint length = 0;
            if (AssocQueryString(isProtocol, executable, scheme, "open", null, ref length) != 1 || length is 0 or > 32768) continue;
            var result = new StringBuilder((int)length);
            if (AssocQueryString(isProtocol, executable, scheme, "open", result, ref length) == 0 && File.Exists(result.ToString()))
                return result.ToString();
        }
        throw new InvalidOperationException("Choose a default web browser in Windows Settings, then try printing again.");
    }

    [DllImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryString(uint flags, uint value, string association, string verb, StringBuilder? output, ref uint length);
#endif
}
