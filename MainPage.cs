using System.Runtime.CompilerServices;
using Foundation;
using UIKit;

namespace AlertWindowLeak;

// Opens a second window, shows an alert on its page and leaves it unanswered, closes the window, then checks whether
// the closed Window can be collected. Both checks deinitialize the window's VisualDiagnosticsOverlay as it's destroyed
// (dotnet/maui#41650), so that leak doesn't hide this one.
public class MainPage : ContentPage
{
    readonly Label _result = new() { Text = "Tap a button. Needs an iPad (multiple windows).", Margin = new Thickness(0, 20, 0, 0) };

    public MainPage()
    {
        var open = new Button { Text = "Close a window with an alert open" };
        open.Clicked += async (_, _) => await Run(dismissFirst: false);
        var dismissed = new Button { Text = "Close a window with an alert open (dismiss it first)" };
        dismissed.Clicked += async (_, _) => await Run(dismissFirst: true);

        Content = new VerticalStackLayout { Padding = 40, Spacing = 12, Children = { open, dismissed, _result } };

        // SIMCTL_CHILD_REPRO_AUTORUN=open (or =dismissed) runs one check once the page is shown.
        var autorun = Environment.GetEnvironmentVariable("REPRO_AUTORUN");
        if (autorun is "open" or "dismissed")
        {
            Loaded += async (_, _) =>
            {
                await Task.Delay(2000);
                await Run(dismissFirst: autorun == "dismissed");
            };
        }
    }

    async Task Run(bool dismissFirst)
    {
        var closed = await OpenAndCloseWindow(dismissFirst);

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

        Report($"REPRO-RESULT dismissFirst={dismissFirst} closedWindowAlive={closed.IsAlive}");
    }

    // No reference to the window survives this method, apart from the WeakReference.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static async Task<WeakReference> OpenAndCloseWindow(bool dismissFirst)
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

        // Left unanswered, as an alert can be when the user (or iOS) closes the window.
        _ = page.DisplayAlertAsync("Alert", "Left open while its window closes", "OK");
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
