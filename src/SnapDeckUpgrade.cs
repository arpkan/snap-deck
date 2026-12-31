using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Microsoft.Win32;

namespace PopDeck
{
    /// <summary>PopDeck was called SnapDeck until v1.2. Takes over its settings and startup entry when both sit in the same folder.</summary>
    internal static class SnapDeckUpgrade
    {
        public const string OldSettingsName = "snapdeck-settings.json";
        public const string OldCatalogUrl = "https://raw.githubusercontent.com/arpkan/snap-deck/main/catalog.json";
        private const string OldRunName = "SnapDeck";
        private const string OldMutexName = @"Local\SnapDeck_Net8_SingleInstance_Mutex";

        /// <summary>
        /// SnapDeck and PopDeck use the same shortcuts and widgets, so only one can run. Offers to close SnapDeck.
        /// Must run before TakeOver, because SnapDeck saves its settings when it closes. False: do not start PopDeck.
        /// </summary>
        public static bool CloseRunningSnapDeck()
        {
            if (!ModuleLoader.IsStandaloneRunning(OldMutexName)) return true;

            var answer = MessageBox.Show(
                "SnapDeck is now called PopDeck, and the old SnapDeck is still running.\n\n" +
                "Both use the same shortcuts and widgets, so only one can be open. Close SnapDeck and continue?",
                "PopDeck", MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (answer != MessageBoxResult.OK) return false;

            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    if (proc.ProcessName.StartsWith("SnapDeck", StringComparison.OrdinalIgnoreCase))
                        AskToEnd(proc.Id);
                }
            }
            for (int i = 0; i < 80; i++)
            {
                if (!ModuleLoader.IsStandaloneRunning(OldMutexName)) return true;
                Thread.Sleep(100);
            }

            MessageBox.Show("SnapDeck did not close. Right-click its icon near the clock, choose Quit, then start PopDeck again.",
                "PopDeck", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        /// <summary>Copies the SnapDeck settings beside this app if there are no PopDeck settings yet. The old file stays as a backup.</summary>
        public static bool TakeOver(string dir, string newSettingsPath, string runKeyPath, string runName, string exePath)
        {
            string oldPath = Path.Combine(dir, OldSettingsName);
            if (File.Exists(newSettingsPath) || !File.Exists(oldPath)) return false;
            try
            {
                SettingsManager.WriteAtomicText(newSettingsPath, File.ReadAllText(oldPath));
            }
            catch
            {
                return false;
            }
            MoveStartupEntry(dir, runKeyPath, runName, exePath);
            return true;
        }

        /// <summary>Only an entry that starts the SnapDeck in this folder is replaced; a copy somewhere else keeps its own.</summary>
        private static void MoveStartupEntry(string dir, string runKeyPath, string runName, string exePath)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, true);
                string? command = key?.GetValue(OldRunName)?.ToString()?.Trim();
                if (key == null || string.IsNullOrEmpty(command)) return;
                string oldExe = command.StartsWith('"') ? command.Substring(1).Split('"')[0] : command;
                string? oldDir = Path.GetDirectoryName(Path.GetFullPath(oldExe));
                if (!string.Equals(oldDir?.TrimEnd('\\'), Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
                key.SetValue(runName, $"\"{exePath}\"");
                key.DeleteValue(OldRunName, false);
            }
            catch { }
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeoutMs, out IntPtr result);

        /// <summary>SnapDeck hides on WM_CLOSE, so send what Windows sends at sign-out: it saves its state and quits.</summary>
        private static void AskToEnd(int processId)
        {
            const uint WmQueryEndSession = 0x11, AbortIfHung = 2;
            var windows = new List<IntPtr>();
            EnumWindows((hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == (uint)processId) windows.Add(hwnd);
                return true;
            }, IntPtr.Zero);
            foreach (IntPtr hwnd in windows)
                SendMessageTimeout(hwnd, WmQueryEndSession, IntPtr.Zero, (IntPtr)1, AbortIfHung, 3000, out _);
        }
    }
}
