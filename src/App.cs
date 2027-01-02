using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using PopDeck.Contracts;

namespace PopDeck
{
    public sealed class App : Application
    {
        private const string SingleInstanceMutexName = @"Local\PopDeck_Net8_SingleInstance_Mutex";
        private const string ShowWindowEventName = @"Local\PopDeck_Net8_ShowWindow_Event";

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
                if (!SnapDeckUpgrade.CloseRunningSnapDeck()) return 0;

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
                Name = "PopDeckShowListener"
            };
            _showListenerThread.Start();
        }

        private static void RunSnapDeckUpgradeTests(Action<bool, string> assert)
        {
            string dir = Path.Combine(Path.GetTempPath(), "popdeck-upgrade-" + Guid.NewGuid().ToString("N"));
            string elsewhere = Path.Combine(dir, "elsewhere");
            string runKey = @"Software\PopDeckSelfTest-" + Guid.NewGuid().ToString("N");
            string oldPath = Path.Combine(dir, SnapDeckUpgrade.OldSettingsName), newPath = Path.Combine(dir, "popdeck-settings.json");
            string newExe = Path.Combine(dir, "PopDeck.exe");
            string? Run(string name)
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey);
                return key?.GetValue(name)?.ToString();
            }
            void SetOldRun(string exe)
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(runKey);
                key.DeleteValue("PopDeck", false);
                key.SetValue("SnapDeck", $"\"{exe}\"");
            }
            bool TakeOver() => SnapDeckUpgrade.TakeOver(dir, newPath, runKey, "PopDeck", newExe);
            try
            {
                Directory.CreateDirectory(elsewhere);
                assert(!TakeOver() && !File.Exists(newPath), "Upgrade: nothing to take over without SnapDeck settings");

                File.WriteAllText(oldPath, "{\"PinnedEdge\":\"Left\"}");
                SetOldRun(Path.Combine(dir, "SnapDeck.exe"));
                assert(TakeOver() && File.ReadAllText(newPath) == File.ReadAllText(oldPath), "Upgrade: SnapDeck settings are taken over and the old file stays");
                assert(Run("PopDeck") == $"\"{newExe}\"" && Run("SnapDeck") == null, "Upgrade: Start with Windows moves from SnapDeck to PopDeck");

                File.WriteAllText(newPath, "{}");
                assert(!TakeOver() && File.ReadAllText(newPath) == "{}", "Upgrade: existing PopDeck settings are never replaced");

                File.Delete(newPath);
                SetOldRun(Path.Combine(elsewhere, "SnapDeck.exe"));
                assert(TakeOver() && Run("PopDeck") == null && Run("SnapDeck") != null, "Upgrade: a SnapDeck in another folder keeps its startup entry");

                var s = new DeckSettings { CatalogUrl = SnapDeckUpgrade.OldCatalogUrl };
                SettingsManager.Normalize(s);
                assert(s.CatalogUrl == SettingsManager.DefaultCatalogUrl, "Upgrade: the old catalog address moves to PopDeck's");
                s.CatalogUrl = "https://example.com/my-catalog.json";
                SettingsManager.Normalize(s);
                assert(s.CatalogUrl == "https://example.com/my-catalog.json", "Upgrade: a custom catalog address is left alone");

                // Widgets: a SnapDeck version is listed until the PopDeck version is beside it
                string modules = Path.Combine(dir, "modules");
                Directory.CreateDirectory(modules);
                foreach (string f in new[] { "CalQuick.Module.dll", "CamTune.Module.dll", "CamTune.PopDeck.dll" })
                    File.WriteAllText(Path.Combine(modules, f), "x");
                var found = ModuleLoader.DiscoverModuleDlls(modules).Select(f => Path.GetFileName(f)).ToList();
                assert(found.SequenceEqual(new[] { "CalQuick.Module.dll", "CamTune.PopDeck.dll" }), "Upgrade: old widgets are listed only until they are updated");
                var old = ModuleLoader.LoadModule(Path.Combine(modules, "CalQuick.Module.dll"), false, _ => throw new InvalidOperationException(), _ => dir);
                assert(old.Id == "calquick" && old.LoadStatus == ModuleLoadStatus.MadeForSnapDeck && ModuleUpdater.CompareVersions("v1.0.0", old.Version) > 0,
                    "Upgrade: an old widget keeps its place and can be updated");
                var import = ModuleUpdater.ImportLocalModuleDll(Path.Combine(modules, "CalQuick.Module.dll"), elsewhere, false);
                assert(!import.Ok && import.Message.Contains("CalQuick.PopDeck.dll"), "Upgrade: importing an old widget file names the right one");
                assert(ModuleUpdater.CreateBuiltInCatalog().Modules.All(m => m.AssetPattern.EndsWith(ModuleLoader.ModuleSuffix, StringComparison.Ordinal)
                    && ModuleUpdater.NormalizeModuleFileName(m.DisplayName) == m.AssetPattern), "Catalog offers only PopDeck widget files");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
                try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(runKey, false); } catch { }
            }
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
                Assert(PopContractVersion.Current == 1, "PopContractVersion.Current == 1");

                // 2. Pure portable storage paths
                Assert(SettingsManager.ActiveSettingsPath.EndsWith("popdeck-settings.json", StringComparison.OrdinalIgnoreCase),
                    "Pure portable settings file name is popdeck-settings.json");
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

                var oldSizes = new DeckSettings { DrawerWidthDip = 456, DrawerCustomHeightDip = 480 };
                oldSizes.Modules.Add(new ModuleEntry { Id = "calquick" });
                oldSizes.Modules.Add(new ModuleEntry { Id = "camtune", DrawerWidthDip = 5000, DrawerHeightDip = 620 });
                oldSizes.DashboardPresets.Add(new DashboardPreset { Id = "all", Name = "All" });
                SettingsManager.Normalize(oldSizes);
                SettingsManager.Normalize(oldSizes);
                Assert(oldSizes.DrawerCustomHeightDip == null && oldSizes.DashboardPresets.First(p => p.Id == "all").DrawerHeightDip == 480 &&
                       oldSizes.Modules[0].DrawerHeightDip == 480 && oldSizes.Modules[0].DrawerWidthDip == null &&
                       oldSizes.Modules[1].DrawerHeightDip == 620 && oldSizes.Modules[1].DrawerWidthDip == 760,
                    "Normalize moves the old shared drawer height to each deck and keeps sizes already set per deck");

                // 3b. Upgrade from SnapDeck, in a temporary folder and registry key
                RunSnapDeckUpgradeTests(Assert);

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
                string sampleHash = ModuleUpdater.ComputeSha256Hex(Encoding.UTF8.GetBytes("popdeck-test"));
                Assert(sampleHash.Length == 64, "ComputeSha256Hex returns 64-char hex digest");

                string sumsSample = $"{sampleHash}  TimePulse.PopDeck.dll\n# comment\n{sampleHash} *AudioRoute.PopDeck.dll\n";
                var parsedSums = ModuleUpdater.ParseSha256Sums(sumsSample);
                Assert(parsedSums.Count == 2 && parsedSums["TimePulse.PopDeck.dll"] == sampleHash && parsedSums["AudioRoute.PopDeck.dll"] == sampleHash,
                    "ParseSha256Sums parses both standard and binary-mode entries");

                Assert(ModuleUpdater.CompareVersions("v1.2.0", "1.1.9") > 0, "CompareVersions v1.2.0 > 1.1.9");
                Assert(ModuleUpdater.CompareVersions("v1.0.0", "1.0.0") == 0, "CompareVersions v1.0.0 == 1.0.0");
                Assert(ModuleUpdater.CompareVersions("v1.0.0", "1.1.0") < 0, "CompareVersions v1.0.0 < 1.1.0");

                // 7. Built-in catalog integrity
                var builtIn = ModuleUpdater.CreateBuiltInCatalog();
                Assert(builtIn.Modules.Count == 5 && builtIn.Modules.Any(m => m.Id == "jotpad"), "Built-in catalog contains 5 suite modules");

                // 7b. Board column geometry
                var boxes = CanvasLayout.Stack(new List<CardBox> { new("top", 0, 0, 336, 100), new("low", 0, 112, 336, 100), new("far", 0, 600, 336, 100), new("side", 344, 40, 336, 300) });
                double Y(List<CardBox> set, string id) => set.First(b => b.Id == id).Y;
                Assert(Y(boxes, "top") == 0 && Y(boxes, "low") == 108 && Y(boxes, "far") == 216 && Y(boxes, "side") == 0, "CanvasLayout stacks cards upwards with an 8 px gap");
                var taken = CanvasLayout.Place(new CardBox("drag", 0, 30, 336, 150), boxes);
                Assert(Y(taken, "drag") == 0 && Y(taken, "top") == 158 && Y(taken, "low") == 266 && Y(taken, "side") == 0, "Landing slot: upper half takes the card's place and pushes its column down");
                var beneath = CanvasLayout.Place(new CardBox("drag", 344, 200, 336, 80), boxes);
                Assert(Y(beneath, "side") == 0 && Y(beneath, "drag") == 308 && Y(beneath, "low") == 108, "Landing slot: lower half lands beneath the card");
                var wide = CanvasLayout.Place(new CardBox("drag", 0, 60, 680, 80), boxes);
                Assert(Y(wide, "top") == 0 && Y(wide, "drag") == 108 && Y(wide, "side") == 196 && Y(wide, "low") == 196 && CanvasLayout.Stack(wide).All(wide.Contains),
                    "Landing slot: a wide card fits between cards in both columns and re-stacks the same");
                Assert(CanvasLayout.ColumnAt(150, 336, 2, 1) == 0 && CanvasLayout.ColumnAt(200, 336, 2, 1) == 1 && CanvasLayout.ColumnAt(700, 336, 3, 2) == 1,
                    "CanvasLayout.ColumnAt picks the nearest column that fits the card");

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

            string summary = $"PopDeck Self-Test: {passed} PASSED, {failed} FAILED";
            lines.Add(summary);

            string outPath = Path.Combine(Path.GetTempPath(), "popdeck-selftest.txt");
            try { File.WriteAllLines(outPath, lines); } catch { }

            return failed == 0 ? 0 : 1;
        }
    }
}
