using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Syno.TableView;
using Syno.TinyTorrent.Shared;
using Windows.Foundation;
using Windows.System;

namespace Syno.TinyTorrent.Controls;

public sealed partial class FileBrowser : UserControl
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model),
        typeof(FileSelection),
        typeof(FileBrowser),
        new PropertyMetadata(null, OnModelChanged)
    );
    public FileSelection Model
    {
        get => (FileSelection)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    internal Thickness ToolbarPadding
    {
        get => Toolbar.Padding;
        set => Toolbar.Padding = value;
    }

    public FileBrowser(FileSelection model)
    {
        Model = model;
        InitializeComponent();
        if (!Model.ShowsProgress)
            Files.Columns.Remove(ProgressColumn);
        var schema = Files
            .Schema<FileNode>()
            .Key(node => node.Path)
            .Hierarchy(
                NameColumn,
                node => node.Children,
                node => node.IsExpanded,
                (node, expanded) => Model.Expand(node, expanded),
                node => node.State is FolderState.Unloaded or FolderState.Loading
            )
            .SortKey(NameColumn, node => node.Name)
            .SortKey(SizeColumn, node => node.Size)
            .SortKey(PriorityColumn, node => node.Priority);
        if (Model.ShowsProgress)
            schema.SortKey(ProgressColumn, node => node.Progress);
        Files.ItemContextRequested += (_, args) =>
            ShowPriority(
                args.Target,
                args.SelectedItems.OfType<FileNode>().ToArray(),
                args.Position
            );
        // WinUI can deliver Unloaded while this control is still in the tree, as
        // ContentDialog does, so a late Unloaded is ignored and Loaded can repeat.
        Loaded += (_, _) =>
        {
            Model.Changed -= OnChanged;
            Model.Changed += OnChanged;
            RefreshEnabled();
        };
        Unloaded += (_, _) =>
        {
            if (!IsLoaded)
            {
                Model.Changed -= OnChanged;
            }
        };
        RefreshText();
    }

    private static void OnModelChanged(
        DependencyObject sender,
        DependencyPropertyChangedEventArgs args
    )
    {
        var browser = (FileBrowser)sender;
        if (browser.Files is null)
            return;
        if (browser.IsLoaded)
        {
            if (args.OldValue is FileSelection previous)
                previous.Changed -= browser.OnChanged;
            browser.Model.Changed += browser.OnChanged;
        }
        browser.Files.Selection = Selection.Empty;
        browser.RefreshText();
        browser.RefreshEnabled();
    }

    /// <summary>
    /// Show another torrent's files. They are the person's change, so the table takes them whole
    /// and fits its columns to them once they stay on screen, even when the two torrents share
    /// paths.
    /// </summary>
    internal void Show(FileSelection model)
    {
        Files.Withdraw();
        Model = model;
    }

    internal void RefreshText()
    {
        Bindings.Update();
        Files.Strings = Model.Text.Table;
        NameColumn.DisplayName = Model.Text.Get("files", "name");
        SizeColumn.DisplayName = Model.Text.Get("columns", "size");
        ProgressColumn.DisplayName = Model.Text.Get("columns", "progress");
        PriorityColumn.DisplayName = Model.Text.Get("files", "priority");
        Model.Refresh();
    }

    // Starts showing the file once the table can; the file's folders may
    // need a load first.
    internal bool Reveal(int index)
    {
        if (!Files.IsLoaded || Files.ActualHeight <= 0 || Files.ActualWidth <= 0)
            return false;
        _ = Select(Model, index);
        return true;
    }

    private async Task Select(FileSelection model, int index)
    {
        if (await model.Reveal(index) is not { } node || model != Model || !Files.IsLoaded)
            return;
        Files.RefreshView();
        Files.Selection = new Selection((object[])[node], node);
        Files.ScrollIntoView(node);
        Files.FocusRows(FocusState.Keyboard);
    }

    private void OnChanged(object? sender, bool changed)
    {
        RefreshEnabled();
        if (
            changed
            && Files.Sort is { } sort
            && (sort.Column == ProgressColumn || sort.Column == PriorityColumn)
        )
            Files.RefreshView();
    }

    private void RefreshEnabled() => Files.IsEnabled = Model.IsEnabled;

    private void OnAll(object sender, RoutedEventArgs args)
    {
        Model.SelectMatching(Model.AllMatching != true);
        All.IsChecked = Model.AllMatching;
    }

    private void OnWanted(object sender, RoutedEventArgs args)
    {
        var box = (CheckBox)sender;
        var node = (FileNode)box.Tag;
        node.Toggle();
        // The click changed the box itself, also when no choice was made.
        box.IsChecked = node.Wanted;
    }

    private void OnExpand(object sender, RoutedEventArgs args)
    {
        Model.Expand(true);
        Files.RefreshView();
    }

    private void OnCollapse(object sender, RoutedEventArgs args)
    {
        Model.Expand(false);
        Files.RefreshView();
    }

    internal void ShowPriority(FrameworkElement target, FileNode[] nodes, Point? position = null)
    {
        // The menu can stay open while the browser changes to another torrent,
        // and its choice belongs to the files it was opened for.
        var model = Model;
        if (!model.IsEnabled || nodes.Length == 0)
            return;
        var menu = MenuItems.Flyout(
            () => FilePriority.All.Select(Choice).ToArray(),
            () => model.Text
        );
        FlyoutShowOptions options = new();
        if (position is { } point)
            options.Position = point;
        menu.ShowAt(target, options);

        MenuChoice Choice(FilePriority priority) =>
            new(
                model.Text.Get("files", priority.TextKey),
                priority.Glyph,
                nodes.All(node => node.Priority == priority.Value),
                new RelayCommand(
                    () => model.Choose(nodes, new FileAction.Set(priority.Value)),
                    () => true
                )
            )
            {
                AccessKey = model.Text.Get("files", priority.TextKey + "_key"),
                Group = "FilePriority",
            };
    }

    private void OnFilesKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.F2)
            return;
        FrameworkElement? target = null;
        for (
            var element = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            element is not null;
            element = VisualTreeHelper.GetParent(element)
        )
        {
            if (element is ListViewItem row)
            {
                target = row;
                break;
            }
            if (ReferenceEquals(element, Files) || element is ListView)
            {
                target = Files;
                break;
            }
            if (element is ButtonBase or ComboBox or TextBox or PasswordBox or Slider)
                return;
        }
        if (target is null || Files.Selection.Current is not FileNode current)
            return;
        FileNode[] nodes = Files.Selection.Items.Contains(current)
            ? Files.Selection.Items.OfType<FileNode>().ToArray()
            : [current];
        ShowPriority(target, nodes);
        args.Handled = true;
    }
}
