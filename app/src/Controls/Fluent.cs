using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;

namespace Syno.TinyTorrent.Controls;

/// <summary>
/// Fluent 2's size tokens, which TableView's Spacing.xaml defines, for controls that code builds.
/// </summary>
internal static class Fluent
{
    public static double Size40 => Read();
    public static double Size60 => Read();
    public static double Size80 => Read();
    public static double Size120 => Read();
    public static double Size160 => Read();
    public static double Size200 => Read();
    public static double Size240 => Read();
    public static double Size320 => Read();
    public static double Size480 => Read();

    private static double Read([CallerMemberName] string token = "") =>
        (double)Application.Current.Resources[token];
}
