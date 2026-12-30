using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace SnapDeck
{
    public static class SettingsManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRunName = "SnapDeck";

        public static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>Pure portable directory directly beside SnapDeck.exe (no %APPDATA% fallback).</summary>
        public static string ActiveDataDir =>
            Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

        public static string ActiveSettingsPath => Path.Combine(ActiveDataDir, "snapdeck-settings.json");
        public static string ActiveModulesDir => Path.Combine(ActiveDataDir, "modules");

        public static DeckSettings Load()
        {
            try
            {
                DeckSettings? settings = null;
                if (File.Exists(ActiveSettingsPath))
                {
                    string json = File.ReadAllText(ActiveSettingsPath);
                    settings = JsonSerializer.Deserialize<DeckSettings>(json, JsonOptions);
                }
                settings ??= new DeckSettings();
                Normalize(settings);
                return settings;
            }
            catch
            {
                var fallback = new DeckSettings();
                Normalize(fallback);
                return fallback;
            }
        }

        public static void Normalize(DeckSettings s)
        {
            s.CatalogUrl = string.IsNullOrWhiteSpace(s.CatalogUrl)
                ? "https://raw.githubusercontent.com/arpkan/snap-deck/main/catalog.json"
                : s.CatalogUrl.Trim();

            s.PinnedEdge = string.Equals(s.PinnedEdge, "Left", StringComparison.OrdinalIgnoreCase)
                ? "Left"
                : "Right";

            s.ThemePreference = NormalizeThemePreference(s.ThemePreference);

            s.DrawerWidthDip = (double.IsNaN(s.DrawerWidthDip) || double.IsInfinity(s.DrawerWidthDip) || s.DrawerWidthDip <= 0)
                ? 380.0
                : Math.Clamp(s.DrawerWidthDip, 340.0, 760.0);

            if (s.DrawerCustomHeightDip.HasValue)
            {
                double h = s.DrawerCustomHeightDip.Value;
                s.DrawerCustomHeightDip = (double.IsNaN(h) || double.IsInfinity(h) || h < 260.0)
                    ? null
                    : Math.Clamp(h, 260.0, 1000.0);
            }

            s.MonitorScalePercent = s.MonitorScalePercent == null
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(s.MonitorScalePercent, StringComparer.OrdinalIgnoreCase);

            var cleanScales = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in s.MonitorScalePercent)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                    cleanScales[kv.Key] = Math.Clamp(kv.Value, 85, 160);
            }
            s.MonitorScalePercent = cleanScales;

            s.AllDockedLayoutMode = NormalizeLayoutMode(s.AllDockedLayoutMode);

            s.DashboardPresets ??= new List<DashboardPreset>();
            if (s.DashboardPresets.Count == 0)
            {
                s.DashboardPresets = CreateDefaultDashboardPresets();
            }
            else
            {
                var cleanPresets = new List<DashboardPreset>();
                var seenPresetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in s.DashboardPresets)
                {
                    if (string.IsNullOrWhiteSpace(p.Id) || !seenPresetIds.Add(p.Id.Trim())) continue;
                    p.Id = p.Id.Trim().ToLowerInvariant();
                    p.Name = string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name.Trim();
                    p.ColorHex = string.IsNullOrWhiteSpace(p.ColorHex) ? "#60CDFF" : p.ColorHex.Trim();
                    p.LayoutMode = NormalizeLayoutMode(p.LayoutMode);
                    p.DrawerWidthDip = (double.IsNaN(p.DrawerWidthDip) || double.IsInfinity(p.DrawerWidthDip) || p.DrawerWidthDip <= 0)
                        ? DefaultWidthForLayoutMode(p.LayoutMode)
                        : Math.Clamp(p.DrawerWidthDip, 340.0, 1140.0);
                    p.ModuleIds = (p.ModuleIds ?? new List<string>())
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .Select(x => x.Trim().ToLowerInvariant())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    var cleanSpans = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    if (p.CardSpans != null)
                    {
                        foreach (var kv in p.CardSpans)
                        {
                            if (!string.IsNullOrWhiteSpace(kv.Key))
                                cleanSpans[kv.Key.Trim().ToLowerInvariant()] = Math.Clamp(kv.Value, 1, 2);
                        }
                    }
                    p.CardSpans = cleanSpans;
                    var cleanCanvas = new Dictionary<string, CanvasCardPos>(StringComparer.OrdinalIgnoreCase);
                    if (p.CardCanvasPositions != null)
                    {
                        foreach (var kv in p.CardCanvasPositions)
                        {
                            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null)
                            {
                                double cx = double.IsNaN(kv.Value.X) || double.IsInfinity(kv.Value.X) ? 0 : Math.Clamp(kv.Value.X, 0, 2000);
                                double cy = double.IsNaN(kv.Value.Y) || double.IsInfinity(kv.Value.Y) ? 0 : Math.Clamp(kv.Value.Y, 0, 4000);
                                double? cw = kv.Value.Width.HasValue && !double.IsNaN(kv.Value.Width.Value) && kv.Value.Width.Value >= 220
                                    ? Math.Clamp(kv.Value.Width.Value, 220, 1100)
                                    : null;
                                cleanCanvas[kv.Key.Trim().ToLowerInvariant()] = new CanvasCardPos(cx, cy, cw);
                            }
                        }
                    }
                    p.CardCanvasPositions = cleanCanvas;
                    p.FullModuleIds = (p.FullModuleIds ?? new List<string>())
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .Select(x => x.Trim().ToLowerInvariant())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    cleanPresets.Add(p);
                }

                // Ensure all 3 built-in starter presets always exist
                foreach (var def in CreateDefaultDashboardPresets())
                {
                    if (!seenPresetIds.Contains(def.Id))
                    {
                        cleanPresets.Insert(0, def);
                        seenPresetIds.Add(def.Id);
                    }
                }
                s.DashboardPresets = cleanPresets;
            }

            if (string.IsNullOrWhiteSpace(s.ActiveDashboardPresetId) ||
                !s.DashboardPresets.Any(p => string.Equals(p.Id, s.ActiveDashboardPresetId, StringComparison.OrdinalIgnoreCase)))
            {
                s.ActiveDashboardPresetId = "all";
            }
            s.Scenes = null;

            s.Modules ??= new List<ModuleEntry>();
            var dedup = new List<ModuleEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in s.Modules)
            {
                if (string.IsNullOrWhiteSpace(m.Id) || !seen.Add(m.Id.Trim())) continue;
                m.Id = m.Id.Trim().ToLowerInvariant();
                m.PopoutWidthDip = (double.IsNaN(m.PopoutWidthDip) || double.IsInfinity(m.PopoutWidthDip) || m.PopoutWidthDip <= 0)
                    ? 380.0
                    : Math.Clamp(m.PopoutWidthDip, 340.0, 760.0);
                if (m.PopoutHeightDip.HasValue)
                {
                    double ph = m.PopoutHeightDip.Value;
                    m.PopoutHeightDip = (double.IsNaN(ph) || double.IsInfinity(ph) || ph < 230.0)
                        ? null
                        : Math.Clamp(ph, 230.0, 1000.0);
                }
                dedup.Add(m);
            }
            s.Modules = dedup;
        }

        public static string NormalizeLayoutMode(string? mode)
        {
            if (string.Equals(mode, "Auto", StringComparison.OrdinalIgnoreCase)) return "Auto";
            if (string.Equals(mode, "Stack1Col", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "stack", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "1-Col", StringComparison.OrdinalIgnoreCase)) return "Stack1Col";
            if (string.Equals(mode, "Board3Col", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "wide", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "3-Col", StringComparison.OrdinalIgnoreCase)) return "Board3Col";
            return "Bento2Col";
        }

        public static double DefaultWidthForLayoutMode(string mode) => NormalizeLayoutMode(mode) switch
        {
            "Stack1Col" => 380.0,
            "Board3Col" => 980.0,
            _ => 720.0
        };

        public static List<DashboardPreset> CreateDefaultDashboardPresets() => new List<DashboardPreset>
        {
            new DashboardPreset
            {
                Id = "all",
                Name = "All",
                ColorHex = "#60CDFF",
                IsBuiltIn = true,
                LayoutMode = "Bento2Col",
                DrawerWidthDip = 720.0,
                ModuleIds = new List<string> { "audioroute", "camtune", "calquick", "timepulse" },
                CardSpans = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                FullModuleIds = new List<string>()
            },
            new DashboardPreset
            {
                Id = "meeting",
                Name = "Meeting",
                ColorHex = "#6EE7B7",
                IsBuiltIn = true,
                LayoutMode = "Bento2Col",
                DrawerWidthDip = 720.0,
                ModuleIds = new List<string> { "audioroute", "camtune" },
                CardSpans = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                FullModuleIds = new List<string> { "audioroute", "camtune" }
            },
            new DashboardPreset
            {
                Id = "focus",
                Name = "Focus",
                ColorHex = "#A78BFA",
                IsBuiltIn = true,
                LayoutMode = "Bento2Col",
                DrawerWidthDip = 720.0,
                ModuleIds = new List<string> { "calquick", "timepulse" },
                CardSpans = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                FullModuleIds = new List<string> { "calquick", "timepulse" }
            }
        };

        public static ModuleEntry GetOrCreateModuleEntry(DeckSettings settings, string moduleId)
        {
            var existing = settings.Modules.FirstOrDefault(m =>
                string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;

            var created = new ModuleEntry
            {
                Id = moduleId.Trim().ToLowerInvariant(),
                Enabled = true,
                PopoutWidthDip = 380.0,
                PopoutAlwaysOnTop = true
            };
            settings.Modules.Add(created);
            return created;
        }

        public static string NormalizeThemePreference(string? preference)
        {
            if (string.Equals(preference, "Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
            if (string.Equals(preference, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
            return "Auto";
        }

        private static readonly object SaveLock = new object();

        public static void WriteAtomicText(string path, string content)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            string tmpPath = path + "." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
            try
            {
                File.WriteAllText(tmpPath, content);
                File.Move(tmpPath, path, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                throw;
            }
        }

        public static void Save(DeckSettings settings)
        {
            try
            {
                lock (SaveLock)
                {
                    Normalize(settings);
                    string json = JsonSerializer.Serialize(settings, JsonOptions);
                    WriteAtomicText(ActiveSettingsPath, json);
                }
            }
            catch { }
        }

        public static bool IsStartWithWindowsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                object? val = key?.GetValue(AppRunName);
                return val != null && !string.IsNullOrWhiteSpace(val.ToString());
            }
            catch
            {
                return false;
            }
        }

        public static bool SetStartWithWindows(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                if (key == null) return false;
                if (enable)
                {
                    string? exePath = Environment.ProcessPath;
                    if (string.IsNullOrWhiteSpace(exePath)) return false;
                    key.SetValue(AppRunName, $"\"{exePath}\"");
                }
                else
                {
                    key.DeleteValue(AppRunName, false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void DisableStandaloneStartupKey(string? runName)
        {
            if (string.IsNullOrWhiteSpace(runName)) return;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                key?.DeleteValue(runName, false);
            }
            catch { }
        }
    }
}
