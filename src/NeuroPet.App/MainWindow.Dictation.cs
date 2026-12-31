using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using NeuroPet.Core;

namespace NeuroPet.App;

public partial class MainWindow
{
    private const int DictateId = 0x4e50;
    private nint _shortcutWindow;
    private int _registeredDictationKey;
    private System.Windows.Threading.DispatcherTimer? _holdTimer;
    private readonly ShortcutHold _heldShortcut = new();

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    internal static bool DictationKeyDown(string? name) => DictationShortcut.VirtualKey(name) is int key &&
        key != 0 && (GetAsyncKeyState(key) & 0x8000) != 0;

    private void DisableDictationKey()
    {
        if (_shortcutWindow == 0) return;
        if (_holdTimer != null)
        {
            _holdTimer.Stop();
            _holdTimer = null;
            _heldShortcut.Reset();
        }
        else UnregisterHotKey(_shortcutWindow, DictateId);
        _shortcutWindow = 0;
        _registeredDictationKey = 0;
    }

    private void UpdateDictationKey()
    {
        if (!_isPrimary) return;
        int key = DictationShortcut.VirtualKey(_settings.DictationKey);
        if (key == 0 || _settings.MicMode != NeuroPet.Core.MicrophoneMode.PushToTalk || !_settings.DesktopDictation || _settings.MicrophoneAccess != NeuroPet.Core.MicrophoneConsent.Allowed ||
            _locked || _gameMode || _originalRunning)
        {
            DisableDictationKey();
            return;
        }
        if (_shortcutWindow != 0 && _registeredDictationKey == key) return;
        DisableDictationKey();
        nint handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        if (DictationShortcut.HoldKey(key))
        {
            // Modifier-only shortcuts cannot reliably use RegisterHotKey. Check only the selected key.
            _shortcutWindow = handle;
            _registeredDictationKey = key;
            _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
            _holdTimer.Tick += (_, _) =>
            {
                if (!_heldShortcut.Update(DictationKeyDown(_settings.DictationKey), Environment.TickCount64)) return;
                if (!Pets.Any(p => p._chat?.IsActive == true)) OpenDictation(key);
            };
            _holdTimer.Start();
            return;
        }
        if (RegisterHotKey(handle, DictateId, 0x4000 /* MOD_NOREPEAT */, (uint)key))
        { _shortcutWindow = handle; _registeredDictationKey = key; }
        else
        {
            _settings.DesktopDictation = false;
            _settings.Save();
            _trayIcon?.ShowBalloonTip(7000, "Evil Pet", $"{DictationShortcut.Normalize(_settings.DictationKey)} is unavailable. You can still dictate in chat.",
                System.Windows.Forms.ToolTipIcon.Info);
        }
    }

    private nint DictationMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        int key = (int)((long)lParam >> 16) & 0xffff;
        if (message != 0x0312 || wParam != DictateId || hwnd != _shortcutWindow || key != _registeredDictationKey) return 0;
        handled = true;
        OpenDictation(key);
        return 0;
    }

    private void OpenDictation(int key)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (_shortcutWindow == 0 || key != _registeredDictationKey || key != DictationShortcut.VirtualKey(_settings.DictationKey) || _locked || _gameMode || _originalRunning || !IsEnabled ||
                !_settings.DesktopDictation || _settings.MicrophoneAccess != NeuroPet.Core.MicrophoneConsent.Allowed) return;
            var pet = Pets.FirstOrDefault(p => p._chat?.IsActive == true) ?? this;
            pet.OpenChat();
            if (pet._chat is { } chat)
                chat.Dispatcher.InvokeAsync(() => chat.BeginDesktopDictation?.Invoke(),
                    System.Windows.Threading.DispatcherPriority.Input);
        });
    }
}
