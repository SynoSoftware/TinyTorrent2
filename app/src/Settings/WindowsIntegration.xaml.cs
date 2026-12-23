using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Controls;

namespace Syno.TinyTorrent.Settings;

public sealed partial class WindowsIntegration : UserControl
{
    private bool _refreshing;
    public Editor Model { get; }
    internal SettingsSection Section => IntegrationSection;

    internal WindowsIntegration(Editor model)
    {
        Model = model;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Model.Registration.PropertyChanged += OnRegistration;
            Refresh();
        };
        Unloaded += (_, _) => Model.Registration.PropertyChanged -= OnRegistration;
    }

    private void OnRegistration(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
            Refresh();
    }

    private void Refresh()
    {
        _refreshing = true;
        Bindings.Update();
        _refreshing = false;
    }

    internal Control? Field(string name) =>
        name switch
        {
            "start_signin" => Startup,
            "open_defaults" => Handlers,
            _ => null,
        };

    private async void OnStartup(object sender, RoutedEventArgs args)
    {
        var registration = Model.Registration;
        if (!_refreshing && registration.IsKnown && Startup.IsOn != registration.Startup)
            await registration.SetStartup(Startup.IsOn);
    }

    private async void OnHandlers(object sender, RoutedEventArgs args)
    {
        var registration = Model.Registration;
        if (!_refreshing && registration.IsKnown && Handlers.IsOn != registration.Handlers)
            await registration.SetHandlers(Handlers.IsOn);
    }
}
