using System.Runtime.CompilerServices;
using Foundation;
using UIKit;

namespace AlertWindowLeak;

// Opens a second window, shows an alert or action sheet on its page and leaves it unanswered, closes the window, then
// checks whether the closed Window can be collected. Every check deinitializes the window's VisualDiagnosticsOverlay as
// it's destroyed (dotnet/maui#41650), so that leak doesn't hide this one.
public class MainPage : ContentPage
{
    readonly Label _result = new() { Text = "Tap a button. Needs an iPad (multiple windows).", Margin = new Thickness(0, 20, 0, 0) };

    public MainPage()
    {
        var layout = new VerticalStackLayout { Padding = 40, Spacing = 12 };
        foreach (var (text, sheet, dismissFirst) in new[]
        {
            ("Close a window with an alert open", false, false),
            ("Close a window with an alert open (dismiss it first)", false, true),
            ("Close a window with an action sheet open", true, false),
            ("Close a window with an action sheet open (dismiss it first)", true, true),
        })
        {
            var button = new Button { Text = text };
            button.Clicked += async (_, _) => await Run(sheet, dismissFirst);
            layout.Children.Add(button);
        }

        layout.Children.Add(_result);
        Content = layout;

        // SIMCTL_CHILD_REPRO_AUTORUN=open, =dismissed, =sheet or =sheet-dismissed runs one check once the page is shown.
        var autorun = Environment.GetEnvironmentVariable("REPRO_AUTORUN");
        if (autorun is "open" or "dismissed" or "sheet" or "sheet-dismissed")
        {
            Loaded += async (_, _) =>
            {
                await Task.Delay(2000);
                await Run(sheet: autorun.StartsWith("sheet"), dismissFirst: autorun.EndsWith("dismissed"));
            };
        }
    }

    async Task Run(bool sheet, bool dismissFirst)
    {
        var closed = await OpenAndCloseWindow(sheet, dismissFirst);

        // In iPad full-screen mode, closing the front window shows the home screen; check once the app is back.
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active)
        {
            Report("REPRO-WAITING the window closed; reopen the app to finish the check");
            await WhenAppActive();
        }

        for (var i = 0; i < 3 && closed.IsAlive; i++)
        {
            await Task.Delay(500);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Report($"REPRO-RESULT dialog={(sheet ? "actionSheet" : "alert")} dismissFirst={dismissFirst} closedWindowAlive={closed.IsAlive}");
    }

    // No reference to the window survives this method, apart from the WeakReference.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static async Task<WeakReference> OpenAndCloseWindow(bool sheet, bool dismissFirst)
    {
        var page = new ContentPage { Content = new Label { Text = "Second window", Margin = 40 } };
        var window = new Window(page);
        window.Destroying += static (sender, _) => ((IWindow)sender!).VisualDiagnosticsOverlay?.Deinitialize();

        var destroyed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Destroying += (_, _) => destroyed.TrySetResult();

        var app = Application.Current!;
        app.OpenWindow(window);
        for (var i = 0; i < 50 && window.Handler is null; i++)
        {
            await Task.Delay(100);
        }

        if (window.Handler is null)
        {
            throw new TimeoutException("The window didn't open; this needs an iPad, where apps can have several windows.");
        }

        await Task.Delay(1000);

        // Left unanswered, as a dialog can be when the user (or iOS) closes the window.
        _ = sheet
            ? page.DisplayActionSheetAsync("Action sheet left open while its window closes", "Cancel", null, "A", "B")
            : page.DisplayAlertAsync("Alert", "Left open while its window closes", "OK");
        await Task.Delay(1500);

        if (dismissFirst &&
            window.Handler?.PlatformView is UIWindow { RootViewController: { } root } &&
            root.PresentedViewController is UIAlertController alert)
        {
            var dismissed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            root.DismissViewController(false, () =>
            {
                // Dismissing isn't enough: the alert's button handlers hold the page until the native alert is released.
                alert.Dispose();
                dismissed.SetResult();
            });
            await dismissed.Task;
        }

        app.CloseWindow(window);
        await destroyed.Task;
        await Task.Yield(); // MAUI raises Destroying before it removes the window and disconnects its handler.

        return new WeakReference(window);
    }

    static Task WhenAppActive()
    {
        var active = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        NSObject? observer = null;
        observer = NSNotificationCenter.DefaultCenter.AddObserver(UIApplication.DidBecomeActiveNotification, _ =>
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer!);
            active.TrySetResult();
        });
        return active.Task;
    }

    void Report(string line)
    {
        Console.WriteLine(line);
        _result.Text += Environment.NewLine + line;
    }
}
