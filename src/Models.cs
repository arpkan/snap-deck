using System;
using System.Collections.Generic;
using System.Windows;
using SnapDeck.Contracts;

namespace SnapDeck
{
    public enum AuthenticodeStatus
    {
        SignedValid,
        Unsigned,
        InvalidSignature
    }

    public enum ModuleLoadStatus
    {
        Loaded,
        IncompatibleApi,
        Faulted,
        PendingHandover
    }

    public sealed class WorkspaceScene
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<string> ModuleIds { get; set; } = new List<string>();
    }

    public sealed class ModuleEntry
    {
        public string Id { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public string? DataDir { get; set; }
        public bool IsPoppedOut { get; set; }
        public int PopoutLeftPx { get; set; }
        public int PopoutTopPx { get; set; }
        public bool HasPopoutPosition { get; set; }
        public double PopoutWidthDip { get; set; } = 380.0;
        public double? PopoutHeightDip { get; set; }
        public bool PopoutAlwaysOnTop { get; set; } = true;
    }

    public sealed class DeckSettings
    {
        public string CatalogUrl { get; set; } = "https://raw.githubusercontent.com/arpkan/snap-deck/main/catalog.json";
        public int RailAnchorLeftPx { get; set; }
        public int RailAnchorTopPx { get; set; }
        public bool HasPixelPosition { get; set; }
        public string PinnedEdge { get; set; } = "Right"; // "Right" | "Left"
        public bool EdgeAutoHidePeek { get; set; }
        public bool CollapseOnOutsideClick { get; set; }
        public double DrawerWidthDip { get; set; } = 380.0;
        public double? DrawerCustomHeightDip { get; set; }
        public string? ActiveRailTab { get; set; } = "all"; // null | "all" | <moduleId>
        public bool AlwaysOnTop { get; set; } = true;
        public bool StartMinimized { get; set; }
        public bool LastWindowVisible { get; set; } = true;
        public bool RequireSignedModules { get; set; }
        public bool HotkeysEnabled { get; set; } = true;
        public string ThemePreference { get; set; } = "Auto"; // "Auto" | "Dark" | "Light"
        public Dictionary<string, int> MonitorScalePercent { get; set; } =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<WorkspaceScene> Scenes { get; set; } = new List<WorkspaceScene>();
        public List<ModuleEntry> Modules { get; set; } = new List<ModuleEntry>();
    }

    public sealed class CatalogManifest
    {
        public int SchemaVersion { get; set; } = 1;
        public List<CatalogModuleItem> Modules { get; set; } = new List<CatalogModuleItem>();
    }

    public sealed class CatalogModuleItem
    {
        public string Id { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Repo { get; set; } = string.Empty;
        public string AssetPattern { get; set; } = string.Empty;
        public string? ArchAssetPattern { get; set; }
        public string ChecksumAsset { get; set; } = "SHA256SUMS.txt";
        public string DefaultHotkey { get; set; } = string.Empty;
        public string AccentHex { get; set; } = "#60CDFF";
        public string? StandaloneMutex { get; set; }
        public string? StandaloneExitEvent { get; set; }
        public string? StandaloneRunName { get; set; }
        public string? SettingsFileName { get; set; }
    }

    public sealed class CatalogReleaseInfo
    {
        public CatalogModuleItem Item { get; init; } = null!;
        public string? LatestTag { get; init; }
        public string? DownloadUrl { get; init; }
        public string? AssetName { get; init; }
        public string? ChecksumUrl { get; init; }
        public string? ErrorMessage { get; init; }
    }

    public sealed class LoadedModuleInstance : IDisposable
    {
        public string Id { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string Version { get; init; } = "1.0.0";
        public string DefaultHotkey { get; init; } = string.Empty;
        public string AccentColorHex { get; init; } = "#60CDFF";
        public string DllPath { get; init; } = string.Empty;
        public string ActiveDataDir { get; set; } = string.Empty;
        public AuthenticodeStatus SignatureStatus { get; init; } = AuthenticodeStatus.Unsigned;
        public ModuleLoadStatus LoadStatus { get; set; } = ModuleLoadStatus.Loaded;
        public string? ErrorMessage { get; set; }
        public ISnapWidgetModule? Module { get; init; }
        internal ModuleLoadContext? LoadContext { get; init; }
        public FrameworkElement? MainView { get; set; }
        public FrameworkElement? SideDrawerView { get; set; }
        public FrameworkElement? SettingsView { get; set; }
        public WidgetBadgeState Badge { get; set; } = new WidgetBadgeState();
        public PopoutHostWindow? PopoutWindow { get; set; }

        public bool IsPoppedOut => PopoutWindow != null;
        public bool SupportsSideDrawer => Module?.SupportsSideDrawer == true;

        public FrameworkElement? EnsureSideDrawerView()
        {
            if (SideDrawerView == null && Module != null && Module.SupportsSideDrawer)
            {
                try { SideDrawerView = Module.CreateSideDrawer(); } catch { }
            }
            return SideDrawerView;
        }

        public FrameworkElement? EnsureSettingsView()
        {
            if (SettingsView == null && Module != null)
            {
                try { SettingsView = Module.CreateSettingsView(); } catch { }
            }
            return SettingsView;
        }

        public void Dispose()
        {
            try { PopoutWindow?.CloseWithoutDocking(); } catch { }
            PopoutWindow = null;
            try { Module?.Dispose(); } catch { }
            MainView = null;
            SideDrawerView = null;
            SettingsView = null;
            try { LoadContext?.Unload(); } catch { }
        }
    }
}
