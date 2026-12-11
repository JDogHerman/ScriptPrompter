using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using ScriptPrompter.Core.Input;

namespace ScriptPrompter.App;

/// <summary>Converts between WPF keys and the saved key names in <see cref="Hotkey"/>.</summary>
public static class KeyNames
{
    /// <summary>The saved name for a key. Keys with two WPF names get the familiar one.</summary>
    public static string Of(Key key) => key switch
    {
        Key.PageDown => "PageDown",
        Key.PageUp => "PageUp",
        Key.Enter => "Enter",
        Key.CapsLock => "CapsLock",
        Key.PrintScreen => "PrintScreen",
        _ => key.ToString(),
    };

    public static bool TryParse(string name, out Key key)
    {
        key = Key.None;
        // Enum.TryParse would read "1" as the key numbered 1; digit keys are saved as D1, NumPad1.
        if (name.Length == 0 || name.All(char.IsAsciiDigit)) return false;
        return Enum.TryParse(name, ignoreCase: true, out key) && key != Key.None;
    }

    public static HotkeyModifiers Of(ModifierKeys modifiers) =>
        (modifiers.HasFlag(ModifierKeys.Control) ? HotkeyModifiers.Ctrl : 0)
        | (modifiers.HasFlag(ModifierKeys.Alt) ? HotkeyModifiers.Alt : 0)
        | (modifiers.HasFlag(ModifierKeys.Shift) ? HotkeyModifiers.Shift : 0)
        | (modifiers.HasFlag(ModifierKeys.Windows) ? HotkeyModifiers.Win : 0);

    /// <summary>The key a key event is really about (Alt combinations arrive as Key.System).</summary>
    public static Key RealKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        _ => e.Key,
    };

    public static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    /// <summary>The hotkey for a key event, or null for a lone modifier.</summary>
    public static Hotkey? FromEvent(KeyEventArgs e)
    {
        var key = RealKey(e);
        if (key == Key.None || IsModifier(key)) return null;
        return new Hotkey(Of(Keyboard.Modifiers), Of(key));
    }
}

/// <summary>
/// System-wide hotkeys (Win32 RegisterHotKey), so a pedal or Stream Deck button works while another
/// app, such as slides, is in front. Only used when the speaker turns it on; the keys are then taken
/// from other apps until it is turned off or ScriptPrompter closes.
/// </summary>
public sealed class GlobalHotkeys : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, ModNoRepeat = 0x4000;

    private readonly HwndSource _source;
    private readonly Dictionary<int, Hotkey> _registered = [];

    public GlobalHotkeys(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(handle) ?? throw new InvalidOperationException("No window handle for hotkeys.");
        _source.AddHook(WndProc);
    }

    /// <summary>Raised on the UI thread when a registered key is pressed anywhere.</summary>
    public event Action<Hotkey>? Pressed;

    /// <summary>Replaces the registered keys. Returns the keys Windows refused (usually taken by another app).</summary>
    public IReadOnlyList<Hotkey> Register(IEnumerable<Hotkey> keys)
    {
        UnregisterAll();
        var refused = new List<Hotkey>();
        int id = 1;
        foreach (var hotkey in keys.Distinct())
        {
            if (!KeyNames.TryParse(hotkey.Key, out var key))
            {
                refused.Add(hotkey);
                continue;
            }
            uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            uint mods = ModNoRepeat
                | (hotkey.Modifiers.HasFlag(HotkeyModifiers.Alt) ? ModAlt : 0)
                | (hotkey.Modifiers.HasFlag(HotkeyModifiers.Ctrl) ? ModControl : 0)
                | (hotkey.Modifiers.HasFlag(HotkeyModifiers.Shift) ? ModShift : 0)
                | (hotkey.Modifiers.HasFlag(HotkeyModifiers.Win) ? ModWin : 0);
            if (vk != 0 && RegisterHotKey(_source.Handle, id, mods, vk)) _registered[id++] = hotkey;
            else refused.Add(hotkey);
        }
        return refused;
    }

    public void UnregisterAll()
    {
        foreach (var id in _registered.Keys) UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _registered.TryGetValue(wParam.ToInt32(), out var hotkey))
        {
            handled = true;
            Pressed?.Invoke(hotkey);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
