using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SMonitor.App.Services;
using SMonitor.Core.Input;
using SMonitor.Core.Native;

namespace SMonitor.App.UI.Controls;

/// <summary>
/// Interactive keyboard shortcut recorder box. Suspends global hotkeys while focused so
/// existing combos can be overwritten smoothly.
/// </summary>
public sealed class HotkeyBox : Border
{
    public static readonly DependencyProperty HotkeyTextProperty = DependencyProperty.Register(
        nameof(HotkeyText), typeof(string), typeof(HotkeyBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnHotkeyTextChanged));

    public static readonly DependencyProperty ModifiersOnlyProperty = DependencyProperty.Register(
        nameof(ModifiersOnly), typeof(bool), typeof(HotkeyBox),
        new PropertyMetadata(false));

    public static Action<bool>? RecordingChanged { get; set; }

    public string HotkeyText
    {
        get => (string)GetValue(HotkeyTextProperty);
        set => SetValue(HotkeyTextProperty, value);
    }

    public bool ModifiersOnly
    {
        get => (bool)GetValue(ModifiersOnlyProperty);
        set => SetValue(ModifiersOnlyProperty, value);
    }

    private readonly TextBlock _label;
    private readonly TextBlock _hint;
    private bool _recording;

    public HotkeyBox()
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(10, 6, 10, 6);
        MinWidth = 170;
        Height = 32;
        SnapsToDevicePixels = true;

        var panel = new DockPanel { LastChildFill = true };
        _hint = new TextBlock
        {
            Text = "⌨",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Opacity = 0.55
        };
        DockPanel.SetDock(_hint, Dock.Right);
        panel.Children.Add(_hint);

        _label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        panel.Children.Add(_label);
        Child = panel;

        SetResourceReference(BackgroundProperty, "ControlFillColorDefaultBrush");
        SetResourceReference(BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        _label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

        UpdateDisplay();
        Loc.LanguageChanged += () => Dispatcher.BeginInvoke(UpdateDisplay);
    }

    private static void OnHotkeyTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyBox hb) hb.UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        if (_recording)
        {
            _label.Text = ModifiersOnly
                ? Loc.T("Удерживайте модификатор…", "Hold modifier…")
                : Loc.T("Нажмите сочетание…", "Press shortcut…");
            _label.Opacity = 0.85;
            return;
        }
        if (string.IsNullOrWhiteSpace(HotkeyText))
        {
            _label.Text = Loc.T("Не назначено", "Not assigned");
            _label.Opacity = 0.5;
        }
        else
        {
            _label.Text = HotkeyText;
            _label.Opacity = 1.0;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        _recording = true;
        RecordingChanged?.Invoke(true);
        SetResourceReference(BorderBrushProperty, "SystemAccentColorPrimaryBrush");
        BorderThickness = new Thickness(1.5);
        UpdateDisplay();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (_recording)
        {
            _recording = false;
            RecordingChanged?.Invoke(false);
        }
        SetResourceReference(BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        BorderThickness = new Thickness(1);
        UpdateDisplay();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!_recording) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            ClearFocus();
            return;
        }

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && (key == Key.Back || key == Key.Delete))
        {
            HotkeyText = "";
            ClearFocus();
            return;
        }

        uint winMods = 0;
        if (mods.HasFlag(ModifierKeys.Control)) winMods |= Win32.MOD_CONTROL;
        if (mods.HasFlag(ModifierKeys.Alt)) winMods |= Win32.MOD_ALT;
        if (mods.HasFlag(ModifierKeys.Shift)) winMods |= Win32.MOD_SHIFT;
        if (mods.HasFlag(ModifierKeys.Windows)) winMods |= Win32.MOD_WIN;

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);

        if (ModifiersOnly)
        {
            if (Hotkey.IsModifierVk(vk) && winMods != 0)
            {
                // Format modifiers only
                var parts = new List<string>();
                if ((winMods & Win32.MOD_CONTROL) != 0) parts.Add("Ctrl");
                if ((winMods & Win32.MOD_ALT) != 0) parts.Add("Alt");
                if ((winMods & Win32.MOD_SHIFT) != 0) parts.Add("Shift");
                if ((winMods & Win32.MOD_WIN) != 0) parts.Add("Win");
                _label.Text = string.Join("+", parts);
                HotkeyText = _label.Text;
            }
            return;
        }

        if (Hotkey.IsModifierVk(vk)) return;

        // Require a modifier unless it's a special key like Pause / F1..F24 / PrintScreen / ScrollLock
        bool allowBare = (vk >= 0x70 && vk <= 0x87) || vk is 0x13 or 0x2C or 0x91;
        if (winMods == 0 && !allowBare) return;

        var formatted = Hotkey.Format(winMods, vk);
        if (!string.IsNullOrEmpty(formatted) && Hotkey.TryParse(formatted, out _))
        {
            HotkeyText = formatted;
            ClearFocus();
        }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (_recording && ModifiersOnly && Keyboard.Modifiers == ModifierKeys.None && !string.IsNullOrEmpty(HotkeyText))
        {
            e.Handled = true;
            ClearFocus();
            return;
        }
        base.OnPreviewKeyUp(e);
    }

    private void ClearFocus()
    {
        _recording = false;
        RecordingChanged?.Invoke(false);
        Keyboard.ClearFocus();
        TraversalRequest req = new(FocusNavigationDirection.Next);
        MoveFocus(req);
        UpdateDisplay();
    }
}
