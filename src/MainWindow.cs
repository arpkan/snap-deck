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
        private const double MaxBoardDrawerWidth = 1140.0;
        private const double DefaultDrawerHeight = 560.0;
        private const double MinDrawerHeight = 280.0;
        private const double MaxDrawerHeight = 980.0;
        private const double EdgeSnapThresholdDip = 18.0;

        private static readonly string[] PresetColorSwatches =
        {
            "#60CDFF", "#6EE7B7", "#A78BFA", "#FBBF24",
            "#FB923C", "#FB7185", "#2DD4BF", "#38BDF8"
        };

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
        private bool _catalogPopoverOpen;
        private bool _hasPendingCatalogUpdate;
        private double _lockedSettingsHeightDip = DefaultDrawerHeight;
        private List<string> _hotkeyConflicts = new List<string>();

        // ⊞ All Docked Free 8 px Snap-Grid Canvas state (v1.8)
        private const double CanvasSnapUnitDip = 8.0;
        private Grid? _allDockedBoardGrid;
        private Canvas? _allDockedCanvas;
        private int _allDockedRenderedCols = 1;
        private readonly List<string> _allDockedVisibleOrder = new List<string>();
        private readonly Dictionary<string, Border> _allDockedCardMap =
            new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private string? _cardDragModId;
        private FrameworkElement? _cardDragHeader;
        private Point _cardDragStartPt;
        private double _cardDragOriginLeft;
        private double _cardDragOriginTop;
        private bool _cardDragActive;
        private bool _cardDragMoved;
        private string _presetDraftColor = "#FBBF24";

        // In-place live pill/dot references (prevent drawer rebuild on 1 Hz badge ticks — SD-01 / SD-05)
        private Border? _activeHeaderPillBorder;
        private TextBlock? _activeHeaderPillText;
        private string? _activeHeaderPillModId;
        private readonly Dictionary<string, (Border Pill, TextBlock Text)> _allDockedCardPills =
            new Dictionary<string, (Border, TextBlock)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (Ellipse Dot, Button Btn)> _railModuleControls =
            new Dictionary<string, (Ellipse, Button)>(StringComparer.OrdinalIgnoreCase);
        private int _appliedDrawerLeftShiftPx;

        // Dragging state for rail & live swap-as-you-drag module icon reordering
        private bool _isDraggingRail;
        private bool _isRestoringPosition;
        private LoadedModuleInstance? _railReorderMod;
        private Button? _railReorderSourceBtn;
        private Point _railReorderStartPt;
        private bool _railReorderDragging;
        private bool _railReorderChanged;
        private bool _suppressNextRailClick;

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

            // Installed module icons stack (supports live drag-to-reorder)
            _railModulesPanel = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 2, 0, 2) };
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
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                if (e.Key == Key.OemPlus || e.Key == Key.Add)
                {
                    AdjustMonitorScaleDelta(+5);
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.OemMinus || e.Key == Key.Subtract)
                {
                    AdjustMonitorScaleDelta(-5);
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.D0 || e.Key == Key.NumPad0)
                {
                    SetMonitorScalePercent(100);
                    e.Handled = true;
                    return;
                }
            }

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
            // Dispose and unload any existing instance for this DLL FIRST before loading a new
            // collectible AssemblyLoadContext, preventing COM singleton RCW type-identity clashes
            // (e.g. AudioRoute MMDeviceEnumerator / CamTune DirectShow) across reloads.
            string stemId = System.IO.Path.GetFileNameWithoutExtension(dllPath)
                .Replace(".Module", "", StringComparison.OrdinalIgnoreCase)
                .Trim()
                .ToLowerInvariant();

            int existingIdx = _modules.FindIndex(m =>
                string.Equals(m.DllPath, dllPath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(stemId) && string.Equals(m.Id, stemId, StringComparison.OrdinalIgnoreCase)));

            bool wasPoppedOut = false;
            if (existingIdx >= 0)
            {
                var old = _modules[existingIdx];
                wasPoppedOut = old.IsPoppedOut;
                UiHelpers.DetachFromParent(old.MainView);
                UiHelpers.DetachFromParent(old.SettingsView);
                UiHelpers.DetachFromParent(old.SideDrawerView);
                _modules.RemoveAt(existingIdx);
                old.Dispose();
                old = null;

                // Flush lingering COM RCWs from the unloaded collectible ALC before re-activating COM
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            var newInst = LoadSingleModuleInternal(dllPath);

            // Guard against a renamed DLL that reports the same Module.Id as another loaded entry
            int dupIdx = _modules.FindIndex(m =>
                string.Equals(m.Id, newInst.Id, StringComparison.OrdinalIgnoreCase));
            if (dupIdx >= 0)
            {
                var dup = _modules[dupIdx];
                wasPoppedOut = wasPoppedOut || dup.IsPoppedOut;
                UiHelpers.DetachFromParent(dup.MainView);
                UiHelpers.DetachFromParent(dup.SettingsView);
                UiHelpers.DetachFromParent(dup.SideDrawerView);
                _modules.RemoveAt(dupIdx);
                dup.Dispose();
                if (existingIdx < 0) existingIdx = dupIdx;
            }

            if (existingIdx >= 0 && existingIdx <= _modules.Count)
            {
                _modules.Insert(existingIdx, newInst);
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

            try { mod.Module?.SetCompactMode(false); } catch { }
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
            tip += "\nDrag up/down to reorder";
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
            _railReorderChanged = false;
        }

        private void OnRailModulePreviewMouseMove(MouseEventArgs e)
        {
            if (_railReorderMod == null || _railReorderSourceBtn == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishRailReorder(commit: _railReorderChanged);
                return;
            }

            Point pos = e.GetPosition(_railModulesPanel);
            if (!_railReorderDragging)
            {
                if (Math.Abs(pos.Y - _railReorderStartPt.Y) < 4.0) return;
                _railReorderDragging = true;
                _suppressNextRailClick = true;
                _railReorderSourceBtn.Opacity = 0.82;
                _railReorderSourceBtn.Cursor = Cursors.SizeNS;
                _railReorderSourceBtn.BorderThickness = new Thickness(1.5);
                _railReorderSourceBtn.SetResourceReference(Control.BorderBrushProperty, "BrushAccent");
                if (!_railReorderSourceBtn.IsMouseCaptured) _railReorderSourceBtn.CaptureMouse();
            }

            // Live swap-as-you-drag: move the existing Button in-place so capture never breaks
            double slotH = Math.Max(34.0, _railReorderSourceBtn.ActualHeight + 4.0);
            int curIdx = _modules.IndexOf(_railReorderMod);
            int targetIdx = Math.Clamp((int)Math.Floor(pos.Y / slotH), 0, _modules.Count - 1);

            if (curIdx >= 0 && targetIdx != curIdx)
            {
                _modules.RemoveAt(curIdx);
                _modules.Insert(targetIdx, _railReorderMod);
                _railModulesPanel.Children.Remove(_railReorderSourceBtn);
                _railModulesPanel.Children.Insert(targetIdx, _railReorderSourceBtn);
                _railReorderChanged = true;
            }
        }

        private void OnRailModulePreviewMouseUp(MouseButtonEventArgs e)
        {
            if (_railReorderMod == null) return;
            bool wasDragging = _railReorderDragging;
            bool changed = _railReorderChanged;
            FinishRailReorder(commit: changed);

            if (wasDragging)
            {
                _suppressNextRailClick = false;
                e.Handled = true;
            }
        }

        private void FinishRailReorder(bool commit)
        {
            if (_railReorderSourceBtn != null)
            {
                _railReorderSourceBtn.Opacity = 1.0;
                _railReorderSourceBtn.Cursor = Cursors.Hand;
                _railReorderSourceBtn.BorderThickness = new Thickness(0);
                // Only release capture if our reorder drag actually started; never steal ButtonBase's own click capture!
                if (_railReorderDragging && _railReorderSourceBtn.IsMouseCaptured)
                    _railReorderSourceBtn.ReleaseMouseCapture();
            }
            _railReorderMod = null;
            _railReorderSourceBtn = null;
            _railReorderDragging = false;
            _railReorderChanged = false;

            if (commit)
            {
                PersistModuleOrderAndRefresh();
            }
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

        private void SyncModuleOrderToSettings()
        {
            var orderedEntries = new List<ModuleEntry>();
            foreach (var m in _modules)
                orderedEntries.Add(SettingsManager.GetOrCreateModuleEntry(_settings, m.Id));
            foreach (var e in _settings.Modules)
            {
                if (!orderedEntries.Contains(e)) orderedEntries.Add(e);
            }
            _settings.Modules = orderedEntries;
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
                        _drawerBorder.Width = Math.Clamp(_settings.DrawerWidthDip, MinDrawerWidth, GetMaxAllowedDrawerWidthDip(isBoardMode: false));
                        _drawerBorder.Height = _lockedSettingsHeightDip;
                        RenderDeckSettingsView();
                    }
                    else
                    {
                        if (string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase))
                        {
                            var activePreset = GetActiveDashboardPreset();
                            _drawerBorder.Width = Math.Clamp(activePreset.DrawerWidthDip, MinDrawerWidth, GetMaxAllowedDrawerWidthDip(isBoardMode: true));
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
                                var activePreset = GetActiveDashboardPreset();
                                _drawerBorder.Width = Math.Clamp(activePreset.DrawerWidthDip, MinDrawerWidth, GetMaxAllowedDrawerWidthDip(isBoardMode: true));
                                _drawerBorder.Height = _settings.DrawerCustomHeightDip ?? DefaultDrawerHeight;
                                RenderAllDockedView();
                            }
                            else
                            {
                                _drawerBorder.Width = Math.Clamp(_settings.DrawerWidthDip, MinDrawerWidth, GetMaxAllowedDrawerWidthDip(isBoardMode: false));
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
                try { mod.Module?.SetCompactMode(false); } catch { }
                UiHelpers.DetachFromParent(mod.MainView);
                _drawerBodyHost.Children.Add(mod.MainView);
            }
        }

        private double GetMaxAllowedDrawerWidthDip(bool isBoardMode)
        {
            double ceiling = isBoardMode ? MaxBoardDrawerWidth : MaxDrawerWidth;
            try
            {
                var mi = UiHelpers.GetMonitorInfoForWindow(this);
                var dpi = UiHelpers.GetWindowDpi(this);
                double scaleX = (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0) * Math.Max(0.85, _uiScale);
                double workWidthDip = mi.rcWork.Width / scaleX;
                if (workWidthDip > 400.0)
                {
                    double avail = Math.Floor(workWidthDip - RailWidthDip - DrawerGapDip - (ShadowPad * 2) - 16.0);
                    return Math.Clamp(avail, MinDrawerWidth, ceiling);
                }
            }
            catch { }
            return ceiling;
        }

        private DashboardPreset GetActiveDashboardPreset()
        {
            var found = _settings.DashboardPresets.FirstOrDefault(p =>
                string.Equals(p.Id, _settings.ActiveDashboardPresetId, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;

            found = _settings.DashboardPresets.FirstOrDefault();
            if (found != null)
            {
                _settings.ActiveDashboardPresetId = found.Id;
                return found;
            }

            _settings.DashboardPresets = SettingsManager.CreateDefaultDashboardPresets();
            _settings.ActiveDashboardPresetId = "all";
            return _settings.DashboardPresets[0];
        }

        private static int ResolveEffectiveAllDockedColumns(string layoutMode, double drawerWidthDip)
        {
            string norm = SettingsManager.NormalizeLayoutMode(layoutMode);
            return norm switch
            {
                "Stack1Col" => 1,
                "Bento2Col" => 2,
                "Board3Col" => 3,
                _ => drawerWidthDip < 560.0 ? 1 : (drawerWidthDip < 880.0 ? 2 : 3)
            };
        }

        private int GetCardSpanForActivePreset(string moduleId, int maxCols)
        {
            if (maxCols <= 1) return 1;
            var preset = GetActiveDashboardPreset();
            if (preset.CardSpans != null && preset.CardSpans.TryGetValue(moduleId, out int span))
                return Math.Clamp(span, 1, Math.Min(2, maxCols));
            return 1;
        }

        private bool IsModuleFullInActivePreset(string moduleId)
        {
            var preset = GetActiveDashboardPreset();
            return preset.FullModuleIds != null &&
                   preset.FullModuleIds.Any(id => string.Equals(id, moduleId, StringComparison.OrdinalIgnoreCase));
        }

        private void SetAllDockedLayoutMode(string mode)
        {
            string norm = SettingsManager.NormalizeLayoutMode(mode);
            var preset = GetActiveDashboardPreset();
            _settings.AllDockedLayoutMode = norm;
            preset.LayoutMode = norm;

            double maxBoard = GetMaxAllowedDrawerWidthDip(isBoardMode: true);
            double targetW = norm switch
            {
                "Stack1Col" => 380.0,
                "Bento2Col" => 720.0,
                "Board3Col" => 980.0,
                _ => _drawerBorder.Width
            };
            targetW = Math.Clamp(targetW, MinDrawerWidth, maxBoard);
            preset.DrawerWidthDip = Math.Round(targetW);

            SaveSettings();
            ExecuteWithZeroRailShift(() =>
            {
                _drawerBorder.Width = targetW;
                if (!_settingsOpen && string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase))
                    RenderAllDockedView();
            });
        }

        private void ApplyDashboardPreset(string presetId, bool showToast = false)
        {
            var preset = _settings.DashboardPresets.FirstOrDefault(p =>
                string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
            if (preset == null) return;

            _settings.ActiveDashboardPresetId = preset.Id;
            _settings.AllDockedLayoutMode = SettingsManager.NormalizeLayoutMode(preset.LayoutMode);
            double targetW = Math.Clamp(preset.DrawerWidthDip, MinDrawerWidth, GetMaxAllowedDrawerWidthDip(isBoardMode: true));
            SaveSettings();

            ExecuteWithZeroRailShift(() =>
            {
                _drawerBorder.Width = targetW;
                if (!_settingsOpen && string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase))
                    RenderAllDockedView();
            });

            if (showToast) ShowToast($"Applied preset \"{preset.Name}\"");
        }

        private static double SnapToGrid(double value) =>
            Math.Round(value / CanvasSnapUnitDip) * CanvasSnapUnitDip;

        private void ToggleCardSpan(string moduleId)
        {
            var preset = GetActiveDashboardPreset();
            int cur = GetCardSpanForActivePreset(moduleId, _allDockedRenderedCols);
            int next = cur >= 2 ? 1 : 2;
            preset.CardSpans[moduleId.ToLowerInvariant()] = next;
            preset.CardCanvasPositions.Clear();
            SaveSettings();
            RenderAllDockedView();
        }

        private void TidyAllDockedCanvas()
        {
            var preset = GetActiveDashboardPreset();
            preset.CardCanvasPositions.Clear();
            SaveSettings();
            RenderAllDockedView();
            ShowToast("Tidied board to compact masonry grid");
        }

        private void ToggleCardCompactMode(string moduleId)
        {
            var preset = GetActiveDashboardPreset();
            int idx = preset.FullModuleIds.FindIndex(id => string.Equals(id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                preset.FullModuleIds.RemoveAt(idx);
            else
                preset.FullModuleIds.Add(moduleId.ToLowerInvariant());

            SaveSettings();
            RenderAllDockedView();
        }

        private void RenderAllDockedView()
        {
            CancelCardDrag();
            DetachAllHostedViewsFromDrawer();
            _drawerTitleStack.Children.Clear();
            _drawerActionsStack.Children.Clear();
            _allDockedCardMap.Clear();
            _allDockedVisibleOrder.Clear();
            _allDockedBoardGrid = null;
            _allDockedCanvas = null;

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

            var activePreset = GetActiveDashboardPreset();
            string activeMode = SettingsManager.NormalizeLayoutMode(activePreset.LayoutMode);
            _settings.AllDockedLayoutMode = activeMode;
            int cols = ResolveEffectiveAllDockedColumns(activeMode, _drawerBorder.Width);
            _allDockedRenderedCols = cols;

            var rootStack = new Grid();
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 0: Preset pills
            rootStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 1: 4-mode layout bar
            rootStack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Row 2: Cards

            // Row 0: User-Saved Dashboard Preset Pill Strip
            var presetRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var preset in _settings.DashboardPresets)
            {
                presetRow.Children.Add(CreateDashboardPresetPill(preset));
            }
            var savePresetBtn = UiHelpers.CreateFluentPillButton("+ Save Preset", isPrimary: false, height: 28, fontSize: 11.5);
            savePresetBtn.Padding = new Thickness(12, 0, 12, 0);
            savePresetBtn.Margin = new Thickness(0, 0, 0, 5);
            savePresetBtn.ToolTip = "Save current board layout, module selection, spans, and Compact/Full states as a preset";
            savePresetBtn.Click += (_, _) => OpenSavePresetPopover();
            presetRow.Children.Add(savePresetBtn);
            Grid.SetRow(presetRow, 0);
            rootStack.Children.Add(presetRow);

            // Row 1: 4-Mode Layout Segmented Switcher (Auto | 1-Col | 2-Col | 3-Col)
            var layoutBar = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            layoutBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layoutBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var modeGroup = new StackPanel { Orientation = Orientation.Horizontal };
            var modeDefs = new (string Id, string Label, string Tip)[]
            {
                ("Auto",      "Auto",  "Responsive columns (<560 px: 1-Col, 560–880 px: 2-Col, ≥880 px: 3-Col)"),
                ("Stack1Col", "1-Col", "1-Col Stack (380 px)"),
                ("Bento2Col", "2-Col", "2-Col Bento (720 px)"),
                ("Board3Col", "3-Col", "3-Col Board (980 px)")
            };
            foreach (var md in modeDefs)
            {
                bool isAct = string.Equals(activeMode, md.Id, StringComparison.OrdinalIgnoreCase);
                var mBtn = CreateBoardSegmentButton(md.Label, isAct, md.Tip);
                mBtn.Margin = new Thickness(0, 0, 4, 0);
                string capturedMode = md.Id;
                mBtn.Click += (_, _) => SetAllDockedLayoutMode(capturedMode);
                modeGroup.Children.Add(mBtn);
            }
            if (cols > 1)
            {
                var tidyBtn = CreateBoardSegmentButton("Tidy", false, "Auto-pack all cards tightly into masonry columns (8 px grid)");
                tidyBtn.Margin = new Thickness(4, 0, 0, 0);
                tidyBtn.Click += (_, _) => TidyAllDockedCanvas();
                modeGroup.Children.Add(tidyBtn);
            }
            Grid.SetColumn(modeGroup, 0);
            layoutBar.Children.Add(modeGroup);

            if (_drawerBorder.Width >= 460.0)
            {
                var hintTb = new TextBlock
                {
                    Text = cols > 1
                        ? "Drag headers freely (8 px snap grid) · Double-click for Full/Compact"
                        : "Drag headers to reorder · Double-click for Full/Compact",
                    FontSize = 10,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(8, 0, 2, 0),
                    Opacity = 0.78
                };
                hintTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                Grid.SetColumn(hintTb, 1);
                layoutBar.Children.Add(hintTb);
            }

            Grid.SetRow(layoutBar, 1);
            rootStack.Children.Add(layoutBar);

            var sv = UiHelpers.CreateSlimScrollViewer();
            var visibleModules = GetModulesForActivePreset();

            if (_modules.Count == 0)
            {
                sv.Content = CreateEmptyOnboardingCard();
            }
            else if (visibleModules.Count == 0)
            {
                var emptyScene = new TextBlock
                {
                    Text = "No installed modules match this preset yet. Open the Module Catalog (+) to install widgets.",
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(6, 16, 6, 16)
                };
                emptyScene.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                sv.Content = emptyScene;
            }
            else if (cols == 1)
            {
                var boardGrid = new Grid();
                boardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                _allDockedBoardGrid = boardGrid;

                foreach (var mod in visibleModules)
                {
                    _allDockedVisibleOrder.Add(mod.Id);
                    var card = CreateAllDockedModuleCard(mod, cols);
                    _allDockedCardMap[mod.Id] = card;
                    boardGrid.Children.Add(card);
                }

                PackAllDockedCardsInPlace();
                sv.Content = boardGrid;
            }
            else
            {
                double innerW = Math.Max(320.0, _drawerBorder.Width - 36.0);
                var canvas = new Canvas
                {
                    Width = innerW,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent,
                    ClipToBounds = false
                };
                _allDockedCanvas = canvas;

                foreach (var mod in visibleModules)
                {
                    _allDockedVisibleOrder.Add(mod.Id);
                    var card = CreateAllDockedModuleCard(mod, cols);
                    card.Margin = new Thickness(0);
                    card.SizeChanged += (_, _) => UpdateAllDockedCanvasHeight();
                    _allDockedCardMap[mod.Id] = card;
                    canvas.Children.Add(card);
                }

                PackAllDockedCardsInPlace();
                sv.Content = canvas;
            }

            Grid.SetRow(sv, 2);
            rootStack.Children.Add(sv);
            _drawerBodyHost.Children.Add(rootStack);
        }

        private DrawingBrush CreateCanvasSnapDotGridBrush()
        {
            var dotColor = _isLightTheme
                ? Color.FromArgb(0x38, 0x16, 0x1B, 0x26)
                : Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF);
            var dot = new GeometryDrawing
            {
                Brush = new SolidColorBrush(dotColor),
                Geometry = new EllipseGeometry(new Point(8, 8), 1.1, 1.1)
            };
            var brush = new DrawingBrush
            {
                Drawing = dot,
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 16, 16),
                ViewportUnits = BrushMappingMode.Absolute
            };
            brush.Freeze();
            return brush;
        }

        private void UpdateAllDockedCanvasHeight(double extraBottomDip = 12.0)
        {
            if (_allDockedCanvas == null) return;
            double maxBottom = 160.0;
            foreach (string modId in _allDockedVisibleOrder)
            {
                if (!_allDockedCardMap.TryGetValue(modId, out var card)) continue;
                double top = Canvas.GetTop(card);
                if (double.IsNaN(top)) top = 0;
                double h = card.ActualHeight > 1 ? card.ActualHeight : card.DesiredSize.Height;
                if (h < 40) h = 110;
                maxBottom = Math.Max(maxBottom, top + h);
            }
            _allDockedCanvas.Height = Math.Ceiling(maxBottom + extraBottomDip);
        }

        private void PackAllDockedCardsInPlace()
        {
            int cols = Math.Max(1, _allDockedRenderedCols);
            var preset = GetActiveDashboardPreset();

            if (cols == 1 && _allDockedBoardGrid != null)
            {
                _allDockedBoardGrid.RowDefinitions.Clear();
                int row = 0;
                foreach (string modId in _allDockedVisibleOrder)
                {
                    if (!_allDockedCardMap.TryGetValue(modId, out var card)) continue;
                    _allDockedBoardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetRow(card, row);
                    Grid.SetColumn(card, 0);
                    Grid.SetColumnSpan(card, 1);
                    row++;
                }
                return;
            }

            if (_allDockedCanvas == null) return;

            double canvasW = Math.Max(320.0, _allDockedCanvas.Width);
            double gutter = CanvasSnapUnitDip; // 8 DIP base Fluent gutter
            double colW = Math.Max(180.0, Math.Floor(((canvasW - (cols - 1) * gutter) / cols) / CanvasSnapUnitDip) * CanvasSnapUnitDip);

            // Track masonry bottom Y per column for any unpositioned cards (zero dead gaps!)
            double[] colBottomY = new double[cols];

            // Seed column bottoms from already-saved positions so newly added cards pack neatly below them
            foreach (string modId in _allDockedVisibleOrder)
            {
                if (!_allDockedCardMap.TryGetValue(modId, out var card)) continue;
                string key = modId.ToLowerInvariant();
                var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, modId, StringComparison.OrdinalIgnoreCase));
                int span = (mod != null && !mod.IsPoppedOut) ? Math.Clamp(GetCardSpanForActivePreset(modId, cols), 1, cols) : 1;
                double cardW = span >= 2 ? Math.Min(canvasW, colW * span + gutter * (span - 1)) : colW;

                card.Width = cardW;
                Grid.SetColumnSpan(card, span); // Keep Grid.ColumnSpan metadata synced for tests
                card.Measure(new Size(cardW, double.PositiveInfinity));
                double measuredH = Math.Max(68.0, card.DesiredSize.Height);

                if (preset.CardCanvasPositions.TryGetValue(key, out var saved) && saved != null)
                {
                    double clampedX = SnapToGrid(Math.Clamp(saved.X, 0, Math.Max(0, canvasW - cardW)));
                    double clampedY = SnapToGrid(Math.Max(0, saved.Y));
                    Canvas.SetLeft(card, clampedX);
                    Canvas.SetTop(card, clampedY);
                    Panel.SetZIndex(card, 2);

                    int startCol = Math.Clamp((int)Math.Round(clampedX / (colW + gutter)), 0, cols - 1);
                    int endCol = Math.Clamp((int)Math.Floor((clampedX + cardW - 1) / (colW + gutter)), startCol, cols - 1);
                    double bottom = SnapToGrid(clampedY + measuredH + gutter);
                    for (int c = startCol; c <= endCol; c++)
                        colBottomY[c] = Math.Max(colBottomY[c], bottom);
                }
            }

            // Place any unpositioned cards using tight zero-gap masonry packing onto the 8 px grid
            foreach (string modId in _allDockedVisibleOrder)
            {
                if (!_allDockedCardMap.TryGetValue(modId, out var card)) continue;
                string key = modId.ToLowerInvariant();
                if (preset.CardCanvasPositions.ContainsKey(key)) continue;

                var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, modId, StringComparison.OrdinalIgnoreCase));
                int span = (mod != null && !mod.IsPoppedOut) ? Math.Clamp(GetCardSpanForActivePreset(modId, cols), 1, cols) : 1;
                double cardW = span >= 2 ? Math.Min(canvasW, colW * span + gutter * (span - 1)) : colW;

                card.Measure(new Size(cardW, double.PositiveInfinity));
                double measuredH = Math.Max(68.0, card.DesiredSize.Height);

                double x, y;
                if (span >= 2)
                {
                    x = 0;
                    y = SnapToGrid(colBottomY.Max());
                    double nextBottom = SnapToGrid(y + measuredH + gutter);
                    for (int c = 0; c < cols; c++) colBottomY[c] = nextBottom;
                }
                else
                {
                    int bestCol = 0;
                    for (int c = 1; c < cols; c++)
                    {
                        if (colBottomY[c] < colBottomY[bestCol]) bestCol = c;
                    }
                    x = SnapToGrid(bestCol * (colW + gutter));
                    y = SnapToGrid(colBottomY[bestCol]);
                    colBottomY[bestCol] = SnapToGrid(y + measuredH + gutter);
                }

                Canvas.SetLeft(card, x);
                Canvas.SetTop(card, y);
                Panel.SetZIndex(card, 2);
                preset.CardCanvasPositions[key] = new CanvasCardPos(x, y, cardW);
            }

            UpdateAllDockedCanvasHeight();
        }

        private List<LoadedModuleInstance> GetModulesForActivePreset()
        {
            var preset = GetActiveDashboardPreset();
            bool isAllBuiltIn = string.Equals(preset.Id, "all", StringComparison.OrdinalIgnoreCase);

            var byId = _modules.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
            var ordered = new List<LoadedModuleInstance>();
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // For built-in "all", respect the user's primary _modules order (synced with side rail),
            // unless the user reordered cards while in "all" (which keeps both in sync).
            if (isAllBuiltIn)
            {
                foreach (var mod in _modules)
                {
                    if (added.Add(mod.Id)) ordered.Add(mod);
                }
                return ordered;
            }

            foreach (string id in preset.ModuleIds)
            {
                if (byId.TryGetValue(id, out var mod) && added.Add(mod.Id))
                    ordered.Add(mod);
            }
            return ordered;
        }

        private Button CreateBoardSegmentButton(string label, bool active, string tooltip)
        {
            var btn = new Button
            {
                Content = label,
                Height = 26,
                Padding = new Thickness(11, 0, 11, 0),
                FontSize = 11.5,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                ToolTip = tooltip,
                Cursor = Cursors.Hand,
                Focusable = true,
                BorderThickness = new Thickness(1)
            };
            btn.Template = UiHelpers.CreatePillButtonTemplate(7);
            if (active)
            {
                btn.SetResourceReference(Control.BackgroundProperty, "BrushAccentBg");
                btn.SetResourceReference(Control.ForegroundProperty, "BrushAccent");
                btn.SetResourceReference(Control.BorderBrushProperty, "BrushAccent");
            }
            else
            {
                btn.SetResourceReference(Control.BackgroundProperty, "BrushControlBg");
                btn.SetResourceReference(Control.ForegroundProperty, "BrushTextSecondary");
                btn.SetResourceReference(Control.BorderBrushProperty, "BrushControlBorder");
            }
            return btn;
        }

        private UIElement CreateDashboardPresetPill(DashboardPreset preset)
        {
            bool active = string.Equals(_settings.ActiveDashboardPresetId, preset.Id, StringComparison.OrdinalIgnoreCase);
            var pill = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Height = 28,
                Margin = new Thickness(0, 0, 6, 5),
                Cursor = Cursors.Hand
            };
            if (active)
            {
                pill.SetResourceReference(Border.BackgroundProperty, "BrushAccentBg");
                pill.SetResourceReference(Border.BorderBrushProperty, "BrushAccent");
            }
            else
            {
                pill.SetResourceReference(Border.BackgroundProperty, "BrushControlBg");
                pill.SetResourceReference(Border.BorderBrushProperty, "BrushControlBorder");
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var mainBtn = new Button
            {
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 0, preset.IsBuiltIn ? 11 : 6, 0),
                Height = 26,
                Cursor = Cursors.Hand,
                Focusable = true,
                ToolTip = $"Apply \"{preset.Name}\" preset ({preset.LayoutMode}, {Math.Round(preset.DrawerWidthDip)} px)"
            };
            mainBtn.Template = UiHelpers.CreatePillButtonTemplate(7);
            var btnContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var dot = new Ellipse
            {
                Width = 7.5,
                Height = 7.5,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            try { dot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(preset.ColorHex)); }
            catch { dot.SetResourceReference(Shape.FillProperty, "BrushAccent"); }
            btnContent.Children.Add(dot);

            var lbl = new TextBlock
            {
                Text = preset.Name,
                FontSize = 12,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, active ? "BrushAccent" : "BrushTextPrimary");
            btnContent.Children.Add(lbl);
            mainBtn.Content = btnContent;
            string capturedId = preset.Id;
            mainBtn.Click += (_, _) => ApplyDashboardPreset(capturedId);
            row.Children.Add(mainBtn);

            if (!preset.IsBuiltIn)
            {
                var delBtn = new Button
                {
                    Content = "×",
                    FontSize = 12,
                    Width = 22,
                    Height = 24,
                    Margin = new Thickness(0, 0, 4, 0),
                    Padding = new Thickness(0),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand,
                    Focusable = true,
                    ToolTip = $"Delete \"{preset.Name}\" preset"
                };
                delBtn.SetResourceReference(Control.ForegroundProperty, "BrushTextSecondary");
                delBtn.Template = UiHelpers.CreateRoundedButtonTemplate(5);
                delBtn.Click += (_, _) => DeleteDashboardPresetWithUndo(capturedId);
                row.Children.Add(delBtn);
            }

            pill.Child = row;
            return pill;
        }

        private void DeleteDashboardPresetWithUndo(string presetId)
        {
            int idx = _settings.DashboardPresets.FindIndex(p =>
                !p.IsBuiltIn && string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return;

            var removed = _settings.DashboardPresets[idx].Clone();
            bool wasActive = string.Equals(_settings.ActiveDashboardPresetId, removed.Id, StringComparison.OrdinalIgnoreCase);
            _settings.DashboardPresets.RemoveAt(idx);
            if (wasActive)
            {
                _settings.ActiveDashboardPresetId = "all";
                var allP = GetActiveDashboardPreset();
                _settings.AllDockedLayoutMode = SettingsManager.NormalizeLayoutMode(allP.LayoutMode);
            }
            SaveSettings();

            ExecuteWithZeroRailShift(() =>
            {
                if (wasActive)
                {
                    var allP = GetActiveDashboardPreset();
                    _drawerBorder.Width = Math.Clamp(allP.DrawerWidthDip, MinDrawerWidth, GetMaxAllowedDrawerWidthDip(isBoardMode: true));
                }
                if (!_settingsOpen && string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase))
                    RenderAllDockedView();
            });

            ShowToast($"Deleted preset \"{removed.Name}\"", "Undo", () =>
            {
                if (_settings.DashboardPresets.Any(p => string.Equals(p.Id, removed.Id, StringComparison.OrdinalIgnoreCase)))
                    return;
                int insertAt = Math.Clamp(idx, 0, _settings.DashboardPresets.Count);
                _settings.DashboardPresets.Insert(insertAt, removed);
                if (wasActive) ApplyDashboardPreset(removed.Id);
                else
                {
                    SaveSettings();
                    if (!_settingsOpen && string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase))
                        RenderAllDockedView();
                }
                ShowToast($"Restored preset \"{removed.Name}\"");
            }, durationMs: 4500);
        }

        private void OpenSavePresetPopover()
        {
            var active = GetActiveDashboardPreset();
            bool canUpdateInPlace = !active.IsBuiltIn;
            _presetDraftColor = string.IsNullOrWhiteSpace(active.ColorHex) ? "#FBBF24" : active.ColorHex;

            var root = new StackPanel();

            // Header
            var hdr = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hTitle = new TextBlock
            {
                Text = "Save Dashboard Preset",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            hTitle.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(hTitle, 0);
            hdr.Children.Add(hTitle);

            var closeBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateCloseIcon(), "Close (Esc)", 26, 6);
            closeBtn.Click += (_, _) => ClosePopover();
            Grid.SetColumn(closeBtn, 1);
            hdr.Children.Add(closeBtn);
            root.Children.Add(hdr);

            // Name input
            var nameLbl = new TextBlock { Text = "PRESET NAME", FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            nameLbl.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            root.Children.Add(nameLbl);

            var nameBox = new TextBox
            {
                Text = canUpdateInPlace ? active.Name : string.Empty,
                Height = 30,
                Padding = new Thickness(8, 5, 8, 5),
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(1)
            };
            nameBox.SetResourceReference(Control.BackgroundProperty, "BrushControlBg");
            nameBox.SetResourceReference(Control.ForegroundProperty, "BrushTextPrimary");
            nameBox.SetResourceReference(Control.BorderBrushProperty, "BrushControlBorder");
            nameBox.SetResourceReference(TextBoxBase.CaretBrushProperty, "BrushTextPrimary");
            root.Children.Add(nameBox);

            // 8-color dot swatch picker
            var colorLbl = new TextBlock { Text = "COLOR TAG", FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            colorLbl.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            root.Children.Add(colorLbl);

            var swatchPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var swatchBorders = new List<(string Hex, Border Bd)>();
            foreach (string hex in PresetColorSwatches)
            {
                string capturedHex = hex;
                var outer = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Margin = new Thickness(0, 0, 6, 0),
                    Padding = new Thickness(2),
                    BorderThickness = new Thickness(2),
                    Cursor = Cursors.Hand
                };
                var inner = new Ellipse { Width = 14, Height = 14 };
                try { inner.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); } catch { }
                outer.Child = inner;
                outer.MouseLeftButtonUp += (_, _) =>
                {
                    _presetDraftColor = capturedHex;
                    foreach (var sw in swatchBorders)
                    {
                        if (string.Equals(sw.Hex, _presetDraftColor, StringComparison.OrdinalIgnoreCase))
                            sw.Bd.SetResourceReference(Border.BorderBrushProperty, "BrushTextPrimary");
                        else
                            sw.Bd.BorderBrush = Brushes.Transparent;
                    }
                };
                if (string.Equals(hex, _presetDraftColor, StringComparison.OrdinalIgnoreCase))
                    outer.SetResourceReference(Border.BorderBrushProperty, "BrushTextPrimary");
                else
                    outer.BorderBrush = Brushes.Transparent;
                swatchBorders.Add((hex, outer));
                swatchPanel.Children.Add(outer);
            }
            root.Children.Add(swatchPanel);

            // Included modules checklist
            var modLbl = new TextBlock { Text = "INCLUDED WIDGETS", FontSize = 10, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            modLbl.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            root.Children.Add(modLbl);

            var currentSet = new HashSet<string>(GetModulesForActivePreset().Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
            var checks = new List<(string Id, CheckBox Cb)>();
            var checksWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var mod in _modules)
            {
                var cb = new CheckBox
                {
                    Content = mod.DisplayName,
                    IsChecked = currentSet.Count == 0 || currentSet.Contains(mod.Id),
                    Margin = new Thickness(0, 0, 12, 5),
                    FontSize = 11.5
                };
                cb.SetResourceReference(Control.ForegroundProperty, "BrushTextPrimary");
                checks.Add((mod.Id, cb));
                checksWrap.Children.Add(cb);
            }
            root.Children.Add(checksWrap);

            // Snapshot summary
            string modeLabel = SettingsManager.NormalizeLayoutMode(active.LayoutMode) switch
            {
                "Stack1Col" => "1-Col",
                "Bento2Col" => "2-Col Bento",
                "Board3Col" => "3-Col Board",
                _ => "Auto"
            };
            var summaryTb = new TextBlock
            {
                Text = $"Captures {modeLabel} · {Math.Round(_drawerBorder.Width)} px · current card order, spans & Compact/Full states.",
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            summaryTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            root.Children.Add(summaryTb);

            // Action row
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = UiHelpers.CreateFluentPillButton("Cancel", false, 26, 11);
            cancelBtn.Margin = new Thickness(0, 0, 6, 0);
            cancelBtn.Click += (_, _) => ClosePopover();
            actions.Children.Add(cancelBtn);

            void CommitSave(bool updateExisting)
            {
                string rawName = (nameBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(rawName))
                {
                    rawName = $"Preset {_settings.DashboardPresets.Count + 1}";
                }
                var selectedIds = checks.Where(c => c.Cb.IsChecked == true).Select(c => c.Id.ToLowerInvariant()).ToList();
                if (selectedIds.Count == 0)
                {
                    ShowToast("Select at least one module for the preset");
                    return;
                }

                // Preserve visible drag order first, then any newly checked modules
                var orderedIds = _allDockedVisibleOrder
                    .Where(id => selectedIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                    .Select(id => id.ToLowerInvariant())
                    .ToList();
                foreach (var id in selectedIds)
                {
                    if (!orderedIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                        orderedIds.Add(id);
                }

                var spansCopy = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in active.CardSpans)
                {
                    if (orderedIds.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                        spansCopy[kv.Key.ToLowerInvariant()] = Math.Clamp(kv.Value, 1, 2);
                }
                var canvasPosCopy = new Dictionary<string, CanvasCardPos>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in active.CardCanvasPositions)
                {
                    if (orderedIds.Contains(kv.Key, StringComparer.OrdinalIgnoreCase) && kv.Value != null)
                        canvasPosCopy[kv.Key.ToLowerInvariant()] = kv.Value.Clone();
                }
                var fullCopy = active.FullModuleIds
                    .Where(id => orderedIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                    .Select(id => id.ToLowerInvariant())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (updateExisting && !active.IsBuiltIn)
                {
                    active.Name = rawName;
                    active.ColorHex = _presetDraftColor;
                    active.LayoutMode = SettingsManager.NormalizeLayoutMode(_settings.AllDockedLayoutMode);
                    active.DrawerWidthDip = Math.Round(_drawerBorder.Width);
                    active.ModuleIds = orderedIds;
                    active.CardSpans = spansCopy;
                    active.CardCanvasPositions = canvasPosCopy;
                    active.FullModuleIds = fullCopy;
                    SaveSettings();
                    ClosePopover();
                    RenderAllDockedView();
                    ShowToast($"Updated preset \"{active.Name}\"");
                }
                else
                {
                    string slug = new string(rawName.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
                    if (string.IsNullOrEmpty(slug)) slug = "preset";
                    string uniqueId = slug;
                    int suffix = 2;
                    while (_settings.DashboardPresets.Any(p => string.Equals(p.Id, uniqueId, StringComparison.OrdinalIgnoreCase)))
                    {
                        uniqueId = $"{slug}-{suffix++}";
                    }
                    var created = new DashboardPreset
                    {
                        Id = uniqueId,
                        Name = rawName,
                        ColorHex = _presetDraftColor,
                        IsBuiltIn = false,
                        LayoutMode = SettingsManager.NormalizeLayoutMode(_settings.AllDockedLayoutMode),
                        DrawerWidthDip = Math.Round(_drawerBorder.Width),
                        ModuleIds = orderedIds,
                        CardSpans = spansCopy,
                        CardCanvasPositions = canvasPosCopy,
                        FullModuleIds = fullCopy
                    };
                    _settings.DashboardPresets.Add(created);
                    _settings.ActiveDashboardPresetId = created.Id;
                    SaveSettings();
                    ClosePopover();
                    RenderAllDockedView();
                    ShowToast($"Saved preset \"{created.Name}\"");
                }
            }

            if (canUpdateInPlace)
            {
                var updateBtn = UiHelpers.CreateFluentPillButton("Save Changes", false, 26, 11);
                updateBtn.Margin = new Thickness(0, 0, 6, 0);
                updateBtn.Click += (_, _) => CommitSave(updateExisting: true);
                actions.Children.Add(updateBtn);
            }

            var saveBtn = UiHelpers.CreateFluentPillButton(canUpdateInPlace ? "Save as New" : "Save Preset", true, 26, 11);
            saveBtn.Click += (_, _) => CommitSave(updateExisting: false);
            actions.Children.Add(saveBtn);

            root.Children.Add(actions);

            _catalogPopoverOpen = false;
            _drawerPopoverCard.Child = root;
            _drawerScrim.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                nameBox.Focus();
                nameBox.SelectAll();
            }));
        }

        private Border CreateAllDockedModuleCard(LoadedModuleInstance mod, int cols)
        {
            bool isMultiCol = cols > 1;
            int span = GetCardSpanForActivePreset(mod.Id, cols);
            bool isFull = IsModuleFullInActivePreset(mod.Id);

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = isMultiCol ? new Thickness(4) : new Thickness(0, 0, 0, 8),
                Tag = mod.Id
            };
            card.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
            card.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");

            var sp = new StackPanel();

            // Draggable Card Header (free 2D live swap-as-you-drag + Alt+Arrow keyboard accessibility, zero ↑/↓ clutter)
            var hdr = new Grid
            {
                Margin = new Thickness(0, 0, 0, 6),
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                Focusable = true,
                Tag = mod.Id
            };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var grip = new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 11,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.55,
                ToolTip = "Drag card to rearrange (or Alt+Arrow keys)"
            };
            grip.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            left.Children.Add(grip);

            var icon = UiHelpers.CreateModuleIconVisual(mod, 16);
            if (icon is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 6, 0);
            left.Children.Add(icon);

            var nameTb = new TextBlock
            {
                Text = mod.DisplayName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = $"Open {mod.DisplayName} single view"
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            nameTb.MouseLeftButtonUp += (_, ev) =>
            {
                if (!_cardDragMoved)
                {
                    ev.Handled = true;
                    ShowAndOpenTab(mod.Id);
                }
            };
            left.Children.Add(nameTb);

            var (cardPill, cardPillText) = CreateLivePillBadge(mod);
            _allDockedCardPills[mod.Id] = (cardPill, cardPillText);
            left.Children.Add(cardPill);

            Grid.SetColumn(left, 0);
            hdr.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            if (!mod.IsPoppedOut && mod.LoadStatus == ModuleLoadStatus.Loaded)
            {
                if (isMultiCol)
                {
                    var spanBtn = CreateCardHeaderToggleButton("↔", span >= 2,
                        span >= 2 ? "Reset to 1× column width" : "Span 2 columns");
                    spanBtn.Margin = new Thickness(0, 0, 3, 0);
                    string capId = mod.Id;
                    spanBtn.Click += (_, _) => ToggleCardSpan(capId);
                    right.Children.Add(spanBtn);
                }

                var densityBtn = CreateCardHeaderToggleButton(isFull ? "⤡" : "⤢", isFull,
                    isFull ? "Switch to Compact view (double-click header)" : "Expand to Full view (double-click header)");
                densityBtn.Margin = new Thickness(0, 0, 3, 0);
                string capCompactId = mod.Id;
                densityBtn.Click += (_, _) => ToggleCardCompactMode(capCompactId);
                right.Children.Add(densityBtn);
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
                var popBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreatePopoutIcon(13), "Pop out to floating window", 26, 6);
                popBtn.Click += (_, _) => PopOutModule(mod);
                right.Children.Add(popBtn);
            }

            Grid.SetColumn(right, 1);
            hdr.Children.Add(right);

            // Wire free 2D drag-and-drop & double-click Compact/Full & Alt+Arrow keyboard reordering
            string dragModId = mod.Id;
            hdr.PreviewMouseLeftButtonDown += (s, ev) => OnCardHeaderMouseDown(dragModId, hdr, ev);
            hdr.PreviewMouseMove += (s, ev) => OnCardHeaderMouseMove(hdr, ev);
            hdr.PreviewMouseLeftButtonUp += (s, ev) => OnCardHeaderMouseUp(hdr, ev);
            hdr.LostMouseCapture += (s, ev) => FinishCardDrag(commit: true);
            hdr.PreviewKeyDown += (s, ev) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
                {
                    if (_allDockedRenderedCols > 1 && _allDockedCanvas != null)
                    {
                        var (dx, dy) = ev.Key switch
                        {
                            Key.Left => (-CanvasSnapUnitDip * 2, 0.0),
                            Key.Right => (CanvasSnapUnitDip * 2, 0.0),
                            Key.Up => (0.0, -CanvasSnapUnitDip * 2),
                            Key.Down => (0.0, CanvasSnapUnitDip * 2),
                            _ => (0.0, 0.0)
                        };
                        if (dx != 0 || dy != 0)
                        {
                            NudgeCardOnCanvas(dragModId, dx, dy);
                            ev.Handled = true;
                        }
                    }
                    else
                    {
                        int delta = ev.Key switch
                        {
                            Key.Left or Key.Up => -1,
                            Key.Right or Key.Down => +1,
                            _ => 0
                        };
                        if (delta != 0)
                        {
                            MoveCardInActivePreset(dragModId, delta);
                            ev.Handled = true;
                        }
                    }
                }
            };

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
                try { mod.Module?.SetCompactMode(!isFull); } catch { }
                UiHelpers.DetachFromParent(mod.MainView);
                sp.Children.Add(mod.MainView);
            }

            card.Child = sp;
            return card;
        }

        private Button CreateCardHeaderToggleButton(string glyph, bool active, string tooltip)
        {
            var btn = new Button
            {
                Content = glyph,
                Width = 26,
                Height = 26,
                Padding = new Thickness(0),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                ToolTip = tooltip,
                Cursor = Cursors.Hand,
                Focusable = true,
                BorderThickness = new Thickness(1)
            };
            btn.Template = UiHelpers.CreatePillButtonTemplate(6);
            if (active)
            {
                btn.SetResourceReference(Control.BackgroundProperty, "BrushAccentBg");
                btn.SetResourceReference(Control.ForegroundProperty, "BrushAccent");
                btn.SetResourceReference(Control.BorderBrushProperty, "BrushAccent");
            }
            else
            {
                btn.Background = Brushes.Transparent;
                btn.BorderBrush = Brushes.Transparent;
                btn.SetResourceReference(Control.ForegroundProperty, "BrushTextSecondary");
            }
            return btn;
        }

        private void OnCardHeaderMouseDown(string modId, FrameworkElement hdr, MouseButtonEventArgs e)
        {
            if (IsInteractiveDragExclusion(e.OriginalSource as DependencyObject, hdr)) return;
            if (e.ClickCount == 2)
            {
                // Double-clicking the card header toggles Compact / Full mode in place
                ToggleCardCompactMode(modId);
                e.Handled = true;
                return;
            }
            IInputElement? surface = _allDockedCanvas ?? (IInputElement?)_allDockedBoardGrid;
            if (surface == null || (_allDockedRenderedCols <= 1 && _allDockedVisibleOrder.Count <= 1)) return;

            _cardDragModId = modId;
            _cardDragHeader = hdr;
            _cardDragStartPt = e.GetPosition(surface);
            _cardDragActive = false;
            _cardDragMoved = false;

            if (_allDockedCanvas != null && _allDockedCardMap.TryGetValue(modId, out var card))
            {
                double left = Canvas.GetLeft(card);
                double top = Canvas.GetTop(card);
                _cardDragOriginLeft = double.IsNaN(left) ? 0 : left;
                _cardDragOriginTop = double.IsNaN(top) ? 0 : top;
            }
        }

        private void OnCardHeaderMouseMove(FrameworkElement hdr, MouseEventArgs e)
        {
            if (_cardDragModId == null || !ReferenceEquals(_cardDragHeader, hdr)) return;
            IInputElement? surface = _allDockedCanvas ?? (IInputElement?)_allDockedBoardGrid;
            if (surface == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishCardDrag(commit: true);
                return;
            }

            Point pt = e.GetPosition(surface);
            if (!_cardDragActive)
            {
                if (Math.Abs(pt.X - _cardDragStartPt.X) < 4.0 && Math.Abs(pt.Y - _cardDragStartPt.Y) < 4.0)
                    return;

                _cardDragActive = true;
                hdr.CaptureMouse();
                if (_allDockedCardMap.TryGetValue(_cardDragModId, out var dragCard))
                {
                    dragCard.SetResourceReference(Border.BorderBrushProperty, "BrushAccent");
                    dragCard.BorderThickness = new Thickness(1.8);
                    Panel.SetZIndex(dragCard, 50);
                }
                if (_allDockedCanvas != null)
                {
                    _allDockedCanvas.Background = CreateCanvasSnapDotGridBrush();
                }
            }

            // Free 8 px Snap-Grid Canvas mode (2-Col / 3-Col): smooth direct 2D dragging anywhere on the canvas!
            if (_allDockedCanvas != null && _allDockedCardMap.TryGetValue(_cardDragModId, out var activeCard))
            {
                double cardW = activeCard.ActualWidth > 10 ? activeCard.ActualWidth : activeCard.Width;
                double maxX = Math.Max(0, _allDockedCanvas.Width - cardW);
                double rawX = _cardDragOriginLeft + (pt.X - _cardDragStartPt.X);
                double rawY = _cardDragOriginTop + (pt.Y - _cardDragStartPt.Y);

                double snappedX = SnapToGrid(Math.Clamp(rawX, 0, maxX));
                double snappedY = SnapToGrid(Math.Max(0, rawY));

                Canvas.SetLeft(activeCard, snappedX);
                Canvas.SetTop(activeCard, snappedY);
                _cardDragMoved = true;

                // Grow canvas dynamically while dragging down so user can freely leave extra vertical space
                double neededH = snappedY + Math.Max(80, activeCard.ActualHeight) + 64;
                if (neededH > _allDockedCanvas.Height)
                    _allDockedCanvas.Height = Math.Ceiling(neededH);
                return;
            }

            // 1-Col Stack mode: live vertical swap
            if (_allDockedBoardGrid == null) return;
            int draggedIdx = _allDockedVisibleOrder.FindIndex(id => string.Equals(id, _cardDragModId, StringComparison.OrdinalIgnoreCase));
            if (draggedIdx < 0) return;

            for (int i = 0; i < _allDockedVisibleOrder.Count; i++)
            {
                if (i == draggedIdx) continue;
                string otherId = _allDockedVisibleOrder[i];
                if (!_allDockedCardMap.TryGetValue(otherId, out var otherCard)) continue;
                if (otherCard.ActualWidth < 10 || otherCard.ActualHeight < 10) continue;

                Point topLeft = otherCard.TranslatePoint(new Point(0, 0), _allDockedBoardGrid);
                var rect = new Rect(topLeft, new Size(otherCard.ActualWidth, otherCard.ActualHeight));
                if (rect.Contains(pt))
                {
                    string movedId = _allDockedVisibleOrder[draggedIdx];
                    _allDockedVisibleOrder.RemoveAt(draggedIdx);
                    _allDockedVisibleOrder.Insert(i, movedId);
                    _cardDragMoved = true;

                    SyncOrderAfterCardMove();
                    PackAllDockedCardsInPlace();
                    _allDockedBoardGrid.UpdateLayout();
                    break;
                }
            }
        }

        private void OnCardHeaderMouseUp(FrameworkElement hdr, MouseButtonEventArgs e)
        {
            if (!ReferenceEquals(_cardDragHeader, hdr)) return;
            bool wasDragging = _cardDragActive;
            FinishCardDrag(commit: true);
            if (wasDragging) e.Handled = true;
        }

        private void CancelCardDrag() => FinishCardDrag(commit: false);

        private void FinishCardDrag(bool commit)
        {
            bool wasActive = _cardDragActive;
            bool didMove = _cardDragMoved;
            string? draggedId = _cardDragModId;
            var hdr = _cardDragHeader;

            _cardDragModId = null;
            _cardDragHeader = null;
            _cardDragActive = false;
            _cardDragMoved = false;

            if (wasActive && hdr != null && hdr.IsMouseCaptured)
            {
                hdr.ReleaseMouseCapture();
            }
            if (draggedId != null && _allDockedCardMap.TryGetValue(draggedId, out var card))
            {
                card.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");
                card.BorderThickness = new Thickness(1);
                Panel.SetZIndex(card, 2);

                if (wasActive && _allDockedCanvas != null)
                {
                    if (commit && didMove)
                    {
                        double x = SnapToGrid(Math.Max(0, Canvas.GetLeft(card)));
                        double y = SnapToGrid(Math.Max(0, Canvas.GetTop(card)));
                        SetCardCanvasPosition(draggedId, x, y, card.Width);
                    }
                    else
                    {
                        Canvas.SetLeft(card, _cardDragOriginLeft);
                        Canvas.SetTop(card, _cardDragOriginTop);
                    }
                }
            }

            if (_allDockedCanvas != null)
            {
                _allDockedCanvas.Background = Brushes.Transparent;
                UpdateAllDockedCanvasHeight();
            }

            if (commit && didMove)
            {
                SaveSettings();
                RebuildRailModuleButtons();
            }
        }

        private void SetCardCanvasPosition(string modId, double x, double y, double? width = null)
        {
            var preset = GetActiveDashboardPreset();
            string key = modId.ToLowerInvariant();
            double snappedX = SnapToGrid(Math.Max(0, x));
            double snappedY = SnapToGrid(Math.Max(0, y));
            preset.CardCanvasPositions[key] = new CanvasCardPos(snappedX, snappedY, width);

            if (_allDockedCardMap.TryGetValue(modId, out var card))
            {
                Canvas.SetLeft(card, snappedX);
                Canvas.SetTop(card, snappedY);
                UpdateAllDockedCanvasHeight();
            }

            // Keep logical reading order sorted top-to-bottom, left-to-right
            _allDockedVisibleOrder.Sort((a, b) =>
            {
                var pa = preset.CardCanvasPositions.TryGetValue(a.ToLowerInvariant(), out var ga) ? ga : new CanvasCardPos(9999, 9999);
                var pb = preset.CardCanvasPositions.TryGetValue(b.ToLowerInvariant(), out var gb) ? gb : new CanvasCardPos(9999, 9999);
                int cmpY = Math.Round(pa.Y / 24.0).CompareTo(Math.Round(pb.Y / 24.0));
                return cmpY != 0 ? cmpY : pa.X.CompareTo(pb.X);
            });
            SyncOrderAfterCardMove();
        }

        private void NudgeCardOnCanvas(string modId, double dx, double dy)
        {
            if (_allDockedCanvas == null || !_allDockedCardMap.TryGetValue(modId, out var card)) return;
            double curX = Canvas.GetLeft(card);
            double curY = Canvas.GetTop(card);
            if (double.IsNaN(curX)) curX = 0;
            if (double.IsNaN(curY)) curY = 0;
            double cardW = card.ActualWidth > 10 ? card.ActualWidth : card.Width;
            double nextX = SnapToGrid(Math.Clamp(curX + dx, 0, Math.Max(0, _allDockedCanvas.Width - cardW)));
            double nextY = SnapToGrid(Math.Max(0, curY + dy));
            SetCardCanvasPosition(modId, nextX, nextY, card.Width);
            SaveSettings();
        }

        private void SyncOrderAfterCardMove()
        {
            var preset = GetActiveDashboardPreset();
            if (string.Equals(preset.Id, "all", StringComparison.OrdinalIgnoreCase))
            {
                // Keep side rail and global module order synchronized when dragging inside All
                var byId = _modules.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
                var reordered = new List<LoadedModuleInstance>();
                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string id in _allDockedVisibleOrder)
                {
                    if (byId.TryGetValue(id, out var m) && added.Add(m.Id)) reordered.Add(m);
                }
                foreach (var m in _modules)
                {
                    if (added.Add(m.Id)) reordered.Add(m);
                }
                _modules.Clear();
                _modules.AddRange(reordered);
                SyncModuleOrderToSettings();
            }
            preset.ModuleIds = _allDockedVisibleOrder.Select(id => id.ToLowerInvariant()).ToList();
        }

        private void MoveCardInActivePreset(string modId, int delta)
        {
            int idx = _allDockedVisibleOrder.FindIndex(id => string.Equals(id, modId, StringComparison.OrdinalIgnoreCase));
            int target = idx + delta;
            if (idx < 0 || target < 0 || target >= _allDockedVisibleOrder.Count) return;

            string moved = _allDockedVisibleOrder[idx];
            _allDockedVisibleOrder.RemoveAt(idx);
            _allDockedVisibleOrder.Insert(target, moved);
            SyncOrderAfterCardMove();
            SaveSettings();
            RebuildRailModuleButtons();
            RenderAllDockedView();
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

            behStack.Children.Add(CreateSwitchRow("Global Hotkeys (Ctrl+Alt+D + Modules)", _settings.HotkeysEnabled, v =>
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
                behStack.Children.Add(confTb);
            }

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

            // Section 4: UI SIZE (THIS MONITOR) — Dedicated full-width card matching all sibling apps (Spec §4 v1.7)
            var uiSizeCard = CreateSettingsCard();
            uiSizeCard.Margin = new Thickness(0, 10, 0, 8);
            var uiSizeStack = new StackPanel();

            string monFriendly = FormatFriendlyMonitorName(UiHelpers.GetMonitorKey(this));
            var uiSizeHdr = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            uiSizeHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            uiSizeHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var uiSizeTitle = new TextBlock
            {
                Text = "UI SIZE (THIS MONITOR)",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            uiSizeTitle.SetResourceReference(TextBlock.ForegroundProperty, "BrushAccent");
            Grid.SetColumn(uiSizeTitle, 0);
            uiSizeHdr.Children.Add(uiSizeTitle);

            var uiSizeMonLbl = new TextBlock
            {
                Text = monFriendly,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            uiSizeMonLbl.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(uiSizeMonLbl, 1);
            uiSizeHdr.Children.Add(uiSizeMonLbl);
            uiSizeStack.Children.Add(uiSizeHdr);

            // Full-width 44 | * | 44 stepper row
            int curPct = (int)Math.Round(_uiScale * 100);
            var stepperGrid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            stepperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            stepperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stepperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });

            var minusBtn = UiHelpers.CreateFluentPillButton("−", false, 28, 14);
            minusBtn.Padding = new Thickness(0);
            minusBtn.ToolTip = "Decrease UI size (Ctrl -)";
            Grid.SetColumn(minusBtn, 0);
            stepperGrid.Children.Add(minusBtn);

            var pctTb = new TextBlock
            {
                Text = $"{curPct}%",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(pctTb, FontNumeralAlignment.Tabular);
            pctTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(pctTb, 1);
            stepperGrid.Children.Add(pctTb);

            var plusBtn = UiHelpers.CreateFluentPillButton("+", false, 28, 14);
            plusBtn.Padding = new Thickness(0);
            plusBtn.ToolTip = "Increase UI size (Ctrl +)";
            Grid.SetColumn(plusBtn, 2);
            stepperGrid.Children.Add(plusBtn);

            minusBtn.Click += (_, _) => AdjustMonitorScale(-5, pctTb);
            plusBtn.Click += (_, _) => AdjustMonitorScale(+5, pctTb);
            uiSizeStack.Children.Add(stepperGrid);

            // Equal-width 3-column presets
            var scalePresetsGrid = new UniformGrid { Columns = 3 };
            var scalePresets = new[] { (100, "100% Normal"), (125, "125% Touch"), (145, "145% Large") };
            for (int i = 0; i < scalePresets.Length; i++)
            {
                var (pctVal, lbl) = scalePresets[i];
                bool active = curPct == pctVal;
                var pBtn = CreateSuiteEqualSegmentButton(lbl, active, 26, 10.5);
                pBtn.Margin = i == 0 ? new Thickness(0, 0, 3, 0) : (i == 2 ? new Thickness(3, 0, 0, 0) : new Thickness(3, 0, 3, 0));
                int capturedPct = pctVal;
                pBtn.Click += (_, _) => SetMonitorScalePercent(capturedPct);
                scalePresetsGrid.Children.Add(pBtn);
            }
            uiSizeStack.Children.Add(scalePresetsGrid);
            uiSizeCard.Child = uiSizeStack;
            sp.Children.Add(uiSizeCard);

            // Section 5: APPEARANCE — Dedicated full-width card directly below UI Size (Spec §4 v1.7)
            var appearanceCard = CreateSettingsCard();
            appearanceCard.Margin = new Thickness(0, 0, 0, 8);
            var appearanceStack = new StackPanel();

            var appLabelRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            appLabelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appLabelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var appLbl = new TextBlock
            {
                Text = "APPEARANCE",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            appLbl.SetResourceReference(TextBlock.ForegroundProperty, "BrushAccent");
            Grid.SetColumn(appLbl, 0);
            appLabelRow.Children.Add(appLbl);

            string resolvedThemeText = string.Equals(_settings.ThemePreference, "Auto", StringComparison.OrdinalIgnoreCase)
                ? (_isLightTheme ? "Windows Light" : "Windows Dark")
                : _settings.ThemePreference;
            var liveThemeTag = new TextBlock
            {
                Text = resolvedThemeText,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            liveThemeTag.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(liveThemeTag, 1);
            appLabelRow.Children.Add(liveThemeTag);
            appearanceStack.Children.Add(appLabelRow);

            var themeGrid = new UniformGrid { Columns = 3 };
            string[] themeOpts = { "Auto", "Dark", "Light" };
            for (int i = 0; i < themeOpts.Length; i++)
            {
                string opt = themeOpts[i];
                bool active = string.Equals(opt, _settings.ThemePreference, StringComparison.OrdinalIgnoreCase);
                var btn = CreateSuiteEqualSegmentButton(opt, active, 28, 11.5);
                btn.Margin = i == 0 ? new Thickness(0, 0, 3, 0) : (i == 2 ? new Thickness(3, 0, 0, 0) : new Thickness(3, 0, 3, 0));
                string captured = opt;
                btn.Click += (_, _) =>
                {
                    _settings.ThemePreference = captured;
                    SaveSettings();
                    ApplyTheme(ThemePalette.ResolveIsLight(captured));
                    RenderDeckSettingsView();
                };
                themeGrid.Children.Add(btn);
            }
            appearanceStack.Children.Add(themeGrid);
            appearanceCard.Child = appearanceStack;
            sp.Children.Add(appearanceCard);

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

        private Button CreateSuiteEqualSegmentButton(string text, bool active, double height, double fontSize)
        {
            var btn = new Button
            {
                Content = text,
                Height = height,
                Padding = new Thickness(4, 0, 4, 0),
                FontSize = fontSize,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                Cursor = Cursors.Hand,
                Focusable = true,
                BorderThickness = new Thickness(1)
            };
            btn.Template = UiHelpers.CreatePillButtonTemplate(7);
            if (active)
            {
                btn.SetResourceReference(Control.BackgroundProperty, "BrushAccentBg");
                btn.SetResourceReference(Control.ForegroundProperty, "BrushAccent");
                btn.SetResourceReference(Control.BorderBrushProperty, "BrushAccent");
            }
            else
            {
                btn.SetResourceReference(Control.BackgroundProperty, "BrushControlBg");
                btn.SetResourceReference(Control.ForegroundProperty, "BrushTextSecondary");
                btn.SetResourceReference(Control.BorderBrushProperty, "BrushControlBorder");
            }
            return btn;
        }

        private void AdjustMonitorScaleDelta(int delta)
        {
            string monKey = UiHelpers.GetMonitorKey(this);
            int cur = _settings.MonitorScalePercent.TryGetValue(monKey, out int saved) ? saved : 100;
            SetMonitorScalePercent(cur + delta);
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
            bool isBoard = !_settingsOpen &&
                           string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase);
            double maxW = GetMaxAllowedDrawerWidthDip(isBoard);
            double delta = IsRightPinned ? -e.HorizontalChange : e.HorizontalChange;
            double nextW = Math.Clamp(_drawerBorder.Width + delta, MinDrawerWidth, maxW);
            if (Math.Abs(nextW - _drawerBorder.Width) < 0.5) return;

            int prevCols = isBoard ? ResolveEffectiveAllDockedColumns(GetActiveDashboardPreset().LayoutMode, _drawerBorder.Width) : 1;
            int nextCols = isBoard ? ResolveEffectiveAllDockedColumns(GetActiveDashboardPreset().LayoutMode, nextW) : 1;

            ExecuteWithZeroRailShift(() =>
            {
                _drawerBorder.Width = nextW;
                if (isBoard)
                    GetActiveDashboardPreset().DrawerWidthDip = Math.Round(nextW);
                else
                    _settings.DrawerWidthDip = Math.Round(nextW);
            });

            if (isBoard && prevCols != nextCols)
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

            // 2. Anchored Right-Edge Drawer Collapse & Expand (1-Col 380 DIP + 2-Col Bento 720 DIP + 3-Col Board 980 DIP)
            _settings.PinnedEdge = "Right";
            RebuildHorizontalOrder();
            _settingsOpen = false;
            _settings.ActiveRailTab = "all";
            _settings.ActiveDashboardPresetId = "all";
            SetAllDockedLayoutMode("Stack1Col");
            SyncDrawerToState(initialLayout: false);
            UpdateLayout();

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            UiHelpers.GetWindowRect(hwnd, out var rectOpen);
            Check(Math.Abs(_drawerBorder.ActualWidth - 380.0) <= 1.0, $"1-Col All Docked opens at 380 DIP (actual {_drawerBorder.ActualWidth:F1})");

            // 2b. Verify 2-Col Bento (720 DIP) & 3-Col Board (980 DIP clamped inside rcWork) keep rail anchored
            double maxBoardDip = GetMaxAllowedDrawerWidthDip(isBoardMode: true);
            SetAllDockedLayoutMode("Bento2Col");
            UpdateLayout();
            UiHelpers.GetWindowRect(hwnd, out var rectBento);
            double expectedBentoW = Math.Min(720.0, maxBoardDip);
            Check(Math.Abs(_drawerBorder.ActualWidth - expectedBentoW) <= 1.5 && _allDockedRenderedCols == 2,
                $"v1.7: 2-Col Bento widens to {expectedBentoW:F0} DIP with 2 columns (actual {_drawerBorder.ActualWidth:F1}, cols={_allDockedRenderedCols})");
            Check(Math.Abs(rectOpen.Right - rectBento.Right) <= 2,
                $"v1.7: 2-Col Bento keeps pinned right rail anchored (openRight={rectOpen.Right}, bentoRight={rectBento.Right})");

            SetAllDockedLayoutMode("Board3Col");
            UpdateLayout();
            UiHelpers.GetWindowRect(hwnd, out var rectBoard3);
            double expectedBoard3W = Math.Min(980.0, maxBoardDip);
            Check(Math.Abs(_drawerBorder.ActualWidth - expectedBoard3W) <= 1.5 && _allDockedRenderedCols == 3,
                $"v1.7: 3-Col Board widens to {expectedBoard3W:F0} DIP with 3 columns (actual {_drawerBorder.ActualWidth:F1}, cols={_allDockedRenderedCols})");
            Check(Math.Abs(rectOpen.Right - rectBoard3.Right) <= 2,
                $"v1.7: 3-Col Board keeps pinned right rail anchored (openRight={rectOpen.Right}, board3Right={rectBoard3.Right})");

            // Verify Auto layout breakpoint resolver
            Check(ResolveEffectiveAllDockedColumns("Auto", 420) == 1 &&
                  ResolveEffectiveAllDockedColumns("Auto", 700) == 2 &&
                  ResolveEffectiveAllDockedColumns("Auto", 920) == 3,
                "v1.7: Auto layout mode resolves 1/2/3 columns at 560/880 px thresholds");

            // Verify custom DashboardPreset create, apply, delete + Undo restore
            var customPreset = new DashboardPreset
            {
                Id = "test-morning",
                Name = "Morning Test",
                ColorHex = "#FBBF24",
                IsBuiltIn = false,
                LayoutMode = "Bento2Col",
                DrawerWidthDip = 720.0,
                ModuleIds = _modules.Select(m => m.Id).Take(2).ToList(),
                CardSpans = _modules.Count > 0 ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [_modules[0].Id] = 2 } : new Dictionary<string, int>(),
                FullModuleIds = _modules.Count > 0 ? new List<string> { _modules[0].Id } : new List<string>()
            };
            _settings.DashboardPresets.Add(customPreset);
            ApplyDashboardPreset("test-morning");
            UpdateLayout();
            Check(string.Equals(_settings.ActiveDashboardPresetId, "test-morning", StringComparison.OrdinalIgnoreCase),
                "v1.7: Custom DashboardPreset applies cleanly");
            if (_modules.Count > 0 && _allDockedCardMap.TryGetValue(_modules[0].Id, out var firstCard))
            {
                Check(Grid.GetColumnSpan(firstCard) == 2, "v1.7: CardSpan=2 applies Grid.ColumnSpan=2 in Bento grid");
                Check(IsModuleFullInActivePreset(_modules[0].Id), "v1.7: FullModuleIds expands card to Full mode");
                ToggleCardCompactMode(_modules[0].Id);
                Check(!IsModuleFullInActivePreset(_modules[0].Id), "v1.7: ToggleCardCompactMode switches card back to Compact");
                ToggleCardSpan(_modules[0].Id);
                Check(GetCardSpanForActivePreset(_modules[0].Id, 2) == 1, "v1.7: ToggleCardSpan switches card back to 1x");
                SetCardCanvasPosition(_modules[0].Id, 19.0, 43.0);
                var snappedPos = GetActiveDashboardPreset().CardCanvasPositions[_modules[0].Id.ToLowerInvariant()];
                Check(Math.Abs(snappedPos.X - 16.0) < 0.1 && Math.Abs(snappedPos.Y - 40.0) < 0.1,
                    "v1.8: Free 8 px Snap-Grid Canvas snaps card positions cleanly to 8 DIP units");
            }
            Check(!ContainsTextVisual(_drawerBodyHost, "↑") && !ContainsTextVisual(_drawerBodyHost, "↓"),
                "v1.7: All-Docked cards have zero ↑/↓ arrow clutter buttons");
            DeleteDashboardPresetWithUndo("test-morning");
            Check(!_settings.DashboardPresets.Any(p => p.Id == "test-morning"), "v1.7: Deleting custom preset removes it");
            _toastActionCallback?.Invoke();
            Check(_settings.DashboardPresets.Any(p => p.Id == "test-morning"), "v1.7: 4.5s Undo toast restores deleted preset");
            _settings.DashboardPresets.RemoveAll(p => p.Id == "test-morning");
            ApplyDashboardPreset("all");
            SetAllDockedLayoutMode("Stack1Col");
            UpdateLayout();

            CollapseDrawer();
            UpdateLayout();
            UiHelpers.GetWindowRect(hwnd, out var rectClosed);
            Check(!IsDrawerVisible, "CollapseDrawer hides Unified Drawer");
            Check(Math.Abs(rectOpen.Right - rectClosed.Right) <= 2, $"Anchored right edge invariant holds (openRight={rectOpen.Right}, closedRight={rectClosed.Right})");

            // 3. Re-open and test Locked-Height Settings invariant (DeltaH == 0) + v1.7 UI SIZE & APPEARANCE cards
            ShowAndOpenTab("all");
            UpdateLayout();
            double heightBeforeSettings = _drawerBorder.ActualHeight;
            ToggleSettingsMode();
            UpdateLayout();
            double heightInSettings = _drawerBorder.ActualHeight;
            Check(_settingsOpen && IsDrawerVisible, "Settings view opens inside Unified Drawer");
            Check(Math.Abs(heightBeforeSettings - heightInSettings) <= 1.0, $"Locked-height Settings invariant holds (before={heightBeforeSettings:F1}, settings={heightInSettings:F1})");
            Check(ContainsTextVisual(_drawerBodyHost, "UI SIZE (THIS MONITOR)") && ContainsTextVisual(_drawerBodyHost, "APPEARANCE"),
                "v1.7: Settings renders dedicated UI SIZE (THIS MONITOR) and APPEARANCE suite-parity cards");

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
