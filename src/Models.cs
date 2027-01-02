using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using PopDeck.Contracts;

namespace PopDeck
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
        PendingHandover,
        /// <summary>A *.Module.dll from before the rename. It cannot run here, but keeps its place until it is updated.</summary>
        MadeForSnapDeck
    }

    public sealed class WorkspaceScene
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<string> ModuleIds { get; set; } = new List<string>();
    }

    public sealed class CanvasCardPos
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double? Width { get; set; }
        /// <summary>Column width when saved; it tells which column X was in after the drawer width changes.</summary>
        public double? ColumnWidth { get; set; }

        public CanvasCardPos() { }
        public CanvasCardPos(double x, double y, double? width = null) { X = x; Y = y; Width = width; }
        public CanvasCardPos Clone() => new CanvasCardPos(X, Y, Width) { ColumnWidth = ColumnWidth };
    }

    public sealed class DashboardPreset
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string ColorHex { get; set; } = "#60CDFF";
        public bool IsBuiltIn { get; set; }
        public string LayoutMode { get; set; } = "Bento2Col"; // "Auto" | "Stack1Col" | "Bento2Col" | "Board3Col"
        public double DrawerWidthDip { get; set; } = 720.0;
        /// <summary>Height chosen for this preset; null means the default height.</summary>
        public double? DrawerHeightDip { get; set; }
        public List<string> ModuleIds { get; set; } = new List<string>();
        public Dictionary<string, int> CardSpans { get; set; } =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, CanvasCardPos> CardCanvasPositions { get; set; } =
            new Dictionary<string, CanvasCardPos>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Column count that CardCanvasPositions belongs to; null in layouts saved by older versions.</summary>
        public int? CanvasColumns { get; set; }
        /// <summary>Card positions for the column counts not in use, keyed "2" or "3".</summary>
        public Dictionary<string, Dictionary<string, CanvasCardPos>> SavedColumnLayouts { get; set; } =
            new Dictionary<string, Dictionary<string, CanvasCardPos>>();
        public List<string> FullModuleIds { get; set; } = new List<string>();
        /// <summary>Apps whose side panel (live video, agenda) is open as a card of its own on this board.</summary>
        public List<string> OpenPanelIds { get; set; } = new List<string>();

        private const string PanelSuffix = ":side";
        /// <summary>Card id of an app's side panel, used for its place and width on the board.</summary>
        public static string PanelCardId(string moduleId) => moduleId.ToLowerInvariant() + PanelSuffix;
        public static bool IsPanelCard(string cardId) => cardId.EndsWith(PanelSuffix, StringComparison.OrdinalIgnoreCase);
        /// <summary>The app a card belongs to: itself for an app card, its owner for a panel card.</summary>
        public static string ModuleOfCard(string cardId) => IsPanelCard(cardId) ? cardId[..^PanelSuffix.Length] : cardId;

        public bool IsPanelOpen(string moduleId) => OpenPanelIds.Contains(moduleId, StringComparer.OrdinalIgnoreCase);

        public void SetPanelOpen(string moduleId, bool open)
        {
            OpenPanelIds.RemoveAll(id => string.Equals(id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (open) OpenPanelIds.Add(moduleId.ToLowerInvariant());
        }

        /// <summary>Switches to the layout remembered for this column count, or to an empty one that gets packed afresh.</summary>
        public void UseCanvasColumns(int cols)
        {
            if (cols < 2 || CanvasColumns == cols) return;
            if (CanvasColumns is int previous)
            {
                if (CardCanvasPositions.Count > 0) SavedColumnLayouts[previous.ToString()] = CardCanvasPositions;
                CardCanvasPositions = SavedColumnLayouts.Remove(cols.ToString(), out var saved)
                    ? saved
                    : new Dictionary<string, CanvasCardPos>(StringComparer.OrdinalIgnoreCase);
            }
            CanvasColumns = cols;
        }

        public static Dictionary<string, CanvasCardPos> CopyPositions(
            Dictionary<string, CanvasCardPos> source, ICollection<string>? onlyIds = null)
        {
            var copy = new Dictionary<string, CanvasCardPos>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in source)
            {
                if (kv.Value != null && (onlyIds == null || onlyIds.Contains(kv.Key, StringComparer.OrdinalIgnoreCase)))
                    copy[kv.Key.ToLowerInvariant()] = kv.Value.Clone();
            }
            return copy;
        }

        public Dictionary<string, Dictionary<string, CanvasCardPos>> CopySavedColumnLayouts(ICollection<string>? onlyIds = null) =>
            SavedColumnLayouts.ToDictionary(kv => kv.Key, kv => CopyPositions(kv.Value, onlyIds));

        public DashboardPreset Clone()
        {
            return new DashboardPreset
            {
                Id = Id,
                Name = Name,
                ColorHex = ColorHex,
                IsBuiltIn = IsBuiltIn,
                LayoutMode = LayoutMode,
                DrawerWidthDip = DrawerWidthDip,
                DrawerHeightDip = DrawerHeightDip,
                ModuleIds = new List<string>(ModuleIds),
                CardSpans = new Dictionary<string, int>(CardSpans, StringComparer.OrdinalIgnoreCase),
                CardCanvasPositions = CopyPositions(CardCanvasPositions),
                CanvasColumns = CanvasColumns,
                SavedColumnLayouts = CopySavedColumnLayouts(),
                FullModuleIds = new List<string>(FullModuleIds),
                OpenPanelIds = new List<string>(OpenPanelIds)
            };
        }
    }

    public sealed class ModuleEntry
    {
        public string Id { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public string? DataDir { get; set; }
        /// <summary>Drawer size chosen for this app's own view; null width means the shared default, null height means fit to content.</summary>
        public double? DrawerWidthDip { get; set; }
        public double? DrawerHeightDip { get; set; }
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
        public string CatalogUrl { get; set; } = SettingsManager.DefaultCatalogUrl;
        public int RailAnchorLeftPx { get; set; }
        public int RailAnchorTopPx { get; set; }
        public bool HasPixelPosition { get; set; }
        public string PinnedEdge { get; set; } = "Right"; // "Right" | "Left"
        public bool EdgeAutoHidePeek { get; set; }
        public bool CollapseOnOutsideClick { get; set; }
        /// <summary>Width of the Settings page, and of apps that have not been resized yet.</summary>
        public double DrawerWidthDip { get; set; } = 380.0;
        /// <summary>One height for every view, from versions before 1.3. Normalize moves it to each view and clears it.</summary>
        public double? DrawerCustomHeightDip { get; set; }
        /// <summary>Set once when SnapDeck settings were taken over, until the "now called PopDeck" message is closed.</summary>
        public bool ShowRenameNotice { get; set; }
        public string? ActiveRailTab { get; set; } = "all"; // null | "all" | <moduleId>
        public string ActiveDashboardPresetId { get; set; } = "all";
        public string AllDockedLayoutMode { get; set; } = "Bento2Col"; // "Auto" | "Stack1Col" | "Bento2Col" | "Board3Col"
        public bool AlwaysOnTop { get; set; } = true;
        public bool StartMinimized { get; set; }
        public bool LastWindowVisible { get; set; } = true;
        public bool RequireSignedModules { get; set; }
        public bool HotkeysEnabled { get; set; } = true;
        public string ThemePreference { get; set; } = "Auto"; // "Auto" | "Dark" | "Light"
        public Dictionary<string, int> MonitorScalePercent { get; set; } =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<DashboardPreset> DashboardPresets { get; set; } = new List<DashboardPreset>();
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<WorkspaceScene>? Scenes { get; set; }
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
        public IPopWidgetModule? Module { get; init; }
        internal ModuleLoadContext? LoadContext { get; init; }
        public FrameworkElement? MainView { get; set; }
        public FrameworkElement? SideDrawerView { get; set; }
        public FrameworkElement? SettingsView { get; set; }
        public WidgetBadgeState Badge { get; set; } = new WidgetBadgeState();
        public PopoutHostWindow? PopoutWindow { get; set; }

        public bool IsPoppedOut => PopoutWindow != null;
        /// <summary>The cursor or the keyboard focus is somewhere inside this widget.</summary>
        public bool HasCursor => MainView is { IsKeyboardFocusWithin: true } || SettingsView is { IsKeyboardFocusWithin: true } || SideDrawerView is { IsKeyboardFocusWithin: true };
        public bool SupportsSideDrawer => Module?.SupportsSideDrawer == true;

        public FrameworkElement? EnsureSideDrawerView()
        {
            if (SideDrawerView == null && Module != null && Module.SupportsSideDrawer)
            {
                try { SideDrawerView = Module.CreateSideDrawer(); } catch { }
            }
            return SideDrawerView;
        }

        private double? _sideDrawerMinHeight;

        /// <summary>Hands out the side panel for a card on the board, which sets the height itself.</summary>
        public FrameworkElement? TakeSideDrawerViewForCard()
        {
            var view = EnsureSideDrawerView();
            if (view == null) return null;
            UiHelpers.DetachFromParent(view);
            _sideDrawerMinHeight ??= view.MinHeight;
            view.MinHeight = 0;
            return view;
        }

        /// <summary>Takes the side panel out of wherever it is shown and gives it its own minimum height back.</summary>
        public void ReleaseSideDrawerView()
        {
            UiHelpers.DetachFromParent(SideDrawerView);
            if (SideDrawerView != null && _sideDrawerMinHeight is double min) SideDrawerView.MinHeight = min;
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
