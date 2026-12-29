using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using SnapDeck.Contracts;

namespace SnapDeck
{
    /// <summary>
    /// SnapDeck Host Shell: Permanent 48 px Pinned Edge Icon Rail + Anchored 380 px Unified
    /// Dashboard Drawer (Single-Widget, All-Docked Bento/Stack with Scenes, Locked-Height Settings)
    /// + Layer 20 Floating Popovers (Module Catalog & Updates, Standalone Handover) + Edge Auto-Hide Peek.
    /// </summary>
    public sealed class MainWindow : Window
    {
        private const double ShadowPad = 14.0;
        private const double RailWidthDip = 48.0;
        private const double PeekWidthDip = 6.0;
        private const double DrawerGapDip = 8.0;
        private const double SideDrawerWidthDip = 300.0;
        private const double MinDrawerWidth = 340.0;
        private const double MaxDrawerWidth = 760.0;
        private const double DefaultDrawerHeight = 560.0;
        private const double MinDrawerHeight = 280.0;
        private const double MaxDrawerHeight = 980.0;
        private const double EdgeSnapThresholdDip = 18.0;

        private readonly DeckSettings _settings;
        private readonly bool _isSelfTest;
        private readonly ModuleUpdater _updater;
        private readonly HotkeyManager _hotkeys;
        private readonly TrayIconManager _tray;
        private readonly List<LoadedModuleInstance> _modules = new List<LoadedModuleInstance>();
        private CatalogManifest _catalog;
        private List<CatalogReleaseInfo>? _cachedReleaseInfos;

        private bool _isLightTheme;
        private double _uiScale = 1.0;
        private bool _isShuttingDown;
        private bool _isPeeking;
        private bool _settingsOpen;
        private bool _moduleSettingsOpen;
        private bool _secondarySideDrawerOpen;
        private string _activeSceneId = "all";
        private bool _catalogPopoverOpen;
        private bool _hasPendingCatalogUpdate;
        private double _lockedSettingsHeightDip = DefaultDrawerHeight;
        private List<string> _hotkeyConflicts = new List<string>();

        // In-place live pill/dot references (prevent drawer rebuild on 1 Hz badge ticks — SD-01 / SD-05)
        private Border? _activeHeaderPillBorder;
        private TextBlock? _activeHeaderPillText;
        private string? _activeHeaderPillModId;
        private readonly Dictionary<string, (Border Pill, TextBlock Text)> _allDockedCardPills =
            new Dictionary<string, (Border, TextBlock)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (Ellipse Dot, Button Btn)> _railModuleControls =
            new Dictionary<string, (Ellipse, Button)>(StringComparer.OrdinalIgnoreCase);
        private int _appliedDrawerLeftShiftPx;

        // Dragging state for rail & module icon reordering
        private bool _isDraggingRail;
        private bool _isRestoringPosition;
        private LoadedModuleInstance? _railReorderMod;
        private Button? _railReorderSourceBtn;
        private Point _railReorderStartPt;
        private bool _railReorderDragging;
        private bool _suppressNextRailClick;
        private int _railReorderTargetIndex = -1;
        private readonly Border _railDropIndicator;

        // UI Elements
        private readonly Grid _rootGrid;
        private readonly StackPanel _layoutStack;
        private readonly Border _peekPill;
        private readonly Border _railBorder;
        private readonly DropShadowEffect _railShadow;
        private readonly Button _allDockedRailBtn;
        private readonly StackPanel _railModulesPanel;
        private readonly Button _catalogRailBtn;
        private readonly Ellipse _catalogUpdateDot;
        private readonly Button _pinRailBtn;
        private readonly Button _settingsRailBtn;

        private readonly Border _drawerBorder;
        private readonly DropShadowEffect _drawerShadow;
        private readonly Grid _drawerContentGrid;
        private readonly Grid _drawerHeaderGrid;
        private readonly StackPanel _drawerTitleStack;
        private readonly StackPanel _drawerActionsStack;
        private readonly Grid _drawerBodyHost;
        private readonly Border _drawerScrim;
        private readonly Border _drawerPopoverCard;
        private readonly Border _toastBorder;
        private readonly TextBlock _toastText;
        private readonly Button _toastActionBtn;
        private readonly Thumb _drawerResizeEdgeThumb;
        private readonly Thumb _drawerResizeBottomThumb;

        private readonly Border _sideDrawerBorder;
        private readonly DropShadowEffect _sideShadow;
        private readonly ContentControl _sideDrawerContent;

        // Timers
        private readonly DispatcherTimer _peekCollapseTimer;
        private readonly DispatcherTimer _peekExpandTimer;
        private readonly DispatcherTimer _toastTimer;
        private Action? _toastActionCallback;
        private CancellationTokenSource? _catalogCts;
        private int _pendingHandoverIndex = -1;
        private List<(CatalogModuleItem Item, string? ProcessDir)> _pendingHandovers = new List<(CatalogModuleItem, string?)>();

        public MainWindow(DeckSettings settings, bool isSelfTest = false)
        {
            _settings = settings;
            _isSelfTest = isSelfTest;
            _updater = new ModuleUpdater();
            _hotkeys = new HotkeyManager();
            _tray = new TrayIconManager();
            _catalog = ModuleUpdater.CreateBuiltInCatalog();
            _isLightTheme = ThemePalette.ResolveIsLight(_settings.ThemePreference);

            Title = "SnapDeck";
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Topmost = _settings.AlwaysOnTop;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            _railShadow = CreateShadow(_isLightTheme);
            _drawerShadow = CreateShadow(_isLightTheme);
            _sideShadow = CreateShadow(_isLightTheme);

            _rootGrid = new Grid
            {
                Margin = new Thickness(ShadowPad),
                LayoutTransform = new ScaleTransform(1.0, 1.0)
            };

            _layoutStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Top
            };

            // 1. Edge Auto-Hide Peek 6 px Handle
            _peekPill = new Border
            {
                Width = PeekWidthDip,
                Height = 104,
                CornerRadius = new CornerRadius(3),
                Cursor = Cursors.Hand,
                Opacity = 0.78,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                ToolTip = "SnapDeck — Hover or click to expand (Ctrl+Alt+D)"
            };
            _peekPill.SetResourceReference(Border.BackgroundProperty, "BrushAccent");
            _peekPill.MouseEnter += (_, _) =>
            {
                if (_isPeeking)
                {
                    _peekExpandTimer?.Stop();
                    _peekExpandTimer?.Start();
                }
            };
            _peekPill.MouseLeave += (_, _) => _peekExpandTimer?.Stop();
            _peekPill.MouseLeftButtonUp += (_, _) => ExitPeekMode();

            // 2. Permanent 48 px Pinned Edge Icon Rail
            var railStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 6, 0, 6) };

            // Top drag grip (22 DIP tall for easy grabbing)
            var gripBorder = new Border
            {
                Height = 22,
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                ToolTip = "Drag to move SnapDeck (snaps to Left/Right monitor edge)"
            };
            var gripDots = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            for (int i = 0; i < 3; i++)
            {
                var dot = new Ellipse { Width = 3.5, Height = 3.5, Margin = new Thickness(1.5, 0, 1.5, 0), Opacity = 0.65 };
                dot.SetResourceReference(Shape.FillProperty, "BrushTextSecondary");
                gripDots.Children.Add(dot);
            }
            gripBorder.Child = gripDots;
            railStack.Children.Add(gripBorder);

            // All Docked button
            _allDockedRailBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateAllGridIcon(15), "All Docked Dashboard", 34, 8);
            _allDockedRailBtn.Margin = new Thickness(0, 4, 0, 4);
            _allDockedRailBtn.Click += (_, _) => ToggleRailTab("all");
            railStack.Children.Add(_allDockedRailBtn);

            railStack.Children.Add(CreateRailSeparator());

            // Installed module icons stack + drag-reorder drop indicator
            _railModulesPanel = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 2, 0, 2) };
            _railDropIndicator = new Border
            {
                Height = 2.5,
                CornerRadius = new CornerRadius(1.25),
                Margin = new Thickness(7, 1, 7, 1),
                Visibility = Visibility.Collapsed
            };
            _railDropIndicator.SetResourceReference(Border.BackgroundProperty, "BrushAccent");
            railStack.Children.Add(_railModulesPanel);

            // + Catalog & Updates button with optional update dot
            var catalogIconGrid = new Grid { Width = 24, Height = 24 };
            catalogIconGrid.Children.Add(UiHelpers.CreatePlusIcon(14));
            _catalogUpdateDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 1, 0),
                Visibility = Visibility.Collapsed
            };
            _catalogUpdateDot.SetResourceReference(Shape.FillProperty, "BrushAccent");
            catalogIconGrid.Children.Add(_catalogUpdateDot);

            _catalogRailBtn = UiHelpers.CreateFluentIconButton(catalogIconGrid, "Module Catalog & Updates", 34, 8);
            _catalogRailBtn.Margin = new Thickness(0, 2, 0, 4);
            _catalogRailBtn.Click += (_, _) => OpenCatalogPopover();
            railStack.Children.Add(_catalogRailBtn);

            railStack.Children.Add(CreateRailSeparator());

            // Utility icons: Pin, Gear, Hide
            _pinRailBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreatePinIcon(Topmost), "Always on Top", 32, 8);
            _pinRailBtn.Margin = new Thickness(0, 4, 0, 2);
            _pinRailBtn.Click += (_, _) => ToggleTopmost();
            railStack.Children.Add(_pinRailBtn);

            _settingsRailBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateGearIcon(15), "SnapDeck Settings", 32, 8);
            _settingsRailBtn.Margin = new Thickness(0, 2, 0, 2);
            _settingsRailBtn.Click += (_, _) => ToggleSettingsMode();
            railStack.Children.Add(_settingsRailBtn);

            var hideRailBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateHideIcon(13), "Hide SnapDeck to Tray (Ctrl+Alt+D)", 32, 8);
            hideRailBtn.Margin = new Thickness(0, 2, 0, 2);
            hideRailBtn.Click += (_, _) => HideToTray();
            railStack.Children.Add(hideRailBtn);

            _railBorder = new Border
            {
                Width = RailWidthDip,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                Effect = _railShadow,
                VerticalAlignment = VerticalAlignment.Top,
                Child = railStack
            };
            _railBorder.SetResourceReference(Border.BackgroundProperty, "BrushCardBg");
            _railBorder.SetResourceReference(Border.BorderBrushProperty, "BrushCardBorder");
            _railBorder.MouseLeftButtonDown += OnWindowDragSurfaceMouseDown;

            // 3. Optional Secondary Sidecar Drawer (300 DIP)
            _sideDrawerContent = new ContentControl { Focusable = false };
            _sideDrawerBorder = new Border
            {
                Width = SideDrawerWidthDip,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                Effect = _sideShadow,
                Padding = new Thickness(12),
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Child = _sideDrawerContent
            };
            _sideDrawerBorder.SetResourceReference(Border.BackgroundProperty, "BrushCardBg");
            _sideDrawerBorder.SetResourceReference(Border.BorderBrushProperty, "BrushCardBorder");

            // 4. Unified Dashboard Drawer (380 DIP default, anchored)
            _drawerContentGrid = new Grid();
            _drawerContentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            _drawerContentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body

            _drawerHeaderGrid = new Grid
            {
                Height = 44,
                Margin = new Thickness(14, 6, 10, 2),
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll
            };
            _drawerHeaderGrid.MouseLeftButtonDown += OnWindowDragSurfaceMouseDown;
            _drawerHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _drawerHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _drawerTitleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _drawerActionsStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_drawerTitleStack, 0);
            Grid.SetColumn(_drawerActionsStack, 1);
            _drawerHeaderGrid.Children.Add(_drawerTitleStack);
            _drawerHeaderGrid.Children.Add(_drawerActionsStack);

            Grid.SetRow(_drawerHeaderGrid, 0);
            _drawerContentGrid.Children.Add(_drawerHeaderGrid);

            _drawerBodyHost = new Grid { Margin = new Thickness(12, 2, 12, 12) };
            Grid.SetRow(_drawerBodyHost, 1);
            _drawerContentGrid.Children.Add(_drawerBodyHost);

            // Layer 20 Floating Popover + Scrim inside Drawer
            _drawerPopoverCard = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(12),
                Padding = new Thickness(12),
                VerticalAlignment = VerticalAlignment.Center,
                MaxHeight = 460
            };
            _drawerPopoverCard.SetResourceReference(Border.BackgroundProperty, "BrushPopoverBg");
            _drawerPopoverCard.SetResourceReference(Border.BorderBrushProperty, "BrushCardBorder");

            _drawerScrim = new Border
            {
                CornerRadius = new CornerRadius(14),
                Visibility = Visibility.Collapsed,
                Child = _drawerPopoverCard
            };
            _drawerScrim.SetResourceReference(Border.BackgroundProperty, "BrushScrimBg");
            _drawerScrim.MouseLeftButtonDown += (s, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, _drawerScrim))
                {
                    ClosePopover();
                    e.Handled = true;
                }
            };
            Panel.SetZIndex(_drawerScrim, 20);
            Grid.SetRowSpan(_drawerScrim, 2);
            _drawerContentGrid.Children.Add(_drawerScrim);

            // Layer 30 Non-Resizing Toast inside Drawer
            var toastPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _toastText = new TextBlock
            {
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 250
            };
            _toastText.SetResourceReference(TextBlock.ForegroundProperty, "BrushToastText");
            _toastActionBtn = UiHelpers.CreateFluentPillButton("Undo", isPrimary: false, height: 22, fontSize: 10.5);
            _toastActionBtn.Margin = new Thickness(8, 0, 0, 0);
            _toastActionBtn.Visibility = Visibility.Collapsed;
            _toastActionBtn.Click += (_, _) =>
            {
                var cb = _toastActionCallback;
                HideToast();
                cb?.Invoke();
            };
            toastPanel.Children.Add(_toastText);
            toastPanel.Children.Add(_toastActionBtn);

            _toastBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = Visibility.Collapsed,
                Child = toastPanel
            };
            _toastBorder.SetResourceReference(Border.BackgroundProperty, "BrushToastBg");
            Panel.SetZIndex(_toastBorder, 30);
            Grid.SetRowSpan(_toastBorder, 2);
            _drawerContentGrid.Children.Add(_toastBorder);

            // Inner-edge horizontal resize thumb & bottom vertical resize thumb
            _drawerResizeEdgeThumb = new Thumb
            {
                Width = 6,
                Cursor = Cursors.SizeWE,
                Opacity = 0.01,
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            _drawerResizeEdgeThumb.DragDelta += OnDrawerEdgeResizeDelta;
            _drawerResizeEdgeThumb.DragCompleted += (_, _) => SaveSettings();
            Panel.SetZIndex(_drawerResizeEdgeThumb, 25);
            Grid.SetRow(_drawerResizeEdgeThumb, 1);

            _drawerResizeBottomThumb = new Thumb
            {
                Height = 6,
                Cursor = Cursors.SizeNS,
                Opacity = 0.01,
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            _drawerResizeBottomThumb.DragDelta += OnDrawerBottomResizeDelta;
            _drawerResizeBottomThumb.DragCompleted += (_, _) => SaveSettings();
            _drawerResizeBottomThumb.MouseDoubleClick += (_, e) =>
            {
                e.Handled = true;
                _settings.DrawerCustomHeightDip = null;
                if (_drawerBorder != null)
                {
                    if (!_settingsOpen && !string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase))
                        _drawerBorder.Height = double.NaN;
                    else
                        _drawerBorder.Height = DefaultDrawerHeight;
                }
                SaveSettings();
                ShowToast("Drawer height reset to Auto-Fit");
            };
            Panel.SetZIndex(_drawerResizeBottomThumb, 25);
            Grid.SetRow(_drawerResizeBottomThumb, 1);

            _drawerContentGrid.Children.Add(_drawerResizeEdgeThumb);
            _drawerContentGrid.Children.Add(_drawerResizeBottomThumb);

            _drawerBorder = new Border
            {
                Width = Math.Clamp(_settings.DrawerWidthDip, MinDrawerWidth, MaxDrawerWidth),
                Height = _settings.DrawerCustomHeightDip ?? double.NaN,
                MinHeight = MinDrawerHeight,
                MaxHeight = MaxDrawerHeight,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                Effect = _drawerShadow,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Child = _drawerContentGrid
            };
            _drawerBorder.SetResourceReference(Border.BackgroundProperty, "BrushCardBg");
            _drawerBorder.SetResourceReference(Border.BorderBrushProperty, "BrushCardBorder");

            _rootGrid.Children.Add(_layoutStack);
            Content = _rootGrid;

            // Timers
            _peekCollapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _peekCollapseTimer.Tick += (_, _) =>
            {
                _peekCollapseTimer.Stop();
                if (_settings.EdgeAutoHidePeek && !IsDrawerVisible && !_isDraggingRail && !IsMouseOver)
                {
                    EnterPeekMode();
                }
            };

            _peekExpandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            _peekExpandTimer.Tick += (_, _) =>
            {
                _peekExpandTimer.Stop();
                ExitPeekMode();
            };

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2300) };
            _toastTimer.Tick += (_, _) => HideToast();

            // Wire Tray Events
            _tray.GetLoadedModules = () => _modules;
            _tray.GetTopmostState = () => Topmost;
            _tray.GetStartupState = () => SettingsManager.IsStartWithWindowsEnabled();
            _tray.ToggleShowRequested += () => Dispatcher.BeginInvoke(ToggleShowHideFromUser);
            _tray.OpenAllDockedRequested += () => Dispatcher.BeginInvoke(() => ShowAndOpenTab("all"));
            _tray.FocusModuleRequested += id => Dispatcher.BeginInvoke(() => FocusOrToggleModule(id, forceOpen: true));
            _tray.DockAllPopoutsRequested += () => Dispatcher.BeginInvoke(DockAllPopouts);
            _tray.CheckUpdatesRequested += () => Dispatcher.BeginInvoke(() => { EnsureShown(); OpenCatalogPopover(); });
            _tray.ToggleTopmostRequested += () => Dispatcher.BeginInvoke(ToggleTopmost);
            _tray.ToggleStartupRequested += () => Dispatcher.BeginInvoke(ToggleStartWithWindows);
            _tray.ResetLayoutRequested += () => Dispatcher.BeginInvoke(ResetLayoutAndPosition);
            _tray.ExitRequested += () => Dispatcher.BeginInvoke(QuitApplication);

            // Wire Hotkeys
            _hotkeys.DeckTogglePressed += () => Dispatcher.BeginInvoke(ToggleShowHideFromUser);
            _hotkeys.ModuleHotkeyPressed += id => Dispatcher.BeginInvoke(() => FocusOrToggleModule(id, forceOpen: false));

            // System theme listener
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

            // Window lifecycle hooks
            SourceInitialized += OnSourceInitialized;
            Loaded += OnWindowLoaded;
            PreviewKeyDown += OnMainWindowPreviewKeyDown;
            MouseLeave += (_, _) => SchedulePeekIfEligible();
            MouseEnter += (_, _) => _peekCollapseTimer.Stop();
            Deactivated += (_, _) =>
            {
                if (_settings.CollapseOnOutsideClick && IsDrawerVisible && !_catalogPopoverOpen)
                {
                    CollapseDrawer();
                }
                SchedulePeekIfEligible();
            };
            Closing += OnWindowClosing;

            UiHelpers.ApplyGlobalSlimScrollBarStyle(this);
            ApplyTheme(_isLightTheme);
            RebuildHorizontalOrder();
            DiscoverAndLoadAllModules();
            RebuildRailModuleButtons();
            SyncDrawerToState(initialLayout: true);
        }

        private bool IsRightPinned => !string.Equals(_settings.PinnedEdge, "Left", StringComparison.OrdinalIgnoreCase);
        private bool IsDrawerVisible => _drawerBorder.Visibility == Visibility.Visible;

        private static DropShadowEffect CreateShadow(bool isLight) => new DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 20,
            ShadowDepth = 5,
            Opacity = isLight ? ThemePalette.Light.ShadowOpacity : ThemePalette.Dark.ShadowOpacity
        };

        private void OnMainWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (_drawerScrim.Visibility == Visibility.Visible)
            {
                ClosePopover();
                e.Handled = true;
            }
            else if (_moduleSettingsOpen && !string.IsNullOrWhiteSpace(_settings.ActiveRailTab))
            {
                ToggleModuleSettings(_settings.ActiveRailTab);
                e.Handled = true;
            }
            else if (_settingsOpen)
            {
                ToggleSettingsMode();
                e.Handled = true;
            }
            else if (_secondarySideDrawerOpen)
            {
                CloseSecondarySideDrawer();
                e.Handled = true;
            }
            else if (IsDrawerVisible)
            {
                CollapseDrawer();
                e.Handled = true;
            }
        }

        private static Border CreateRailSeparator()
        {
            var sep = new Border
            {
                Height = 1,
                Margin = new Thickness(9, 4, 9, 4)
            };
            sep.SetResourceReference(Border.BackgroundProperty, "BrushSectionBorder");
            return sep;
        }

        #region Startup, Visibility & Anchored Positioning

        /// <summary>
        /// Pre-initializes Win32 HWND when starting hidden in tray so global hotkeys
        /// (Ctrl+Alt+D + module hotkeys) work immediately before the window is ever shown.
        /// </summary>
        public void StartHiddenInTray()
        {
            new WindowInteropHelper(this).EnsureHandle();
            InitializeHostServicesOnce();
            Hide();
            UpdateTrayTooltip();
        }

        private bool _hostServicesInitialized;

        private void InitializeHostServicesOnce()
        {
            if (_hostServicesInitialized) return;
            _hostServicesInitialized = true;
            _hotkeys.Attach(this);
            RefreshHotkeys();
            ApplyScaleForCurrentMonitor();
            RestoreSavedPopouts();
            CheckForStandaloneHandovers();
            UpdateTrayTooltip();
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            InitializeHostServicesOnce();
            RestoreRailAnchorPosition();
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            UpdateLayout();
            RestoreRailAnchorPosition();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RestoreRailAnchorPosition));
        }

        private void ApplyScaleForCurrentMonitor()
        {
            string monKey = UiHelpers.GetMonitorKey(this);
            int pct = _settings.MonitorScalePercent.TryGetValue(monKey, out int saved) ? Math.Clamp(saved, 85, 160) : 100;
            _uiScale = pct / 100.0;
            _rootGrid.LayoutTransform = new ScaleTransform(_uiScale, _uiScale);
            foreach (var m in _modules)
            {
                m.PopoutWindow?.SetUiScale(_uiScale);
            }
        }

        private void RebuildHorizontalOrder()
        {
            _layoutStack.Children.Clear();
            if (IsRightPinned)
            {
                _sideDrawerBorder.Margin = new Thickness(0, 0, DrawerGapDip, 0);
                _drawerBorder.Margin = new Thickness(0, 0, DrawerGapDip, 0);
                _drawerResizeEdgeThumb.HorizontalAlignment = HorizontalAlignment.Left;
                _layoutStack.Children.Add(_sideDrawerBorder);
                _layoutStack.Children.Add(_drawerBorder);
                _layoutStack.Children.Add(_railBorder);
                _layoutStack.Children.Add(_peekPill);
            }
            else
            {
                _drawerBorder.Margin = new Thickness(DrawerGapDip, 0, 0, 0);
                _sideDrawerBorder.Margin = new Thickness(DrawerGapDip, 0, 0, 0);
                _drawerResizeEdgeThumb.HorizontalAlignment = HorizontalAlignment.Right;
                _layoutStack.Children.Add(_peekPill);
                _layoutStack.Children.Add(_railBorder);
                _layoutStack.Children.Add(_drawerBorder);
                _layoutStack.Children.Add(_sideDrawerBorder);
            }
        }

        private double CalculateTotalWidthDip()
        {
            double w = ShadowPad * 2;
            if (_isPeeking)
            {
                w += PeekWidthDip;
            }
            else
            {
                w += RailWidthDip;
                if (IsDrawerVisible)
                    w += DrawerGapDip + _drawerBorder.Width;
                if (_secondarySideDrawerOpen && _sideDrawerBorder.Visibility == Visibility.Visible)
                    w += DrawerGapDip + SideDrawerWidthDip;
            }
            return w;
        }

        private void RestoreRailAnchorPosition()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            var mi = _settings.HasPixelPosition
                ? UiHelpers.GetMonitorInfoForPoint(_settings.RailAnchorLeftPx, _settings.RailAnchorTopPx)
                : UiHelpers.GetMonitorInfoForWindow(this);

            var dpi = UiHelpers.GetWindowDpi(this);
            double totalW = CalculateTotalWidthDip();
            int totalWPx = (int)Math.Round(totalW * _uiScale * dpi.DpiScaleX);
            if (hwnd != IntPtr.Zero && UiHelpers.GetWindowRect(hwnd, out var curRect) && curRect.Width > 30)
            {
                totalWPx = curRect.Width;
            }
            int padPx = (int)Math.Round(ShadowPad * _uiScale * dpi.DpiScaleX);
            int railWPx = (int)Math.Round(RailWidthDip * _uiScale * dpi.DpiScaleX);

            int winLeftPx;
            int winTopPx;

            if (_settings.HasPixelPosition)
            {
                int railRightPx = _settings.RailAnchorLeftPx + railWPx;
                if (IsRightPinned)
                    winLeftPx = railRightPx + padPx - totalWPx;
                else
                    winLeftPx = _settings.RailAnchorLeftPx - padPx;

                int minLeft = mi.rcWork.Left - padPx - (IsRightPinned ? 0 : 20);
                int maxLeft = Math.Max(minLeft, mi.rcWork.Right - railWPx - padPx);
                winLeftPx = Math.Clamp(winLeftPx, minLeft, maxLeft);

                int minTop = mi.rcWork.Top - padPx;
                int maxTop = Math.Max(minTop, mi.rcWork.Bottom - 160);
                winTopPx = Math.Clamp(_settings.RailAnchorTopPx - padPx, minTop, maxTop);
            }
            else
            {
                if (IsRightPinned)
                    winLeftPx = mi.rcWork.Right - totalWPx + padPx - 6;
                else
                    winLeftPx = mi.rcWork.Left - padPx + 6;

                winTopPx = mi.rcWork.Top + Math.Max(16, (mi.rcWork.Height - 620) / 3);
            }

            _isRestoringPosition = true;
            try
            {
                if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
                {
                    Left = winLeftPx / dpi.DpiScaleX;
                    Top = winTopPx / dpi.DpiScaleY;
                }
                UiHelpers.MoveWindowAtomicPx(this, winLeftPx, winTopPx);
            }
            finally
            {
                _isRestoringPosition = false;
            }
        }

        private void PersistRailAnchorFromCurrentRect()
        {
            if (_isRestoringPosition || !IsVisible) return;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !UiHelpers.GetWindowRect(hwnd, out var r) || r.Width < 30) return;

            var dpi = UiHelpers.GetWindowDpi(this);
            int padPx = (int)Math.Round(ShadowPad * _uiScale * dpi.DpiScaleX);
            int railWPx = (int)Math.Round(RailWidthDip * _uiScale * dpi.DpiScaleX);

            int railLeftPx = IsRightPinned
                ? (r.Right - padPx - (_isPeeking ? (int)Math.Round(PeekWidthDip * _uiScale * dpi.DpiScaleX) : railWPx))
                : (r.Left + padPx);

            _settings.RailAnchorLeftPx = railLeftPx;
            _settings.RailAnchorTopPx = r.Top + padPx;
            _settings.HasPixelPosition = true;
        }

        /// <summary>
        /// Anchored Horizontal Expansion / Collapse invariant: keeps the Pinned Edge Rail at the
        /// exact same screen pixel X when opening, closing, or resizing the Unified Drawer or Sidecar.
        /// </summary>
        private void ExecuteWithZeroRailShift(Action layoutMutation)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            UiHelpers.RECT rectBefore = default;
            bool hasRect = hwnd != IntPtr.Zero && UiHelpers.GetWindowRect(hwnd, out rectBefore);
            double scaledBeforeDip = CalculateTotalWidthDip() * _uiScale;

            layoutMutation();
            UpdateLayout();

            if (!hasRect || !IsRightPinned) return;

            double scaledAfterDip = CalculateTotalWidthDip() * _uiScale;
            double deltaDip = scaledAfterDip - scaledBeforeDip;
            if (Math.Abs(deltaDip) < 0.01) return;

            var dpi = UiHelpers.GetWindowDpi(this);
            int deltaPx = (int)Math.Round(deltaDip * dpi.DpiScaleX);
            int newLeftPx;
            if (deltaPx > 0)
            {
                var mi = UiHelpers.GetMonitorInfoForWindow(this);
                int padPx = (int)Math.Round(ShadowPad * _uiScale * dpi.DpiScaleX);
                int minLeft = mi.rcWork.Left - padPx;
                newLeftPx = Math.Max(minLeft, rectBefore.Left - deltaPx);
                _appliedDrawerLeftShiftPx += (rectBefore.Left - newLeftPx);
            }
            else
            {
                int restore = Math.Min(-deltaPx, _appliedDrawerLeftShiftPx > 0 ? _appliedDrawerLeftShiftPx : -deltaPx);
                newLeftPx = rectBefore.Left + restore;
                _appliedDrawerLeftShiftPx = Math.Max(0, _appliedDrawerLeftShiftPx - restore);
            }

            UiHelpers.MoveWindowAtomicPx(this, newLeftPx, rectBefore.Top);
        }

        public void ShowFromExternalSignal()
        {
            EnsureShown();
            ExitPeekMode();
            Activate();
        }

        private void EnsureShown()
        {
            if (!IsVisible)
            {
                Show();
                UpdateLayout();
                RestoreRailAnchorPosition();
                _settings.LastWindowVisible = true;
                SaveSettings();
            }
            ExitPeekMode();
            Activate();
        }

        private void HideToTray()
        {
            if (_isPeeking) ExitPeekMode();
            PersistRailAnchorFromCurrentRect();
            Hide();
            _settings.LastWindowVisible = false;
            SaveSettings();
        }

        private void ToggleShowHideFromUser()
        {
            if (!IsVisible)
            {
                EnsureShown();
            }
            else if (_isPeeking)
            {
                ExitPeekMode();
                Activate();
            }
            else
            {
                HideToTray();
            }
        }

        private void SchedulePeekIfEligible()
        {
            if (_settings.EdgeAutoHidePeek && IsVisible && !IsDrawerVisible && !_isPeeking && !_isDraggingRail)
            {
                _peekCollapseTimer.Stop();
                _peekCollapseTimer.Start();
            }
        }

        private void EnterPeekMode()
        {
            if (_isPeeking || IsDrawerVisible) return;
            ExecuteWithZeroRailShift(() =>
            {
                _isPeeking = true;
                _railBorder.Visibility = Visibility.Collapsed;
                _peekPill.Visibility = Visibility.Visible;
            });
        }

        private void ExitPeekMode()
        {
            _peekCollapseTimer.Stop();
            _peekExpandTimer.Stop();
            if (!_isPeeking) return;
            ExecuteWithZeroRailShift(() =>
            {
                _isPeeking = false;
                _peekPill.Visibility = Visibility.Collapsed;
                _railBorder.Visibility = Visibility.Visible;
            });
        }

        #endregion

        #region Module Loading, Pop-Out / Dock-Back & Handover

        private void DiscoverAndLoadAllModules()
        {
            var dllPaths = ModuleLoader.DiscoverModuleDlls(SettingsManager.ActiveModulesDir);
            var loadedById = new Dictionary<string, LoadedModuleInstance>(StringComparer.OrdinalIgnoreCase);

            foreach (string dll in dllPaths)
            {
                var inst = LoadSingleModuleInternal(dll);
                loadedById[inst.Id] = inst;
            }

            // Order according to settings.Modules, then append newly discovered modules
            _modules.Clear();
            foreach (var entry in _settings.Modules)
            {
                if (loadedById.TryGetValue(entry.Id, out var inst))
                {
                    _modules.Add(inst);
                    loadedById.Remove(entry.Id);
                }
            }
            foreach (var extra in loadedById.Values)
            {
                _modules.Add(extra);
                SettingsManager.GetOrCreateModuleEntry(_settings, extra.Id);
            }
        }

        private LoadedModuleInstance LoadSingleModuleInternal(string dllPath)
        {
            var instance = ModuleLoader.LoadModule(
                dllPath,
                _settings.RequireSignedModules,
                modId => new SnapHostContextImpl(
                    getDataDir: () => ResolveModuleDataDir(modId),
                    getIsLight: () => _isLightTheme,
                    showToast: (msg, label, cb, ms) => Dispatcher.BeginInvoke(() => ShowModuleToast(modId, msg, label, cb, ms)),
                    toggleSideDrawer: () => Dispatcher.BeginInvoke(() => ToggleModuleSideDrawer(modId)),
                    toggleSettings: () => Dispatcher.BeginInvoke(() => ToggleModuleSettings(modId))),
                ResolveModuleDataDir,
                onBadgeChanged: (modId, badge) =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var target = _modules.FirstOrDefault(m => string.Equals(m.Id, modId, StringComparison.OrdinalIgnoreCase));
                        if (target != null)
                        {
                            target.Badge = badge ?? new WidgetBadgeState();
                            OnModuleBadgeUpdated(target);
                        }
                    });
                });

            return instance;
        }

        private string ResolveModuleDataDir(string moduleId)
        {
            var entry = SettingsManager.GetOrCreateModuleEntry(_settings, moduleId);
            if (!string.IsNullOrWhiteSpace(entry.DataDir) && Directory.Exists(entry.DataDir))
                return entry.DataDir;
            return SettingsManager.ActiveDataDir;
        }

        private void ReloadOrAddModuleDll(string dllPath)
        {
            // Unload existing instance with same DLL path or ID
            var newInst = LoadSingleModuleInternal(dllPath);
            int idx = _modules.FindIndex(m =>
                string.Equals(m.Id, newInst.Id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.DllPath, dllPath, StringComparison.OrdinalIgnoreCase));

            bool wasPoppedOut = false;
            if (idx >= 0)
            {
                var old = _modules[idx];
                wasPoppedOut = old.IsPoppedOut;
                old.Dispose();
                _modules[idx] = newInst;
            }
            else
            {
                _modules.Add(newInst);
                SettingsManager.GetOrCreateModuleEntry(_settings, newInst.Id);
            }

            SaveSettings();
            RefreshHotkeys();
            RebuildRailModuleButtons();

            if (wasPoppedOut && newInst.LoadStatus == ModuleLoadStatus.Loaded)
                PopOutModule(newInst);
            else
                SyncDrawerToState(initialLayout: false);

            UpdateTrayTooltip();
        }

        private void RemoveModule(LoadedModuleInstance mod)
        {
            bool wasActive = string.Equals(_settings.ActiveRailTab, mod.Id, StringComparison.OrdinalIgnoreCase);
            mod.Dispose();
            _modules.Remove(mod);
            _settings.Modules.RemoveAll(e => string.Equals(e.Id, mod.Id, StringComparison.OrdinalIgnoreCase));

            try
            {
                if (!string.IsNullOrWhiteSpace(mod.DllPath) && File.Exists(mod.DllPath))
                    File.Delete(mod.DllPath);
            }
            catch { }

            if (wasActive) _settings.ActiveRailTab = "all";
            SaveSettings();
            RefreshHotkeys();
            RebuildRailModuleButtons();
            SyncDrawerToState(initialLayout: false);
            UpdateTrayTooltip();
            ShowToast($"Removed {mod.DisplayName}");
        }

        private void RestoreSavedPopouts()
        {
            foreach (var mod in _modules)
            {
                var entry = SettingsManager.GetOrCreateModuleEntry(_settings, mod.Id);
                if (entry.IsPoppedOut && mod.LoadStatus == ModuleLoadStatus.Loaded)
                {
                    PopOutModule(mod, save: false);
                }
            }
            RebuildRailModuleButtons();
        }

        public void PopOutModule(LoadedModuleInstance mod, bool save = true)
        {
            if (mod.LoadStatus != ModuleLoadStatus.Loaded || mod.MainView == null) return;
            if (mod.PopoutWindow != null)
            {
                mod.PopoutWindow.Activate();
                return;
            }

            if (_secondarySideDrawerOpen && string.Equals(_settings.ActiveRailTab, mod.Id, StringComparison.OrdinalIgnoreCase))
            {
                CloseSecondarySideDrawer();
            }

            var entry = SettingsManager.GetOrCreateModuleEntry(_settings, mod.Id);
            entry.IsPoppedOut = true;

            UiHelpers.DetachFromParent(mod.MainView);
            UiHelpers.DetachFromParent(mod.SideDrawerView);
            UiHelpers.DetachFromParent(mod.SettingsView);

            var win = new PopoutHostWindow(
                mod,
                entry,
                _isLightTheme,
                _uiScale,
                onDockRequested: OnPopoutWindowDockedBack,
                onSettingsChanged: SaveSettings);

            mod.PopoutWindow = win;
            win.Show();

            // Spec §3.3 (SD-11): auto-switch active single tab to next docked module or collapse
            if (string.Equals(_settings.ActiveRailTab, mod.Id, StringComparison.OrdinalIgnoreCase))
            {
                var nextDocked = _modules.FirstOrDefault(m =>
                    m.LoadStatus == ModuleLoadStatus.Loaded && !m.IsPoppedOut &&
                    !string.Equals(m.Id, mod.Id, StringComparison.OrdinalIgnoreCase));
                _moduleSettingsOpen = false;
                _settings.ActiveRailTab = nextDocked?.Id;
            }

            if (save) SaveSettings();
            RebuildRailModuleButtons();
            SyncDrawerToState(initialLayout: false);
            UpdateTrayTooltip();
        }

        private void OnPopoutWindowDockedBack(LoadedModuleInstance mod)
        {
            mod.PopoutWindow = null;
            var entry = SettingsManager.GetOrCreateModuleEntry(_settings, mod.Id);
            entry.IsPoppedOut = false;

            if (!_isShuttingDown)
            {
                SaveSettings();
                RebuildRailModuleButtons();
                if (!IsDrawerVisible)
                {
                    _settings.ActiveRailTab = mod.Id;
                }
                SyncDrawerToState(initialLayout: false);
                UpdateTrayTooltip();
            }
        }

        private void DockAllPopouts()
        {
            foreach (var mod in _modules.ToList())
            {
                mod.PopoutWindow?.DockBack();
            }
        }

        private void CheckForStandaloneHandovers()
        {
            _pendingHandovers.Clear();
            foreach (var mod in _modules)
            {
                var catItem = _catalog.Modules.FirstOrDefault(c =>
                    string.Equals(c.Id, mod.Id, StringComparison.OrdinalIgnoreCase));
                if (catItem != null && ModuleLoader.IsStandaloneRunning(catItem.StandaloneMutex))
                {
                    string? procDir = ModuleLoader.TryFindRunningProcessDirectory(catItem.StandaloneRunName);
                    _pendingHandovers.Add((catItem, procDir));
                }
            }

            if (_pendingHandovers.Count > 0)
            {
                _pendingHandoverIndex = 0;
                ShowNextHandoverPopover();
            }
        }

        private void ShowNextHandoverPopover()
        {
            if (_pendingHandoverIndex < 0 || _pendingHandoverIndex >= _pendingHandovers.Count)
            {
                ClosePopover();
                return;
            }

            var (item, procDir) = _pendingHandovers[_pendingHandoverIndex];
            if (!IsDrawerVisible)
            {
                _settings.ActiveRailTab = "all";
                SyncDrawerToState(initialLayout: false);
            }

            var stack = new StackPanel();
            var title = new TextBlock
            {
                Text = $"{item.DisplayName} is running standalone",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            stack.Children.Add(title);

            var desc = new TextBlock
            {
                Text = $"Move {item.DisplayName} into SnapDeck? SnapDeck will link its existing settings folder"
                     + (string.IsNullOrWhiteSpace(procDir) ? "" : $" ({procDir})")
                     + ", close the standalone window gracefully, and disable its duplicate Windows startup entry.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            stack.Children.Add(desc);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var keepBtn = UiHelpers.CreateFluentPillButton("Keep Standalone", isPrimary: false);
            keepBtn.Margin = new Thickness(0, 0, 8, 0);
            keepBtn.Click += (_, _) =>
            {
                _pendingHandoverIndex++;
                ShowNextHandoverPopover();
            };

            var moveBtn = UiHelpers.CreateFluentPillButton("Move into SnapDeck", isPrimary: true);
            moveBtn.Click += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(procDir) && Directory.Exists(procDir))
                {
                    var entry = SettingsManager.GetOrCreateModuleEntry(_settings, item.Id);
                    entry.DataDir = procDir;
                    SaveSettings();
                }

                bool signaled = ModuleLoader.TryRequestStandaloneGracefulExit(item.StandaloneExitEvent, item.StandaloneRunName);
                var existing = _modules.FirstOrDefault(m => string.Equals(m.Id, item.Id, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    ReloadOrAddModuleDll(existing.DllPath);
                }

                ShowToast(signaled
                    ? $"{item.DisplayName} moved into SnapDeck"
                    : $"Linked {item.DisplayName} — close standalone app if still open");
                _pendingHandoverIndex++;
                ShowNextHandoverPopover();
            };

            btnRow.Children.Add(keepBtn);
            btnRow.Children.Add(moveBtn);
            stack.Children.Add(btnRow);

            OpenCustomPopover(stack);
        }

        #endregion

        #region Rail & Drawer Navigation

        private void RebuildRailModuleButtons()
        {
            _railModulesPanel.Children.Clear();
            _railModuleControls.Clear();
            foreach (var mod in _modules)
            {
                bool isSelected = !_settingsOpen && IsDrawerVisible &&
                                  string.Equals(_settings.ActiveRailTab, mod.Id, StringComparison.OrdinalIgnoreCase);

                var grid = new Grid { Width = 34, Height = 34 };

                // Spec §2.1 (SD-14): crisp 3x18 screen-edge active accent indicator bar
                if (isSelected)
                {
                    var activeBar = new Border
                    {
                        Width = 3,
                        Height = 18,
                        CornerRadius = new CornerRadius(1.5),
                        HorizontalAlignment = IsRightPinned ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    activeBar.SetResourceReference(Border.BackgroundProperty, "BrushAccent");
                    grid.Children.Add(activeBar);
                }

                var icon = UiHelpers.CreateModuleIconVisual(mod, 20);
                if (icon is FrameworkElement fe)
                {
                    fe.HorizontalAlignment = HorizontalAlignment.Center;
                    fe.VerticalAlignment = VerticalAlignment.Center;
                }
                grid.Children.Add(icon);

                // Live status micro-dot (7x7 bottom-right)
                var dot = new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 3, 3)
                };
                ApplyRailStatusDotVisual(dot, mod);
                grid.Children.Add(dot);

                // Subtle ↗ badge when popped out
                if (mod.IsPoppedOut)
                {
                    var popBadge = new TextBlock
                    {
                        Text = "↗",
                        FontSize = 8.5,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(0, 1, 2, 0)
                    };
                    popBadge.SetResourceReference(TextBlock.ForegroundProperty, "BrushAccent");
                    grid.Children.Add(popBadge);
                }

                var btn = UiHelpers.CreateFluentIconButton(grid, FormatModuleRailTooltip(mod), 34, 8);
                btn.Margin = new Thickness(0, 2, 0, 2);
                btn.Tag = mod.Id;

                if (isSelected)
                {
                    btn.SetResourceReference(Control.BackgroundProperty, "BrushAccentBg");
                }

                var capturedMod = mod;
                btn.Click += (_, _) =>
                {
                    if (_suppressNextRailClick)
                    {
                        _suppressNextRailClick = false;
                        return;
                    }
                    FocusOrToggleModule(capturedMod.Id, forceOpen: false);
                };
                btn.PreviewMouseLeftButtonDown += (s, e) => OnRailModulePreviewMouseDown(capturedMod, btn, e);
                btn.PreviewMouseMove += (_, e) => OnRailModulePreviewMouseMove(e);
                btn.PreviewMouseLeftButtonUp += (_, e) => OnRailModulePreviewMouseUp(e);
                btn.ContextMenu = BuildModuleContextMenu(capturedMod);
                _railModulesPanel.Children.Add(btn);
                _railModuleControls[mod.Id] = (dot, btn);
            }

            // Update active highlights on All Docked & Settings buttons
            bool allSelected = !_settingsOpen && IsDrawerVisible &&
                               string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase);
            _allDockedRailBtn.Background = allSelected
                ? (Brush)FindResource("BrushAccentBg")
                : Brushes.Transparent;

            _settingsRailBtn.Background = _settingsOpen && IsDrawerVisible
                ? (Brush)FindResource("BrushAccentBg")
                : Brushes.Transparent;

            _catalogUpdateDot.Visibility = _hasPendingCatalogUpdate ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string FormatModuleRailTooltip(LoadedModuleInstance mod)
        {
            string tip = mod.DisplayName;
            if (!string.IsNullOrWhiteSpace(mod.DefaultHotkey)) tip += $" ({mod.DefaultHotkey})";
            if (mod.IsPoppedOut) tip += " • Popped Out";
            if (!string.IsNullOrWhiteSpace(mod.Badge.Tooltip)) tip += $"\n{mod.Badge.Tooltip}";
            return tip;
        }

        private static void ApplyRailStatusDotVisual(Ellipse dot, LoadedModuleInstance mod)
        {
            dot.Visibility = mod.Badge.Severity == WidgetBadgeSeverity.None && mod.LoadStatus == ModuleLoadStatus.Loaded
                ? Visibility.Collapsed
                : Visibility.Visible;

            if (mod.LoadStatus != ModuleLoadStatus.Loaded || mod.Badge.Severity == WidgetBadgeSeverity.Error)
                dot.SetResourceReference(Shape.FillProperty, "BrushError");
            else if (mod.Badge.Severity == WidgetBadgeSeverity.Warning)
                dot.SetResourceReference(Shape.FillProperty, "BrushWarning");
            else
                dot.SetResourceReference(Shape.FillProperty, "BrushSuccess");
        }

        private ContextMenu BuildModuleContextMenu(LoadedModuleInstance mod)
        {
            var cm = new ContextMenu();

            var openItem = new MenuItem { Header = $"Open {mod.DisplayName} Docked" };
            openItem.Click += (_, _) => ShowAndOpenTab(mod.Id);
            cm.Items.Add(openItem);

            var popItem = new MenuItem { Header = mod.IsPoppedOut ? "↙ Dock Back into SnapDeck" : "↗ Pop Out to Floating Window" };
            popItem.Click += (_, _) =>
            {
                if (mod.IsPoppedOut) mod.PopoutWindow?.DockBack();
                else PopOutModule(mod);
            };
            cm.Items.Add(popItem);

            if (mod.Module != null)
            {
                var setItem = new MenuItem { Header = $"{mod.DisplayName} Settings" };
                setItem.Click += (_, _) =>
                {
                    ShowAndOpenTab(mod.Id);
                    _moduleSettingsOpen = true;
                    SyncDrawerToState(initialLayout: false);
                };
                cm.Items.Add(setItem);
            }

            cm.Items.Add(new Separator());

            var upItem = new MenuItem { Header = "Move Up on Rail" };
            upItem.Click += (_, _) => MoveModuleOrder(mod, -1);
            cm.Items.Add(upItem);

            var downItem = new MenuItem { Header = "Move Down on Rail" };
            downItem.Click += (_, _) => MoveModuleOrder(mod, +1);
            cm.Items.Add(downItem);

            var sortItem = new MenuItem { Header = "Sort Apps A–Z" };
            sortItem.Click += (_, _) => SortModulesAlphabetically();
            cm.Items.Add(sortItem);

            cm.Items.Add(new Separator());

            var removeItem = new MenuItem { Header = "Remove Module" };
            removeItem.Click += (_, _) => RemoveModule(mod);
            cm.Items.Add(removeItem);

            return cm;
        }

        private void OnRailModulePreviewMouseDown(LoadedModuleInstance mod, Button btn, MouseButtonEventArgs e)
        {
            if (_modules.Count < 2 || e.LeftButton != MouseButtonState.Pressed) return;
            _railReorderMod = mod;
            _railReorderSourceBtn = btn;
            _railReorderStartPt = e.GetPosition(_railModulesPanel);
            _railReorderDragging = false;
            _railReorderTargetIndex = -1;
        }

        private void OnRailModulePreviewMouseMove(MouseEventArgs e)
        {
            if (_railReorderMod == null || _railReorderSourceBtn == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                CancelRailReorder();
                return;
            }

            Point pos = e.GetPosition(_railModulesPanel);
            if (!_railReorderDragging)
            {
                if (Math.Abs(pos.Y - _railReorderStartPt.Y) < 6.0) return;
                _railReorderDragging = true;
                _suppressNextRailClick = true;
                _railReorderSourceBtn.Opacity = 0.5;
                _railReorderSourceBtn.CaptureMouse();
            }

            // Determine insertion index based on vertical position within _railModulesPanel
            int btnCount = _modules.Count;
            int targetIdx = btnCount;
            int visualSlot = 0;
            foreach (UIElement child in _railModulesPanel.Children)
            {
                if (ReferenceEquals(child, _railDropIndicator)) continue;
                if (child is FrameworkElement fe)
                {
                    Point topLeft = fe.TranslatePoint(new Point(0, 0), _railModulesPanel);
                    double midY = topLeft.Y + fe.ActualHeight / 2.0;
                    if (pos.Y < midY)
                    {
                        targetIdx = visualSlot;
                        break;
                    }
                }
                visualSlot++;
            }

            if (targetIdx != _railReorderTargetIndex)
            {
                _railReorderTargetIndex = targetIdx;
                _railModulesPanel.Children.Remove(_railDropIndicator);
                int clamped = Math.Clamp(targetIdx, 0, _railModulesPanel.Children.Count);
                _railDropIndicator.Visibility = Visibility.Visible;
                _railModulesPanel.Children.Insert(clamped, _railDropIndicator);
            }
        }

        private void OnRailModulePreviewMouseUp(MouseButtonEventArgs e)
        {
            if (_railReorderMod == null) return;
            var mod = _railReorderMod;
            bool wasDragging = _railReorderDragging;
            int targetIdx = _railReorderTargetIndex;
            CancelRailReorder();

            if (wasDragging)
            {
                _suppressNextRailClick = false;
                e.Handled = true;
                if (targetIdx >= 0)
                    ReorderModuleToIndex(mod, targetIdx);
            }
        }

        private void CancelRailReorder()
        {
            if (_railReorderSourceBtn != null)
            {
                _railReorderSourceBtn.Opacity = 1.0;
                // Only release capture if our reorder drag actually started; never steal ButtonBase's own click capture!
                if (_railReorderDragging && _railReorderSourceBtn.IsMouseCaptured)
                    _railReorderSourceBtn.ReleaseMouseCapture();
            }
            _railModulesPanel.Children.Remove(_railDropIndicator);
            _railDropIndicator.Visibility = Visibility.Collapsed;
            _railReorderMod = null;
            _railReorderSourceBtn = null;
            _railReorderDragging = false;
            _railReorderTargetIndex = -1;
        }

        private void ReorderModuleToIndex(LoadedModuleInstance mod, int insertSlotIndex)
        {
            int curIdx = _modules.IndexOf(mod);
            if (curIdx < 0) return;
            int dest = insertSlotIndex > curIdx ? insertSlotIndex - 1 : insertSlotIndex;
            dest = Math.Clamp(dest, 0, _modules.Count - 1);
            if (dest == curIdx) return;

            _modules.RemoveAt(curIdx);
            _modules.Insert(dest, mod);
            PersistModuleOrderAndRefresh();
        }

        private void MoveModuleOrder(LoadedModuleInstance mod, int delta)
        {
            int idx = _modules.IndexOf(mod);
            int target = idx + delta;
            if (idx < 0 || target < 0 || target >= _modules.Count) return;

            _modules.RemoveAt(idx);
            _modules.Insert(target, mod);
            PersistModuleOrderAndRefresh();
        }

        private void SortModulesAlphabetically()
        {
            if (_modules.Count < 2) return;
            _modules.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            PersistModuleOrderAndRefresh();
            ShowToast("Apps sorted A–Z");
        }

        private void PersistModuleOrderAndRefresh()
        {
            var orderedEntries = new List<ModuleEntry>();
            foreach (var m in _modules)
                orderedEntries.Add(SettingsManager.GetOrCreateModuleEntry(_settings, m.Id));
            _settings.Modules = orderedEntries;
            SaveSettings();
            RebuildRailModuleButtons();
            if (_settingsOpen || (IsDrawerVisible && string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase)))
                SyncDrawerToState(initialLayout: false);
        }

        private void ShowAndOpenTab(string tabId)
        {
            EnsureShown();
            _settingsOpen = false;
            _moduleSettingsOpen = false;
            _settings.ActiveRailTab = tabId;
            SaveSettings();
            SyncDrawerToState(initialLayout: false);
        }

        private void ToggleRailTab(string tabId)
        {
            EnsureShown();
            if (!_settingsOpen && IsDrawerVisible &&
                string.Equals(_settings.ActiveRailTab, tabId, StringComparison.OrdinalIgnoreCase))
            {
                CollapseDrawer();
            }
            else
            {
                _settingsOpen = false;
                _moduleSettingsOpen = false;
                _settings.ActiveRailTab = tabId;
                SaveSettings();
                SyncDrawerToState(initialLayout: false);
            }
        }

        private void FocusOrToggleModule(string moduleId, bool forceOpen)
        {
            var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (mod == null) return;

            if (mod.IsPoppedOut && mod.PopoutWindow != null)
            {
                if (!forceOpen && mod.PopoutWindow.IsVisible && mod.PopoutWindow.IsActive)
                {
                    mod.PopoutWindow.Hide();
                }
                else
                {
                    mod.PopoutWindow.Show();
                    mod.PopoutWindow.Activate();
                }
                return;
            }

            if (forceOpen) ShowAndOpenTab(mod.Id);
            else ToggleRailTab(mod.Id);
        }

        private void ToggleSettingsMode()
        {
            EnsureShown();
            if (_settingsOpen && IsDrawerVisible)
            {
                _settingsOpen = false;
                if (string.IsNullOrWhiteSpace(_settings.ActiveRailTab))
                    CollapseDrawer();
                else
                    SyncDrawerToState(initialLayout: false);
            }
            else
            {
                // Locked-height invariant: snapshot active drawer height before entering Settings
                if (IsDrawerVisible && _drawerBorder.ActualHeight >= MinDrawerHeight)
                    _lockedSettingsHeightDip = _drawerBorder.ActualHeight;
                else
                    _lockedSettingsHeightDip = _settings.DrawerCustomHeightDip ?? DefaultDrawerHeight;

                _settingsOpen = true;
                _moduleSettingsOpen = false;
                CloseSecondarySideDrawer();
                SyncDrawerToState(initialLayout: false);
            }
        }

        private void CollapseDrawer()
        {
            ClosePopover();
            CloseSecondarySideDrawer();
            _settingsOpen = false;
            _moduleSettingsOpen = false;
            _settings.ActiveRailTab = null;
            SaveSettings();
            SyncDrawerToState(initialLayout: false);
        }

        private void SyncDrawerToState(bool initialLayout)
        {
            bool shouldOpen = _settingsOpen || !string.IsNullOrWhiteSpace(_settings.ActiveRailTab);

            Action mutate = () =>
            {
                if (!shouldOpen)
                {
                    DetachAllHostedViewsFromDrawer();
                    _drawerBorder.Visibility = Visibility.Collapsed;
                    _sideDrawerBorder.Visibility = Visibility.Collapsed;
                    _secondarySideDrawerOpen = false;
                }
                else
                {
                    _drawerBorder.Visibility = Visibility.Visible;
                    if (_settingsOpen)
                    {
                        _drawerBorder.Height = _lockedSettingsHeightDip;
                        RenderDeckSettingsView();
                    }
                    else
                    {
                        if (string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase))
                        {
                            _drawerBorder.Height = _settings.DrawerCustomHeightDip ?? DefaultDrawerHeight;
                            CloseSecondarySideDrawerInternal();
                            RenderAllDockedView();
                        }
                        else
                        {
                            var mod = _modules.FirstOrDefault(m =>
                                string.Equals(m.Id, _settings.ActiveRailTab, StringComparison.OrdinalIgnoreCase));
                            if (mod == null)
                            {
                                _settings.ActiveRailTab = "all";
                                _drawerBorder.Height = _settings.DrawerCustomHeightDip ?? DefaultDrawerHeight;
                                RenderAllDockedView();
                            }
                            else
                            {
                                _drawerBorder.Height = _settings.DrawerCustomHeightDip ?? double.NaN;
                                RenderSingleModuleView(mod);
                            }
                        }
                    }
                }
            };

            if (initialLayout)
            {
                mutate();
            }
            else
            {
                ExecuteWithZeroRailShift(mutate);
            }

            RebuildRailModuleButtons();
        }

        private void DetachAllHostedViewsFromDrawer(bool preserveOpenSidecar = false)
        {
            foreach (var m in _modules)
            {
                if (!m.IsPoppedOut)
                {
                    UiHelpers.DetachFromParent(m.MainView);
                    UiHelpers.DetachFromParent(m.SettingsView);
                    if (!preserveOpenSidecar)
                        UiHelpers.DetachFromParent(m.SideDrawerView);
                }
            }
            _drawerBodyHost.Children.Clear();
            _allDockedCardPills.Clear();
            _activeHeaderPillBorder = null;
            _activeHeaderPillText = null;
            _activeHeaderPillModId = null;
            if (!preserveOpenSidecar)
            {
                _sideDrawerContent.Content = null;
                _sideDrawerBorder.Visibility = Visibility.Collapsed;
                _secondarySideDrawerOpen = false;
            }
        }

        #endregion

        #region Drawer Views (Single Module, All Docked, Locked-Height Settings)

        private void RenderSingleModuleView(LoadedModuleInstance mod)
        {
            bool keepSidecar = _secondarySideDrawerOpen &&
                               !mod.IsPoppedOut &&
                               ReferenceEquals(_sideDrawerContent.Content, mod.SideDrawerView) &&
                               mod.SideDrawerView != null;
            DetachAllHostedViewsFromDrawer(preserveOpenSidecar: keepSidecar);
            _drawerTitleStack.Children.Clear();
            _drawerActionsStack.Children.Clear();

            var icon = UiHelpers.CreateModuleIconVisual(mod, 19);
            if (icon is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 8, 0);
            _drawerTitleStack.Children.Add(icon);

            var title = new TextBlock
            {
                Text = mod.DisplayName,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            _drawerTitleStack.Children.Add(title);

            // Always mount a live header pill element so OnModuleBadgeUpdated updates in-place (SD-01 / SD-05)
            var (pillBorder, pillText) = CreateLivePillBadge(mod);
            _activeHeaderPillBorder = pillBorder;
            _activeHeaderPillText = pillText;
            _activeHeaderPillModId = mod.Id;
            _drawerTitleStack.Children.Add(pillBorder);

            if (mod.LoadStatus == ModuleLoadStatus.Loaded && !mod.IsPoppedOut && mod.SupportsSideDrawer)
            {
                var sideBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateSideDrawerIcon(), "Toggle side panel");
                sideBtn.Click += (_, _) => ToggleModuleSideDrawer(mod.Id);
                _drawerActionsStack.Children.Add(sideBtn);
            }

            if (mod.LoadStatus == ModuleLoadStatus.Loaded)
            {
                if (mod.IsPoppedOut)
                {
                    var dockBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateDockBackIcon(), "Dock back into SnapDeck");
                    dockBtn.Click += (_, _) => mod.PopoutWindow?.DockBack();
                    _drawerActionsStack.Children.Add(dockBtn);
                }
                else
                {
                    var popBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreatePopoutIcon(), "Pop out to independent window");
                    popBtn.Click += (_, _) => PopOutModule(mod);
                    _drawerActionsStack.Children.Add(popBtn);
                }
            }

            if (mod.Module != null && !mod.IsPoppedOut)
            {
                var modSetBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateGearIcon(), $"{mod.DisplayName} Settings");
                if (_moduleSettingsOpen) modSetBtn.SetResourceReference(Control.BackgroundProperty, "BrushAccentBg");
                modSetBtn.Click += (_, _) => ToggleModuleSettings(mod.Id);
                _drawerActionsStack.Children.Add(modSetBtn);
            }

            var collapseBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateCloseIcon(), "Collapse Drawer");
            collapseBtn.Click += (_, _) => CollapseDrawer();
            _drawerActionsStack.Children.Add(collapseBtn);

            if (mod.LoadStatus != ModuleLoadStatus.Loaded)
            {
                _drawerBodyHost.Children.Add(CreateFaultedModuleCard(mod));
                return;
            }

            if (mod.IsPoppedOut)
            {
                _drawerBodyHost.Children.Add(CreatePoppedOutPlaceholder(mod));
                return;
            }

            if (_moduleSettingsOpen)
            {
                var setView = mod.EnsureSettingsView();
                if (setView != null)
                {
                    var sv = UiHelpers.CreateSlimScrollViewer();
                    UiHelpers.DetachFromParent(setView);
                    sv.Content = setView;
                    _drawerBodyHost.Children.Add(sv);
                    return;
                }
            }

            if (mod.MainView != null)
            {
                UiHelpers.DetachFromParent(mod.MainView);
                _drawerBodyHost.Children.Add(mod.MainView);
            }
        }

        private void RenderAllDockedView()
        {
            DetachAllHostedViewsFromDrawer();
            _drawerTitleStack.Children.Clear();
            _drawerActionsStack.Children.Clear();

            var appPng = UiHelpers.LoadEmbeddedPng("SnapDeck.assets.snapdeck.png");
            if (appPng != null)
            {
                _drawerTitleStack.Children.Add(new Image
                {
                    Source = appPng,
                    Width = 19,
                    Height = 19,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            var title = new TextBlock
            {
                Text = "SnapDeck",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            _drawerTitleStack.Children.Add(title);

            var sub = new TextBlock
            {
                Text = "All Docked",
                FontSize = 11.5,
                Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            _drawerTitleStack.Children.Add(sub);

            var catalogBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreatePlusIcon(13), "Module Catalog & Updates");
            catalogBtn.Click += (_, _) => OpenCatalogPopover();
            _drawerActionsStack.Children.Add(catalogBtn);

            var collapseBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateCloseIcon(), "Collapse Drawer");
            collapseBtn.Click += (_, _) => CollapseDrawer();
            _drawerActionsStack.Children.Add(collapseBtn);

            var rootStack = new Grid();
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Scene pills
            rootStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Modules

            // Scene filter pills bar
            var sceneRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            sceneRow.Children.Add(CreateScenePill("all", "All"));
            foreach (var scene in _settings.Scenes)
            {
                sceneRow.Children.Add(CreateScenePill(scene.Id, scene.Name));
            }
            Grid.SetRow(sceneRow, 0);
            rootStack.Children.Add(sceneRow);

            var sv = UiHelpers.CreateSlimScrollViewer();
            var visibleModules = GetModulesForActiveScene();

            if (_modules.Count == 0)
            {
                sv.Content = CreateEmptyOnboardingCard();
            }
            else if (visibleModules.Count == 0)
            {
                var emptyScene = new TextBlock
                {
                    Text = "No installed modules match this scene yet. Open the Module Catalog (+) to install widgets.",
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(6, 16, 6, 16)
                };
                emptyScene.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                sv.Content = emptyScene;
            }
            else
            {
                bool bento2Col = _drawerBorder.Width >= 640.0 && visibleModules.Count > 1;
                Panel container = bento2Col
                    ? new UniformGrid { Columns = 2 }
                    : new StackPanel { Orientation = Orientation.Vertical };

                foreach (var mod in visibleModules)
                {
                    var card = CreateAllDockedModuleCard(mod, bento2Col);
                    container.Children.Add(card);
                }
                sv.Content = container;
            }

            Grid.SetRow(sv, 1);
            rootStack.Children.Add(sv);
            _drawerBodyHost.Children.Add(rootStack);
        }

        private List<LoadedModuleInstance> GetModulesForActiveScene()
        {
            if (string.Equals(_activeSceneId, "all", StringComparison.OrdinalIgnoreCase))
                return _modules.ToList();

            var scene = _settings.Scenes.FirstOrDefault(s =>
                string.Equals(s.Id, _activeSceneId, StringComparison.OrdinalIgnoreCase));
            if (scene == null) return _modules.ToList();

            var set = new HashSet<string>(scene.ModuleIds, StringComparer.OrdinalIgnoreCase);
            return _modules.Where(m => set.Contains(m.Id)).ToList();
        }

        private Button CreateScenePill(string sceneId, string label)
        {
            bool active = string.Equals(_activeSceneId, sceneId, StringComparison.OrdinalIgnoreCase);
            var btn = UiHelpers.CreateFluentPillButton(label, isPrimary: active, height: 24, fontSize: 11);
            btn.Margin = new Thickness(0, 0, 6, 4);
            btn.Click += (_, _) =>
            {
                _activeSceneId = sceneId;
                RenderAllDockedView();
            };
            return btn;
        }

        private Border CreateAllDockedModuleCard(LoadedModuleInstance mod, bool isBento)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = isBento ? new Thickness(4) : new Thickness(0, 0, 0, 8)
            };
            card.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
            card.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");

            var sp = new StackPanel();

            // Compact card header
            var hdr = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var icon = UiHelpers.CreateModuleIconVisual(mod, 16);
            if (icon is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 6, 0);
            left.Children.Add(icon);

            var nameTb = new TextBlock
            {
                Text = mod.DisplayName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            nameTb.MouseLeftButtonUp += (_, _) => ShowAndOpenTab(mod.Id);
            left.Children.Add(nameTb);

            var (cardPill, cardPillText) = CreateLivePillBadge(mod);
            _allDockedCardPills[mod.Id] = (cardPill, cardPillText);
            left.Children.Add(cardPill);

            Grid.SetColumn(left, 0);
            hdr.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            int modIdx = _modules.IndexOf(mod);
            if (_modules.Count > 1 && modIdx >= 0)
            {
                var upBtn = UiHelpers.CreateFluentPillButton("↑", false, 20, 10);
                upBtn.Padding = new Thickness(5, 0, 5, 0);
                upBtn.Margin = new Thickness(0, 0, 2, 0);
                upBtn.ToolTip = "Move app up";
                upBtn.IsEnabled = modIdx > 0;
                upBtn.Click += (_, _) => MoveModuleOrder(mod, -1);
                right.Children.Add(upBtn);

                var dnBtn = UiHelpers.CreateFluentPillButton("↓", false, 20, 10);
                dnBtn.Padding = new Thickness(5, 0, 5, 0);
                dnBtn.Margin = new Thickness(0, 0, 4, 0);
                dnBtn.ToolTip = "Move app down";
                dnBtn.IsEnabled = modIdx < _modules.Count - 1;
                dnBtn.Click += (_, _) => MoveModuleOrder(mod, +1);
                right.Children.Add(dnBtn);
            }

            if (mod.IsPoppedOut)
            {
                var focusBtn = UiHelpers.CreateFluentPillButton("Focus", false, 22, 10.5);
                focusBtn.Margin = new Thickness(0, 0, 4, 0);
                focusBtn.Click += (_, _) => { mod.PopoutWindow?.Show(); mod.PopoutWindow?.Activate(); };
                right.Children.Add(focusBtn);

                var dockBtn = UiHelpers.CreateFluentPillButton("↙ Dock", false, 22, 10.5);
                dockBtn.Click += (_, _) => mod.PopoutWindow?.DockBack();
                right.Children.Add(dockBtn);
            }
            else if (mod.LoadStatus == ModuleLoadStatus.Loaded)
            {
                var popBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreatePopoutIcon(12), "Pop out to floating window", 24, 6);
                popBtn.Click += (_, _) => PopOutModule(mod);
                right.Children.Add(popBtn);
            }
            Grid.SetColumn(right, 1);
            hdr.Children.Add(right);
            sp.Children.Add(hdr);

            if (mod.LoadStatus != ModuleLoadStatus.Loaded)
            {
                var err = new TextBlock { Text = mod.ErrorMessage ?? "Failed to load", FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
                err.SetResourceReference(TextBlock.ForegroundProperty, "BrushError");
                sp.Children.Add(err);
            }
            else if (mod.IsPoppedOut)
            {
                var info = new TextBlock { Text = "Popped out in its own floating window", FontSize = 11 };
                info.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                sp.Children.Add(info);
            }
            else if (mod.MainView != null)
            {
                UiHelpers.DetachFromParent(mod.MainView);
                sp.Children.Add(mod.MainView);
            }

            card.Child = sp;
            return card;
        }

        private Border CreateEmptyOnboardingCard()
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 22, 18, 22),
                Margin = new Thickness(0, 8, 0, 8)
            };
            card.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
            card.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");

            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var png = UiHelpers.LoadEmbeddedPng("SnapDeck.assets.snapdeck.png");
            if (png != null)
            {
                sp.Children.Add(new Image
                {
                    Source = png,
                    Width = 44,
                    Height = 44,
                    Margin = new Thickness(0, 0, 0, 12),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            var heading = new TextBlock
            {
                Text = "Welcome to SnapDeck",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            sp.Children.Add(heading);

            var desc = new TextBlock
            {
                Text = "No widget modules are installed yet. Install AudioRoute, CamTune, CalQuick, or TimePulse from the Module Catalog or import a local *.Module.dll.",
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            sp.Children.Add(desc);

            var primaryBtn = UiHelpers.CreateFluentPillButton("+ Open Module Catalog", isPrimary: true, height: 32, fontSize: 12);
            primaryBtn.HorizontalAlignment = HorizontalAlignment.Center;
            primaryBtn.Margin = new Thickness(0, 0, 0, 8);
            primaryBtn.Click += (_, _) => OpenCatalogPopover();
            sp.Children.Add(primaryBtn);

            var importBtn = UiHelpers.CreateFluentPillButton("Import local .Module.dll…", isPrimary: false, height: 28, fontSize: 11.5);
            importBtn.HorizontalAlignment = HorizontalAlignment.Center;
            importBtn.Click += (_, _) => PromptImportLocalDll();
            sp.Children.Add(importBtn);

            card.Child = sp;
            return card;
        }

        private Border CreatePoppedOutPlaceholder(LoadedModuleInstance mod)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16),
                VerticalAlignment = VerticalAlignment.Top
            };
            card.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
            card.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");

            var sp = new StackPanel();
            var tb = new TextBlock
            {
                Text = $"{mod.DisplayName} is currently popped out in an independent floating window.",
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            sp.Children.Add(tb);

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var focusBtn = UiHelpers.CreateFluentPillButton("Focus Window", isPrimary: true);
            focusBtn.Margin = new Thickness(0, 0, 8, 0);
            focusBtn.Click += (_, _) => { mod.PopoutWindow?.Show(); mod.PopoutWindow?.Activate(); };

            var dockBtn = UiHelpers.CreateFluentPillButton("↙ Dock Back", isPrimary: false);
            dockBtn.Click += (_, _) => mod.PopoutWindow?.DockBack();

            row.Children.Add(focusBtn);
            row.Children.Add(dockBtn);
            sp.Children.Add(row);
            card.Child = sp;
            return card;
        }

        private Border CreateFaultedModuleCard(LoadedModuleInstance mod)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14),
                VerticalAlignment = VerticalAlignment.Top
            };
            card.SetResourceReference(Border.BackgroundProperty, "BrushErrorBg");
            card.SetResourceReference(Border.BorderBrushProperty, "BrushError");

            var sp = new StackPanel();
            var title = new TextBlock
            {
                Text = mod.LoadStatus == ModuleLoadStatus.IncompatibleApi ? "Incompatible Module API" : "Module Failed to Load",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushError");
            sp.Children.Add(title);

            var msg = new TextBlock
            {
                Text = mod.ErrorMessage ?? "Unknown module error.",
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            msg.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            sp.Children.Add(msg);

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var retryBtn = UiHelpers.CreateFluentPillButton("Retry Load", false);
            retryBtn.Margin = new Thickness(0, 0, 8, 0);
            retryBtn.Click += (_, _) => ReloadOrAddModuleDll(mod.DllPath);
            var rmBtn = UiHelpers.CreateFluentPillButton("Remove", false);
            rmBtn.Click += (_, _) => RemoveModule(mod);
            row.Children.Add(retryBtn);
            row.Children.Add(rmBtn);
            sp.Children.Add(row);

            card.Child = sp;
            return card;
        }

        private (Border Pill, TextBlock Text) CreateLivePillBadge(LoadedModuleInstance mod)
        {
            var tb = new TextBlock
            {
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            };
            var b = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Child = tb
            };
            b.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                try { mod.Module?.OnHeaderPillClicked(); } catch { }
            };
            ApplyPillBadgeState(b, tb, mod.Badge);
            return (b, tb);
        }

        private static void ApplyPillBadgeState(Border pill, TextBlock tb, WidgetBadgeState? badge)
        {
            if (badge == null || string.IsNullOrWhiteSpace(badge.PillText))
            {
                pill.Visibility = Visibility.Collapsed;
                return;
            }
            tb.Text = badge.PillText;
            pill.ToolTip = badge.Tooltip ?? badge.PillText;
            string bgKey = badge.Severity switch
            {
                WidgetBadgeSeverity.Error => "BrushErrorBg",
                WidgetBadgeSeverity.Warning => "BrushWarningBg",
                WidgetBadgeSeverity.Active => "BrushSuccessBg",
                _ => "BrushAccentBg"
            };
            string fgKey = badge.Severity switch
            {
                WidgetBadgeSeverity.Error => "BrushError",
                WidgetBadgeSeverity.Warning => "BrushWarning",
                WidgetBadgeSeverity.Active => "BrushSuccess",
                _ => "BrushAccent"
            };
            pill.SetResourceReference(Border.BackgroundProperty, bgKey);
            tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            pill.Visibility = Visibility.Visible;
        }

        private void RenderDeckSettingsView()
        {
            DetachAllHostedViewsFromDrawer();
            _drawerTitleStack.Children.Clear();
            _drawerActionsStack.Children.Clear();

            var title = new TextBlock
            {
                Text = "SnapDeck Settings",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            _drawerTitleStack.Children.Add(title);

            var doneBtn = UiHelpers.CreateFluentPillButton("Done", isPrimary: true, height: 26, fontSize: 11);
            doneBtn.Click += (_, _) => ToggleSettingsMode();
            _drawerActionsStack.Children.Add(doneBtn);

            var sv = UiHelpers.CreateSlimScrollViewer();
            var sp = new StackPanel { Margin = new Thickness(0, 0, 6, 4) };

            // Section 1: Installed Modules
            sp.Children.Add(CreateSettingsSectionHeader("Installed Modules"));
            var modSec = CreateSettingsCard();
            var modList = new StackPanel();
            if (_modules.Count == 0)
            {
                var none = new TextBlock { Text = "No modules installed in modules\\ yet.", FontSize = 11.5, Margin = new Thickness(0, 2, 0, 8) };
                none.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                modList.Children.Add(none);
            }
            else
            {
                for (int i = 0; i < _modules.Count; i++)
                {
                    var mod = _modules[i];
                    var row = new Grid { Margin = new Thickness(0, 3, 0, 5) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var left = new StackPanel();
                    var nameLine = new StackPanel { Orientation = Orientation.Horizontal };
                    var nameTb = new TextBlock { Text = $"{mod.DisplayName} v{mod.Version}", FontSize = 12, FontWeight = FontWeights.SemiBold };
                    nameTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
                    nameLine.Children.Add(nameTb);

                    string sigText = mod.SignatureStatus == AuthenticodeStatus.SignedValid ? "Signed" : "Unsigned";
                    var sigTb = new TextBlock { Text = $"  • {sigText}", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
                    sigTb.SetResourceReference(TextBlock.ForegroundProperty, mod.SignatureStatus == AuthenticodeStatus.SignedValid ? "BrushSuccess" : "BrushTextSecondary");
                    nameLine.Children.Add(sigTb);
                    left.Children.Add(nameLine);

                    var dirTb = new TextBlock
                    {
                        Text = $"Data: {mod.ActiveDataDir}",
                        FontSize = 10,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    dirTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                    left.Children.Add(dirTb);
                    Grid.SetColumn(left, 0);
                    row.Children.Add(left);

                    var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    var upBtn = UiHelpers.CreateFluentPillButton("↑", false, 22, 10.5);
                    upBtn.Padding = new Thickness(6, 0, 6, 0);
                    upBtn.Margin = new Thickness(2, 0, 2, 0);
                    upBtn.Click += (_, _) => MoveModuleOrder(mod, -1);

                    var dnBtn = UiHelpers.CreateFluentPillButton("↓", false, 22, 10.5);
                    dnBtn.Padding = new Thickness(6, 0, 6, 0);
                    dnBtn.Margin = new Thickness(0, 0, 4, 0);
                    dnBtn.Click += (_, _) => MoveModuleOrder(mod, +1);

                    var popToggleBtn = UiHelpers.CreateFluentPillButton(mod.IsPoppedOut ? "↙" : "↗", false, 22, 11);
                    popToggleBtn.Padding = new Thickness(6, 0, 6, 0);
                    popToggleBtn.ToolTip = mod.IsPoppedOut ? "Dock back into SnapDeck" : "Pop out to floating window";
                    popToggleBtn.Margin = new Thickness(0, 0, 3, 0);
                    popToggleBtn.Click += (_, _) =>
                    {
                        if (mod.IsPoppedOut) mod.PopoutWindow?.DockBack();
                        else PopOutModule(mod);
                        if (_settingsOpen) RenderDeckSettingsView();
                    };

                    var linkBtn = UiHelpers.CreateFluentPillButton("Folder", false, 22, 10.5);
                    linkBtn.Padding = new Thickness(7, 0, 7, 0);
                    linkBtn.ToolTip = "Link existing portable settings folder";
                    linkBtn.Margin = new Thickness(0, 0, 3, 0);
                    linkBtn.Click += (_, _) => LinkModuleDataDir(mod);

                    var rmBtn = UiHelpers.CreateFluentPillButton("×", false, 22, 11);
                    rmBtn.Padding = new Thickness(6, 0, 6, 0);
                    rmBtn.ToolTip = "Remove module DLL";
                    rmBtn.Click += (_, _) => RemoveModule(mod);

                    btns.Children.Add(upBtn);
                    btns.Children.Add(dnBtn);
                    btns.Children.Add(popToggleBtn);
                    btns.Children.Add(linkBtn);
                    btns.Children.Add(rmBtn);
                    Grid.SetColumn(btns, 1);
                    row.Children.Add(btns);
                    modList.Children.Add(row);
                }
            }

            // Single-row compact action bar (fits cleanly at 380 DIP without orphan wrap — SD-12)
            var modActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var catBtn = UiHelpers.CreateFluentPillButton("Catalog & Updates", true, 26, 10.5);
            catBtn.Padding = new Thickness(9, 0, 9, 0);
            catBtn.Margin = new Thickness(0, 0, 5, 0);
            catBtn.Click += (_, _) => OpenCatalogPopover();
            var impBtn = UiHelpers.CreateFluentPillButton("Import .dll…", false, 26, 10.5);
            impBtn.Padding = new Thickness(9, 0, 9, 0);
            impBtn.Margin = new Thickness(0, 0, 5, 0);
            impBtn.Click += (_, _) => PromptImportLocalDll();
            var sortAzBtn = UiHelpers.CreateFluentPillButton("Sort A–Z", false, 26, 10.5);
            sortAzBtn.Padding = new Thickness(9, 0, 9, 0);
            sortAzBtn.IsEnabled = _modules.Count > 1;
            sortAzBtn.Click += (_, _) => SortModulesAlphabetically();
            modActions.Children.Add(catBtn);
            modActions.Children.Add(impBtn);
            modActions.Children.Add(sortAzBtn);
            modList.Children.Add(modActions);
            modSec.Child = modList;
            sp.Children.Add(modSec);

            // Section 2: Rail & Window Behavior
            sp.Children.Add(CreateSettingsSectionHeader("Rail & Window Behavior"));
            var behSec = CreateSettingsCard();
            var behStack = new StackPanel();

            behStack.Children.Add(CreateSegmentedRow("Pinned Edge", new[] { "Left", "Right" }, _settings.PinnedEdge, val =>
            {
                _settings.PinnedEdge = val;
                SaveSettings();
                RebuildHorizontalOrder();
                RestoreRailAnchorPosition();
                RenderDeckSettingsView();
            }));

            behStack.Children.Add(CreateSwitchRow("Edge Auto-Hide Peek (6 px handle)", _settings.EdgeAutoHidePeek, v =>
            {
                _settings.EdgeAutoHidePeek = v;
                SaveSettings();
            }));

            behStack.Children.Add(CreateSwitchRow("Collapse Drawer on Outside Click", _settings.CollapseOnOutsideClick, v =>
            {
                _settings.CollapseOnOutsideClick = v;
                SaveSettings();
            }));

            behStack.Children.Add(CreateSwitchRow("Always on Top", _settings.AlwaysOnTop, v =>
            {
                _settings.AlwaysOnTop = v;
                Topmost = v;
                _pinRailBtn.Content = UiHelpers.CreatePinIcon(v);
                SaveSettings();
            }));

            behStack.Children.Add(CreateSwitchRow("Start with Windows", SettingsManager.IsStartWithWindowsEnabled(), v =>
            {
                SettingsManager.SetStartWithWindows(v);
            }));

            behStack.Children.Add(CreateSwitchRow("Start Minimized to Tray", _settings.StartMinimized, v =>
            {
                _settings.StartMinimized = v;
                SaveSettings();
            }));

            behSec.Child = behStack;
            sp.Children.Add(behSec);

            // Section 3: Security & Storage
            sp.Children.Add(CreateSettingsSectionHeader("Security & Portable Storage"));
            var secCard = CreateSettingsCard();
            var secStack = new StackPanel();

            secStack.Children.Add(CreateSwitchRow("Require Signed Modules Only", _settings.RequireSignedModules, v =>
            {
                _settings.RequireSignedModules = v;
                SaveSettings();
                ShowToast(v ? "Signed-only mode enabled" : "Unsigned local/GitHub modules allowed");
            }));

            var storageRow = new Grid { Margin = new Thickness(0, 6, 0, 2) };
            storageRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            storageRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var pathTb = new TextBlock
            {
                Text = SettingsManager.ActiveModulesDir,
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            pathTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(pathTb, 0);
            storageRow.Children.Add(pathTb);

            var openDirBtn = UiHelpers.CreateFluentPillButton("Open", false, 24, 10.5);
            openDirBtn.Click += (_, _) =>
            {
                try
                {
                    Directory.CreateDirectory(SettingsManager.ActiveModulesDir);
                    Process.Start(new ProcessStartInfo("explorer.exe", SettingsManager.ActiveModulesDir) { UseShellExecute = true });
                }
                catch { }
            };
            Grid.SetColumn(openDirBtn, 1);
            storageRow.Children.Add(openDirBtn);
            secStack.Children.Add(storageRow);

            secCard.Child = secStack;
            sp.Children.Add(secCard);

            // Section 4: Appearance & Hotkeys
            sp.Children.Add(CreateSettingsSectionHeader("Appearance & Hotkeys"));
            var appCard = CreateSettingsCard();
            var appStack = new StackPanel();

            appStack.Children.Add(CreateSwitchRow("Global Hotkeys (Ctrl+Alt+D + Modules)", _settings.HotkeysEnabled, v =>
            {
                _settings.HotkeysEnabled = v;
                SaveSettings();
                RefreshHotkeys(showConflictToast: true);
                if (_settingsOpen) RenderDeckSettingsView();
            }));

            if (_hotkeyConflicts.Count > 0 && _settings.HotkeysEnabled)
            {
                var confTb = new TextBlock
                {
                    Text = $"Conflict: {string.Join(", ", _hotkeyConflicts)} already in use",
                    FontSize = 10.5,
                    Margin = new Thickness(0, 0, 0, 4),
                    TextWrapping = TextWrapping.Wrap
                };
                confTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushWarning");
                appStack.Children.Add(confTb);
            }

            // Appearance header with live Windows Dark/Light tag (Spec §4 / SD-12)
            var appLabelRow = new Grid { Margin = new Thickness(0, 5, 0, 3) };
            appLabelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appLabelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var appLbl = new TextBlock { Text = "Appearance", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            appLbl.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(appLbl, 0);
            appLabelRow.Children.Add(appLbl);
            var liveThemeTag = new TextBlock
            {
                Text = _isLightTheme ? "Windows Light" : "Windows Dark",
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            liveThemeTag.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(liveThemeTag, 1);
            appLabelRow.Children.Add(liveThemeTag);
            appStack.Children.Add(appLabelRow);

            var themeSeg = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            foreach (string opt in new[] { "Auto", "Dark", "Light" })
            {
                bool active = string.Equals(opt, _settings.ThemePreference, StringComparison.OrdinalIgnoreCase);
                var btn = UiHelpers.CreateFluentPillButton(opt, active, 24, 11);
                btn.Margin = new Thickness(0, 0, 6, 0);
                string captured = opt;
                btn.Click += (_, _) =>
                {
                    _settings.ThemePreference = captured;
                    SaveSettings();
                    ApplyTheme(ThemePalette.ResolveIsLight(captured));
                    RenderDeckSettingsView();
                };
                themeSeg.Children.Add(btn);
            }
            appStack.Children.Add(themeSeg);

            // UI Size stepper (85-160%) + Display label + suite presets (100% | 125% | 145% — SD-12)
            var scaleRow = new Grid { Margin = new Thickness(0, 6, 0, 4) };
            scaleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scaleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string monFriendly = FormatFriendlyMonitorName(UiHelpers.GetMonitorKey(this));
            var scaleLbl = new TextBlock { Text = $"UI Size ({monFriendly})", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            scaleLbl.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(scaleLbl, 0);
            scaleRow.Children.Add(scaleLbl);

            var stepPanel = new StackPanel { Orientation = Orientation.Horizontal };
            int curPct = (int)Math.Round(_uiScale * 100);
            var minusBtn = UiHelpers.CreateFluentPillButton("−", false, 24, 12);
            minusBtn.Padding = new Thickness(8, 0, 8, 0);
            var pctTb = new TextBlock
            {
                Text = $"{curPct}%",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Width = 42,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            pctTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            var plusBtn = UiHelpers.CreateFluentPillButton("+", false, 24, 12);
            plusBtn.Padding = new Thickness(8, 0, 8, 0);

            minusBtn.Click += (_, _) => AdjustMonitorScale(-5, pctTb);
            plusBtn.Click += (_, _) => AdjustMonitorScale(+5, pctTb);

            stepPanel.Children.Add(minusBtn);
            stepPanel.Children.Add(pctTb);
            stepPanel.Children.Add(plusBtn);
            Grid.SetColumn(stepPanel, 1);
            scaleRow.Children.Add(stepPanel);
            appStack.Children.Add(scaleRow);

            var presetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            foreach (var (pctVal, lbl) in new[] { (100, "100% Normal"), (125, "125% Touch"), (145, "145% Large") })
            {
                bool active = curPct == pctVal;
                var pBtn = UiHelpers.CreateFluentPillButton(lbl, active, 22, 10.5);
                pBtn.Padding = new Thickness(8, 0, 8, 0);
                pBtn.Margin = new Thickness(0, 0, 5, 0);
                int capturedPct = pctVal;
                pBtn.Click += (_, _) => SetMonitorScalePercent(capturedPct);
                presetRow.Children.Add(pBtn);
            }
            appStack.Children.Add(presetRow);

            appCard.Child = appStack;
            sp.Children.Add(appCard);

            // Section 5: Maintenance
            var footerRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 4) };
            var resetBtn = UiHelpers.CreateFluentPillButton("Reset Layout", false, 28, 11.5);
            resetBtn.Margin = new Thickness(0, 0, 8, 0);
            resetBtn.Click += (_, _) => ResetLayoutAndPosition();

            var quitBtn = UiHelpers.CreateFluentPillButton("Quit SnapDeck", false, 28, 11.5);
            quitBtn.SetResourceReference(Control.ForegroundProperty, "BrushError");
            quitBtn.Click += (_, _) => QuitApplication();

            footerRow.Children.Add(resetBtn);
            footerRow.Children.Add(quitBtn);
            sp.Children.Add(footerRow);

            sv.Content = sp;
            _drawerBodyHost.Children.Add(sv);
        }

        private TextBlock CreateSettingsSectionHeader(string text)
        {
            var tb = new TextBlock
            {
                Text = text.ToUpperInvariant(),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, 10, 0, 5)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            return tb;
        }

        private Border CreateSettingsCard()
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 8, 11, 8)
            };
            b.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
            b.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");
            return b;
        }

        private Grid CreateSwitchRow(string label, bool value, Action<bool> onChange)
        {
            var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tb = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(tb, 0);
            g.Children.Add(tb);

            var sw = UiHelpers.CreateFluentToggleSwitch(value, onChange);
            Grid.SetColumn(sw, 1);
            g.Children.Add(sw);
            return g;
        }

        private Grid CreateSegmentedRow(string label, string[] options, string current, Action<string> onSelect)
        {
            var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tb = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(tb, 0);
            g.Children.Add(tb);

            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (string opt in options)
            {
                bool active = string.Equals(opt, current, StringComparison.OrdinalIgnoreCase);
                var btn = UiHelpers.CreateFluentPillButton(opt, active, 24, 11);
                btn.Margin = new Thickness(4, 0, 0, 0);
                string captured = opt;
                btn.Click += (_, _) => onSelect(captured);
                sp.Children.Add(btn);
            }
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);
            return g;
        }

        private static string FormatFriendlyMonitorName(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return "Display 1";
            int idx = key.LastIndexOf("DISPLAY", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string num = key.Substring(idx + 7).Trim();
                if (!string.IsNullOrEmpty(num)) return $"Display {num}";
            }
            return "Display 1";
        }

        private void SetMonitorScalePercent(int pct)
        {
            string monKey = UiHelpers.GetMonitorKey(this);
            int clamped = Math.Clamp(pct, 85, 160);
            _settings.MonitorScalePercent[monKey] = clamped;
            SaveSettings();
            ExecuteWithZeroRailShift(ApplyScaleForCurrentMonitor);
            if (_settingsOpen) RenderDeckSettingsView();
        }

        private void AdjustMonitorScale(int delta, TextBlock displayTb)
        {
            string monKey = UiHelpers.GetMonitorKey(this);
            int cur = _settings.MonitorScalePercent.TryGetValue(monKey, out int saved) ? saved : 100;
            int next = Math.Clamp(cur + delta, 85, 160);
            _settings.MonitorScalePercent[monKey] = next;
            SaveSettings();
            ExecuteWithZeroRailShift(() =>
            {
                ApplyScaleForCurrentMonitor();
                displayTb.Text = $"{next}%";
            });
            if (_settingsOpen) RenderDeckSettingsView();
        }

        private void LinkModuleDataDir(LoadedModuleInstance mod)
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = $"Select portable folder containing {mod.DisplayName}'s settings JSON",
                UseDescriptionForTitle = true,
                InitialDirectory = mod.ActiveDataDir
            };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && Directory.Exists(dlg.SelectedPath))
            {
                var entry = SettingsManager.GetOrCreateModuleEntry(_settings, mod.Id);
                entry.DataDir = dlg.SelectedPath;
                SaveSettings();
                ReloadOrAddModuleDll(mod.DllPath);
                ShowToast($"Linked {mod.DisplayName} data folder");
            }
        }

        #endregion

        #region Layer 20 Module Catalog & Updates Popover

        private void OpenCatalogPopover()
        {
            EnsureShown();
            if (!IsDrawerVisible)
            {
                _settingsOpen = false;
                _settings.ActiveRailTab = "all";
                SyncDrawerToState(initialLayout: false);
            }

            _catalogPopoverOpen = true;
            RenderCatalogPopoverContent(isLoading: true, releaseInfos: _cachedReleaseInfos);
            _drawerScrim.Visibility = Visibility.Visible;

            _ = RefreshCatalogAsync();
        }

        private async Task RefreshCatalogAsync()
        {
            _catalogCts?.Cancel();
            _catalogCts = new CancellationTokenSource();
            var ct = _catalogCts.Token;

            try
            {
                _catalog = await _updater.FetchCatalogManifestAsync(_settings.CatalogUrl, ct);
                var infos = await _updater.QueryLatestReleasesAsync(_catalog, ct);
                if (ct.IsCancellationRequested) return;

                _cachedReleaseInfos = infos;
                bool anyUpdate = false;
                foreach (var info in infos)
                {
                    var installed = _modules.FirstOrDefault(m => string.Equals(m.Id, info.Item.Id, StringComparison.OrdinalIgnoreCase));
                    if (installed != null && !string.IsNullOrWhiteSpace(info.LatestTag) &&
                        !string.IsNullOrWhiteSpace(info.DownloadUrl) &&
                        ModuleUpdater.CompareVersions(info.LatestTag, installed.Version) > 0)
                    {
                        anyUpdate = true;
                    }
                }
                _hasPendingCatalogUpdate = anyUpdate;

                await Dispatcher.InvokeAsync(() =>
                {
                    RebuildRailModuleButtons();
                    UpdateTrayTooltip();
                    if (_catalogPopoverOpen)
                    {
                        RenderCatalogPopoverContent(isLoading: false, releaseInfos: infos);
                    }
                });
            }
            catch
            {
                if (!ct.IsCancellationRequested)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (_catalogPopoverOpen)
                            RenderCatalogPopoverContent(isLoading: false, releaseInfos: _cachedReleaseInfos);
                    });
                }
            }
        }

        private void RenderCatalogPopoverContent(bool isLoading, List<CatalogReleaseInfo>? releaseInfos)
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Header
            var hdr = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new TextBlock
            {
                Text = isLoading ? "Module Catalog (Checking GitHub…)" : "Module Catalog & Updates",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(title, 0);
            hdr.Children.Add(title);

            var closeBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateCloseIcon(), "Close", 26, 6);
            closeBtn.Click += (_, _) => ClosePopover();
            Grid.SetColumn(closeBtn, 1);
            hdr.Children.Add(closeBtn);
            Grid.SetRow(hdr, 0);
            root.Children.Add(hdr);

            // List
            var sv = UiHelpers.CreateSlimScrollViewer();
            sv.MaxHeight = 310;
            var list = new StackPanel();

            var items = releaseInfos ?? _catalog.Modules.Select(m => new CatalogReleaseInfo { Item = m }).ToList();
            foreach (var info in items)
            {
                var installed = _modules.FirstOrDefault(m => string.Equals(m.Id, info.Item.Id, StringComparison.OrdinalIgnoreCase));
                bool hasModuleAsset = !string.IsNullOrWhiteSpace(info.DownloadUrl);
                bool canUpdate = installed != null && hasModuleAsset && ModuleUpdater.CompareVersions(info.LatestTag, installed.Version) > 0;

                var card = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 4, 6)
                };
                card.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
                card.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                UIElement iconEl = installed != null
                    ? UiHelpers.CreateModuleIconVisual(installed, 26)
                    : UiHelpers.CreateModuleMonogram(info.Item.DisplayName, info.Item.AccentHex, 26);
                if (iconEl is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 9, 0);
                Grid.SetColumn(iconEl, 0);
                g.Children.Add(iconEl);

                var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
                var nTb = new TextBlock { Text = info.Item.DisplayName, FontSize = 12, FontWeight = FontWeights.SemiBold };
                nTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
                nameRow.Children.Add(nTb);

                string verLabel = installed != null
                    ? (canUpdate ? $"  v{installed.Version} → {info.LatestTag}" : $"  v{installed.Version}")
                    : (string.IsNullOrWhiteSpace(info.LatestTag) ? "" : $"  {info.LatestTag}");
                if (!string.IsNullOrEmpty(verLabel))
                {
                    var vTb = new TextBlock { Text = verLabel, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
                    vTb.SetResourceReference(TextBlock.ForegroundProperty, canUpdate ? "BrushAccent" : "BrushTextSecondary");
                    nameRow.Children.Add(vTb);
                }
                mid.Children.Add(nameRow);

                var descTb = new TextBlock
                {
                    Text = info.Item.Description,
                    FontSize = 10.5,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                descTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                mid.Children.Add(descTb);
                Grid.SetColumn(mid, 1);
                g.Children.Add(mid);

                string btnText = installed == null
                    ? (hasModuleAsset ? "Install" : "Pending")
                    : (canUpdate ? "Update" : "Installed");

                var actionBtn = UiHelpers.CreateFluentPillButton(btnText, isPrimary: (installed == null && hasModuleAsset) || canUpdate, height: 24, fontSize: 10.5);
                actionBtn.Margin = new Thickness(8, 0, 0, 0);
                actionBtn.IsEnabled = hasModuleAsset && (installed == null || canUpdate);
                if (!hasModuleAsset && !string.IsNullOrWhiteSpace(info.ErrorMessage))
                    actionBtn.ToolTip = info.ErrorMessage;

                var capturedInfo = info;
                actionBtn.Click += async (_, _) =>
                {
                    actionBtn.IsEnabled = false;
                    actionBtn.Content = "…";
                    var res = await _updater.DownloadAndInstallModuleAsync(
                        capturedInfo,
                        SettingsManager.ActiveModulesDir,
                        _settings.RequireSignedModules,
                        CancellationToken.None);

                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (res.Ok && !string.IsNullOrWhiteSpace(res.InstalledDllPath))
                        {
                            ReloadOrAddModuleDll(res.InstalledDllPath);
                            ShowToast(res.Message);
                            RenderCatalogPopoverContent(isLoading: false, releaseInfos: _cachedReleaseInfos);
                        }
                        else
                        {
                            actionBtn.Content = btnText;
                            actionBtn.IsEnabled = true;
                            ShowToast(res.Message, durationMs: 3600);
                        }
                    });
                };

                Grid.SetColumn(actionBtn, 2);
                g.Children.Add(actionBtn);
                card.Child = g;
                list.Children.Add(card);
            }

            sv.Content = list;
            Grid.SetRow(sv, 1);
            root.Children.Add(sv);

            // Footer buttons
            var foot = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var importBtn = UiHelpers.CreateFluentPillButton("+ Import local .Module.dll…", false, 26, 11);
            importBtn.HorizontalAlignment = HorizontalAlignment.Left;
            importBtn.Click += (_, _) => PromptImportLocalDll();
            Grid.SetColumn(importBtn, 0);
            foot.Children.Add(importBtn);

            var refreshBtn = UiHelpers.CreateFluentPillButton("Refresh", false, 26, 11);
            refreshBtn.Click += (_, _) => _ = RefreshCatalogAsync();
            Grid.SetColumn(refreshBtn, 1);
            foot.Children.Add(refreshBtn);

            Grid.SetRow(foot, 2);
            root.Children.Add(foot);

            _drawerPopoverCard.Child = root;
        }

        private void OpenCustomPopover(UIElement content)
        {
            _catalogPopoverOpen = false;
            _drawerPopoverCard.Child = content;
            _drawerScrim.Visibility = Visibility.Visible;
        }

        private void ClosePopover()
        {
            _catalogPopoverOpen = false;
            _drawerScrim.Visibility = Visibility.Collapsed;
            _drawerPopoverCard.Child = null;
        }

        private void PromptImportLocalDll()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Import SnapDeck Widget Module (*.Module.dll)",
                Filter = "SnapDeck Modules (*.Module.dll)|*.Module.dll|All Files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog() == true)
            {
                var res = ModuleUpdater.ImportLocalModuleDll(dlg.FileName, SettingsManager.ActiveModulesDir, _settings.RequireSignedModules);
                if (res.Ok && !string.IsNullOrWhiteSpace(res.InstalledDllPath))
                {
                    ClosePopover();
                    ReloadOrAddModuleDll(res.InstalledDllPath);
                    ShowToast(res.Message);
                }
                else
                {
                    ShowToast(res.Message, durationMs: 3600);
                }
            }
        }

        #endregion

        #region Module Host Context Callbacks (Sidecar, Settings, Badges, Toasts)

        private void ToggleModuleSideDrawer(string moduleId)
        {
            var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (mod == null || !mod.SupportsSideDrawer) return;

            if (mod.PopoutWindow != null)
            {
                mod.PopoutWindow.ToggleSideDrawer();
                return;
            }

            if (_secondarySideDrawerOpen)
            {
                CloseSecondarySideDrawer();
            }
            else
            {
                var sideView = mod.EnsureSideDrawerView();
                if (sideView == null) return;
                ExecuteWithZeroRailShift(() =>
                {
                    UiHelpers.DetachFromParent(sideView);
                    _sideDrawerContent.Content = sideView;
                    _sideDrawerBorder.Visibility = Visibility.Visible;
                    _secondarySideDrawerOpen = true;
                });
            }
        }

        private void CloseSecondarySideDrawer()
        {
            if (!_secondarySideDrawerOpen) return;
            ExecuteWithZeroRailShift(CloseSecondarySideDrawerInternal);
        }

        private void CloseSecondarySideDrawerInternal()
        {
            _secondarySideDrawerOpen = false;
            _sideDrawerBorder.Visibility = Visibility.Collapsed;
            _sideDrawerContent.Content = null;
        }

        private void ToggleModuleSettings(string moduleId)
        {
            var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (mod == null || mod.Module == null) return;

            if (mod.PopoutWindow != null)
            {
                mod.PopoutWindow.ToggleSettingsView();
                return;
            }

            if (string.Equals(_settings.ActiveRailTab, mod.Id, StringComparison.OrdinalIgnoreCase) && IsDrawerVisible)
            {
                _moduleSettingsOpen = !_moduleSettingsOpen;
                RenderSingleModuleView(mod);
            }
        }

        /// <summary>
        /// Updates badges strictly in-place (rail micro-dot, active header pill, All-Docked card pill,
        /// popout header pill, and tray tooltip) without rebuilding or detaching MainView or Sidecar (SD-01 / SD-05).
        /// </summary>
        private void OnModuleBadgeUpdated(LoadedModuleInstance mod)
        {
            mod.PopoutWindow?.UpdateBadge(mod.Badge);

            if (_railModuleControls.TryGetValue(mod.Id, out var railCtrl))
            {
                ApplyRailStatusDotVisual(railCtrl.Dot, mod);
                railCtrl.Btn.ToolTip = FormatModuleRailTooltip(mod);
            }

            if (_activeHeaderPillBorder != null && _activeHeaderPillText != null &&
                string.Equals(_activeHeaderPillModId, mod.Id, StringComparison.OrdinalIgnoreCase))
            {
                ApplyPillBadgeState(_activeHeaderPillBorder, _activeHeaderPillText, mod.Badge);
            }

            if (_allDockedCardPills.TryGetValue(mod.Id, out var cardPill))
            {
                ApplyPillBadgeState(cardPill.Pill, cardPill.Text, mod.Badge);
            }

            UpdateTrayTooltip();
        }

        private void ShowModuleToast(string moduleId, string message, string? actionLabel, Action? actionCallback, int durationMs)
        {
            var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (mod?.PopoutWindow != null)
            {
                mod.PopoutWindow.ShowToast(message, actionLabel, actionCallback, durationMs);
                return;
            }
            ShowToast(message, actionLabel, actionCallback, durationMs);
        }

        private void ShowToast(string message, string? actionLabel = null, Action? actionCallback = null, int durationMs = 2300)
        {
            _toastText.Text = message;
            _toastActionCallback = actionCallback;
            if (!string.IsNullOrWhiteSpace(actionLabel) && actionCallback != null)
            {
                _toastActionBtn.Content = actionLabel;
                _toastActionBtn.Visibility = Visibility.Visible;
            }
            else
            {
                _toastActionBtn.Visibility = Visibility.Collapsed;
            }
            _toastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 1000, 10000));
            _toastTimer.Start();
        }

        private void HideToast()
        {
            _toastTimer.Stop();
            _toastBorder.Visibility = Visibility.Collapsed;
            _toastActionCallback = null;
        }

        #endregion

        #region Dragging, Magnetic Edge Snap & Drawer Resizing

        private static bool IsInteractiveDragExclusion(DependencyObject? source, DependencyObject boundary)
        {
            DependencyObject? cur = source;
            while (cur != null && cur != boundary)
            {
                if (cur is ButtonBase || cur is TextBoxBase || cur is Slider || cur is Thumb)
                    return true;
                if (cur is Border b && b.Cursor == Cursors.Hand)
                    return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private void OnWindowDragSurfaceMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            if (sender is DependencyObject boundary && IsInteractiveDragExclusion(e.OriginalSource as DependencyObject, boundary))
                return;

            _isDraggingRail = true;
            _peekCollapseTimer.Stop();
            try
            {
                DragMove();
            }
            catch { }
            finally
            {
                _isDraggingRail = false;
                FinishDragSnapAndPersist();
            }
            e.Handled = true;
        }

        private void FinishDragSnapAndPersist()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !UiHelpers.GetWindowRect(hwnd, out var r)) return;

            var mi = UiHelpers.GetMonitorInfoForWindow(this);
            var dpi = UiHelpers.GetWindowDpi(this);
            int padPx = (int)Math.Round(ShadowPad * _uiScale * dpi.DpiScaleX);
            int snapPx = (int)Math.Round(EdgeSnapThresholdDip * _uiScale * dpi.DpiScaleX);

            int visualLeft = r.Left + padPx;
            int visualRight = r.Right - padPx;
            int targetX = r.Left;
            string newEdge = _settings.PinnedEdge;

            if (Math.Abs(mi.rcWork.Right - visualRight) <= snapPx)
            {
                targetX = mi.rcWork.Right - (r.Width - padPx);
                newEdge = "Right";
            }
            else if (Math.Abs(visualLeft - mi.rcWork.Left) <= snapPx)
            {
                targetX = mi.rcWork.Left - padPx;
                newEdge = "Left";
            }

            int targetY = Math.Clamp(r.Top, mi.rcWork.Top - padPx, Math.Max(mi.rcWork.Top - padPx, mi.rcWork.Bottom - 200));
            UiHelpers.MoveWindowAtomicPx(this, targetX, targetY);

            if (!string.Equals(newEdge, _settings.PinnedEdge, StringComparison.OrdinalIgnoreCase))
            {
                _settings.PinnedEdge = newEdge;
                RebuildHorizontalOrder();
            }

            PersistRailAnchorFromCurrentRect();
            ApplyScaleForCurrentMonitor();
            SaveSettings();
        }

        private void OnDrawerEdgeResizeDelta(object sender, DragDeltaEventArgs e)
        {
            double delta = IsRightPinned ? -e.HorizontalChange : e.HorizontalChange;
            double nextW = Math.Clamp(_drawerBorder.Width + delta, MinDrawerWidth, MaxDrawerWidth);
            if (Math.Abs(nextW - _drawerBorder.Width) < 0.5) return;

            bool prevBento = _drawerBorder.Width >= 640.0;
            bool nextBento = nextW >= 640.0;

            ExecuteWithZeroRailShift(() =>
            {
                _drawerBorder.Width = nextW;
                _settings.DrawerWidthDip = Math.Round(nextW);
            });

            if (prevBento != nextBento && !_settingsOpen &&
                string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase))
            {
                RenderAllDockedView();
            }
        }

        private void OnDrawerBottomResizeDelta(object sender, DragDeltaEventArgs e)
        {
            double curH = double.IsNaN(_drawerBorder.Height) ? _drawerBorder.ActualHeight : _drawerBorder.Height;
            if (double.IsNaN(curH) || double.IsInfinity(curH) || curH < 100.0) curH = DefaultDrawerHeight;
            double nextH = Math.Clamp(curH + e.VerticalChange, MinDrawerHeight, MaxDrawerHeight);
            _drawerBorder.Height = nextH;
            if (_settingsOpen)
                _lockedSettingsHeightDip = nextH;
            else
                _settings.DrawerCustomHeightDip = Math.Round(nextH);
        }

        #endregion

        #region Theme, Hotkeys, Tray, Reset & Shutdown

        private void ApplyTheme(bool isLight)
        {
            _isLightTheme = isLight;
            var p = ThemePalette.ApplyGlobalAndWindow(this, isLight);
            _railShadow.Opacity = p.ShadowOpacity;
            _drawerShadow.Opacity = p.ShadowOpacity;
            _sideShadow.Opacity = p.ShadowOpacity;

            foreach (var mod in _modules)
            {
                try { mod.Module?.ApplyTheme(isLight); } catch { }
                mod.PopoutWindow?.ApplyTheme(isLight);
            }
            RebuildRailModuleButtons();
        }

        private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General &&
                string.Equals(_settings.ThemePreference, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.BeginInvoke(() =>
                {
                    bool nextLight = ThemePalette.IsSystemLightTheme();
                    if (nextLight != _isLightTheme) ApplyTheme(nextLight);
                });
            }
        }

        private void RefreshHotkeys(bool showConflictToast = false)
        {
            var pairs = _modules
                .Where(m => m.LoadStatus == ModuleLoadStatus.Loaded && !string.IsNullOrWhiteSpace(m.DefaultHotkey))
                .Select(m => (m.Id, m.DefaultHotkey));
            _hotkeyConflicts = _hotkeys.SetEnabled(_settings.HotkeysEnabled, pairs);
            if (_hotkeyConflicts.Count > 0 && (showConflictToast || IsVisible))
            {
                ShowToast($"Hotkey conflict: {string.Join(", ", _hotkeyConflicts)} already in use", durationMs: 3600);
            }
        }

        private void UpdateTrayTooltip()
        {
            int loadedCount = _modules.Count(m => m.LoadStatus == ModuleLoadStatus.Loaded);
            int popCount = _modules.Count(m => m.IsPoppedOut);
            bool hasAlert = _hasPendingCatalogUpdate ||
                            _modules.Any(m => m.Badge.HasAlert || m.Badge.Severity == WidgetBadgeSeverity.Error);

            string tip = loadedCount == 0
                ? "SnapDeck • No modules installed"
                : popCount > 0
                    ? $"SnapDeck • {loadedCount} modules ({popCount} popped out)"
                    : $"SnapDeck • {loadedCount} modules";

            if (_hasPendingCatalogUpdate) tip += " • Update available";
            _tray.UpdateStatus(hasAlert, tip);
        }

        private void ToggleTopmost()
        {
            Topmost = !Topmost;
            _settings.AlwaysOnTop = Topmost;
            _pinRailBtn.Content = UiHelpers.CreatePinIcon(Topmost);
            SaveSettings();
        }

        private void ToggleStartWithWindows()
        {
            bool cur = SettingsManager.IsStartWithWindowsEnabled();
            SettingsManager.SetStartWithWindows(!cur);
            if (_settingsOpen) RenderDeckSettingsView();
        }

        private void ResetLayoutAndPosition()
        {
            DockAllPopouts();
            _settings.HasPixelPosition = false;
            _settings.PinnedEdge = "Right";
            _settings.DrawerWidthDip = 380.0;
            _settings.DrawerCustomHeightDip = null;
            _settings.EdgeAutoHidePeek = false;
            _settings.MonitorScalePercent.Clear();

            _drawerBorder.Width = 380.0;
            _drawerBorder.Height = DefaultDrawerHeight;
            _lockedSettingsHeightDip = DefaultDrawerHeight;

            ExitPeekMode();
            RebuildHorizontalOrder();
            ApplyScaleForCurrentMonitor();
            RestoreRailAnchorPosition();
            SaveSettings();
            ShowToast("Layout & position reset");
            if (_settingsOpen) RenderDeckSettingsView();
        }

        private void SaveSettings()
        {
            if (!_isSelfTest) SettingsManager.Save(_settings);
        }

        public void FlushStateForSessionEnding()
        {
            PersistRailAnchorFromCurrentRect();
            foreach (var mod in _modules)
            {
                mod.PopoutWindow?.PersistBoundsNow();
            }
            SaveSettings();
        }

        public void QuitApplication()
        {
            _isShuttingDown = true;
            FlushStateForSessionEnding();
            Close();
            Application.Current?.Shutdown();
        }

        private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_isShuttingDown)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }

            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            _peekCollapseTimer.Stop();
            _peekExpandTimer.Stop();
            _toastTimer.Stop();
            _catalogCts?.Cancel();

            foreach (var mod in _modules)
            {
                mod.Dispose();
            }
            _modules.Clear();

            _hotkeys.Dispose();
            _tray.Dispose();
            _updater.Dispose();
        }

        #endregion

        #region Live WPF Layout Self-Test (--selftest)

        public (bool Passed, List<string> Details) RunWpfLayoutSelfTest()
        {
            var details = new List<string>();
            bool ok = true;

            void Check(bool cond, string name)
            {
                details.Add($"{(cond ? "PASS" : "FAIL")}: {name}");
                if (!cond) ok = false;
            }

            // 1. Rail dimensions & initial open drawer width
            Show();
            UpdateLayout();
            Check(Math.Abs(_railBorder.ActualWidth - RailWidthDip) <= 1.0, $"Rail width is {RailWidthDip} DIP (actual {_railBorder.ActualWidth:F1})");

            // 2. Anchored Right-Edge Drawer Collapse & Expand
            _settings.PinnedEdge = "Right";
            RebuildHorizontalOrder();
            _settingsOpen = false;
            _settings.ActiveRailTab = "all";
            SyncDrawerToState(initialLayout: false);
            UpdateLayout();

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            UiHelpers.GetWindowRect(hwnd, out var rectOpen);
            Check(Math.Abs(_drawerBorder.ActualWidth - 380.0) <= 1.0, $"Unified Drawer opens at 380 DIP (actual {_drawerBorder.ActualWidth:F1})");

            CollapseDrawer();
            UpdateLayout();
            UiHelpers.GetWindowRect(hwnd, out var rectClosed);
            Check(!IsDrawerVisible, "CollapseDrawer hides Unified Drawer");
            Check(Math.Abs(rectOpen.Right - rectClosed.Right) <= 2, $"Anchored right edge invariant holds (openRight={rectOpen.Right}, closedRight={rectClosed.Right})");

            // 3. Re-open and test Locked-Height Settings invariant (DeltaH == 0)
            ShowAndOpenTab("all");
            UpdateLayout();
            double heightBeforeSettings = _drawerBorder.ActualHeight;
            ToggleSettingsMode();
            UpdateLayout();
            double heightInSettings = _drawerBorder.ActualHeight;
            Check(_settingsOpen && IsDrawerVisible, "Settings view opens inside Unified Drawer");
            Check(Math.Abs(heightBeforeSettings - heightInSettings) <= 1.0, $"Locked-height Settings invariant holds (before={heightBeforeSettings:F1}, settings={heightInSettings:F1})");

            // 4. Theme toggle Dark -> Light -> Dark
            ApplyTheme(true);
            Check(_isLightTheme && ReferenceEquals(Resources["BrushCardBg"], ThemePalette.Light.CardBg), "Light theme applies cleanly");
            ApplyTheme(false);
            Check(!_isLightTheme && ReferenceEquals(Resources["BrushCardBg"], ThemePalette.Dark.CardBg), "Dark theme applies cleanly");

            // 5. Edge Auto-Hide Peek mode collapse/expand
            CollapseDrawer();
            EnterPeekMode();
            UpdateLayout();
            Check(_isPeeking && _peekPill.Visibility == Visibility.Visible && Math.Abs(_peekPill.ActualWidth - PeekWidthDip) <= 1.0,
                $"Edge Auto-Hide Peek collapses to {PeekWidthDip} DIP pill");
            ExitPeekMode();
            UpdateLayout();
            Check(!_isPeeking && _railBorder.Visibility == Visibility.Visible, "ExitPeekMode restores 48 DIP rail");

            // 6. Verify dynamically loaded native *.Module.dll plugins + QA defect regression checks (SD-01..SD-16)
            Check(_railBorder.CornerRadius.TopLeft == 14.0 && _drawerBorder.CornerRadius.TopLeft == 14.0,
                "SD-14: Rail & Drawer CornerRadius == 14 DIP");
            Check(_drawerBorder.MaxHeight == MaxDrawerHeight,
                $"SD-09: Drawer MaxHeight == MaxDrawerHeight ({MaxDrawerHeight})");
            Check(_allDockedRailBtn.Focusable && _catalogRailBtn.Focusable && _pinRailBtn.Focusable && _settingsRailBtn.Focusable,
                "SD-07: Rail & Drawer buttons are keyboard-focusable");

            // SD-07: Esc dismisses Layer 20 popover
            RenderCatalogPopoverContent(isLoading: false, releaseInfos: null);
            _drawerScrim.Visibility = Visibility.Visible;
            if (_drawerScrim.Visibility == Visibility.Visible) ClosePopover();
            Check(_drawerScrim.Visibility == Visibility.Collapsed, "SD-07: Esc / ClosePopover dismisses floating popover");

            if (_modules.Count > 0)
            {
                foreach (var mod in _modules)
                {
                    Check(mod.LoadStatus == ModuleLoadStatus.Loaded && mod.MainView != null,
                        $"Loaded module {mod.DisplayName} v{mod.Version} ({mod.Id}) [SupportsSideDrawer={mod.SupportsSideDrawer}, LazyInit={mod.SettingsView == null}]");

                    // SD-02: Verify embedded module Settings hide standalone Quit App & Start with Windows
                    var setView = mod.EnsureSettingsView();
                    Check(setView != null, $"SD-16: Lazy EnsureSettingsView created for {mod.DisplayName}");
                    if (setView != null)
                    {
                        bool hasBadStandalone = ContainsTextVisual(setView, "Quit App") || ContainsTextVisual(setView, "Start with Windows");
                        Check(!hasBadStandalone, $"SD-02: {mod.DisplayName} embedded Settings hides Quit App & Start with Windows");
                    }
                }

                // SD-01 & SD-05: Sidecar survives live BadgeChanged and MainView is NOT detached/rebuilt
                var sideMod = _modules.FirstOrDefault(m => m.LoadStatus == ModuleLoadStatus.Loaded && m.SupportsSideDrawer);
                if (sideMod != null)
                {
                    ShowAndOpenTab(sideMod.Id);
                    UpdateLayout();
                    var bodyBefore = _drawerBodyHost.Children.Count > 0 ? _drawerBodyHost.Children[0] : null;
                    ToggleModuleSideDrawer(sideMod.Id);
                    UpdateLayout();
                    sideMod.Badge = new WidgetBadgeState { Severity = WidgetBadgeSeverity.Active, PillText = "LIVE", Tooltip = "Test badge" };
                    OnModuleBadgeUpdated(sideMod);
                    UpdateLayout();
                    var bodyAfter = _drawerBodyHost.Children.Count > 0 ? _drawerBodyHost.Children[0] : null;
                    Check(_secondarySideDrawerOpen && _sideDrawerContent.Content != null,
                        $"SD-01: {sideMod.DisplayName} sidecar content survives live BadgeChanged");
                    Check(ReferenceEquals(bodyBefore, bodyAfter) && _activeHeaderPillText?.Text == "LIVE",
                        $"SD-05: OnModuleBadgeUpdated updates pill in-place without detaching MainView");
                    CloseSecondarySideDrawer();
                }

                // SD-03: Bottom drawer resize in single-module Auto-Fit mode never produces NaN & serializes cleanly
                var firstLoaded = _modules.FirstOrDefault(m => m.LoadStatus == ModuleLoadStatus.Loaded && m.MainView != null);
                if (firstLoaded != null)
                {
                    _settings.DrawerCustomHeightDip = null;
                    ShowAndOpenTab(firstLoaded.Id);
                    UpdateLayout();
                    OnDrawerBottomResizeDelta(this, new DragDeltaEventArgs(0, 35));
                    bool validHeight = !double.IsNaN(_drawerBorder.Height) && _drawerBorder.Height >= MinDrawerHeight;
                    bool jsonOk = false;
                    try
                    {
                        string serialized = System.Text.Json.JsonSerializer.Serialize(_settings, SettingsManager.JsonOptions);
                        jsonOk = !string.IsNullOrEmpty(serialized);
                    }
                    catch { }
                    Check(validHeight && jsonOk, $"SD-03: Bottom resize from Auto-Fit produces valid height ({_drawerBorder.Height:F0}) and valid JSON");
                    _settings.DrawerCustomHeightDip = null;

                    // SD-11: Pop-out active single tab auto-switches to another docked module
                    ShowAndOpenTab(firstLoaded.Id);
                    UpdateLayout();
                    PopOutModule(firstLoaded, save: false);
                    UpdateLayout();
                    Check(firstLoaded.IsPoppedOut && firstLoaded.PopoutWindow != null,
                        $"PopOutModule re-parented {firstLoaded.DisplayName} into live PopoutHostWindow");
                    Check(!string.Equals(_settings.ActiveRailTab, firstLoaded.Id, StringComparison.OrdinalIgnoreCase),
                        $"SD-11: Popping out active tab auto-switched ActiveRailTab to '{_settings.ActiveRailTab ?? "(collapsed)"}'");

                    firstLoaded.PopoutWindow?.DockBack();
                    UpdateLayout();
                    Check(!firstLoaded.IsPoppedOut && firstLoaded.PopoutWindow == null,
                        $"DockBack seamlessly returned {firstLoaded.DisplayName} to SnapDeck");

                    // Verify undocked position persists across DockBack -> PopOut cycle
                    var entry = SettingsManager.GetOrCreateModuleEntry(_settings, firstLoaded.Id);
                    entry.PopoutLeftPx = 500;
                    entry.PopoutTopPx = 180;
                    entry.HasPopoutPosition = true;
                    PopOutModule(firstLoaded, save: false);
                    firstLoaded.PopoutWindow?.UpdateLayout();
                    if (firstLoaded.PopoutWindow != null)
                    {
                        IntPtr popHwnd = new WindowInteropHelper(firstLoaded.PopoutWindow).Handle;
                        UiHelpers.GetWindowRect(popHwnd, out var popRect);
                        Check(Math.Abs(popRect.Left - 500) <= 2 && Math.Abs(popRect.Top - 180) <= 2,
                            $"PopoutHostWindow restores exact saved undocked position ({popRect.Left},{popRect.Top})");
                    }
                    firstLoaded.PopoutWindow?.DockBack();
                }

                // SD-04: CalQuick Settings host is a Grid hosting its modal overlay scrim
                var cq = _modules.FirstOrDefault(m => string.Equals(m.Id, "calquick", StringComparison.OrdinalIgnoreCase));
                if (cq != null)
                {
                    var cqSet = cq.EnsureSettingsView();
                    Check(cqSet is Grid g && g.Children.Count >= 2, "SD-04: CalQuick embedded Settings hosts its own modal overlay scrim");
                }

                // Verify normal click on rail module icon opens that module (regression test for CancelRailReorder capture bug)
                if (_modules.Count >= 1)
                {
                    CollapseDrawer();
                    UpdateLayout();
                    if (_railModuleControls.TryGetValue(_modules[0].Id, out var firstRailCtrl))
                    {
                        var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(firstRailCtrl.Btn);
                        var inv = peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke) as System.Windows.Automation.Provider.IInvokeProvider;
                        inv?.Invoke();
                        Dispatcher.Invoke(() => { }, DispatcherPriority.Input);
                        UpdateLayout();
                    }
                    Check(IsDrawerVisible && string.Equals(_settings.ActiveRailTab, _modules[0].Id, StringComparison.OrdinalIgnoreCase),
                        $"Clicking rail icon for {_modules[0].DisplayName} opens its docked view");
                }

                // Verify module arranging & A-Z sorting
                if (_modules.Count >= 2)
                {
                    string firstIdBefore = _modules[0].Id;
                    string secondIdBefore = _modules[1].Id;
                    MoveModuleOrder(_modules[0], +1);
                    Check(_modules[0].Id == secondIdBefore && _modules[1].Id == firstIdBefore,
                        "MoveModuleOrder rearranges apps and persists order");
                    SortModulesAlphabetically();
                    Check(string.Compare(_modules[0].DisplayName, _modules[1].DisplayName, StringComparison.OrdinalIgnoreCase) <= 0,
                        "SortModulesAlphabetically sorts apps A-Z");
                }
            }

            // 7. Verify SnapDeck rail window position save & restore
            _settings.PinnedEdge = "Left";
            RebuildHorizontalOrder();
            _settings.HasPixelPosition = true;
            _settings.RailAnchorLeftPx = 220;
            _settings.RailAnchorTopPx = 160;
            RestoreRailAnchorPosition();
            UpdateLayout();
            var dpiCheck = UiHelpers.GetWindowDpi(this);
            int padCheckPx = (int)Math.Round(ShadowPad * _uiScale * dpiCheck.DpiScaleX);
            UiHelpers.GetWindowRect(hwnd, out var restoredRect);
            Check(Math.Abs((restoredRect.Left + padCheckPx) - 220) <= 2 && Math.Abs((restoredRect.Top + padCheckPx) - 160) <= 2,
                $"RestoreRailAnchorPosition restores exact saved window pixel position ({restoredRect.Left + padCheckPx},{restoredRect.Top + padCheckPx})");

            _isShuttingDown = true;
            Close();
            return (ok, details);
        }

        private static bool ContainsTextVisual(DependencyObject root, string needle)
        {
            if (root is TextBlock tb && tb.Text != null &&
                tb.Text.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return true;

            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is DependencyObject dep && ContainsTextVisual(dep, needle))
                    return true;
            }
            return false;
        }

        public void CapturePortfolioScreenshots(string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            Show();
            UpdateLayout();

            void SaveShot(string fileName)
            {
                UpdateLayout();
                Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                double w = Math.Ceiling(_rootGrid.ActualWidth);
                double h = Math.Ceiling(_rootGrid.ActualHeight);
                if (w < 10 || h < 10) return;

                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)Math.Ceiling(w * 2),
                    (int)Math.Ceiling(h * 2),
                    192,
                    192,
                    PixelFormats.Pbgra32);

                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    var vb = new VisualBrush(_rootGrid) { Stretch = Stretch.None };
                    dc.DrawRectangle(vb, null, new Rect(0, 0, w, h));
                }
                rtb.Render(dv);

                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var fs = File.Create(System.IO.Path.Combine(outputDir, fileName));
                enc.Save(fs);
            }

            // 1. Dark Mode — All Docked (or first module) + 48 px Pinned Edge Rail
            ApplyTheme(false);
            _settings.PinnedEdge = "Right";
            RebuildHorizontalOrder();
            ShowAndOpenTab("all");
            SaveShot("snapdeck-all-dark.png");

            // 2. Dark Mode — Single Module (TimePulse or first loaded)
            var tp = _modules.FirstOrDefault(m => string.Equals(m.Id, "timepulse", StringComparison.OrdinalIgnoreCase)) ?? _modules.FirstOrDefault();
            if (tp != null)
            {
                ShowAndOpenTab(tp.Id);
                SaveShot("snapdeck-single-dark.png");
            }

            // 3. Light Mode — All Docked + 48 px Pinned Edge Rail
            ApplyTheme(true);
            ShowAndOpenTab("all");
            SaveShot("snapdeck-all-light.png");

            // 4. Dark Mode — Module Catalog Popover
            ApplyTheme(false);
            RenderCatalogPopoverContent(isLoading: false, releaseInfos: null);
            _drawerScrim.Visibility = Visibility.Visible;
            SaveShot("snapdeck-catalog-dark.png");
            ClosePopover();

            _isShuttingDown = true;
            Close();
        }

        #endregion
    }
}
