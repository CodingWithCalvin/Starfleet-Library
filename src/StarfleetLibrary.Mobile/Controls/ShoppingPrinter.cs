using StarfleetLibrary.Core;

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
        }
        finally { presenting = false; }
    }

}
