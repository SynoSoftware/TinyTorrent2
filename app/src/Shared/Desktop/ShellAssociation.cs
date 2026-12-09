using System.Runtime.InteropServices;
using System.Text;

namespace Syno.TinyTorrent.Shared.Desktop;

internal static class ShellAssociation
{
    internal const uint Executable = 2;
    internal const uint FriendlyDocument = 3;
    internal const uint FriendlyApplication = 4;
    internal const uint ApplicationId = 21;

    internal static string Get(string association, uint kind)
    {
        uint length = 0;
        if (AssocQueryStringW(IgnoreUnknown, kind, association, "open", null, ref length) < 0 || length == 0)
            return string.Empty;
        var value = new StringBuilder(checked((int)length));
        return AssocQueryStringW(IgnoreUnknown, kind, association, "open", value, ref length) == 0
            ? value.ToString()
            : string.Empty;
    }

    // ASSOCF_INIT_IGNOREUNKNOWN: an unregistered type fails instead of
    // answering with the Unknown type's Open With program.
    private const uint IgnoreUnknown = 0x400;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryStringW(
        uint flags,
        uint kind,
        string association,
        string extra,
        StringBuilder? value,
        ref uint length
    );
}
