using System.Reflection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainWindow
{
    private async Task CaptureLocationWarning(List<object> outcomes)
    {
        var field = typeof(MainViewModel).GetField("_locationSnooze", BindingFlags.Instance | BindingFlags.NonPublic)!;
        const string key = "location:capture";
        var location = new MainViewModel.LocationCondition(@"\\server\downloads", "download_path_unavailable", 1);
        try
        {
            for (var choice = 0; choice < 3; choice++)
            {
                field.SetValue(Model, null);
                Model.ObserveLocation(key, location);
                await CaptureLayout();
                if (!Model.ShowsStatus || Model.CurrentStatus?.CanSnooze != true)
                    throw new InvalidOperationException("The location warning did not appear.");
                CaptureInvoke(StatusSnooze);
                await CaptureLayout();
                var items = VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot)
                    .Where(popup => popup.IsOpen)
                    .SelectMany(popup => CaptureElements(popup.Child))
                    .OfType<MenuFlyoutItem>().ToArray();
                if (items.Length != 3)
                    throw new InvalidOperationException("The location warning has no complete snooze menu.");
                if (choice == 0)
                    await CapturePage("location-snooze-menu");
                CaptureInvoke(items[choice]);
                Model.ObserveLocation(key, null);
                Model.ObserveLocation(key, location with { Count = 4 });
                if (Model.CurrentStatus?.CanSnooze == true)
                    throw new InvalidOperationException("A changed location warning bypassed the snooze.");
                Model.ObserveStopped(new MainViewModel.StoppedCondition.One("Capture torrent", "storage_failed", string.Empty));
                if (!Model.ShowsStatus || Model.CurrentStatus?.CanSnooze != false)
                    throw new InvalidOperationException("Snooze hid a higher-priority torrent problem.");
                Model.ObserveStopped(null);
                outcomes.Add(new { choice, snoozed = Model.CurrentStatus?.CanSnooze != true });
            }
            field.SetValue(Model, null);
            Model.ObserveLocation(key, location);
            Model.SnoozeLocations(TimeSpan.FromMilliseconds(50));
            await Task.Delay(100);
            Model.ObserveLocation(key, location);
            if (!Model.ShowsStatus || Model.CurrentStatus?.CanSnooze != true)
                throw new InvalidOperationException("The location warning did not return after the snooze expired.");
            outcomes.Add(new { expiry = true });
        }
        finally
        {
            field.SetValue(Model, null);
            Model.ObserveStopped(null);
            Model.ObserveLocation(key, null);
        }
    }
}
