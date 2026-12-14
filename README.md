# A closed window stays alive while an alert or action sheet is open on it (iOS)

.NET MAUI 10.0.130, iOS (iPad, where an app can have several windows). Two leaks:

- **Alert**, since 10.0.120: [dotnet/maui#41680](https://github.com/dotnet/maui/issues/41680), fixed in `net11` by
  [dotnet/maui#41753](https://github.com/dotnet/maui/pull/41753).
- **Action sheet**, older and separate: on iPad, the sheet's rotation observer stays registered with
  `NSNotificationCenter` until the sheet is answered, and it holds the page, the window and the sheet.

The app's one page has four buttons:

- **Close a window with an alert open** opens a second window with `Application.OpenWindow`, calls
  `DisplayAlertAsync` on its page and leaves the alert unanswered, closes the window with `Application.CloseWindow`,
  waits for `Window.Destroying`, runs the GC, and shows whether the closed `Window` is still alive (through a
  `WeakReference`).
- **Close a window with an alert open (dismiss it first)** does the same, but before closing the window it dismisses
  the alert and disposes its `UIAlertController`.
- **Close a window with an action sheet open** and **(dismiss it first)** do the same with `DisplayActionSheetAsync`.

Both buttons deinitialize the window's `VisualDiagnosticsOverlay` as it's destroyed. That's the workaround for
[dotnet/maui#41650](https://github.com/dotnet/maui/issues/41650), which would otherwise keep every closed window alive
and hide this leak.

## Steps

1. Run the app on an iPad (or iPad simulator).
2. Tap **Close a window with an alert open**. The second window opens, shows an alert, then closes; reopen the app if
   the iPad shows the home screen. The page shows `closedWindowAlive=True`.
3. Tap **Close a window with an alert open (dismiss it first)**. The page shows `closedWindowAlive=False`.
4. Tap either action sheet button. The page shows `closedWindowAlive=True`, even when the sheet was dismissed first.

**Expected:** a closed window can be collected, whether or not an alert or action sheet was open on it.

**Actual:** with an alert left open, or an action sheet open whether or not it was dismissed, the closed `Window`
(and its page) stays alive for the rest of the app's life.

Each check also writes `REPRO-` lines to the system log. To run one check unattended on an iPad simulator:

```sh
dotnet build -f net10.0-ios -p:RuntimeIdentifier=iossimulator-arm64
xcrun simctl install <iPad UDID> bin/Debug/net10.0-ios/iossimulator-arm64/AlertWindowLeak.app
SIMCTL_CHILD_REPRO_AUTORUN=open xcrun simctl launch <iPad UDID> com.example.alertwindowleak   # or =dismissed, =sheet, =sheet-dismissed
# once the log shows REPRO-WAITING, bring the app back (it doesn't restart it):
xcrun simctl launch <iPad UDID> com.example.alertwindowleak
xcrun simctl spawn <iPad UDID> log show --last 2m --predicate 'process == "AlertWindowLeak" AND eventMessage CONTAINS "REPRO-"'
```

In iPad full-screen mode, closing the front window shows the home screen and iOS soon suspends the app, so the check
waits until the app is active again before it runs the GC. With Stage Manager or windowed apps it runs straight away.

To try another MAUI version, change the `Microsoft.Maui.Controls` version in `AlertWindowLeak.csproj` and delete
`bin` and `obj`.

Results on an iPad Air 11-inch (M3) simulator, iOS 27.2, built with Xcode 27.2:

| MAUI     | Alert left open    | Alert dismissed and disposed first | Action sheet left open | Action sheet dismissed and disposed first |
|----------|--------------------|------------------------------------|------------------------|-------------------------------------------|
| 10.0.110 | `False` (3 of 3)   | not run                            | `True` (2 of 2)        | `True` (1 of 1)                           |
| 10.0.120 | `True` (2 of 2)    | `False` (1 of 1)                   | not run                | not run                                   |
| 10.0.130 | `True` (9 of 9)    | `False` (5 of 5)                   | `True` (3 of 3)        | `True` (5 of 5)                           |

Each cell is `closedWindowAlive`.
