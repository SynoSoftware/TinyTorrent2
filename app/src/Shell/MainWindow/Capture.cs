using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Syno.TinyTorrent.Settings;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shared.Storage;
using Syno.TinyTorrent.Torrents;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.System;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainWindow
{
    private delegate Task CaptureJourney(MainWindow window, List<object> outcomes, List<string> completed);

    // The mode the review runs, or null when the person uses the window.
    private static readonly string? ReviewMode =
        Environment.GetEnvironmentVariable("TINYTORRENT_CAPTURE_REVIEW") is { Length: > 0 } mode ? mode : null;

    // Capture.ps1 lists the same modes for its -Review parameter.
    private static readonly Dictionary<string, CaptureJourney> CaptureJourneys = new()
    {
        ["1"] = (window, outcomes, completed) => window.CaptureFull(window.FirstTorrent(), outcomes, completed),
        ["smoke"] = (window, outcomes, _) => window.CaptureSmoke(window.FirstTorrent(), outcomes),
        ["shell"] = (window, outcomes, _) => window.CaptureShell(window.FirstTorrent(), outcomes),
        ["menus"] = (window, outcomes, _) => window.CaptureMenus(window.FirstTorrent(), outcomes),
        ["menu-choices"] = (window, outcomes, _) => window.CaptureChoices(outcomes),
        ["peer-preferences"] = (window, outcomes, _) => window.CapturePreferences(outcomes),
        ["update-check"] = (window, outcomes, _) => window.CaptureUpdateCheck(outcomes),
        ["location-warning"] = (window, outcomes, _) => window.CaptureLocationWarning(outcomes),
        ["schedule"] = (window, outcomes, completed) => window.CaptureSchedule(outcomes, completed),
        ["desktop"] = (window, outcomes, completed) => window.CaptureDesktop(window.FirstTorrent(), outcomes, completed),
        ["dialogs"] = (window, outcomes, completed) => window.CaptureDialogs(outcomes, completed),
        ["dialog-layout"] = (window, outcomes, completed) => window.CaptureDialogLayout(outcomes, completed),
        ["recovery"] = (window, outcomes, completed) => window.CaptureRecovery(outcomes, completed),
        ["details"] = (window, outcomes, _) => window.CaptureDetails(window.FirstTorrent(), outcomes),
        ["details-files"] = (window, outcomes, completed) =>
            window.CaptureDetailsFiles(window.FirstTorrent(), outcomes, completed),
        ["file-controls"] = (window, outcomes, _) => window.CaptureFileControls(window.FirstTorrent(), outcomes),
        ["files"] = (window, outcomes, completed) => window.CaptureFiles(outcomes, completed),
        ["files-layout"] = (window, outcomes, completed) => window.CaptureFiles(outcomes, completed, layoutOnly: true),
        ["search"] = (window, outcomes, completed) => window.CaptureSearch(window.FirstTorrent(), outcomes, completed),
        ["library"] = (window, outcomes, completed) => window.CaptureLibrary(outcomes, completed),
        ["library-files"] = (window, outcomes, completed) => window.CaptureLibraryFiles(outcomes, completed),
        ["traffic"] = (window, outcomes, completed) => window.CaptureTraffic(window.FirstTorrent(), outcomes, completed),
        ["peers"] = (window, outcomes, completed) => window.CapturePeers(window.FirstTorrent(), outcomes, completed),
        ["peer-switch"] = (window, outcomes, completed) =>
            window.CapturePeerSwitch(window.FirstTorrent(), outcomes, completed),
        ["map"] = (window, outcomes, _) => window.CaptureMap(outcomes),
        ["map-performance"] = (window, outcomes, _) => window.CaptureMapPerformance(outcomes),
        ["map-geography"] = (window, outcomes, _) => window.CaptureMapPerformance(outcomes, geographyOnly: true),
        ["map-arcs"] = (window, outcomes, _) => window.CaptureMapPerformance(outcomes, arcsOnly: true),
        ["map-composition"] = (window, outcomes, _) => window.CaptureMapComposition(outcomes),
        ["map-handoff"] = (window, outcomes, _) => window.CaptureMapComposition(outcomes, handoffOnly: true),
        ["selection"] = (window, outcomes, _) => window.CaptureSelection(outcomes),
        ["selection-frame"] = (window, outcomes, _) => window.CaptureSelectionFrame(outcomes),
        ["performance"] = (window, outcomes, _) => window.CapturePerformance(outcomes),
        ["performance-map"] = (window, outcomes, _) => window.CapturePerformance(outcomes, mapOnly: true),
        ["performance-selection"] = (window, outcomes, _) => window.CapturePerformance(outcomes, selectionOnly: true),
        ["connections"] = (window, outcomes, completed) =>
            window.CaptureConnections(window.FirstTorrent(), outcomes, completed),
        ["edits"] = (window, outcomes, completed) => window.CaptureEdits(window.FirstTorrent(), outcomes, completed),
        ["add-batch"] = (window, outcomes, _) => window.CaptureAddBatch(outcomes),
        ["add-layout"] = (window, outcomes, completed) =>
            window.CaptureAddLayout(window.FirstTorrent(), outcomes, completed),
        ["settings-layout"] = (window, outcomes, completed) => window.CaptureSettingsLayout(outcomes, completed),
        ["settings-prototype"] = (window, outcomes, completed) => window.CaptureSettingsPrototype(outcomes, completed),
        ["subtitle-tasks"] = (window, outcomes, completed) => window.CaptureSubtitleTasks(outcomes, completed),
        ["memory"] = (window, outcomes, _) => window.CaptureMemory(outcomes),
        ["footer"] = (window, outcomes, completed) => window.CaptureFooter(window.FirstTorrent(), outcomes, completed),
        ["workspace"] = (window, outcomes, completed) => window.CaptureWorkspace(outcomes, completed),
        ["discovery"] = (window, outcomes, completed) => window.CaptureDiscovery(outcomes, completed),
    };

    private string? _captureDirectory;
    private Task? _capture;

    internal static bool IsCaptureReview => ReviewMode is not null;

    internal void ShowCaptureReview()
    {
        if (IsPerformanceHold)
        {
            // The owner drives a hold run by hand, so it fills the main display's work
            // area with its title bar and waits for a click to activate it.
            AppWindow.MoveAndResize(Microsoft.UI.Windowing.DisplayArea.Primary.WorkArea);
            AppWindow.Show(false);
            return;
        }
        if (IsPerformanceReview)
        {
            ((Microsoft.UI.Windowing.OverlappedPresenter)AppWindow.Presenter).SetBorderAndTitleBar(false, false);
            AppWindow.ResizeClient(new SizeInt32(1920, 1080));
            var display = PerformanceDisplay();
            var main = Microsoft.UI.Windowing.DisplayArea.Primary.OuterBounds;
            // Native input needs the window in front. A replay drives the window in-process, so it
            // shows on another display without taking the owner's focus, and goes off-screen only
            // when there is none, because off-screen the map skips drawing that a display shows.
            if (!IsPerformanceReplay || display.X != main.X || display.Y != main.Y)
            {
                // The borderless window keeps an invisible resize frame, so the client area goes
                // to the display's origin, and a 1920x1080 display holds it.
                AppWindow.Move(new PointInt32(display.X, display.Y));
                var client = PerformanceInput.Screen(WinRT.Interop.WindowNative.GetWindowHandle(this), default);
                AppWindow.Move(new PointInt32(2 * display.X - (int)client.X, 2 * display.Y - (int)client.Y));
                if (!IsPerformanceReplay)
                {
                    Activate();
                    return;
                }
                AppWindow.IsShownInSwitchers = false;
                AppWindow.Show(false);
                return;
            }
        }
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Move(new PointInt32(-10000, -10000));
        AppWindow.Show(false);
    }

    /// <summary>
    /// The display a performance run uses: one other than the main display when one holds the
    /// 1920x1080 client area, so the owner keeps the main display.
    /// </summary>
    private static RectInt32 PerformanceDisplay()
    {
        var main = Microsoft.UI.Windowing.DisplayArea.Primary;
        var displays = Microsoft.UI.Windowing.DisplayArea.FindAll();
        for (var index = 0; index < displays.Count; index++)
        {
            var bounds = displays[index].OuterBounds;
            if (displays[index].DisplayId.Value != main.DisplayId.Value && bounds.Width >= 1920 && bounds.Height >= 1080)
                return bounds;
        }
        return main.OuterBounds;
    }

    partial void ConfigureCapture()
    {
        var directory = Environment.GetEnvironmentVariable("TINYTORRENT_CAPTURE_DIRECTORY");
        if (string.IsNullOrWhiteSpace(directory))
            return;
        if (!Path.IsPathFullyQualified(directory))
        {
            Debug.WriteLine("TINYTORRENT_CAPTURE_DIRECTORY requires an absolute path.");
            return;
        }
        _captureDirectory = directory;
        if (ReviewMode is { } mode)
        {
            Root.Loaded += (_, _) =>
            {
                if (_capture is null)
                {
                    Bindings.Initialize();
                    _capture = CaptureReview(mode);
                }
            };
            return;
        }
        var shortcut = new KeyboardAccelerator
        {
            Key = VirtualKey.F12,
            Modifiers = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
        };
        shortcut.Invoked += (_, args) =>
        {
            if (_capture is not { IsCompleted: false })
                _capture = CaptureUi();
            args.Handled = true;
        };
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Root.KeyboardAccelerators.Add(shortcut);
    }

    private async Task CaptureUi(string? name = null)
    {
        if (_captureDirectory is null || Root.XamlRoot is null)
            return;
        var clock = Stopwatch.StartNew();
        try
        {
            await Task.Delay(500);
            await CaptureLayout();
            var stamp = DateTime.UtcNow.ToString(
                "yyyyMMdd-HHmmss-fffffff",
                CultureInfo.InvariantCulture
            );
            var directory = Path.Combine(
                _captureDirectory,
                name is null ? stamp : name + "-" + stamp
            );
            Directory.CreateDirectory(directory);
            var folder = await StorageFolder.GetFolderFromPathAsync(directory);
            var scale = Root.XamlRoot.RasterizationScale;
            var scene = new List<FrameworkElement> { Root };
            // A rendering of Root leaves out its own popups, such as the
            // toasts, and the open-popup list leaves them out too.
            scene.AddRange(
                VisualTreeHelper
                    .GetOpenPopupsForXamlRoot(Root.XamlRoot)
                    .Concat(
                        CaptureElements(Root).OfType<Microsoft.UI.Xaml.Controls.Primitives.Popup>()
                    )
                    .Distinct()
                    .Where(popup => popup.IsOpen)
                    .Select(popup => popup.Child)
                    .OfType<FrameworkElement>()
            );
            var frames = new List<object>();
            var controls = new List<object>();
            var bitmaps = scene.Select(_ => new RenderTargetBitmap()).ToArray();
            var images = new byte[]?[scene.Count];
            var stable = false;
            var rendering = Stopwatch.StartNew();
            // Theme transitions can produce identical frames during their
            // initial delay. Every pass renders the whole scene, so the window
            // and its popups wait out that delay together.
            var unchanged = Stopwatch.StartNew();
            do
            {
                for (var index = 0; index < scene.Count; index++)
                {
                    var element = scene[index];
                    if (!element.IsLoaded || element.ActualWidth <= 0 || element.ActualHeight <= 0)
                        continue;
                    var bitmap = bitmaps[index];
                    await bitmap.RenderAsync(
                        element,
                        (int)Math.Ceiling(element.ActualWidth * scale),
                        (int)Math.Ceiling(element.ActualHeight * scale)
                    );
                    var image = (await bitmap.GetPixelsAsync()).ToArray();
                    if (
                        images[index] is not { } previous
                        || !SameFrame(previous, image, bitmap.PixelWidth, CaretBounds(element, scale))
                    )
                        unchanged.Restart();
                    images[index] = image;
                }
                stable = unchanged.ElapsedMilliseconds >= 500;
            } while (!stable && rendering.ElapsedMilliseconds < 5000);
            for (var index = 0; index < scene.Count; index++)
            {
                var element = scene[index];
                var bitmap = bitmaps[index];
                if (images[index] is not { } pixels)
                    continue;
                if (bitmap.PixelWidth == 0 || bitmap.PixelHeight == 0 || pixels.Length == 0)
                {
                    frames.Add(
                        new
                        {
                            file = (string?)null,
                            type = element.GetType().Name,
                            rendered = false,
                        }
                    );
                    continue;
                }
                var frame = frames.Count == 0 ? "window.png" : $"popup-{frames.Count}.png";
                var file = await folder.CreateFileAsync(
                    frame,
                    CreationCollisionOption.FailIfExists
                );
                using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    (uint)bitmap.PixelWidth,
                    (uint)bitmap.PixelHeight,
                    96 * scale,
                    96 * scale,
                    pixels
                );
                await encoder.FlushAsync();
                frames.Add(
                    new
                    {
                        file = frame,
                        width = bitmap.PixelWidth,
                        height = bitmap.PixelHeight,
                        stable,
                    }
                );
                foreach (
                    var control in CaptureElements(element)
                        .Where(control =>
                            control.IsLoaded && control.ActualWidth > 0 && control.ActualHeight > 0
                        )
                )
                {
                    var point = control
                        .TransformToVisual(element)
                        .TransformPoint(new Windows.Foundation.Point());
                    controls.Add(
                        new
                        {
                            frame,
                            type = control.GetType().Name,
                            name = control.Name,
                            accessibleName = AutomationProperties.GetName(control),
                            text = control is TextBlock label ? label.Text
                            : control is TextBox input ? input.Text
                            : null,
                            x = point.X,
                            y = point.Y,
                            width = control.ActualWidth,
                            height = control.ActualHeight,
                            enabled = control is not Control command || command.IsEnabled,
                            background = (
                                control switch
                                {
                                    Control target => target.Background,
                                    Panel target => target.Background,
                                    Border target => target.Background,
                                    ContentPresenter target => target.Background,
                                    _ => null,
                                } as SolidColorBrush
                            )?.Color.ToString(),
                        }
                    );
                }
            }
            await File.WriteAllTextAsync(
                Path.Combine(directory, "capture.json"),
                JsonSerializer.Serialize(
                    new
                    {
                        scope = "XAML visuals; native chrome, system dialogs and desktop acrylic are not captured",
                        page = Model.Page.ToString(),
                        language = Model.Text.Language,
                        theme = Root.ActualTheme.ToString(),
                        highContrast = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast,
                        textScale = new Windows.UI.ViewManagement.UISettings().TextScaleFactor,
                        scale,
                        milliseconds = clock.ElapsedMilliseconds,
                        frames,
                        controls,
                    }
                )
            );
            Debug.WriteLine($"UI capture saved to {directory} in {clock.ElapsedMilliseconds} ms.");
        }
        catch (Exception error)
        {
            Debug.WriteLine($"UI capture did not complete: {error.Message}");
            if (IsCaptureReview)
                throw;
        }
    }

    // The focused text box in element's pixels, or null when element does not
    // hold it. Its caret blinks at the Windows caret rate, 530 ms by default,
    // so comparing it would restart the unchanged window on almost every blink.
    private Windows.Foundation.Rect? CaretBounds(FrameworkElement element, double scale)
    {
        if (
            FocusManager.GetFocusedElement(Root.XamlRoot) is not FrameworkElement focused
            || focused is not (TextBox or PasswordBox or RichEditBox)
        )
            return null;
        if (!Controls.VisualTree.Contains(element, focused))
            return null;
        var bounds = focused
            .TransformToVisual(element)
            .TransformBounds(new(0, 0, focused.ActualWidth, focused.ActualHeight));
        return new(bounds.X * scale, bounds.Y * scale, bounds.Width * scale, bounds.Height * scale);
    }

    // Compares two BGRA renderings that are width pixels wide, leaving out the
    // pixels inside skipped.
    private static bool SameFrame(
        byte[] previous,
        byte[] current,
        int width,
        Windows.Foundation.Rect? skipped
    )
    {
        if (skipped is not { } area || width == 0 || previous.Length != current.Length)
            return previous.AsSpan().SequenceEqual(current);
        var stride = width * 4;
        var left = Math.Clamp((int)Math.Floor(area.Left), 0, width) * 4;
        var right = Math.Max(Math.Clamp((int)Math.Ceiling(area.Right), 0, width) * 4, left);
        var top = (int)Math.Floor(area.Top);
        var bottom = (int)Math.Ceiling(area.Bottom);
        for (var row = 0; row * stride < current.Length; row++)
        {
            var before = previous.AsSpan(row * stride, stride);
            var after = current.AsSpan(row * stride, stride);
            var same =
                row < top || row >= bottom
                    ? before.SequenceEqual(after)
                    : before[..left].SequenceEqual(after[..left])
                        && before[right..].SequenceEqual(after[right..]);
            if (!same)
                return false;
        }
        return true;
    }

    // Arranges the inspector on Torrents and checks that Library shows the same
    // arrangement and toolbar, that each pane button acts once, and that Close
    // returns focus to the page. The window is narrow and Filters is open, so
    // the toolbar has little room for each page's commands.
    private async Task CaptureWorkspace(List<object> outcomes, List<string> completed)
    {
        Require(await Model.Navigation.Navigate(WindowPage.Torrents), "Torrents did not open.");
        var scale = Root.XamlRoot.RasterizationScale;
        AppWindow.Resize(new SizeInt32((int)(720 * scale), (int)(560 * scale)));
        Model.IsFilterOpen = true;
        Model.IsToolbarOpen = true;
        Model.IsInspectorMaximized = false;
        Model.SetInspector(open: true, compact: false);
        await CaptureLayout();
        var pane = (InspectorPane)InspectorContent.Content;
        Require(InspectorSurface.Visibility == Visibility.Visible,
            "Torrents did not show its inspector.");
        var overflow = new Dictionary<string, int> { ["torrents"] = CheckToolbar() };
        await CapturePage("workspace-torrents");

        await Press("InspectorMaximize");
        Require(Model.IsInspectorMaximized && pane.Surface.IsMaximized
            && WorkspaceContent.Visibility == Visibility.Collapsed && ToolbarRow.Visibility == Visibility.Visible,
            "One Maximize press on Torrents did not maximize below the toolbar.");
        await Press("InspectorMinimize");
        Require(Model.IsInspectorCompact && Model.IsInspectorMaximized,
            "Pin on Torrents lost the maximized choice.");

        Require(await Model.Navigation.Navigate(WindowPage.Library), "Library did not open.");
        await CaptureLayout();
        Require(pane.Surface.IsCompact
            && InspectorRow.Height.Value == 10,
            "Library did not show the inspector pinned on Torrents.");
        await Press("InspectorToggle");
        Require(!Model.IsInspectorCompact && pane.Surface.IsMaximized
            && WorkspaceContent.Visibility == Visibility.Collapsed,
            "Expanding on Library did not restore the maximized inspector.");
        await Press("InspectorMaximize");
        Require(!Model.IsInspectorMaximized && Split.Visibility == Visibility.Visible,
            "One Restore press on Library did not restore the inspector.");
        Split.SetValue(Split.Value - 40);
        await CaptureLayout();
        var height = InspectorRow.Height.Value;
        Require(height > 10 && Math.Abs(height - Split.Value) < 1, "The Library split did not resize the inspector.");
        overflow["library"] = CheckToolbar();
        await CapturePage("workspace-library");

        Require(await Model.Navigation.Navigate(WindowPage.Torrents), "Torrents did not open again.");
        await CaptureLayout();
        Require(!pane.Surface.IsCompact
            && !pane.Surface.IsMaximized && Math.Abs(InspectorRow.Height.Value - height) < 1,
            "Torrents did not show the inspector as it was left on Library.");
        await Press("InspectorClose");
        var focus = FocusManager.GetFocusedElement(Root.XamlRoot) as DependencyObject;
        Require(!Model.HasInspector && InspectorSurface.Visibility == Visibility.Collapsed
            && Controls.VisualTree.Contains(Torrents, focus),
            "Close on Torrents did not hide the inspector and return focus to the torrents.");
        Model.OpenInspector();
        await CaptureLayout();
        Require(ReferenceEquals(InspectorContent.Content, pane) && Math.Abs(InspectorRow.Height.Value - height) < 1,
            "Reopening replaced the Torrents inspector or lost its height.");
        await Press("InspectorMaximize");
        Require(Model.IsInspectorMaximized, "One Maximize press after reopening did not maximize once.");
        await Press("InspectorMaximize");

        completed.Add("workspace");
        outcomes.Add(new
        {
            journey = "workspace continuity across Torrents and Library",
            inspectorHeight = height,
            overflowedCommands = overflow,
        });

        async Task Press(string automationId)
        {
            CaptureInvoke(CaptureElements(pane.Surface).OfType<Button>()
                .Single(button => AutomationProperties.GetAutomationId(button) == automationId));
            await CaptureLayout();
        }

        // Every visible command sits inside the toolbar's column or in its
        // More menu. Returns how many moved to the More menu.
        int CheckToolbar()
        {
            var width = ToolbarRow.ColumnDefinitions[0].ActualWidth;
            var commands = Toolbar.PrimaryCommands.OfType<AppBarButton>()
                .Where(button => button.Visibility == Visibility.Visible)
                .ToArray();
            foreach (var button in commands.Where(button => !button.IsInOverflow))
                Require(button.TransformToVisual(ToolbarRow).TransformPoint(new Windows.Foundation.Point(button.ActualWidth, 0)).X <= width + 0.5,
                    $"The toolbar clipped {button.Label} on {Model.Page}.");
            return commands.Count(button => button.IsInOverflow);
        }

        static void Require(bool condition, string failure)
        {
            if (!condition)
                throw new InvalidOperationException(failure);
        }
    }

    // The row a table's container shows. Its cells hold the row; the container's
    // own Content can be the table's private object for the position.
    private static T? CaptureRow<T>(DependencyObject container)
        where T : class =>
        CaptureElements(container).Select(element => element.DataContext).OfType<T>().FirstOrDefault();

    private static IEnumerable<FrameworkElement> CaptureElements(
        DependencyObject parent,
        bool includeCollapsed = false
    )
    {
        if (!includeCollapsed && parent is UIElement { Visibility: Visibility.Collapsed })
            yield break;
        if (parent is FrameworkElement element)
            yield return element;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            foreach (
                var child in CaptureElements(
                    VisualTreeHelper.GetChild(parent, index),
                    includeCollapsed
                )
            )
                yield return child;
    }

    private static T Field<T>(DependencyObject parent, Setting setting)
        where T : Control =>
        CaptureElements(parent)
            .OfType<Controls.SettingsRow>()
            .Where(row => ReferenceEquals(row.Setting, setting))
            .Select(row => row.Content)
            .OfType<T>()
            .Single();

    private async Task CaptureLayout()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (
            !DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    Root.UpdateLayout();
                    ready.TrySetResult();
                }
            )
        )
            throw new InvalidOperationException("The capture dispatcher is closed.");
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    // A table prepares its rows on another thread, so a layout pass alone can
    // still read the rows it showed before the change.
    private async Task CaptureRows(Syno.TableView.Table table)
    {
        await CaptureLayout();
        await table.ViewReady.WaitAsync(TimeSpan.FromSeconds(20));
        await CaptureLayout();
    }

    // A table scrolls to a row in the frame after it lays out a change, so the
    // row is on screen some frames after the request. False after 20 seconds.
    private async Task<bool> CaptureShown(Func<bool> shown)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            await CaptureLayout();
            if (shown())
            {
                return true;
            }
            if (waited.Elapsed > TimeSpan.FromSeconds(20))
            {
                return false;
            }
            await Task.Delay(50);
        }
    }

    // A page shows its controls, and an invoked button acts, some frames after
    // the request, so one layout pass can be too early to find a control.
    private async Task<T> CaptureControl<T>(DependencyObject parent, Func<T, bool> match)
        where T : Control
    {
        T? control = null;
        await CaptureShown(() =>
            (control = CaptureElements(parent).OfType<T>().FirstOrDefault(match)) is not null
        );
        return control
            ?? throw new TimeoutException($"The page did not show the expected {typeof(T).Name}.");
    }

    private static async Task CaptureReady(
        INotifyPropertyChanged owner,
        Func<bool> ready,
        TimeSpan? timeout = null
    )
    {
        var completion = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        void Changed(object? sender, PropertyChangedEventArgs args)
        {
            if (ready())
                completion.TrySetResult();
        }
        owner.PropertyChanged += Changed;
        try
        {
            if (ready())
                completion.TrySetResult();
            await completion.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(20));
        }
        catch (TimeoutException error) when (owner is Inspector inspector)
        {
            throw new TimeoutException(
                $"Inspector did not settle: visible={inspector.IsVisible}, "
                    + $"available={inspector.IsAvailable}, loading={inspector.IsLoading}, "
                    + $"files={inspector.HasFiles}, error={inspector.Message}",
                error
            );
        }
        finally
        {
            owner.PropertyChanged -= Changed;
        }
    }

    private Toast.CommandError? CommandErrorToast =>
        Model.Notifications.Toasts.OfType<Toast.CommandError>().FirstOrDefault(toast => toast.Key is null);

    // Every message bar and toast the window shows, so their wording and
    // layout can be reviewed together. Toasts come through the same handlers
    // as the engine's messages and the commands' failures; message bars are
    // presented, because their conditions need a failed engine or store.
    private async Task CaptureNotifications(string prefix, Torrent torrent)
    {
        var text = Model.Text;
        var command = new RelayCommand(() => Task.CompletedTask, () => true);
        (string Key, MainViewModel.Status Status)[] bars =
        [
            (
                "stopped",
                new(
                    StatusKind.Engine,
                    text.Get("notifications", "stopped"),
                    text.Get("window", "disconnected"),
                    InfoBarSeverity.Error,
                    new(
                        command,
                        Act.Restart.Button(text)
                    )
                )
            ),
            (
                "storage",
                new(
                    StatusKind.Storage,
                    text.Get("notifications", "storage"),
                    text.Get("window", "storage_failed"),
                    InfoBarSeverity.Error,
                    new(
                        command,
                        Act.OpenFolder.Button(text)
                    )
                )
            ),
            (
                "subtitles-unavailable",
                new(
                    StatusKind.Features,
                    text.Get("notifications", "subtitles_unavailable"),
                    text.Format("window", "database_in_use", Database.FileName),
                    InfoBarSeverity.Error,
                    new(
                        command,
                        Act.Retry.Button(text)
                    ),
                    new(
                        Model.OpenDataFolder,
                        Act.OpenFolder.Button(text, text.Get("window", "database_folder_tip"))
                    )
                )
            ),
            (
                "subtitles-paused",
                new(
                    StatusKind.Subtitles,
                    text.Get("notifications", "subtitles_paused"),
                    Subtitles.SubtitleException.Describe(text, SubtitleFailure.Authentication),
                    InfoBarSeverity.Warning,
                    new(
                        command,
                        Act.Settings.Button(text)
                    )
                )
            ),
            (
                "language",
                new(
                    StatusKind.Language,
                    text.Get("notifications", "language"),
                    text.Get("errors", "language_unsaved"),
                    InfoBarSeverity.Warning,
                    new(
                        command,
                        Act.Settings.Button(text)
                    )
                )
            ),
        ];
        void Notify(string kind, string code, string detail) =>
            Model.Notifications.Receive(
                JsonSerializer.SerializeToElement(
                    new
                    {
                        type = "toast",
                        kind,
                        torrent_id = torrent.TorrentId,
                        name = torrent.Name,
                        code,
                        detail,
                        folder = kind == "delete_failed" ? torrent.SavePath : string.Empty,
                        @switch = "problems",
                        count = 1,
                    }
                )
            );
        // The engine's lasting problems reach the message bar through the
        // same handler as its messages.
        var root = Path.GetPathRoot(torrent.SavePath) ?? string.Empty;
        var location = "location:" + root;
        void Raise(string key, string code, string detail) =>
            Model.ReceiveToast(
                JsonSerializer.SerializeToElement(
                    new
                    {
                        type = "toast",
                        kind = "error",
                        torrent_id = string.Empty,
                        name = string.Empty,
                        code,
                        detail,
                        folder = root,
                        @switch = "problems",
                        count = 3,
                        condition = new { key, change = "raised" },
                    }
                )
            );
        try
        {
            foreach (var (key, status) in bars)
            {
                Model.PresentedStatus = status;
                await CapturePage(prefix + "bar-" + key);
            }
            Model.PresentedStatus = null;
            Raise("stopped", "download_path_unavailable", string.Empty);
            await CapturePage(prefix + "bar-attention");
            Model.ObserveStopped(null);
            Raise(location, "download_location_unavailable", "download_path_unavailable");
            await CapturePage(prefix + "bar-location");
            Model.ObserveLocation(location, null);
            Notify("completed", string.Empty, string.Empty);
            Model.Notifications.ShowOutcome("subtitles", "connected", "OpenSubtitles");
            await CapturePage(prefix + "toast-finished");
            Model.Notifications.Report(new CommandException("storage_failed", null, "move"));
            await CapturePage(prefix + "toast-command");
            Notify("error", "storage_failed", string.Empty);
            await CapturePage(prefix + "toast-torrent");
            Notify("add_failed", string.Empty, string.Empty);
            await CapturePage(prefix + "toast-add");
            Notify("delete_failed", string.Empty, "recycle_failed");
            await CapturePage(prefix + "toast-delete");
            Model.Notifications.Receive(
                JsonSerializer.SerializeToElement(
                    new
                    {
                        type = "toast",
                        kind = "error",
                        torrent_id = torrent.TorrentId,
                        name = torrent.Name,
                        code = "move_source_unavailable",
                        detail = string.Empty,
                        folder = string.Empty,
                        @switch = "problems",
                        count = 1,
                        recovery = new
                        {
                            torrent_ids = Model.Torrents.Select(listed => listed.TorrentId).ToArray(),
                            destination = torrent.SavePath,
                        },
                    }
                )
            );
            await CapturePage(prefix + "toast-move");
            Model.Notifications.ClearError();
            Model.Notifications.ShowSubtitleFailure(
                new(Path.Combine(torrent.Name, "movie.en.srt"), SubtitleFailure.Save)
            );
            await CapturePage(prefix + "toast-subtitle");
        }
        finally
        {
            Model.PresentedStatus = null;
            Model.ObserveStopped(null);
            Model.ObserveLocation(location, null);
            Model.Notifications.ClearError();
            foreach (var toast in Model.Notifications.Toasts.ToArray())
            {
                Model.Notifications.Dismiss(toast);
            }
        }
    }

    private async Task CapturePage(string name, FrameworkElement? content = null)
    {
        await CaptureLayout();
        var scroll = content is null
            ? null
            : CaptureElements(content)
                .OfType<ScrollViewer>()
                .Where(view => view.ScrollableHeight > 0)
                .MaxBy(view => view.ScrollableHeight);
        scroll?.ChangeView(null, 0, null, true);
        await CaptureLayout();
        await CaptureUi(name);
        if (scroll is not { ScrollableHeight: > 0, ViewportHeight: > 0 })
            return;
        for (
            var offset = scroll.ViewportHeight * 0.8;
            offset < scroll.ScrollableHeight;
            offset += scroll.ViewportHeight * 0.8
        )
        {
            scroll.ChangeView(null, offset, null, true);
            await CaptureLayout();
            await CaptureUi(name + "-middle-" + (int)offset);
        }
        scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
        await CaptureLayout();
        await CaptureUi(name + "-bottom");
    }

    private async Task CaptureDialog(string name, Func<Task> open, Func<ContentDialog?> current)
    {
        var closed = open();
        if (_fileDialog?.Draft is { } draft)
            await CaptureReady(draft, () => draft.CanRefresh);
        await CaptureLayout();
        var dialog =
            current() ?? throw new InvalidOperationException("The review dialog did not open.");
        try
        {
            await CapturePage(name, dialog.Content as FrameworkElement);
        }
        finally
        {
            dialog.Hide();
            await closed;
        }
    }

    // The review's languages, by default English and Spanish, each in Light
    // and Dark, chosen through Settings as a person chooses them. The capture
    // receives the name part that tells the scenes apart, such as
    // en-light-720x560, and the size.
    private async Task CaptureMatrix(
        Func<string, SizeInt32, Task> capture,
        string[]? languages = null
    )
    {
        foreach (var language in languages ?? ["en", "es"])
        {
            Model.SelectLanguage(language);
            await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == language);
            foreach (var theme in new[] { "light", "dark" })
            {
                await Model.Settings.Theme.Select(theme);
                await CaptureReady(Model, () => Model.CanClose && Model.Theme == theme);
                await CaptureSizes(size =>
                    capture(language + "-" + theme + "-" + size.Width + "x" + size.Height, size)
                );
            }
        }
    }

    // The review's window sizes in DIPs, each resized in physical pixels and
    // never below the window's minimum width.
    private async Task CaptureSizes(Func<SizeInt32, Task> capture)
    {
        foreach (
            var size in new[]
            {
                new SizeInt32(720, 560),
                new SizeInt32(1040, 680),
                new SizeInt32(1280, 800),
            }
        )
        {
            await CaptureLayout();
            var scale = Root.XamlRoot.RasterizationScale;
            var minimum =
                ((Microsoft.UI.Windowing.OverlappedPresenter)AppWindow.Presenter).PreferredMinimumWidth
                ?? 0;
            AppWindow.Resize(
                new SizeInt32(
                    Math.Max((int)(size.Width * scale), minimum),
                    (int)(size.Height * scale)
                )
            );
            await CaptureLayout();
            await capture(size);
        }
    }

    private static void CaptureInvoke(ContentDialog dialog)
    {
        var button = CaptureElements(dialog)
            .OfType<Button>()
            .First(control => control.Name == "PrimaryButton");
        CaptureInvoke(button);
    }

    private static void CaptureInvoke(Control control)
    {
        control.Focus(FocusState.Programmatic);
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(control);
        if (peer.GetPattern(PatternInterface.Invoke) is not IInvokeProvider invoke)
            throw new InvalidOperationException("The review control cannot be invoked.");
        invoke.Invoke();
    }

    private async Task CaptureSmoke(Torrent target, List<object> outcomes)
    {
        AppWindow.Resize(new SizeInt32(1040, 680));
        await ShowTorrents();
        Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
        await SelectTorrent();
        Run(Model.Properties);
        Model.Inspector.Select(InspectorSection.Pieces);
        await CaptureLayout();
        await CaptureReady(
            Model.Inspector,
            () => !Model.Inspector.IsLoading && Model.Inspector.Pieces is not null
        );
        await CapturePage("pieces", InspectorContent.Content as FrameworkElement);
        Model.CloseInspector();
        Run(Model.Limits);
        await CaptureLayout();
        await CapturePage("speed-limits-settings", _settingsPage);
        outcomes.Add(
            new
            {
                journey = "speed limits settings",
                page = Model.Page.ToString(),
                scope = "Canonical Transfers settings; the obsolete modal Apply/invalid-input scenario is removed.",
            }
        );
        await ShowTorrents();

        Model.AddDraft.EditingMagnet = true;
        var closed = ShowAdd();
        await CaptureLayout();
        var dialog =
            _interaction?.Dialog
            ?? throw new InvalidOperationException("The Add dialog did not open.");
        try
        {
            Model.AddDraft.Magnet = "invalid magnet";
            await Model.AddDraft.PrepareMagnet();
            if (!Model.AddDraft.HasMagnetError || Model.AddDraft.Magnet != "invalid magnet")
                throw new InvalidOperationException("The magnet editor lost the rejected input.");
            outcomes.Add(new { journey = "invalid magnet", rejectedInputRetained = true });
            await CapturePage("invalid-magnet", dialog.Content as FrameworkElement);
        }
        finally
        {
            dialog.Hide();
            await closed;
        }

        await Model.Select((Torrent[])[target], target);
        Run(Model.Properties);
        Model.Inspector.Select(InspectorSection.Trackers);
        await CaptureLayout();
        await CaptureReady(
            Model.Inspector,
            () => !Model.Inspector.IsLoading && Model.Inspector.EditTrackers.CanExecute(null)
        );
        Run(Model.Inspector.EditTrackers);
        Model.Inspector.TrackerInput = "https://example.invalid/announce";
        closed = ShowRemoval([target], DeletionMode.Recycle);
        await CaptureLayout();
        dialog =
            _interaction?.Dialog
            ?? throw new InvalidOperationException("The removal dialog did not open.");
        CaptureInvoke(dialog);
        await closed;
        await CaptureReady(Model.Inspector, () => !Model.Inspector.IsAvailable);
        if (
            !Model.Inspector.HasDraft
            || !Model.Inspector.HasError
            || Model.Inspector.CanSaveTrackers
            || !Model.Inspector.CancelTrackers.CanExecute(null)
        )
            throw new InvalidOperationException(
                "The unavailable properties draft has no safe recovery."
            );
        outcomes.Add(
            new
            {
                journey = "removed torrent with draft",
                draftKept = true,
                saveDisabled = true,
                cancelEnabled = true,
            }
        );
        await CapturePage("removed-properties", InspectorContent.Content as FrameworkElement);
        Run(Model.Inspector.CancelTrackers);
        Model.CloseInspector();
        await CapturePage("empty-torrents");
    }

    private async Task CaptureShell(Torrent target, List<object> outcomes)
    {
        foreach (var theme in new[] { "light", "dark" })
        {
            await Model.Settings.Theme.Select(theme);
            await CaptureReady(Model, () => Model.CanClose && Model.Theme == theme);
            foreach (var width in new[] { 1280, 1040, 720 })
            {
                var scale = Root.XamlRoot.RasterizationScale;
                var minimum =
                    (
                        (Microsoft.UI.Windowing.OverlappedPresenter)AppWindow.Presenter
                    ).PreferredMinimumWidth
                    ?? 0;
                AppWindow.Resize(
                    new SizeInt32(Math.Max((int)(width * scale), minimum), (int)(680 * scale))
                );
                await CaptureLayout();
                CaptureHitRegions(outcomes);
                await CapturePage(theme + "-" + width + "-shell");
                foreach (var menu in new[] { FileMenu, TorrentMenu, ViewMenu, HelpMenu })
                {
                    var peer = FrameworkElementAutomationPeer.CreatePeerForElement(menu);
                    if (
                        peer.GetPattern(PatternInterface.ExpandCollapse)
                        is not IExpandCollapseProvider expand
                    )
                        throw new InvalidOperationException(
                            "The menu does not expose native expansion."
                        );
                    expand.Expand();
                    await CapturePage(theme + "-" + width + "-" + menu.Name);
                    expand.Collapse();
                }
            }
        }
        Torrents.Selection = new Syno.TableView.Selection([], null);
        await SelectTorrent();
        await CaptureLayout();
        var emptyPause = TorrentMenu
            .Items.OfType<MenuFlyoutItem>()
            .Single(item => item.Command == Model.Pause);
        // The commands follow the selection on a later frame.
        for (var wait = 0; emptyPause.IsEnabled && wait < 200; wait++)
            await Task.Delay(50);
        outcomes.Add(new { command = "pause-empty", enabled = emptyPause.IsEnabled });
        if (emptyPause.IsEnabled)
            throw new InvalidOperationException("Pause is enabled with no torrent selected.");
        Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
        await SelectTorrent();
        await CaptureLayout();
        foreach (var command in new[] { Model.Resume, Model.Pause })
        {
            var menuPeer = FrameworkElementAutomationPeer.CreatePeerForElement(TorrentMenu);
            var expand = (IExpandCollapseProvider)
                menuPeer.GetPattern(PatternInterface.ExpandCollapse);
            expand.Expand();
            await CaptureLayout();
            var item = TorrentMenu
                .Items.OfType<MenuFlyoutItem>()
                .Single(item => item.Command == command);
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item);
            if (peer.GetPattern(PatternInterface.Invoke) is not IInvokeProvider invoke)
                throw new InvalidOperationException("The torrent command cannot be invoked.");
            var acknowledged = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var accepted = Model.Text.Format(
                "outcomes",
                "accepted",
                Model.Text.Get("commands", command == Model.Pause ? "pause" : "resume")
            );
            void Announced(object? sender, string message)
            {
                // A resume under the global pause announces when the torrent starts instead.
                if (message == accepted || command == Model.Resume && message == Model.ResumeMessage)
                    acknowledged.TrySetResult();
            }
            Model.Notifications.AnnouncementRequested += Announced;
            try
            {
                invoke.Invoke();
                await acknowledged.Task.WaitAsync(TimeSpan.FromSeconds(20));
            }
            finally
            {
                Model.Notifications.AnnouncementRequested -= Announced;
            }
            if (CommandErrorToast is not null)
                throw new InvalidOperationException("The native torrent command failed.");
            var directory =
                Model.DataDirectory
                ?? throw new InvalidOperationException("The shell capture has no store.");
            using var saved = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(directory, "settings.json"))
            );
            var paused = saved
                .RootElement.GetProperty("torrents")
                .EnumerateArray()
                .Single(torrent =>
                    torrent.GetProperty("torrent_id").GetString() == target.TorrentId
                )
                .GetProperty("paused")
                .GetBoolean();
            var allPaused = saved
                .RootElement.GetProperty("settings")
                .GetProperty("all_paused")
                .GetBoolean();
            outcomes.Add(
                new
                {
                    command = item.Text,
                    enabled = item.IsEnabled,
                    persistedPaused = paused,
                    status = target.State.ToString(),
                    globalPaused = allPaused,
                }
            );
            if (paused != (command == Model.Pause) || !allPaused || !Model.IsSessionPaused)
                throw new InvalidOperationException(
                    "The native torrent command did not save its pause choice while retaining global pause."
                );
            expand.Collapse();
        }
        Run(Model.ShowSettings);
        await CaptureLayout();
        outcomes.Add(
            new
            {
                command = "settings",
                page = Model.Page.ToString(),
                torrentMenu = TorrentMenu.IsEnabled,
            }
        );
        if (Model.Page != WindowPage.Settings)
            throw new InvalidOperationException("Settings did not open.");
        if (TorrentMenu.IsEnabled)
            throw new InvalidOperationException("The Torrent menu is enabled on Settings.");
        await CapturePage("shell-settings", _settingsPage);
        Run(Model.ShowAbout);
        await CaptureLayout();
        outcomes.Add(new { command = "about", page = Model.Page.ToString() });
        if (Model.Page != WindowPage.About)
            throw new InvalidOperationException("About did not open.");
        await CapturePage("shell-about");
        Run(BackButton.Command);
        await CaptureLayout();
        outcomes.Add(new { command = "back", page = Model.Page.ToString() });
        if (Model.Page != WindowPage.Settings)
            throw new InvalidOperationException("Back did not return from About to Settings.");
        Run(ThemeButton.Command);
        await CaptureReady(Model, () => Model.CanClose && Model.Theme == "light");
        await CaptureLayout();
        outcomes.Add(new { command = "theme", theme = Root.ActualTheme.ToString() });
        Run(ThemeButton.Command);
        await CaptureReady(Model, () => Model.CanClose && Model.Theme == "dark");
        Model.IsFilterOpen = true;
        Model.Filter = TorrentFilter.Paused;
        await CapturePage("shell-filters");
        outcomes.Add(new { command = "filters", open = Workspace.IsPaneOpen });
        CloseFilters();
        await CapturePage("shell-filter-closed");
        outcomes.Add(
            new
            {
                command = "close-filters",
                open = Workspace.IsPaneOpen,
                filter = Model.Filter.ToString(),
            }
        );
        if (Workspace.IsPaneOpen)
            throw new InvalidOperationException("The filter pane did not close.");
        if (Model.Filter != TorrentFilter.Paused)
            throw new InvalidOperationException("Closing the filter pane changed the filter.");
        Search.Text = target.Name;
        await CaptureLayout();
        var matches = Model.FindSuggestions(Search.Text).Count;
        outcomes.Add(new { command = "search", matches });
        if (matches == 0)
            throw new InvalidOperationException("Search did not find the torrent by its name.");
        await CapturePage("shell-search");
        Search.Text = string.Empty;
        Model.SelectLanguage("es");
        await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == "es");
        await CaptureLayout();
        var narrow =
            ((Microsoft.UI.Windowing.OverlappedPresenter)AppWindow.Presenter).PreferredMinimumWidth
            ?? 720;
        AppWindow.Resize(new SizeInt32(narrow, 560));
        await CaptureLayout();
        CaptureHitRegions(outcomes);
        await CapturePage("shell-spanish");
        await CaptureDialog(
            "shell-add",
            () =>
            {
                Run(Model.AddMagnet);
                return _interaction?.Completion.Task ?? Task.CompletedTask;
            },
            () => _interaction?.Dialog
        );
    }

    private void CaptureHitRegions(List<object> outcomes)
    {
        const uint WM_NCHITTEST = 0x0084;
        const int HTCLIENT = 1;
        const int HTCAPTION = 2;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = Root.XamlRoot.RasterizationScale;
        var hits = new List<object>();
        var failed = false;

        void Hit(string name, Windows.Foundation.Point position, int expected)
        {
            var point = new PointInt32(
                (int)Math.Round(position.X * scale),
                (int)Math.Round(position.Y * scale)
            );
            if (!ClientToScreen(hwnd, ref point))
                throw new InvalidOperationException(
                    "The review window's client coordinates could not be converted to screen coordinates."
                );
            var coordinates = unchecked(
                (int)((uint)(ushort)point.X | ((uint)(ushort)point.Y << 16))
            );
            var actual = (int)SendMessageW(hwnd, WM_NCHITTEST, 0, coordinates);
            hits.Add(
                new
                {
                    name,
                    screenX = point.X,
                    screenY = point.Y,
                    actual,
                    expected,
                }
            );
            failed |= actual != expected;
        }

        foreach (
            var control in new FrameworkElement[]
            {
                WorkspacePicker,
                FileMenu,
                TorrentMenu,
                ViewMenu,
                HelpMenu,
                Search,
                ThemeButton,
            }
        )
        {
            var center = control
                .TransformToVisual(Root)
                .TransformPoint(
                    new Windows.Foundation.Point(control.ActualWidth / 2, control.ActualHeight / 2)
                );
            Hit(control.Name, center, HTCLIENT);
        }
        var menus = Menus
            .TransformToVisual(Root)
            .TransformBounds(
                new Windows.Foundation.Rect(0, 0, Menus.ActualWidth, Menus.ActualHeight)
            );
        var search = Search
            .TransformToVisual(Root)
            .TransformBounds(
                new Windows.Foundation.Rect(0, 0, Search.ActualWidth, Search.ActualHeight)
            );
        if (search.Left <= menus.Right)
            throw new InvalidOperationException(
                "The review caption has no unused gap between its menus and search."
            );
        Hit(
            "gap",
            new Windows.Foundation.Point(
                (menus.Right + search.Left) / 2,
                (menus.Top + menus.Bottom) / 2
            ),
            HTCAPTION
        );
        outcomes.Add(
            new
            {
                journey = "caption hit regions",
                language = Model.Text.Language,
                theme = Root.ActualTheme.ToString(),
                width = AppWindow.ClientSize.Width,
                hits,
            }
        );
        if (failed)
            throw new InvalidOperationException(
                "The review window returned an unexpected native caption hit classification."
            );
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint hwnd, ref PointInt32 point);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    private async Task<CheckBox[]> CaptureDays(FrameworkElement page, PeriodDraft draft)
    {
        var days = CaptureElements(page)
            .OfType<ItemsRepeater>()
            .Single(repeater => ReferenceEquals(repeater.ItemsSource, draft.Days));
        days.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        await CaptureLayout();
        return draft
            .Days.Select(day =>
                days.TryGetElement(day.Index) is CheckBox control
                && AutomationProperties.GetAutomationId(control) == day.AutomationId
                    ? control
                    : throw new InvalidOperationException(
                        $"The native schedule day {day.Index} is not realized."
                    )
            )
            .ToArray();
    }

    private async Task CaptureSchedule(List<object> outcomes, List<string> completed)
    {
        var schedule = Model.Settings.Schedule;
        var existing = schedule.Periods.ToArray();
        SchedulePeriod? created = null;
        var limits = Model.LimitsIndex;
        try
        {
            await Model.ChooseLimits(LimitMode.Schedule);
            if (!Model.FollowsSchedule)
                throw new InvalidOperationException(
                    "The review could not choose the weekly schedule."
                );
            await ShowSettings(new(SettingsCategory.Schedule));
            await CaptureLayout();
            var page =
                _settingsPage
                ?? throw new InvalidOperationException("The review settings page did not open.");
            Button FindButton(string id) =>
                CaptureElements(page)
                    .OfType<Button>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
            TimePicker FindTime(string id) =>
                CaptureElements(page)
                    .OfType<TimePicker>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
            async Task CaptureTime(string id, string name)
            {
                var picker = FindTime(id);
                var time = picker.SelectedTime;
                picker.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
                await CaptureLayout();
                CaptureInvoke(
                    CaptureElements(picker)
                        .OfType<Button>()
                        .Single(button => button.Name == "FlyoutButton")
                );
                await CaptureLayout();
                var popup = VisualTreeHelper
                    .GetOpenPopupsForXamlRoot(Root.XamlRoot)
                    .Single(popup => popup.Child is TimePickerFlyoutPresenter);
                try
                {
                    await CaptureUi(name);
                }
                finally
                {
                    CaptureInvoke(
                        CaptureElements(popup.Child)
                            .OfType<Button>()
                            .Single(button => button.Name == "DismissButton")
                    );
                    await CaptureLayout();
                }
                if (popup.IsOpen || picker.SelectedTime != time)
                    throw new InvalidOperationException(
                        "Dismissing the native time picker left it open or changed the period time."
                    );
                outcomes.Add(
                    new
                    {
                        journey = "dismiss schedule time picker",
                        picker = id,
                        timeRetained = true,
                    }
                );
            }
            async Task ClearDays()
            {
                var draft =
                    schedule.Draft
                    ?? throw new InvalidOperationException("The schedule editor is closed.");
                foreach (var day in await CaptureDays(page, draft))
                    day.IsChecked = false;
            }
            CaptureInvoke(FindButton("AddPeriod"));
            await CaptureReady(schedule, () => !schedule.IsPending && schedule.IsOpen);
            await CaptureLayout();
            created =
                schedule.OpenPeriod
                ?? throw new InvalidOperationException("Add period did not open the new period.");
            if (existing.Any(period => period.Matches(created)))
                throw new InvalidOperationException(
                    "The review schedule already holds the period that Add creates."
                );
            var draft =
                schedule.Draft
                ?? throw new InvalidOperationException("The new period has no editor.");
            FindTime("PeriodStart").SelectedTime = TimeSpan.FromMinutes(1337);
            FindTime("PeriodEnd").SelectedTime = TimeSpan.FromMinutes(103);
            await CaptureReady(
                schedule,
                () => !schedule.IsPending && schedule.OpenPeriod is { Start: 1337, End: 103 }
            );
            // Each cleared day saves at once until none is left, so the saved
            // period keeps whichever days remained before the last.
            await ClearDays();
            await CaptureReady(schedule, () => schedule.HasError);
            if (
                schedule.Draft != draft
                || draft.Start?.TotalMinutes != 1337
                || draft.End?.TotalMinutes != 103
                || schedule.Periods.Count != existing.Length + 1
                || schedule.OpenPeriod is not { Days.Count: > 0 }
            )
                throw new InvalidOperationException(
                    "Clearing every day changed the saved schedule or lost the editor input."
                );
            outcomes.Add(
                new
                {
                    journey = "empty schedule days",
                    rejected = true,
                    draftRetained = true,
                    exactMinutesRetained = true,
                }
            );
            await CapturePage("schedule-invalid-period", page);
            (await CaptureDays(page, draft))[0].IsChecked = true;
            await CaptureReady(
                schedule,
                () =>
                    !schedule.IsPending
                    && !schedule.HasError
                    && schedule.OpenPeriod?.Days.Count == 1
            );
            created = schedule.Periods.Single(period =>
                period.Days.SequenceEqual(new[] { 0 })
                && period.Start == 1337
                && period.End == 103
                && period.Mode == ScheduleMode.Alternative
            );
            if (
                created.Span.Duration != 206
                || created.Occurrences(0).Single().End != 1543
                || created.Occurrences(1).Single().End != 103
                || schedule.RangeAt(1, 60).Mode != ScheduleMode.Paused
            )
                throw new InvalidOperationException(
                    "The overnight period lost exact minutes or pause precedence."
                );
            outcomes.Add(
                new
                {
                    journey = "save overnight period",
                    start = created.Start,
                    end = created.End,
                    duration = created.Span.Duration,
                    nextDayOccurrence = true,
                    pausePrecedence = true,
                }
            );

            await CaptureMatrix(
                async (suffix, size) =>
                {
                    var prefix = "schedule-" + suffix;
                    await schedule.Close();
                    if (size.Width == 720)
                    {
                        await Model.ChooseLimits(LimitMode.None);
                        if (Model.LimitsIndex != (int)LimitMode.None)
                            throw new InvalidOperationException(
                                "The review could not choose No limits."
                            );
                        await CapturePage(prefix + "-fixed", page);
                        await Model.ChooseLimits(LimitMode.Schedule);
                        if (!Model.FollowsSchedule)
                            throw new InvalidOperationException(
                                "The review could not restore the weekly schedule."
                            );
                    }
                    await CapturePage(prefix + "-overview", page);
                    await schedule.Open(created);
                    await CapturePage(prefix + "-open", page);
                    if (size.Width == 720)
                    {
                        await CaptureTime("PeriodStart", prefix + "-start-picker");
                        await CaptureTime("PeriodEnd", prefix + "-end-picker");
                    }
                    await ClearDays();
                    await CaptureReady(schedule, () => schedule.HasError);
                    await CaptureLayout();
                    await CaptureUi(prefix + "-validation");
                    await schedule.Close();
                    if (!schedule.Periods.Contains(created) || created.Days.Count != 1)
                        throw new InvalidOperationException(
                            "Closing the period changed the saved period."
                        );
                    completed.Add(prefix);
                }
            );
            outcomes.Add(new { journey = "close invalid period", savedPeriodRetained = true });

            await schedule.Reschedule(created, created.Span.Adjust(PeriodAction.Move, 15));
            await CaptureReady(
                schedule,
                () => !schedule.IsPending && schedule.OpenPeriod?.Start != 1337
            );
            created =
                schedule.OpenPeriod
                ?? throw new InvalidOperationException("The moved period did not stay open.");
            if (
                schedule.HasError
                || created.Start != 1350
                || created.End != 116
                || created.Span.Duration != 206
            )
                throw new InvalidOperationException(
                    "Moving the period did not preserve its duration and snap its start."
                );
            outcomes.Add(
                new
                {
                    journey = "move period",
                    start = created.Start,
                    end = created.End,
                    duration = created.Span.Duration,
                }
            );
            await CapturePage("schedule-moved-period", page);
            CaptureInvoke(FindButton("DeletePeriod"));
            await CaptureReady(
                schedule,
                () => !schedule.IsPending && schedule.Periods.Count == existing.Length
            );
            if (
                !existing.All(period =>
                    schedule.Periods.Any(candidate => candidate.Matches(period))
                )
            )
                throw new InvalidOperationException(
                    "Removing the review period changed an existing period."
                );
            created = null;
            outcomes.Add(new { journey = "remove review period", existingPeriodsRetained = true });
        }
        finally
        {
            await schedule.Close();
            if (
                created is { } saved
                && schedule.Periods.FirstOrDefault(period => period.Matches(saved)) is { } remaining
            )
                await schedule.Delete(remaining);
            if (limits >= 0)
                await Model.ChooseLimits((LimitMode)limits);
        }
    }

    private async Task CaptureDesktop(Torrent target, List<object> outcomes, List<string> completed)
    {
        const string magnet = "magnet:?xt=urn:btih:";
        await ShowTorrents();
        Run(Model.AddMagnet);
        await CaptureLayout();
        var dialog =
            _interaction?.Dialog
            ?? throw new InvalidOperationException("The desktop review Add dialog did not open.");
        var input = CaptureElements(dialog)
            .OfType<TextBox>()
            .Single(control => control.Name == "MagnetInput");
        input.Focus(FocusState.Programmatic);
        input.Text = magnet;
        await CaptureLayout();
        if (Model.AddDraft.Magnet != magnet || !Model.AddDraft.HasDraft)
            throw new InvalidOperationException(
                "The unfinished native magnet input did not reach its draft."
            );
        await CaptureMatrix(
            async (suffix, _) =>
            {
                var prefix = "desktop-" + suffix;
                Run(Model.Exit);
                await CaptureReady(
                    Model,
                    () => _interaction is { IsDraftDecision: true, Dialog: not null }
                );
                await CapturePage(prefix + "-exit-prompt");
                var prompt =
                    _interaction?.Dialog
                    ?? throw new InvalidOperationException("Exit did not retain its draft prompt.");
                CaptureInvoke(
                    CaptureElements(prompt)
                        .OfType<Button>()
                        .Single(control => control.Name == "CloseButton")
                );
                await CaptureReady(
                    Model,
                    () =>
                        !Model.IsClosing
                        && Model.CanEdit
                        && Model.AddDraft.IsOpen
                        && _interaction is { IsDraftDecision: false, Dialog: not null }
                );
                await CaptureLayout();
                dialog =
                    _interaction?.Dialog
                    ?? throw new InvalidOperationException(
                        "Keep input did not recover the Add dialog."
                    );
                input = CaptureElements(dialog)
                    .OfType<TextBox>()
                    .Single(control => control.Name == "MagnetInput");
                if (
                    input.Text != magnet
                    || Model.AddDraft.Magnet != magnet
                    || !Model.AddDraft.HasDraft
                )
                    throw new InvalidOperationException("Keep input lost the unfinished magnet.");
                completed.Add(prefix);
            }
        );
        outcomes.Add(
            new
            {
                journey = "Exit with unfinished magnet",
                prompts = 12,
                inputRetained = true,
                addDialogRecovered = true,
                engineConnected = Model.IsConnected,
            }
        );
        await CapturePage("desktop-kept-magnet", dialog.Content as FrameworkElement);
        input.Focus(FocusState.Programmatic);
        Run(Model.Exit);
        await CaptureReady(
            Model,
            () => _interaction is { IsDraftDecision: true, Dialog: not null }
        );
        await CapturePage("desktop-exit-save-invalid");
        CaptureInvoke(
            _interaction?.Dialog
                ?? throw new InvalidOperationException("Exit did not retain its Save prompt.")
        );
        await CaptureReady(
            Model,
            () =>
                !Model.IsClosing
                && Model.CanEdit
                && Model.AddDraft.IsOpen
                && _interaction is { IsDraftDecision: false, Dialog: not null }
                && Model.AddDraft.HasMagnetError
        );
        await CaptureLayout();
        dialog =
            _interaction?.Dialog
            ?? throw new InvalidOperationException("Failed Save did not recover the Add dialog.");
        input = CaptureElements(dialog)
            .OfType<TextBox>()
            .Single(control => control.Name == "MagnetInput");
        if (
            input.Text != magnet
            || Model.AddDraft.Magnet != magnet
            || !Model.AddDraft.HasDraft
            || !ReferenceEquals(FocusManager.GetFocusedElement(Root.XamlRoot), input)
        )
            throw new InvalidOperationException(
                "Failed Save lost the unfinished magnet or its editor focus."
            );
        await CapturePage("desktop-exit-save-failed", dialog.Content as FrameworkElement);
        outcomes.Add(
            new
            {
                journey = "Exit Save with invalid magnet",
                errorRetained = true,
                inputRetained = true,
                addDialogRecovered = true,
                focusRetained = true,
                engineConnected = Model.IsConnected,
            }
        );
        var closed =
            _interaction?.Completion.Task
            ?? throw new InvalidOperationException(
                "The recovered Add dialog has no close completion."
            );
        CaptureInvoke(
            CaptureElements(dialog)
                .OfType<Button>()
                .Single(control => control.Name == "CloseButton")
        );
        await closed;
        await CaptureReady(
            Model.AddDraft,
            () => !Model.AddDraft.HasDraft && !Model.AddDraft.EditingMagnet
        );
        outcomes.Add(new { journey = "cancel recovered Add", draftCleared = true });

        Model.SelectLanguage("es");
        await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == "es");
        await Model.Settings.Theme.Select("light");
        await CaptureReady(Model, () => Model.CanClose && Model.Theme == "light");
        var raster = Root.XamlRoot.RasterizationScale;
        var minimumWidth =
            ((Microsoft.UI.Windowing.OverlappedPresenter)AppWindow.Presenter).PreferredMinimumWidth
            ?? 0;
        AppWindow.Resize(
            new SizeInt32(Math.Max((int)(1040 * raster), minimumWidth), (int)(680 * raster))
        );
        var membership = Model.Torrents.Select(torrent => torrent.TorrentId).Order().ToArray();
        Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
        await SelectTorrent();
        Run(Model.Properties);
        Model.Inspector.Select(InspectorSection.Trackers);
        await CaptureReady(
            Model.Inspector,
            () => !Model.Inspector.IsLoading && Model.Inspector.EditTrackers.CanExecute(null)
        );
        await CaptureLayout();
        CaptureInvoke(
            CaptureElements(InspectorContent)
                .OfType<Button>()
                .Single(control => control.Name == "EditTrackers")
        );
        await CaptureLayout();
        var editor = CaptureElements(InspectorContent)
            .OfType<TextBox>()
            .Single(control => control.Name == "TrackerInput");
        const string trackerInput = "https://example.invalid/unfinished";
        editor.Text = trackerInput;
        await CaptureLayout();
        if (!Model.Inspector.HasDraft || Model.Inspector.TrackerInput != trackerInput)
            throw new InvalidOperationException(
                "The native tracker editor did not retain its unfinished input."
            );
        await CapturePage("desktop-before-restart", InspectorContent.Content as FrameworkElement);
        var signal = Path.Combine(
            _captureDirectory
                ?? throw new InvalidOperationException(
                    "The desktop review has no capture directory."
                ),
            "restart.txt"
        );
        await File.WriteAllTextAsync(signal, "restart");
        await CaptureReady(Model, () => !Model.IsConnected);
        if (
            !Model.Inspector.HasDraft
            || Model.Inspector.TrackerInput != trackerInput
            || Model.Inspector.CanSaveTrackers
            || !Model.Inspector.CancelTrackers.CanExecute(null)
        )
            throw new InvalidOperationException(
                "Disconnect did not preserve a safely cancellable tracker draft."
            );
        var requestedTheme = Root.RequestedTheme;
        try
        {
            // Settings cannot save a theme or a language while the engine is
            // disconnected, so only the window's theme changes.
            foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                Root.RequestedTheme = theme;
                await CaptureSizes(size =>
                    CapturePage(
                        "desktop-disconnected-es-"
                            + theme.ToString().ToLowerInvariant()
                            + "-"
                            + size.Width
                            + "x"
                            + size.Height,
                        InspectorContent.Content as FrameworkElement
                    )
                );
            }
        }
        finally
        {
            Root.RequestedTheme = requestedTheme;
            AppWindow.Resize(
                new SizeInt32(Math.Max((int)(1040 * raster), minimumWidth), (int)(680 * raster))
            );
        }
        await File.WriteAllTextAsync(signal, "disconnected");
        await CaptureReady(Model, () => Model.IsConnected && !Model.IsLoading && Model.CanEdit);
        await CaptureReady(
            Model.Inspector,
            () => !Model.Inspector.IsLoading && Model.Inspector.IsAvailable
        );
        if (
            !membership.SequenceEqual(Model.Torrents.Select(torrent => torrent.TorrentId).Order())
            || Model.Inspector.Target?.TorrentId != target.TorrentId
            || !Model.Inspector.HasDraft
            || Model.Inspector.TrackerInput != trackerInput
            || editor.Text != trackerInput
        )
            throw new InvalidOperationException(
                "Reconnect lost torrent membership or the unfinished tracker draft."
            );
        outcomes.Add(
            new
            {
                journey = "engine restart with tracker draft",
                reconnected = true,
                membershipRetained = true,
                targetRetained = true,
                draftRetained = true,
            }
        );
        await CapturePage("desktop-reconnected", InspectorContent.Content as FrameworkElement);
        CaptureInvoke(
            CaptureElements(InspectorContent)
                .OfType<Button>()
                .Single(control => control.Name == "CancelTrackers")
        );
        await CaptureReady(
            Model.Inspector,
            () => !Model.Inspector.IsEditingTrackers && !Model.Inspector.HasDraft
        );
        Model.CloseInspector();
    }

    // A real Resume while every transfer is paused: the row changes to All
    // paused and the toast says when the torrent starts and offers Resume.
    private async Task CaptureResumeToast(
        Torrent target,
        List<object> outcomes,
        List<string> completed
    )
    {
        Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
        await SelectTorrent();
        var announced = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        void Announced(object? sender, string message)
        {
            if (message == Model.ResumeMessage)
                announced.TrySetResult();
        }
        Model.Notifications.AnnouncementRequested += Announced;
        try
        {
            Run(Model.Resume);
            await announced.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            Model.Notifications.AnnouncementRequested -= Announced;
        }
        try
        {
            await CaptureReady(
                Model,
                () => target.State == TorrentState.AllPaused && Model.HasResumeToast
            );
            await CaptureMatrix(
                async (suffix, _) =>
                {
                    var name = "footer-" + suffix + "-resume-toast";
                    await CaptureLayout();
                    await CaptureUi(name);
                    var toast = Model
                        .Notifications.Toasts.OfType<Toast.Resume>()
                        .FirstOrDefault();
                    outcomes.Add(
                        new
                        {
                            journey = name,
                            scope = "Real Resume while every transfer is paused; the toast button is not pressed",
                            status = target.State.ToString(),
                            message = toast?.Message,
                            action = toast?.ActionText,
                            severity = toast?.Severity.ToString(),
                        }
                    );
                    completed.Add(name);
                    if (
                        toast is null
                        || ToastStack.Visibility != Visibility.Visible
                        || !toast.HasAction
                        || toast.Severity != InfoBarSeverity.Informational
                        || toast.Message != Model.ResumeMessage
                        || !toast.Message.Contains(target.Name, StringComparison.Ordinal)
                        || toast.ActionText != Model.Text.Word(Act.Resume)
                        || target.State != TorrentState.AllPaused
                    )
                        throw new InvalidOperationException(
                            "The blocked resume did not show All paused and its toast."
                        );
                }
            );
        }
        finally
        {
            Run(Model.Pause);
            await CaptureReady(
                Model,
                () => target.State is TorrentState.Paused or TorrentState.Stopped && !Model.HasResumeToast
            );
        }
    }

    private async Task CaptureFooter(Torrent target, List<object> outcomes, List<string> completed)
    {
        var filter = Model.Filter;
        var language = Model.Text.Language;
        var theme = Model.Theme;
        try
        {
            if (!target.IsPaused)
                throw new InvalidOperationException("The footer fixture must be paused.");
            Model.Filter = TorrentFilter.All;
            await ShowTorrents();
            Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
            await SelectTorrent();
            Run(Model.Properties);
            Model.Inspector.Select(InspectorSection.General);
            await CaptureReady(Model.Inspector, () => !Model.Inspector.IsLoading);
            await CaptureLayout();
            var update = UpdateAvailable;
            await CaptureMatrix(
                async (suffix, _) =>
                {
                    object Bounds(FrameworkElement element)
                    {
                        var position = element
                            .TransformToVisual(Root)
                            .TransformPoint(new Windows.Foundation.Point());
                        return new
                        {
                            x = position.X,
                            y = position.Y,
                            width = element.ActualWidth,
                            height = element.ActualHeight,
                        };
                    }
                    async Task Scene(string state, string scope)
                    {
                        var name = "footer-" + suffix + "-" + state;
                        var updateVisibility = update.Visibility;
                        var updateRequested = state is "update" or "combined";
                        void Present()
                        {
                            if (updateRequested)
                                update.Visibility = Visibility.Visible;
                        }
                        PropertyChangedEventHandler changed = (_, _) => Present();
                        Model.PropertyChanged += changed;
                        try
                        {
                            Present();
                            await CaptureLayout();
                            await CaptureUi(name);
                            var retained =
                                Model.Torrents.Any(torrent => torrent.TorrentId == target.TorrentId)
                                && Model.Inspector.Target?.TorrentId == target.TorrentId;
                            outcomes.Add(
                                new
                                {
                                    journey = name,
                                    scope,
                                    table = Bounds(Torrents),
                                    inspector = Bounds(InspectorContent),
                                    status = Bounds(StatusBar),
                                    filter = Model.Filter.ToString(),
                                    fixtureRetained = retained,
                                    updateVisible = update.Visibility == Visibility.Visible,
                                    updateRequested,
                                }
                            );
                            completed.Add(name);
                            if (!retained)
                                throw new InvalidOperationException(
                                    "The footer capture lost its fixture or inspector target."
                                );
                        }
                        finally
                        {
                            Model.PropertyChanged -= changed;
                            update.Visibility = updateVisibility;
                            Bindings.Update();
                        }
                    }
                    try
                    {
                        await Scene("baseline", "Real paused fixture; no presentation overrides");
                        Model.Filter = TorrentFilter.Paused;
                        await Scene("filtered", "Real Paused filter setter");
                        Model.Filter = TorrentFilter.All;
                        await Scene("filter-cleared", "Real All filter setter");
                        await Scene("update", "Simulated update-status visibility");
                        await Model.Settings.ShowMemory.Toggle(true);
                        try
                        {
                            await CaptureReady(
                                Model,
                                () =>
                                    Model.Settings.ShowMemory.ConfirmedOn == true
                                    && Model.UiMemory != Strings.NoValue
                            );
                            await Scene("memory", "Real Show memory usage setting");
                        }
                        finally
                        {
                            await Model.Settings.ShowMemory.Toggle(false);
                        }
                        Model.Filter = TorrentFilter.Paused;
                        await Scene(
                            "combined",
                            "Real Paused filter with simulated update presentation; no engine command or launch"
                        );
                    }
                    finally
                    {
                        Model.Filter = TorrentFilter.All;
                        Bindings.Update();
                    }
                }
            );
            await CaptureResumeToast(target, outcomes, completed);
        }
        finally
        {
            Model.Filter = filter;
            Bindings.Update();
            await Model.Settings.Theme.Select(theme);
            await CaptureReady(Model, () => Model.CanClose && Model.Theme == theme);
            Model.SelectLanguage(language);
            await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == language);
        }
    }

    private async Task CaptureAddBatch(List<object> outcomes)
    {
        var fixture = await File.ReadAllTextAsync(Path.Combine(_captureDirectory!, "fixture.json"));
        var sources = JsonSerializer.Deserialize<string[]>(fixture)!;
        var drop = sources[..^2];
        var draft = Model.AddDraft;
        var clock = Stopwatch.StartNew();
        await Model.AddSources(drop, picked: false);
        var elapsed = clock.ElapsedMilliseconds;
        if (draft.HasDraft)
            throw new InvalidOperationException("The drop left unsubmitted sources.");
        await CaptureReady(Model, () => Model.Torrents.Count() == drop.Length);
        var names = Enumerable.Range(1, drop.Length).Select(index => $"batch-{index}.bin");
        if (!names.ToHashSet().SetEquals(Model.Torrents.Select(torrent => torrent.Name)))
            throw new InvalidOperationException("The drop changed torrent membership.");
        outcomes.Add(new { added = drop.Length, milliseconds = elapsed });

        // Remove the duplicate after preview so the engine itself refuses the merge.
        await draft.Receive(sources[^2..], picked: true);
        var duplicate = draft.Sources.First();
        if (!duplicate.MergeAvailable || draft.Sources.Count != 2)
            throw new InvalidOperationException("The duplicate did not offer its new tracker.");
        duplicate.Merge = true;
        var target = Model.Torrents.Single(torrent => torrent.Name == duplicate.Name);
        var removal = Model.RemovalDraft;
        removal.Begin([target], DeletionMode.Recycle);
        removal.DeleteDownloaded = false;
        removal.DeleteTorrentFiles = false;
        if (!await removal.Submit())
            throw new InvalidOperationException("The merge target could not be removed.");
        if (await draft.Submit()
            || draft.Sources.Count != 1
            || draft.Sources[0] != duplicate
            || duplicate.Problem is not SourceProblem.Refused
                { Error: CommandException { Command: "merge_trackers" } refusal })
            throw new InvalidOperationException("Only the refused merge should remain in Add.");
        await CaptureReady(Model, () => Model.Torrents.Any(torrent => torrent.Name == "later.bin"));
        outcomes.Add(new { merge = refusal.Code, addedAfterRefusal = "later.bin" });
        await draft.Discard();
    }

    private async Task CaptureFileControls(Torrent target, List<object> outcomes)
    {
        var directory =
            Model.DataDirectory
            ?? throw new InvalidOperationException("The detail capture has no store.");
        var preview = Path.Combine(directory, "preview.torrent");
        var metadata = System.Text.Encoding.ASCII.GetBytes(
            "d4:infod6:lengthi1e4:name11:preview.bin12:piece lengthi16384e6:pieces20:"
        );
        await File.WriteAllBytesAsync(
            preview,
            metadata
                .Concat(Convert.FromHexString("11f6ad8ec52a2984abaafd7c3b516503785c2072"))
                .Concat(System.Text.Encoding.ASCII.GetBytes("ee"))
                .ToArray()
        );
        await Model.AddDraft.Discard();
        Model.AddDraft.EditingMagnet = true;
        var closed = ShowAdd();
        await CaptureLayout();
        var dialog =
            _interaction?.Dialog
            ?? throw new InvalidOperationException("The preview review Add dialog did not open.");
        try
        {
            await Model.AddSources((string[])[preview], picked: true).WaitAsync(TimeSpan.FromSeconds(20));
            await CaptureReady(
                Model.AddDraft,
                () => Model.AddDraft.HasFiles && !Model.AddDraft.IsBusy
            );
            await CapturePage("details-add-file-preview", dialog.Content as FrameworkElement);
            var table = CaptureElements(dialog)
                .OfType<Syno.TableView.Table>()
                .Single(control => control.Name == "Files");
            var width = table.Width;
            var originalLanguage = Model.Text.Language;
            try
            {
                table.Width = 240;
                foreach (var previewLanguage in new[] { "en", "es" })
                {
                    Model.SelectLanguage(previewLanguage);
                    await CaptureReady(Model, () => Model.Text.Language == previewLanguage);
                    table.FitWidth();
                    await CapturePage(
                        "details-add-file-preview-narrow-" + previewLanguage,
                        dialog.Content as FrameworkElement
                    );
                }
            }
            finally
            {
                table.Width = width;
                Model.SelectLanguage(originalLanguage);
                await CaptureReady(Model, () => Model.Text.Language == originalLanguage);
            }
            var sourceRetained = ReferenceEquals(table.ItemsSource, Model.AddDraft.Files.Roots);
            var fileDisplayed = CaptureElements(table)
                .OfType<TextBlock>()
                .Any(control => control.Text == "preview.bin");
            outcomes.Add(
                new
                {
                    journey = "native Add file preview",
                    sourceRetained,
                    fileDisplayed,
                    files = Model.AddDraft.Files.Roots.Count,
                }
            );
            if (!sourceRetained || !fileDisplayed)
                throw new InvalidOperationException(
                    "The native file browser did not follow the metadata-ready Add draft."
                );
        }
        finally
        {
            dialog.Hide();
            await closed;
        }
        await ShowTorrents();
        Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
        await SelectTorrent();
        Run(Model.Properties);
        Model.Inspector.Select(InspectorSection.Files);
        await CaptureReady(
            Model.Inspector,
            () => !Model.Inspector.IsLoading && Model.Inspector.HasFiles
        );
        await CaptureLayout();
        var file = Model
            .Inspector.Files.Roots.SelectMany(root => root.Nodes())
            .First(node => !node.IsFolder);
        var priority = await CaptureControl<ComboBox>(InspectorContent, _ => true);
        var originalPriority = priority.SelectedIndex;
        priority.SelectedIndex = 4;
        await CaptureReady(
            Model.Inspector,
            () =>
                !Model.Inspector.IsPending
                && !Model.Inspector.HasFileChanges
                && !Model.Inspector.IsLoading
        );
        if (file.Priority != 7 || !Model.Inspector.Files.HasWanted)
            throw new InvalidOperationException("The native priority choice was not saved.");
        outcomes.Add(
            new
            {
                journey = "native file priority",
                priority = file.Priority,
                appliedImmediately = true,
            }
        );
        priority.SelectedIndex = originalPriority;
        await CaptureReady(
            Model.Inspector,
            () =>
                !Model.Inspector.IsPending
                && !Model.Inspector.HasFileChanges
                && !Model.Inspector.IsLoading
        );
        if (file.PriorityIndex != originalPriority)
            throw new InvalidOperationException(
                "The native priority choice could not be restored."
            );
        Model.Inspector.Select(InspectorSection.Pieces);
        await CaptureReady(
            Model.Inspector,
            () => !Model.Inspector.IsLoading && Model.Inspector.Pieces is { MetadataReady: true }
        );
        outcomes.Add(
            new
            {
                journey = "Inspector piece files",
                pieces = Model.Inspector.Pieces!.Count,
            }
        );
    }

    private async Task CaptureDetails(Torrent target, List<object> outcomes)
    {
        await CaptureFileControls(target, outcomes);
        Model.Inspector.Select(InspectorSection.Trackers);
        await CaptureReady(
            Model.Inspector,
            () => !Model.Inspector.IsLoading && Model.Inspector.EditTrackers.CanExecute(null)
        );
        await CaptureLayout();
        Button FindButton(string name) =>
            CaptureElements(InspectorContent)
                .OfType<Button>()
                .Single(control => control.Name == name);
        var trackers = (Model.Inspector.Trackers ?? [])
            .Select(tracker => (tracker.Url, tracker.Tier))
            .ToHashSet();
        CaptureInvoke(FindButton("EditTrackers"));
        var editor = await CaptureControl<TextBox>(
            InspectorContent,
            control => control.Name == "TrackerInput"
        );
        var originalInput = editor.Text;
        var populated = new (string Url, int Tier)[]
        {
            ("https://example.invalid/announce", 0),
            (
                "https://example.invalid/private/trackers/announce?passkey=0123456789abcdef0123456789abcdef&source=tinytorrent&region=western-europe",
                0
            ),
            ("udp://example.invalid:6969/announce", 1),
            ("https://example.invalid/backup/announce", 1),
        }.ToHashSet();
        var trackerInput = string.Join(
            Environment.NewLine + Environment.NewLine,
            populated
                .GroupBy(tracker => tracker.Tier)
                .OrderBy(tier => tier.Key)
                .Select(tier =>
                    string.Join(Environment.NewLine, tier.Select(tracker => tracker.Url))
                )
        );
        editor.Focus(FocusState.Programmatic);
        editor.Text = trackerInput;
        await CaptureLayout();
        var nativeInput = editor.Text;
        var modelInput = Model.Inspector.TrackerInput;
        var language = Model.Text.Language == "en" ? "es" : "en";
        Model.SelectLanguage(language);
        await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == language);
        await CaptureLayout();
        var inputRetained = editor.Text == nativeInput;
        var modelRetained = Model.Inspector.TrackerInput == modelInput;
        var focusRetained = ReferenceEquals(FocusManager.GetFocusedElement(Root.XamlRoot), editor);
        outcomes.Add(
            new
            {
                journey = "language switch with tracker draft",
                inputRetained,
                modelRetained,
                focusRetained,
                draftRetained = Model.Inspector.HasDraft,
                inputCanonicalized = nativeInput != trackerInput,
                carriageReturns = nativeInput.Count(character => character == '\r'),
                lineFeeds = nativeInput.Count(character => character == '\n'),
                focusSource = "programmatic native focus",
                language,
            }
        );
        if (!inputRetained || !modelRetained || !Model.Inspector.HasDraft || !focusRetained)
            throw new InvalidOperationException(
                "The live language switch lost tracker input or focus."
            );
        await CapturePage(
            "details-live-tracker-draft",
            InspectorContent.Content as FrameworkElement
        );
        if (!Model.IsSessionPaused)
            throw new InvalidOperationException(
                "The tracker capture requires a globally paused fixture."
            );
        CaptureInvoke(FindButton("SaveTrackers"));
        await CaptureReady(
            Model.Inspector,
            () =>
                !Model.Inspector.IsEditingTrackers
                && !Model.Inspector.IsPending
                && !Model.Inspector.IsLoading
                && populated.SetEquals(
                    (Model.Inspector.Trackers ?? []).Select(tracker => (tracker.Url, tracker.Tier))
                )
        );
        outcomes.Add(
            new
            {
                journey = "native tracker save",
                confirmed = true,
                count = populated.Count,
                tiers = new[] { 0, 1 },
                globalPaused = Model.IsSessionPaused,
            }
        );
        await CaptureMatrix(
            async (suffix, size) =>
            {
                if (!Model.IsSessionPaused)
                    throw new InvalidOperationException(
                        "The populated tracker capture lost global pause."
                    );
                await CapturePage(
                    "details-" + suffix + "-trackers",
                    InspectorContent.Content as FrameworkElement
                );
                outcomes.Add(
                    new
                    {
                        journey = "populated tracker capture",
                        language = Model.Text.Language,
                        theme = Model.Theme,
                        requestedWidth = size.Width,
                        requestedHeight = size.Height,
                        clientWidth = AppWindow.ClientSize.Width,
                        count = Model.Inspector.Trackers?.Count ?? 0,
                        globalPaused = Model.IsSessionPaused,
                    }
                );
            }
        );
        CaptureInvoke(FindButton("EditTrackers"));
        editor = await CaptureControl<TextBox>(
            InspectorContent,
            control => control.Name == "TrackerInput"
        );
        if (Model.Inspector.HasDraft)
            throw new InvalidOperationException(
                "Reopening the saved tracker list created an untouched draft."
            );
        outcomes.Add(
            new
            {
                journey = "untouched populated tracker editor",
                draftCreated = false,
                count = Model.Inspector.Trackers?.Count ?? 0,
            }
        );
        editor.Text = originalInput;
        CaptureInvoke(FindButton("SaveTrackers"));
        await CaptureReady(
            Model.Inspector,
            () =>
                !Model.Inspector.IsEditingTrackers
                && !Model.Inspector.IsPending
                && !Model.Inspector.IsLoading
                && trackers.SetEquals(
                    (Model.Inspector.Trackers ?? []).Select(tracker => (tracker.Url, tracker.Tier))
                )
        );
        Model.CloseInspector();

        var settings = Model.Settings;
        await ShowSettings(new(SettingsCategory.General, settings.ShowSplash.Name));
        await CaptureLayout();
        var page =
            _settingsPage
            ?? throw new InvalidOperationException("The detail review settings page did not open.");
        var toggle = Field<ToggleSwitch>(page, settings.ShowSplash);
        var originalSplash = toggle.IsOn;
        toggle.IsOn = !originalSplash;
        await CaptureReady(
            settings,
            () => !settings.ShowSplash.IsPending && !settings.ShowSplash.HasDraft
        );
        if (settings.ShowSplash.IsOn == originalSplash)
            throw new InvalidOperationException(
                "The native setting switch did not apply immediately."
            );
        toggle.IsOn = originalSplash;
        await CaptureReady(
            settings,
            () => !settings.ShowSplash.IsPending && !settings.ShowSplash.HasDraft
        );
        if (settings.ShowSplash.IsOn != originalSplash)
            throw new InvalidOperationException("The native setting switch could not be restored.");
        outcomes.Add(
            new
            {
                journey = "native immediate setting",
                applied = true,
                restored = true,
            }
        );
    }

    private async Task CaptureFull(Torrent target, List<object> outcomes, List<string> completed)
    {
        await CaptureMatrix(
            async (_, size) =>
            {
                var prefix = Model.Theme + "-" + size.Width + "x" + size.Height + "-";
                await ShowTorrents();
                Model.CloseInspector();
                await CapturePage(prefix + "torrents");
                Model.IsFilterOpen = true;
                await CapturePage(prefix + "filters");
                Model.IsFilterOpen = false;
                Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
                await SelectTorrent();
                Run(Model.Properties);
                foreach (var section in Enum.GetValues<InspectorSection>())
                {
                    Model.Inspector.Select(section);
                    await CaptureLayout();
                    await CaptureReady(Model.Inspector, () => !Model.Inspector.IsLoading);
                    await CapturePage(
                        prefix + "properties-" + section,
                        InspectorContent.Content as FrameworkElement
                    );
                }
                Model.CloseInspector();
                foreach (var category in Enum.GetValues<SettingsCategory>())
                {
                    await ShowSettings(new(category));
                    await CapturePage(prefix + "settings-" + category, _settingsPage);
                    if (
                        category == SettingsCategory.Schedule
                        && Model.Settings.Schedule.Periods.FirstOrDefault() is { } period
                    )
                    {
                        await Model.Settings.Schedule.Open(period);
                        await CaptureLayout();
                        await CaptureUi(prefix + "period-editor");
                        await Model.Settings.Schedule.Close();
                    }
                }
                await ShowAbout();
                await CapturePage(prefix + "about");
                await ShowCredits();
                await CapturePage(prefix + "credits");
                await ShowTorrents();
                await CaptureDialog(
                    prefix + "remove",
                    () => ShowRemoval([target], DeletionMode.Recycle),
                    () => _interaction?.Dialog
                );
                await CaptureDialog(
                    prefix + "move",
                    () => ShowMove([target]),
                    () => _interaction?.Dialog
                );
                await CaptureDialog(
                    prefix + "delete",
                    () => ShowRemoval([target], DeletionMode.Permanent),
                    () => _interaction?.Dialog
                );
                Model.AddDraft.EditingMagnet = true;
                await CaptureDialog(prefix + "add", ShowAdd, () => _interaction?.Dialog);
                completed.Add(prefix);
            },
            [Model.Text.Language]
        );
        Model.SelectLanguage("es");
        await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == "es");
        await ShowSettings(new(SettingsCategory.Limits));
        await CapturePage("spanish-limits", _settingsPage);
        Model.SelectLanguage("en");
        await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == "en");
        await CaptureSmoke(target, outcomes);
    }

    private Torrent FirstTorrent() =>
        Model.Torrents.FirstOrDefault()
        ?? throw new InvalidOperationException("The review store has no torrent.");

    // Runs the mode's journey, saves its report and closes the window.
    private async Task CaptureReview(string mode)
    {
        var clock = Stopwatch.StartNew();
        var completed = new List<string>();
        var outcomes = new List<object>();
        Exception? failure = null;
        try
        {
            if (!CaptureJourneys.TryGetValue(mode, out var journey))
                throw new InvalidOperationException(
                    $"There is no capture mode \"{mode}\". The modes are {string.Join(", ", CaptureJourneys.Keys)}."
                );
            var store = Environment.GetEnvironmentVariable("TINYTORRENT_CAPTURE_STORE");
            if (store is null || !Path.IsPathFullyQualified(store))
                throw new InvalidOperationException(
                    "Capture review requires an absolute disposable store path."
                );
            await CaptureReady(Model, () => Model.IsConnected && !Model.IsLoading);
            await Model.LanguageLoad;
            if (!FolderComparer.Instance.Equals(store, Model.DataDirectory))
                throw new InvalidOperationException(
                    "The connected engine does not own the capture store."
                );
            await journey(this, outcomes, completed);
        }
        catch (Exception error)
        {
            failure = error;
        }
        finally
        {
            if (_captureDirectory is not null)
            {
                Directory.CreateDirectory(_captureDirectory);
                await File.WriteAllTextAsync(
                    Path.Combine(_captureDirectory, "review.json"),
                    JsonSerializer.Serialize(
                        new
                        {
                            completed,
                            outcomes,
                            milliseconds = clock.ElapsedMilliseconds,
                            failure = failure?.ToString(),
                            scope = IsPerformanceReplay
                                ? "Offscreen 1080p command replay with synthetic peers; no desktop input, image capture or displayed-frame evidence"
                                : IsPerformanceReview
                                ? "Visible 1080p UI benchmark with synthetic peers and real desktop input; render completion is distinct from display"
                                : "Real XAML views and bounded review journeys in a disposable store; no desktop input or capture",
                        }
                    )
                );
            }
            await Model.CancelDraft();
            await CloseWindow(CloseRequest.Close);
        }
    }
}
