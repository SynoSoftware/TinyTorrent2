using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Syno.TableView;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Syno.TinyTorrent.Controls;

/// <summary>
/// Shows a file or a folder on one line that fills the width it gets. A path that does not
/// fit is shortened by <see cref="Fit"/>, and its tooltip, its accessible name
/// and a copy across the cut give the whole path.
/// </summary>
public sealed partial class PathLine : Panel, ICuttable
{
    private const char Cut = '…';

    public static readonly DependencyProperty FolderProperty = DependencyProperty.Register(
        nameof(Folder),
        typeof(string),
        typeof(PathLine),
        new PropertyMetadata(string.Empty, (line, args) => ((PathLine)line).Show(Close((string?)args.NewValue ?? string.Empty)))
    );

    public static readonly DependencyProperty FileProperty = DependencyProperty.Register(
        nameof(File),
        typeof(string),
        typeof(PathLine),
        new PropertyMetadata(string.Empty, (line, args) => ((PathLine)line).Show((string?)args.NewValue ?? string.Empty))
    );

    public static readonly DependencyProperty TextStyleProperty = DependencyProperty.Register(
        nameof(TextStyle),
        typeof(Style),
        typeof(PathLine),
        new PropertyMetadata(null, (line, args) => ((PathLine)line)._text.Style = (Style?)args.NewValue)
    );

    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.NoWrap };

    // The file's path, or the folder's with its closing separator.
    private string _path = string.Empty;

    // Whether the last arrange laid out a cut path.
    private bool _wasCut;

    public PathLine()
    {
        // A text block has no event for copying, so its two ways to copy, the
        // key and the menu, are each replaced while the path is cut.
        _text.AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), true);
        _text.ContextMenuOpening += OnMenuOpening;
        Children.Add(_text);
    }

    public event EventHandler? IsCutChanged;

    public bool IsCut => _text.Text != _path;

    /// <summary>
    /// The folder's path. Text that is not a full path, such as the words for
    /// several folders, shows as it is. A line shows either a folder or a
    /// <see cref="File"/>.
    /// </summary>
    public string Folder
    {
        get => (string?)GetValue(FolderProperty) ?? string.Empty;
        set => SetValue(FolderProperty, value);
    }

    /// <summary>The file's path, with its name on the same line.</summary>
    public string File
    {
        get => (string?)GetValue(FileProperty) ?? string.Empty;
        set => SetValue(FileProperty, value);
    }

    public Style? TextStyle
    {
        get => (Style?)GetValue(TextStyleProperty);
        set => SetValue(TextStyleProperty, value);
    }

    /// <summary>
    /// The path in at most <paramref name="length"/> characters, and in exactly
    /// that many when it has to be shortened. The file name, or the last folder
    /// of a path that ends with a separator, is kept first, then the drive or
    /// network share, then the parent folder, then the first folder. The folders
    /// between them fill the characters that are left.
    /// </summary>
    public static string Fit(string path, int length)
    {
        if (path.Length <= length)
        {
            return path;
        }
        var root = Path.GetPathRoot(path.AsSpan()).Length;
        // The root of a network share comes without its separator.
        if (root > 0 && root < path.Length && path[root] == '\\')
        {
            root++;
        }
        var spare = length - root - 1;
        if (spare <= 0)
        {
            return path[^Math.Max(0, length)..];
        }
        // A separator that ends the path belongs to the last folder.
        var tail = Before(path.Length);
        if (path.Length - tail >= spare)
        {
            return path[..root] + Cut + path[^spare..];
        }
        spare -= path.Length - tail + 1;
        // The text between the head and the tail is always longer than the spare
        // characters, because the whole path does not fit, so they never meet.
        var head = root;
        var parent = Before(tail);
        if (tail - parent <= spare)
        {
            spare -= tail - parent;
            tail = parent;
        }
        var first = path.IndexOf('\\', root) + 1;
        if (first - root <= spare)
        {
            spare -= first - root;
            head = first;
            for (var next = Before(tail); tail - next <= spare; next = Before(tail))
            {
                spare -= tail - next;
                tail = next;
            }
        }
        return path[..(head + spare)] + Cut + '\\' + path[tail..];

        int Before(int folder) => path.LastIndexOf('\\', folder - 2) + 1;
    }

    private void Show(string path)
    {
        _path = path;
        InvalidateMeasure();
    }

    // A path without a closing separator reads as a file.
    private static string Close(string folder) =>
        Path.IsPathFullyQualified(folder) && !Path.EndsInDirectorySeparator(folder)
            ? folder + Path.DirectorySeparatorChar
            : folder;

    protected override Size MeasureOverride(Size availableSize)
    {
        var path = _path;
        if (!Fits(path))
        {
            // Characters differ in width, so the number that fits is searched.
            var fitting = 0;
            var over = path.Length;
            while (over - fitting > 1)
            {
                var middle = (fitting + over) / 2;
                if (Fits(Fit(path, middle)))
                {
                    fitting = middle;
                }
                else
                {
                    over = middle;
                }
            }
            Fits(Fit(path, fitting));
        }
        ToolTipService.SetToolTip(_text, IsCut ? path : null);
        AutomationProperties.SetName(_text, path);
        return _text.DesiredSize;

        bool Fits(string text)
        {
            _text.Text = text;
            _text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return _text.DesiredSize.Width <= availableSize.Width;
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _text.Arrange(new Rect(new Point(), finalSize));
        if (_wasCut != IsCut)
        {
            _wasCut = IsCut;
            IsCutChanged?.Invoke(this, EventArgs.Empty);
        }
        return finalSize;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (
            args.Key == VirtualKey.C
            && IsCut
            && _text.SelectedText.Contains(Cut)
            && InputKeyboardSource
                .GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(CoreVirtualKeyStates.Down)
        )
        {
            // After the text block's own copy, which would replace this one.
            DispatcherQueue.TryEnqueue(Copy);
        }
    }

    private void OnMenuOpening(object sender, ContextMenuEventArgs args)
    {
        if (!IsCut)
        {
            return;
        }
        args.Handled = true;
        // The platform's Copy, with its word, icon and key.
        var command = new StandardUICommand(StandardUICommandKind.Copy);
        command.ExecuteRequested += (_, _) => Copy();
        new MenuFlyout { Items = { new MenuFlyoutItem { Command = command } } }.ShowAt(_text);
    }

    // The selected text, or the whole path when the selection crosses the cut
    // or is empty.
    private void Copy()
    {
        var selected = _text.SelectedText;
        var content = new DataPackage();
        content.SetText(selected.Length == 0 || selected.Contains(Cut) ? _path : selected);
        try
        {
            Clipboard.SetContent(content);
        }
        catch (COMException)
        {
            // Another program holds the clipboard; the person can copy again.
        }
    }
}
