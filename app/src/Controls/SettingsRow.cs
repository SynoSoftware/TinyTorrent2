using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Controls;

// App.xaml supplies the shared template for each setting.
public sealed partial class SettingsRow : ContentControl
{
    public static readonly DependencyProperty HeaderProperty = Text(nameof(Header));
    public static readonly DependencyProperty DescriptionProperty = Text(nameof(Description));
    public static readonly DependencyProperty SummaryProperty = Text(nameof(Summary));
    public static readonly DependencyProperty ErrorProperty = Text(nameof(Error));
    public static readonly DependencyProperty CautionProperty = Text(nameof(Caution));
    public static readonly DependencyProperty StateTextProperty = Text(nameof(StateText));
    public static readonly DependencyProperty DetailProperty = Element(nameof(Detail));
    public static readonly DependencyProperty IconProperty = Element(nameof(Icon));
    public static readonly DependencyProperty UnitProperty = Text(nameof(Unit));
    public static readonly DependencyProperty UnitSelectorProperty = DependencyProperty.Register(
        nameof(UnitSelector),
        typeof(ComboBox),
        typeof(SettingsRow),
        new PropertyMetadata(
            null,
            (row, _) =>
            {
                ((SettingsRow)row).Connect();
                ((SettingsRow)row).Update();
            }
        )
    );
    public static readonly DependencyProperty SettingProperty = DependencyProperty.Register(
        nameof(Setting),
        typeof(Setting),
        typeof(SettingsRow),
        new PropertyMetadata(null, (row, _) => ((SettingsRow)row).Attach())
    );
    public bool IsAdvanced { get; set; }
    private double _unitWidth;
    private Control? _editor;
    private ComboBox? _unitEditor;

    /// <summary>
    /// The setting this row edits. The row shows its label, unless the row
    /// sets its own header, its error and the unit of a rate. A switch row also
    /// shows the setting's state, On or Off, unless the row sets its own state
    /// text. The row enables and names its content control and unit selector,
    /// and shows the setting's value in them: a switch's state, the item whose
    /// Tag is the value, or a number's text. It saves a switch, a selection or a
    /// unit through the setting. The page saves typed input, and binds the text
    /// box of a text setting.
    /// </summary>
    /// <remarks>
    /// The setting keeps the row alive, so set it once, on a row that lives as
    /// long as the window.
    /// </remarks>
    public Setting? Setting
    {
        get => (Setting?)GetValue(SettingProperty);
        set => SetValue(SettingProperty, value);
    }

    internal void Align(double unitWidth)
    {
        if (_unitWidth == unitWidth)
            return;
        _unitWidth = unitWidth;
        Update();
    }

    public string Unit
    {
        get => (string)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public ComboBox? UnitSelector
    {
        get => (ComboBox?)GetValue(UnitSelectorProperty);
        set => SetValue(UnitSelectorProperty, value);
    }

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }
    /// <summary>Help text under the header. It wraps, as every setting's description does.</summary>
    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    /// <summary>
    /// A value under the header, shown when there is no description. It stays on one line,
    /// because a value that changes must not change the row's height.
    /// </summary>
    public string Summary
    {
        get => (string)GetValue(SummaryProperty);
        set => SetValue(SummaryProperty, value);
    }
    public string Error
    {
        get => (string)GetValue(ErrorProperty);
        set => SetValue(ErrorProperty, value);
    }
    public string Caution
    {
        get => (string)GetValue(CautionProperty);
        set => SetValue(CautionProperty, value);
    }
    public UIElement? Icon
    {
        get => (UIElement?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }
    public string StateText
    {
        get => (string)GetValue(StateTextProperty);
        set => SetValue(StateTextProperty, value);
    }

    // A control as wide as the row, below the header and the setting's control.
    public object? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public static string State(bool isOn, string on, string off) => isOn ? on : off;

    private static DependencyProperty Text(string name) =>
        DependencyProperty.Register(
            name,
            typeof(string),
            typeof(SettingsRow),
            new PropertyMetadata(string.Empty, (row, _) => ((SettingsRow)row).Update())
        );

    private static DependencyProperty Element(string name) =>
        DependencyProperty.Register(
            name,
            typeof(object),
            typeof(SettingsRow),
            new PropertyMetadata(null, (row, _) => ((SettingsRow)row).Update())
        );

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Update();
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (oldContent is Control old)
            old.IsEnabledChanged -= OnContentEnabled;
        if (newContent is Control control)
            control.IsEnabledChanged += OnContentEnabled;
        Connect();
        Update();
    }

    private void OnContentEnabled(object sender, DependencyPropertyChangedEventArgs args) =>
        Update();

    // A header, state text or automation name set locally wins, whether it
    // arrives before or after the setting, because a local value replaces a
    // binding.
    private void Attach()
    {
        if (Setting is not { } setting)
            return;
        if (ReadLocalValue(HeaderProperty) == DependencyProperty.UnsetValue)
            SetBinding(HeaderProperty, Bind(nameof(Setting.Label)));
        SetBinding(ErrorProperty, Bind(nameof(Setting.Message)));
        if (setting.IsRate)
            SetBinding(UnitProperty, Bind(nameof(Setting.RateUnit)));
        setting.PropertyChanged += (_, _) => ShowValue();
        Connect();
    }

    private void Connect()
    {
        if (Setting is not null && Content is FolderBox folder)
            folder.Setting = Setting;
        var editor = Setting is null ? null : Content as Control;
        if (!ReferenceEquals(editor, _editor))
        {
            if (_editor is ToggleSwitch previousSwitch)
                previousSwitch.Toggled -= OnToggled;
            if (_editor is Selector previousChoice)
                previousChoice.SelectionChanged -= OnSelected;
            _editor = editor;
            if (editor is not null)
            {
                Enable(editor, nameof(Setting.Label));
                if (editor is ToggleSwitch toggle)
                {
                    toggle.Toggled += OnToggled;
                    if (ReadLocalValue(StateTextProperty) == DependencyProperty.UnsetValue)
                    {
                        SetBinding(StateTextProperty, Bind(nameof(Setting.StateText)));
                    }
                }
                if (editor is Selector choice)
                {
                    choice.SelectedValuePath = nameof(Tag);
                    choice.SelectionChanged += OnSelected;
                }
                if (editor is TextBox box && Setting is { Kind: not SettingKind.Text })
                    BindNumber(box);
            }
        }
        var unit = Setting is null ? null : UnitSelector;
        if (!ReferenceEquals(unit, _unitEditor))
        {
            if (_unitEditor is not null)
                _unitEditor.SelectionChanged -= OnUnit;
            _unitEditor = unit;
            if (unit is not null)
            {
                Enable(unit, nameof(Setting.UnitLabel));
                unit.SelectedValuePath = nameof(Tag);
                unit.SelectionChanged += OnUnit;
            }
        }
        ShowValue();
    }

    private void BindNumber(TextBox box)
    {
        box.InputScope = new InputScope
        {
            Names = { new InputScopeName(InputScopeNameValue.Number) },
        };
        box.SetBinding(TextBox.PlaceholderTextProperty, Bind(nameof(Setting.Placeholder)));
        box.SetBinding(
            TextBox.TextProperty,
            new Binding
            {
                Source = Setting,
                Path = new PropertyPath(nameof(Setting.Input)),
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
            }
        );
    }

    // Assigned after each notice instead of bound, because the person's choice
    // sets the control's property, which would replace a one-way binding.
    private void ShowValue()
    {
        if (Setting is not { } setting)
            return;
        if (_editor is ToggleSwitch toggle)
            toggle.IsOn = setting.IsOn;
        if (_editor is Selector choice)
            choice.SelectedValue = setting.SelectedValue;
        if (_unitEditor is not null)
            _unitEditor.SelectedValue = setting.DurationUnit;
    }

    private void Enable(Control control, string label)
    {
        control.SetBinding(Control.IsEnabledProperty, Bind(nameof(Setting.CanEdit)));
        if (control.ReadLocalValue(AutomationProperties.NameProperty) == DependencyProperty.UnsetValue)
            control.SetBinding(AutomationProperties.NameProperty, Bind(label));
    }

    private Binding Bind(string path) => new() { Source = Setting, Path = new PropertyPath(path) };

    private async void OnToggled(object sender, RoutedEventArgs args)
    {
        if (Setting is { } setting)
            await setting.Toggle(((ToggleSwitch)sender).IsOn);
    }

    // A selection the row makes equals the setting, so Select saves nothing for it.
    private async void OnSelected(object sender, SelectionChangedEventArgs args)
    {
        if (Setting is { } setting && ((Selector)sender).SelectedItem is FrameworkElement { Tag: string value })
            await setting.Select(value);
    }

    private void OnUnit(object sender, SelectionChangedEventArgs args)
    {
        if (Setting is { } setting && ((Selector)sender).SelectedValue is string unit)
            setting.SelectUnit(unit);
    }

    private void Update()
    {
        AutomationProperties.SetName(this, Header);
        var wraps = Description.Length > 0;
        var caption = wraps ? Description : Summary;
        var hasPrimary =
            Header.Length > 0
            || caption.Length > 0
            || Error.Length > 0
            || Caution.Length > 0
            || Content is not null
            || StateText.Length > 0
            || Unit.Length > 0
            || UnitSelector is not null;
        if (GetTemplateChild("RowRoot") is Grid root)
        {
            root.MinHeight = caption.Length > 0 ? 64 : MinHeight;
            root.RowDefinitions[0].Height = hasPrimary
                ? new GridLength(1, GridUnitType.Star)
                : GridLength.Auto;
            root.RowDefinitions[0].MinHeight = hasPrimary ? 32 : 0;
        }
        if (GetTemplateChild("DetailPresenter") is ContentPresenter detail)
            detail.Margin = new Thickness(0, hasPrimary ? 8 : 0, 0, 0);
        if (GetTemplateChild("DescriptionLabel") is TextBlock label)
        {
            label.Text = caption;
            label.Style = (Style)Application.Current.Resources[
                wraps ? "TinyTorrentDescriptionTextStyle" : "TinyTorrentTitleDetailTextStyle"
            ];
        }
        Show("DescriptionLabel", caption.Length > 0);
        Show("IconPresenter", Icon is not null);
        Show("StateLabel", StateText.Length > 0);
        // A text box without a unit, in a card whose other boxes have one,
        // keeps the unit column empty, so it ends where those boxes end.
        var reservesUnit = Unit.Length == 0 && UnitSelector is null && _unitWidth > 0 && Content is TextBox;
        Show("UnitLabel", Unit.Length > 0 || reservesUnit);
        Show("UnitSelectorHost", UnitSelector is not null);
        if (GetTemplateChild("UnitLabel") is TextBlock unit)
            unit.MinWidth = _unitWidth;
        var help = string.Join(
            " ",
            new[] { Error, caption, Caution, Unit }.Where(text => text.Length > 0)
        );
        // The header shows the error, and only an icon for the caution.
        var tip = Headline.Lines(Caution);
        // A disabled control shows no tooltip and passes the pointer to its
        // parent, so the presenter around it shows the tooltip instead.
        var disabled = Content is Control { IsEnabled: false };
        if (GetTemplateChild("ContentHost") is UIElement host)
            ToolTipService.SetToolTip(host, disabled && tip.Length > 0 ? tip : null);
        foreach (var element in new[] { Content, Detail, UnitSelector }.OfType<UIElement>())
        {
            AutomationProperties.SetHelpText(element, help);
            ToolTipService.SetToolTip(
                element,
                tip.Length == 0 || disabled && ReferenceEquals(element, Content) ? null : tip
            );
        }
    }

    private void Show(string part, bool visible)
    {
        if (GetTemplateChild(part) is UIElement element)
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }
}
