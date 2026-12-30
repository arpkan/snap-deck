using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using SnapDeck.Contracts;

namespace SnapDeck
{
    public sealed class App : Application
    {
        private const string SingleInstanceMutexName = @"Local\SnapDeck_Net8_SingleInstance_Mutex";
        private const string ShowWindowEventName = @"Local\SnapDeck_Net8_ShowWindow_Event";

        private static Mutex? _instanceMutex;
        private static EventWaitHandle? _showEvent;
        private static Thread? _showListenerThread;
        private static volatile bool _stopListener;

        [STAThread]
        public static int Main(string[] args)
        {
            bool selfTest = false;
            string? screenshotDir = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--selftest", StringComparison.OrdinalIgnoreCase))
                    selfTest = true;
                else if (string.Equals(args[i], "--screenshots", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    screenshotDir = args[++i];
            }

            if (selfTest)
            {
                return RunSelfTest();
            }

            if (!string.IsNullOrWhiteSpace(screenshotDir))
            {
                var shotApp = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var s = SettingsManager.Load();
                var win = new MainWindow(s);
                win.CapturePortfolioScreenshots(screenshotDir);
                return 0;
            }

            bool createdNew;
            try
            {
                _instanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew);
            }
            catch
            {
                createdNew = true;
            }

            if (!createdNew)
            {
                try
                {
                    using var ev = EventWaitHandle.OpenExisting(ShowWindowEventName);
                    ev.Set();
                }
                catch { }
                return 0;
            }

            try
            {
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
                var app = new App();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                var settings = SettingsManager.Load();
                var mainWindow = new MainWindow(settings);
                app.MainWindow = mainWindow;
                app.SessionEnding += (_, _) => mainWindow.FlushStateForSessionEnding();

                StartShowListener(app, mainWindow);

                bool startHidden = ShouldStartHidden(settings.StartMinimized, settings.LastWindowVisible);
                if (startHidden)
                {
                    mainWindow.StartHiddenInTray();
                }
                else
                {
                    mainWindow.Show();
                }

                return app.Run();
            }
            finally
            {
                _stopListener = true;
                try { _showEvent?.Set(); } catch { }
                try { _showEvent?.Dispose(); } catch { }
                try { _instanceMutex?.ReleaseMutex(); } catch { }
                try { _instanceMutex?.Dispose(); } catch { }
            }
        }

        public static bool ShouldStartHidden(bool startMinimized, bool lastWindowVisible) =>
            startMinimized || !lastWindowVisible;

        private static void StartShowListener(App app, MainWindow mainWindow)
        {
            _stopListener = false;
            _showListenerThread = new Thread(() =>
            {
                while (!_stopListener && _showEvent != null)
                {
                    try
                    {
                        if (_showEvent.WaitOne())
                        {
                            if (_stopListener) break;
                            app.Dispatcher.BeginInvoke(() => mainWindow.ShowFromExternalSignal());
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            })
            {
                IsBackground = true,
                Name = "SnapDeckShowListener"
            };
            _showListenerThread.Start();
        }

        private static int RunSelfTest()
        {
            var lines = new List<string>();
            int passed = 0;
            int failed = 0;

            void Assert(bool cond, string label)
            {
                if (cond)
                {
                    passed++;
                    lines.Add($"PASS: {label}");
                }
                else
                {
                    failed++;
                    lines.Add($"FAIL: {label}");
                }
            }

            try
            {
                // 1. Contract API version
                Assert(SnapContractVersion.Current == 1, "SnapContractVersion.Current == 1");

                // 2. Pure portable storage paths
                Assert(SettingsManager.ActiveSettingsPath.EndsWith("snapdeck-settings.json", StringComparison.OrdinalIgnoreCase),
                    "Pure portable settings file name is snapdeck-settings.json");
                Assert(SettingsManager.ActiveModulesDir.EndsWith("modules", StringComparison.OrdinalIgnoreCase),
                    "ActiveModulesDir points to portable modules\\ folder");

                // 3. SettingsManager.Normalize clamping & defaults
                var s = new DeckSettings
                {
                    PinnedEdge = "Top",
                    ThemePreference = "Purple",
                    DrawerWidthDip = 9999,
                    DrawerCustomHeightDip = 100,
                    CatalogUrl = "   "
                };
                s.MonitorScalePercent["MON1"] = 250;
                s.MonitorScalePercent["MON2"] = 40;
                s.Modules.Add(new ModuleEntry { Id = "TimePulse", PopoutWidthDip = 999 });
                s.Modules.Add(new ModuleEntry { Id = "timepulse", PopoutWidthDip = 200 }); // duplicate
                SettingsManager.Normalize(s);

                Assert(s.PinnedEdge == "Right", "Normalize falls back invalid PinnedEdge to Right");
                Assert(s.ThemePreference == "Auto", "Normalize falls back invalid ThemePreference to Auto");
                Assert(Math.Abs(s.DrawerWidthDip - 760.0) < 0.01, "Normalize clamps DrawerWidthDip to 760");
                Assert(s.DrawerCustomHeightDip == null, "Normalize clears invalid small DrawerCustomHeightDip");
                Assert(s.MonitorScalePercent["MON1"] == 160 && s.MonitorScalePercent["MON2"] == 85, "Normalize clamps MonitorScalePercent to 85..160");
                Assert(s.DashboardPresets.Count == 3 && s.ActiveDashboardPresetId == "all" && s.AllDockedLayoutMode == "Bento2Col",
                    "Normalize populates default All / Meeting / Focus DashboardPresets and Bento2Col mode");
                Assert(s.Modules.Count == 1 && s.Modules[0].Id == "timepulse" && Math.Abs(s.Modules[0].PopoutWidthDip - 760.0) < 0.01,
                    "Normalize deduplicates modules and clamps PopoutWidthDip");

                // 4. Startup visibility truth table
                Assert(ShouldStartHidden(true, true), "StartMinimized=true + LastVisible=true -> hidden");
                Assert(ShouldStartHidden(true, false), "StartMinimized=true + LastVisible=false -> hidden");
                Assert(ShouldStartHidden(false, false), "StartMinimized=false + LastVisible=false -> hidden");
                Assert(!ShouldStartHidden(false, true), "StartMinimized=false + LastVisible=true -> visible");

                // 5. Hotkey parsing
                Assert(HotkeyManager.TryParseHotkey("Ctrl+Alt+D", out uint mods1, out uint vk1) && vk1 == (uint)'D' && mods1 != 0,
                    "TryParseHotkey parses Ctrl+Alt+D");
                Assert(HotkeyManager.TryParseHotkey("Ctrl+Alt+T", out _, out uint vk2) && vk2 == (uint)'T',
                    "TryParseHotkey parses Ctrl+Alt+T");
                Assert(!HotkeyManager.TryParseHotkey("D", out _, out _),
                    "TryParseHotkey rejects modifier-less key");

                // 6. ModuleUpdater SHA-256 & Version comparison
                string sampleHash = ModuleUpdater.ComputeSha256Hex(Encoding.UTF8.GetBytes("snapdeck-test"));
                Assert(sampleHash.Length == 64, "ComputeSha256Hex returns 64-char hex digest");

                string sumsSample = $"{sampleHash}  TimePulse.Module.dll\n# comment\n{sampleHash} *AudioRoute.Module.dll\n";
                var parsedSums = ModuleUpdater.ParseSha256Sums(sumsSample);
                Assert(parsedSums.Count == 2 && parsedSums["TimePulse.Module.dll"] == sampleHash && parsedSums["AudioRoute.Module.dll"] == sampleHash,
                    "ParseSha256Sums parses both standard and binary-mode entries");

                Assert(ModuleUpdater.CompareVersions("v1.2.0", "1.1.9") > 0, "CompareVersions v1.2.0 > 1.1.9");
                Assert(ModuleUpdater.CompareVersions("v1.0.0", "1.0.0") == 0, "CompareVersions v1.0.0 == 1.0.0");
                Assert(ModuleUpdater.CompareVersions("v1.0.0", "1.1.0") < 0, "CompareVersions v1.0.0 < 1.1.0");

                // 7. Built-in catalog integrity
                var builtIn = ModuleUpdater.CreateBuiltInCatalog();
                Assert(builtIn.Modules.Count == 4, "Built-in catalog contains 4 suite modules");

                // 8. Live WPF layout self-test (rail, drawer, anchored edge, locked-height Settings, themes, peek)
                var testApp = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var testSettings = new DeckSettings();
                SettingsManager.Normalize(testSettings);
                var win = new MainWindow(testSettings, isSelfTest: true);
                var (wpfOk, wpfDetails) = win.RunWpfLayoutSelfTest();
                foreach (var d in wpfDetails)
                {
                    if (d.StartsWith("PASS:")) passed++;
                    else failed++;
                    lines.Add(d);
                }
                Assert(wpfOk, "WPF live layout self-test suite passed");
            }
            catch (Exception ex)
            {
                failed++;
                lines.Add($"FAIL: Unhandled exception: {ex}");
            }

            string summary = $"SnapDeck Self-Test: {passed} PASSED, {failed} FAILED";
            lines.Add(summary);

            string outPath = Path.Combine(Path.GetTempPath(), "snapdeck-selftest.txt");
            try { File.WriteAllLines(outPath, lines); } catch { }

            return failed == 0 ? 0 : 1;
        }
    }
}
