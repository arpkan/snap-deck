using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SnapDeck
{
    public sealed class HotkeyManager : IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const uint ModAlt = 0x0001;
        private const uint ModControl = 0x0002;
        private const uint ModShift = 0x0004;
        private const uint ModNoRepeat = 0x4000;

        public const int HotkeyToggleDeck = 5000;
        private const int ModuleHotkeyBase = 5100;

        private HwndSource? _source;
        private IntPtr _hwnd;
        private readonly List<int> _registered = new List<int>();
        private readonly Dictionary<int, string> _idToModuleId = new Dictionary<int, string>();
        private bool _disposed;

        public event Action? DeckTogglePressed;
        public event Action<string>? ModuleHotkeyPressed;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public void Attach(Window window)
        {
            var helper = new WindowInteropHelper(window);
            _hwnd = helper.EnsureHandle();
            _source = HwndSource.FromHwnd(_hwnd);
            _source?.AddHook(WndProc);
        }

        public List<string> SetEnabled(bool enabled, IEnumerable<(string ModuleId, string Hotkey)> moduleHotkeys)
        {
            var failed = new List<string>();
            UnregisterAll();
            if (!enabled || _hwnd == IntPtr.Zero) return failed;

            if (!TryRegister(HotkeyToggleDeck, ModControl | ModAlt | ModNoRepeat, (uint)'D'))
                failed.Add("Ctrl+Alt+D");

            int nextId = ModuleHotkeyBase;
            foreach (var (moduleId, hotkeyStr) in moduleHotkeys)
            {
                if (string.IsNullOrWhiteSpace(moduleId) || string.IsNullOrWhiteSpace(hotkeyStr)) continue;
                if (!TryParseHotkey(hotkeyStr, out uint mods, out uint vk)) continue;

                int id = nextId++;
                if (TryRegister(id, mods | ModNoRepeat, vk))
                    _idToModuleId[id] = moduleId;
                else
                    failed.Add(hotkeyStr);
            }

            return failed;
        }

        public static bool TryParseHotkey(string hotkey, out uint modifiers, out uint vk)
        {
            modifiers = 0;
            vk = 0;
            if (string.IsNullOrWhiteSpace(hotkey)) return false;

            string[] parts = hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2) return false;

            for (int i = 0; i < parts.Length - 1; i++)
            {
                string p = parts[i].ToUpperInvariant();
                if (p == "CTRL" || p == "CONTROL") modifiers |= ModControl;
                else if (p == "ALT") modifiers |= ModAlt;
                else if (p == "SHIFT") modifiers |= ModShift;
                else return false;
            }

            string key = parts[^1].ToUpperInvariant();
            if (key.Length == 1 && ((key[0] >= 'A' && key[0] <= 'Z') || (key[0] >= '0' && key[0] <= '9')))
            {
                vk = key[0];
                return modifiers != 0;
            }
            return false;
        }

        private bool TryRegister(int id, uint mods, uint vk)
        {
            if (RegisterHotKey(_hwnd, id, mods, vk))
            {
                _registered.Add(id);
                return true;
            }
            return false;
        }

        private void UnregisterAll()
        {
            if (_hwnd != IntPtr.Zero)
            {
                foreach (int id in _registered)
                {
                    try { UnregisterHotKey(_hwnd, id); } catch { }
                }
            }
            _registered.Clear();
            _idToModuleId.Clear();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey)
            {
                int id = wParam.ToInt32();
                if (id == HotkeyToggleDeck)
                {
                    DeckTogglePressed?.Invoke();
                    handled = true;
                }
                else if (_idToModuleId.TryGetValue(id, out string? modId))
                {
                    ModuleHotkeyPressed?.Invoke(modId);
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnregisterAll();
            _source?.RemoveHook(WndProc);
            _source = null;
        }
    }
}
