# A closed window stays alive while an alert is open on it (iOS, MAUI 10.0.120 and later)

.NET MAUI 10.0.130, iOS (iPad, where an app can have several windows). The app's one page has two buttons:

- **Close a window with an alert open** opens a second window with `Application.OpenWindow`, calls
  `DisplayAlertAsync` on its page and leaves the alert unanswered, closes the window with `Application.CloseWindow`,
  waits for `Window.Destroying`, runs the GC, and shows whether the closed `Window` is still alive (through a
  `WeakReference`).
- **Close a window with an alert open (dismiss it first)** does the same, but before closing the window it dismisses
  the alert and disposes its `UIAlertController`.

Both buttons deinitialize the window's `VisualDiagnosticsOverlay` as it's destroyed. That's the workaround for
[dotnet/maui#41650](https://github.com/dotnet/maui/issues/41650), which would otherwise keep every closed window alive
and hide this leak.

## Steps

1. Run the app on an iPad (or iPad simulator).
2. Tap **Close a window with an alert open**. The second window opens, shows an alert, then closes; reopen the app if
   the iPad shows the home screen. The page shows `closedWindowAlive=True`.
3. Tap **Close a window with an alert open (dismiss it first)**. The page shows `closedWindowAlive=False`.

**Expected:** a closed window can be collected, whether or not an alert was open on it.

**Actual:** with the alert left open, the closed `Window` (and its page) stays alive for the rest of the app's life.

Each check also writes `REPRO-` lines to the system log. To run one check unattended on an iPad simulator:

```sh
dotnet build -f net10.0-ios -p:RuntimeIdentifier=iossimulator-arm64
xcrun simctl install <iPad UDID> bin/Debug/net10.0-ios/iossimulator-arm64/AlertWindowLeak.app
SIMCTL_CHILD_REPRO_AUTORUN=open xcrun simctl launch <iPad UDID> com.example.alertwindowleak   # or =dismissed
# once the log shows REPRO-WAITING, bring the app back (it doesn't restart it):
xcrun simctl launch <iPad UDID> com.example.alertwindowleak
xcrun simctl spawn <iPad UDID> log show --last 2m --predicate 'process == "AlertWindowLeak" AND eventMessage CONTAINS "REPRO-"'
```

In iPad full-screen mode, closing the front window shows the home screen and iOS soon suspends the app, so the check
waits until the app is active again before it runs the GC. With Stage Manager or windowed apps it runs straight away.

To try another MAUI version, change the `Microsoft.Maui.Controls` version in `AlertWindowLeak.csproj` and delete
`bin` and `obj`.

Results on an iPad Air 11-inch (M3) simulator, iOS 27.2, built with Xcode 27.2:

| MAUI     | Alert left open                      | Alert dismissed and disposed first    |
|----------|--------------------------------------|---------------------------------------|
| 10.0.110 | `closedWindowAlive=False` (2 of 2)   | not run                               |
| 10.0.120 | `closedWindowAlive=True` (2 of 2)    | `closedWindowAlive=False` (1 of 1)    |
| 10.0.130 | `closedWindowAlive=True` (8 of 8)    | `closedWindowAlive=False` (3 of 3)    |
