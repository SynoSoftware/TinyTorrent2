using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Syno.TinyTorrent.Controls;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Syno.TinyTorrent.Shared;

// A ContentDialog with natural button widths, unless a Check footer's button
// joins them. Buttons sit at the right with Footer at their left, or centred
// when they fill the row without one. The implicit style in App.xaml draws it,
// because ContentDialog's own template always splits the row into equal
// buttons.
public sealed partial class Dialog : ContentDialog
{
    private readonly UISettings _display = new();
    private DialogFooter? _footer;
    private FrameworkElement? _footerElement;
    private CheckBox? _optOut;
    private string _optOutText = string.Empty;
    private long _checkText;
    private bool _focusInitialized;
    private bool _isFailure;
    private string _subject = string.Empty;
    private string _subjectDetail = string.Empty;

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph),
        typeof(string),
        typeof(Dialog),
        new PropertyMetadata(string.Empty, (dialog, _) => ((Dialog)dialog).ShowTitle())
    );

    // Each button's Segoe icon and the tooltip that says what its one word does
    // not.
    public static readonly DependencyProperty PrimaryGlyphProperty = Text(
        nameof(PrimaryGlyph),
        string.Empty
    );
    public static readonly DependencyProperty SecondaryGlyphProperty = Text(
        nameof(SecondaryGlyph),
        string.Empty
    );
    public static readonly DependencyProperty CloseGlyphProperty = Text(
        nameof(CloseGlyph),
        string.Empty
    );
    public static readonly DependencyProperty PrimaryToolTipProperty = Text(
        nameof(PrimaryToolTip),
        null
    );
    public static readonly DependencyProperty SecondaryToolTipProperty = Text(
        nameof(SecondaryToolTip),
        null
    );
    public static readonly DependencyProperty CloseToolTipProperty = Text(
        nameof(CloseToolTip),
        null
    );
    public static readonly DependencyProperty IsCloseButtonEnabledProperty =
        DependencyProperty.Register(
            nameof(IsCloseButtonEnabled),
            typeof(bool),
            typeof(Dialog),
            new PropertyMetadata(true)
        );

    // The opt-out is the footer for the dialog's whole life, so a dialog that
    // offers it shows its other facts in its content.
    public DialogFooter? Footer
    {
        get => _footer;
        set
        {
            if (_footer == value)
                return;
            if (_footer is DialogFooter.OptOut)
                throw new InvalidOperationException("The opt-out check box is the whole footer.");
            if (_footer is DialogFooter.Check previous)
                previous.Status.Check.UnregisterPropertyChangedCallback(
                    ActionButton.TextProperty,
                    _checkText
                );
            _footer = value;
            if (value is DialogFooter.OptOut optOut)
                _optOut = NewOptOut(optOut.Preference);
            _footerElement = value switch
            {
                DialogFooter.OptOut => _optOut,
                DialogFooter.Detail detail => new TextBlock
                {
                    Text = detail.Text,
                    Style = (Style)Application.Current.Resources["TinyTorrentTitleDetailTextStyle"],
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
                DialogFooter.Check check => check.Status,
                _ => null,
            };
            // The check button belongs to content that can outlive the
            // dialog, so the dialog listens to it only while it is the footer.
            if (value is DialogFooter.Check current)
                _checkText = current.Status.Check.RegisterPropertyChangedCallback(
                    ActionButton.TextProperty,
                    (_, _) => AlignActions()
                );
            ShowFooter();
            AlignActions();
        }
    }

    // The opt-out's label. ShowDialog sets it with the dialog's other shared
    // text, before or after Footer.
    public string OptOutText
    {
        get => _optOutText;
        set
        {
            _optOutText = value;
            if (_optOut is not null)
                _optOut.Content = value;
        }
    }

    // The Segoe icon before the title.
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    // The title states a failure, so the error icon takes Glyph's place.
    public bool IsFailure
    {
        get => _isFailure;
        set
        {
            if (_isFailure == value)
                return;
            _isFailure = value;
            ShowTitle();
        }
    }

    // The line under the title, as DialogLabels describes it.
    public string Subject
    {
        get => _subject;
        set
        {
            if (_subject == value)
                return;
            _subject = value;
            ShowTitle();
        }
    }
    public string SubjectDetail
    {
        get => _subjectDetail;
        set
        {
            if (_subjectDetail == value)
                return;
            _subjectDetail = value;
            ShowTitle();
        }
    }

    // Text starts under the title, not under its icon, so the title and the
    // text share one left edge. Read when the dialog opens.
    public bool IsMessage { get; set; }

    public string PrimaryGlyph
    {
        get => (string)GetValue(PrimaryGlyphProperty);
        set => SetValue(PrimaryGlyphProperty, value);
    }
    public string SecondaryGlyph
    {
        get => (string)GetValue(SecondaryGlyphProperty);
        set => SetValue(SecondaryGlyphProperty, value);
    }
    public string CloseGlyph
    {
        get => (string)GetValue(CloseGlyphProperty);
        set => SetValue(CloseGlyphProperty, value);
    }
    public string? PrimaryToolTip
    {
        get => (string?)GetValue(PrimaryToolTipProperty);
        set => SetValue(PrimaryToolTipProperty, value);
    }
    public string? SecondaryToolTip
    {
        get => (string?)GetValue(SecondaryToolTipProperty);
        set => SetValue(SecondaryToolTipProperty, value);
    }
    public string? CloseToolTip
    {
        get => (string?)GetValue(CloseToolTipProperty);
        set => SetValue(CloseToolTipProperty, value);
    }

    // ContentDialog has this property for its other two buttons only.
    public bool IsCloseButtonEnabled
    {
        get => (bool)GetValue(IsCloseButtonEnabledProperty);
        set => SetValue(IsCloseButtonEnabledProperty, value);
    }

    private static DependencyProperty Text(string name, string? value) =>
        DependencyProperty.Register(
            name,
            typeof(string),
            typeof(Dialog),
            new PropertyMetadata(value)
        );

    public Dialog()
    {
        Opened += (_, _) =>
        {
            AlignActions();
        };
        Closed += (_, _) => _focusInitialized = false;
        Loaded += (_, _) => _display.TextScaleFactorChanged += OnTextScale;
        Unloaded += (_, _) => _display.TextScaleFactorChanged -= OnTextScale;
        RegisterPropertyChangedCallback(TitleProperty, (_, _) => ShowTitle());
    }

    // Lifts the one width that dialogs share and ContentDialog's maximum
    // height, for content that sizes itself to the window.
    public void SizeToContent()
    {
        Resources["ContentDialogMinWidth"] = 0.0;
        Resources["ContentDialogMaxWidth"] = double.PositiveInfinity;
        Resources["ContentDialogMaxHeight"] = double.PositiveInfinity;
    }

    // The opt-out is enabled with the primary button, because only a submit
    // saves it.
    private CheckBox NewOptOut(DialogPreference preference)
    {
        var optOut = new CheckBox { Content = _optOutText };
        AutomationProperties.SetAutomationId(optOut, "NeverShow");
        optOut.SetBinding(
            ToggleButton.IsCheckedProperty,
            new Binding
            {
                Source = preference,
                Path = new PropertyPath(nameof(DialogPreference.NeverShow)),
                Mode = BindingMode.TwoWay,
            }
        );
        optOut.SetBinding(
            IsEnabledProperty,
            new Binding
            {
                Source = this,
                Path = new PropertyPath(nameof(IsPrimaryButtonEnabled)),
                Mode = BindingMode.OneWay,
            }
        );
        return optOut;
    }

    protected override void OnApplyTemplate()
    {
        _focusInitialized = false;
        base.OnApplyTemplate();
        if (GetTemplateChild("LayoutRoot") is FrameworkElement root)
        {
            root.GettingFocus += OnGettingFocus;
            root.Loading += (_, _) => _focusInitialized = false;
            root.GotFocus += (_, _) => _focusInitialized = true;
        }
        foreach (
            var name in new[] { "CommandSpace", "PrimaryButton", "SecondaryButton", "CloseButton" }
        )
        {
            if (GetTemplateChild(name) is not FrameworkElement part)
                continue;
            part.SizeChanged += (_, _) => PlaceButtons();
            if (part is ActionButton button)
                button.RegisterPropertyChangedCallback(
                    ActionButton.TextProperty,
                    (_, _) => AlignActions()
                );
        }
        if (IsMessage && GetTemplateChild("Content") is FrameworkElement message)
        {
            Grid.SetColumn(message, 1);
            Grid.SetColumnSpan(message, 1);
        }
        ShowTitle();
        ShowFooter();
        AlignActions();
    }

    private void OnTextScale(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(AlignActions);

    private void AlignActions()
    {
        if (Footer is not DialogFooter.Check check)
            return;
        var action = check.Status.Check;
        var buttons = new[] { "PrimaryButton", "SecondaryButton", "CloseButton" }
            .Select(GetTemplateChild)
            .OfType<ActionButton>()
            .Where(button => button.Text.Length > 0);
        ActionButton.Align(buttons.Prepend(action));
    }

    private void ShowFooter()
    {
        if (GetTemplateChild("FooterHost") is ContentControl host)
        {
            host.Content = _footerElement;
            host.Visibility = _footerElement is null ? Visibility.Collapsed : Visibility.Visible;
        }
        PlaceButtons();
    }

    // The first column and EndColumn share the space the buttons leave free;
    // EndColumn takes half of it only to centre the buttons. A gap of less
    // than a third of the row reads as leftover rather than as a deliberate
    // division, so buttons that fill more than two thirds are centred.
    private void PlaceButtons()
    {
        if (
            GetTemplateChild("CommandSpace") is not Grid row
            || GetTemplateChild("EndColumn") is not ColumnDefinition end
        )
            return;
        var free = row.ColumnDefinitions[0].ActualWidth + end.ActualWidth;
        var width = row.ActualWidth - row.Padding.Left - row.Padding.Right;
        end.Width =
            Footer is null && free < width / 3
                ? new GridLength(1, GridUnitType.Star)
                : new GridLength(0);
        FitButtons(row);
    }

    // Widens the dialog when its button row needs more than the shared width,
    // as a long language or a large text size does, because a button or a fact
    // that is cut off is lost. The dialog keeps the wider width, so it holds
    // still while the footer's fact changes.
    private void FitButtons(Grid row)
    {
        // A row without a width is not laid out yet; its first layout calls
        // this again.
        if (
            row.ActualWidth == 0
            || GetTemplateChild("BackgroundElement") is not Border surface
        )
        {
            return;
        }
        row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width =
            row.DesiredSize.Width + surface.BorderThickness.Left + surface.BorderThickness.Right;
        // The row still has the unlimited size, so the next layout measures it
        // again.
        row.InvalidateMeasure();
        if (width > surface.MaxWidth)
        {
            surface.MinWidth = surface.MaxWidth = width;
        }
    }

    // The template cannot reach Segoe.Font. An empty icon still takes the
    // column spacing, and an empty title row still takes its margin, which
    // pushes down content that draws its own heading.
    private void ShowTitle()
    {
        if (GetTemplateChild("TitleIcon") is FontIcon icon)
        {
            icon.Style = (Style)
                Application.Current.Resources[
                    IsFailure ? "TinyTorrentFailureIconStyle" : "TinyTorrentSurfaceIconStyle"
                ];
            icon.FontFamily = Segoe.Font;
            icon.FontSize = (double)
                Application.Current.Resources[
                    HasSubject ? "TinyTorrentSubjectIconSize" : "TinyTorrentSurfaceIconSize"
                ];
            icon.Glyph = IsFailure ? Segoe.CircleX : Glyph;
            icon.Visibility = Glyph.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (GetTemplateChild("TitleArea") is UIElement area)
        {
            area.Visibility =
                Title is null or "" && Glyph.Length == 0
                    ? Visibility.Collapsed
                    : Visibility.Visible;
        }
        ShowSubject();
    }

    private bool HasSubject => Subject.Length > 0 || SubjectDetail.Length > 0;

    private void ShowSubject()
    {
        if (
            GetTemplateChild("SubjectArea") is not UIElement area
            || GetTemplateChild("SubjectText") is not TextBlock text
            || GetTemplateChild("SubjectSeparator") is not UIElement separator
            || GetTemplateChild("SubjectDetail") is not PathLine detail
        )
            return;
        var isNamed = Subject.Length > 0;
        area.Visibility = HasSubject ? Visibility.Visible : Visibility.Collapsed;
        text.Text = Subject;
        text.Visibility = isNamed ? Visibility.Visible : Visibility.Collapsed;
        separator.Visibility =
            isNamed && SubjectDetail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        detail.Folder = SubjectDetail;
        // A detail without a name takes the whole line, so a long folder has a
        // width to shorten itself to.
        Grid.SetColumn(detail, isNamed ? 2 : 0);
        Grid.SetColumnSpan(detail, isNamed ? 1 : 3);
    }

    // Redirect the initial focus before it lands, so the cue never appears
    // on a content control before moving to the default button.
    private void OnGettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (_focusInitialized)
            return;
        Control? target = Content is DependencyObject content ? Field(content) : null;
        var name = DefaultButton switch
        {
            ContentDialogButton.Primary => "PrimaryButton",
            ContentDialogButton.Secondary => "SecondaryButton",
            _ => "CloseButton",
        };
        if (target is null)
            target = GetTemplateChild(name) as Button;
        if (target is { IsEnabled: true } && target != args.NewFocusedElement)
            args.TrySetNewFocusedElement(target);
    }

    // A combo box uses Enter and Escape for its own list.
    private static Control? Field(DependencyObject parent)
    {
        if (
            parent
            is UIElement { Visibility: Visibility.Collapsed }
                or Control { IsEnabled: false }
                or ComboBox
        )
            return null;
        if (parent is AutoSuggestBox { IsTabStop: true } search)
            return search;
        if (parent is TextBox { IsReadOnly: false, AcceptsReturn: false, IsTabStop: true } box)
            return box;
        if (parent is PasswordBox { IsTabStop: true } secret)
        {
            return secret;
        }
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            if (Field(VisualTreeHelper.GetChild(parent, index)) is { } found)
                return found;
        }
        return null;
    }
}
