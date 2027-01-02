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
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using PopDeck.Contracts;

namespace PopDeck
{
    /// <summary>
    /// PopDeck Host Shell: Permanent 48 px Pinned Edge Icon Rail + Anchored 380 px Unified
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

        // ⊞ All Docked board state
        private const double CardHomeZoneDip = 20.0;
        private const double EdgeScrollZoneDip = 40.0;
        private const double EdgeScrollMaxStepDip = 14.0;
        private const int MaxBoardUndo = 20;
        private sealed record BoardSnapshot(string PresetId, int Columns, List<string> Order, Dictionary<string, CanvasCardPos> Positions);
        private readonly List<BoardSnapshot> _boardUndo = new List<BoardSnapshot>();
        private ScrollViewer? _allDockedScroller;
        private Button? _boardLayoutBtn;
        private TextBlock? _boardLayoutLabel;
        private WrapPanel? _boardPresetRow;
        private Canvas? _boardLayoutMenu;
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
        private bool _cardDragSwallowMouseUp;
        private Point _cardDragLastPt;
        private double _cardDragStartViewY;
        private List<CardBox> _cardDragRest = new List<CardBox>();       // every card, before the drag
        private List<CardBox> _cardDragNeighbours = new List<CardBox>(); // the others, with the dragged card taken out
        private CardBox? _cardDragAttached;                              // the dragged app's panel, which moves along
        private List<CardBox>? _cardDragLayout;                          // what a drop right now would give
        private BoardSnapshot? _cardDragUndo;
        private DispatcherTimer? _cardDragScrollTimer;
        private Border? _cardLandingOutline;
        private string _presetDraftColor = "#FBBF24";

        // In-place live pill/dot references (prevent drawer rebuild on 1 Hz badge ticks — SD-01 / SD-05)
        private Border? _activeHeaderPillBorder;
        private TextBlock? _activeHeaderPillText;
        private string? _activeHeaderPillModId;
        private readonly Dictionary<string, (Border Pill, TextBlock Text)> _allDockedCardPills =
            new Dictionary<string, (Border, TextBlock)>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (Ellipse Dot, Button Btn)> _railModuleControls =
            new Dictionary<string, (Ellipse, Button)>(StringComparer.OrdinalIgnoreCase);
        private int _railPushedRightPx; // how far the rail had to give way because the drawer met the left screen edge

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
        private readonly DockPanel _drawerTitleStack; // docked, so a long name is trimmed at the buttons
        private readonly TextBlock _drawerCenterTitle;
        private ScrollViewer? _deckSettingsScroll;
        private readonly StackPanel _drawerActionsStack;
        private readonly Grid _drawerBodyHost;
        private readonly Border _drawerScrim;
        private readonly Border _drawerPopoverCard;
        private readonly Border _toastBorder;
        private readonly TextBlock _toastText;
        private readonly Button _toastActionBtn;
        private readonly Thumb _drawerResizeEdgeThumb;
        private readonly Thumb _drawerResizeBottomThumb;
        private readonly Thumb _drawerResizeCornerThumb;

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

            Title = "PopDeck";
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
                ToolTip = "PopDeck — Hover or click to expand (Ctrl+Alt+D)"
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
                ToolTip = "Drag to move PopDeck (snaps to Left/Right monitor edge)"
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

            _settingsRailBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateGearIcon(15), "PopDeck Settings", 32, 8);
            _settingsRailBtn.Margin = new Thickness(0, 2, 0, 2);
            _settingsRailBtn.Click += (_, _) => ToggleSettingsMode();
            railStack.Children.Add(_settingsRailBtn);

            var hideRailBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateHideIcon(13), "Hide PopDeck to Tray (Ctrl+Alt+D)", 32, 8);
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
                Margin = new Thickness(12, 8, 10, 6),
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll
            };
            _drawerHeaderGrid.MouseLeftButtonDown += OnWindowDragSurfaceMouseDown;
            _drawerHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _drawerHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _drawerTitleStack = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
            _drawerActionsStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            _drawerHeaderGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 32 }); // Name and buttons
            _drawerHeaderGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Presets that do not fit beside the name
            Grid.SetColumn(_drawerTitleStack, 0);
            Grid.SetColumn(_drawerActionsStack, 1);
            _drawerCenterTitle = new TextBlock
            {
                Text = "SETTINGS",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            _drawerCenterTitle.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumnSpan(_drawerCenterTitle, 2);
            _drawerHeaderGrid.Children.Add(_drawerCenterTitle);
            _drawerHeaderGrid.Children.Add(_drawerTitleStack);
            _drawerHeaderGrid.Children.Add(_drawerActionsStack);

            Grid.SetRow(_drawerHeaderGrid, 0);
            _drawerContentGrid.Children.Add(_drawerHeaderGrid);

            _drawerBodyHost = new Grid { Margin = new Thickness(12, 0, 12, 12) };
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
                Template = UiHelpers.CreateResizeEdgeTemplate(vertical: true),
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
                Template = UiHelpers.CreateResizeEdgeTemplate(vertical: false),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            _drawerResizeBottomThumb.DragDelta += OnDrawerBottomResizeDelta;
            _drawerResizeBottomThumb.DragCompleted += (_, _) => SaveSettings();
            _drawerResizeBottomThumb.MouseDoubleClick += (_, e) =>
            {
                e.Handled = true;
                if (!_settingsOpen) RememberDeckHeight(null);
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

            // Visible grip in the free bottom corner (the one away from the rail): resizes width and height together
            _drawerResizeCornerThumb = new Thumb
            {
                Width = 24,
                Height = 24,
                VerticalAlignment = VerticalAlignment.Bottom,
                ToolTip = "Drag to resize"
            };
            _drawerResizeCornerThumb.DragDelta += OnDrawerCornerResizeDelta;
            _drawerResizeCornerThumb.DragCompleted += (_, _) => SaveSettings();
            Panel.SetZIndex(_drawerResizeCornerThumb, 26);
            Grid.SetRow(_drawerResizeCornerThumb, 1);
            _drawerContentGrid.Children.Add(_drawerResizeCornerThumb);

            _drawerBorder = new Border
            {
                Width = Math.Clamp(_settings.DrawerWidthDip, MinDrawerWidth, MaxDrawerWidth),
                Height = double.NaN,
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
            _hotkeys.ModuleHotkeyPressed += id => Dispatcher.BeginInvoke(() => OnModuleShortcut(id));
            if (!_isSelfTest && Application.Current != null) Application.Current.Deactivated += OnAppDeactivated;

            // System theme listener
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

            // Window lifecycle hooks
            SourceInitialized += OnSourceInitialized;
            Loaded += OnWindowLoaded;
            PreviewKeyDown += OnMainWindowPreviewKeyDown;
            Deactivated += (_, _) => CloseBoardLayoutMenu();
            PreviewMouseDown += (_, e) =>
            {
                // A click anywhere else closes the layout menu; its own button toggles it
                if (_boardLayoutMenu != null && e.OriginalSource is DependencyObject src &&
                    !IsWithin(src, _boardLayoutMenu) && !IsWithin(src, _boardLayoutBtn)) CloseBoardLayoutMenu();
            };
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

        /// <summary>A widget with the cursor in it may use a key before PopDeck does, e.g. Esc to take back a change.</summary>
        private static void OfferKeyTo(LoadedModuleInstance? mod, KeyEventArgs e)
        {
            try { mod?.Module?.OnPreviewKeyDown(e); } catch { }
        }

        private void OnMainWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_cardDragActive && _boardLayoutMenu == null && _drawerScrim.Visibility != Visibility.Visible)
            {
                OfferKeyTo(_modules.FirstOrDefault(m => !m.IsPoppedOut && m.HasCursor), e);
                if (e.Handled) return;
            }
            if (OnSizeKey(e.Key, Keyboard.Modifiers) ||
                e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBoxBase && UndoBoardChange())
            {
                e.Handled = true;
                return;
            }

            if (e.Key != Key.Escape) return;
            if (_cardDragActive)
            {
                CancelCardDrag();
                _cardDragSwallowMouseUp = true;
                e.Handled = true;
            }
            else if (_boardLayoutMenu != null)
            {
                CloseBoardLayoutMenu();
                _boardLayoutBtn?.Focus();
                e.Handled = true;
            }
            else if (_drawerScrim.Visibility == Visibility.Visible)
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
            if (_settings.ShowRenameNotice && _pendingHandovers.Count == 0) ShowRenameNoticePopover();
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
                _drawerResizeCornerThumb.HorizontalAlignment = HorizontalAlignment.Left;
                _drawerResizeCornerThumb.Cursor = Cursors.SizeNESW;
                _drawerResizeCornerThumb.Template = UiHelpers.CreateResizeCornerTemplate(bottomLeft: true);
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
                _drawerResizeCornerThumb.HorizontalAlignment = HorizontalAlignment.Right;
                _drawerResizeCornerThumb.Cursor = Cursors.SizeNWSE;
                _drawerResizeCornerThumb.Template = UiHelpers.CreateResizeCornerTemplate(bottomLeft: false);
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

            _railPushedRightPx = 0;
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
                _railPushedRightPx += newLeftPx - (rectBefore.Left - deltaPx);
            }
            else
            {
                int giveBack = Math.Min(-deltaPx, _railPushedRightPx);
                newLeftPx = rectBefore.Left - deltaPx - giveBack;
                _railPushedRightPx -= giveBack;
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
                modId => new PopHostContextImpl(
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
            string stemId = ModuleLoader.ModuleStem(dllPath)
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
                // An old SnapDeck version of the same widget would show up again in its place
                string snapDeckDll = System.IO.Path.Combine(SettingsManager.ActiveModulesDir, ModuleLoader.ModuleStem(mod.DllPath) + ModuleLoader.SnapDeckSuffix);
                if (File.Exists(snapDeckDll)) File.Delete(snapDeckDll);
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
            mod.ReleaseSideDrawerView();
            UiHelpers.DetachFromParent(mod.SettingsView);
            // Docking CamTune back later must not turn the camera on by itself
            if (string.Equals(mod.Id, SettingsManager.CameraModuleId, StringComparison.OrdinalIgnoreCase))
                foreach (var preset in _settings.DashboardPresets) preset.SetPanelOpen(mod.Id, false);

            var win = new PopoutHostWindow(
                mod,
                entry,
                _isLightTheme,
                _uiScale,
                onDockRequested: OnPopoutWindowDockedBack,
                onSettingsChanged: SaveSettings,
                onSizeKey: OnSizeKey);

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

        /// <summary>Shown once after SnapDeck settings were taken over.</summary>
        private void ShowRenameNoticePopover()
        {
            if (!IsDrawerVisible)
            {
                _settings.ActiveRailTab = "all";
                SyncDrawerToState(initialLayout: false);
            }

            bool oldWidgets = _modules.Any(m => m.LoadStatus == ModuleLoadStatus.MadeForSnapDeck);
            var stack = new StackPanel();
            var title = new TextBlock
            {
                Text = "SnapDeck is now called PopDeck",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            stack.Children.Add(title);

            var desc = new TextBlock
            {
                Text = oldWidgets
                    ? "Your settings are unchanged. Your widgets need one update to work in PopDeck."
                    : "Your settings and widgets are unchanged.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            stack.Children.Add(desc);

            void Done()
            {
                _settings.ShowRenameNotice = false;
                SaveSettings();
                ClosePopover();
            }
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var okBtn = UiHelpers.CreateFluentPillButton(oldWidgets ? "Later" : "OK", isPrimary: !oldWidgets);
            okBtn.Click += (_, _) => Done();
            btnRow.Children.Add(okBtn);
            if (oldWidgets)
            {
                var updateBtn = UiHelpers.CreateFluentPillButton("Update widgets", isPrimary: true);
                updateBtn.Margin = new Thickness(8, 0, 0, 0);
                updateBtn.Click += (_, _) => { Done(); _ = UpdateSnapDeckWidgetsAsync(); };
                btnRow.Children.Add(updateBtn);
            }
            stack.Children.Add(btnRow);
            OpenCustomPopover(stack);
        }

        private bool _updatingSnapDeckWidgets;

        /// <summary>Replaces every widget made for SnapDeck with its PopDeck version. Runs only when the user asks.</summary>
        private async Task UpdateSnapDeckWidgetsAsync()
        {
            if (_updatingSnapDeckWidgets) return;
            _updatingSnapDeckWidgets = true;
            try
            {
                ShowToast("Looking for updates…", durationMs: 120000);
                _catalog = await _updater.FetchCatalogManifestAsync(_settings.CatalogUrl, CancellationToken.None);
                _cachedReleaseInfos = await _updater.QueryLatestReleasesAsync(_catalog, CancellationToken.None);
                int updated = 0;
                string? problem = null;
                foreach (var old in _modules.Where(m => m.LoadStatus == ModuleLoadStatus.MadeForSnapDeck).ToList())
                {
                    var info = _cachedReleaseInfos.FirstOrDefault(i => string.Equals(i.Item.Id, old.Id, StringComparison.OrdinalIgnoreCase));
                    if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
                    {
                        problem = $"{old.DisplayName}: {info?.ErrorMessage ?? "not in the catalog"}";
                        continue;
                    }
                    ShowToast($"Updating {old.DisplayName}…", durationMs: 120000);
                    try
                    {
                        var res = await _updater.DownloadAndInstallModuleAsync(info, SettingsManager.ActiveModulesDir, _settings.RequireSignedModules, CancellationToken.None);
                        if (res.Ok && !string.IsNullOrWhiteSpace(res.InstalledDllPath))
                        {
                            ReloadOrAddModuleDll(res.InstalledDllPath);
                            updated++;
                        }
                        else problem = $"{old.DisplayName}: {res.Message}";
                    }
                    catch (Exception ex)
                    {
                        problem = $"{old.DisplayName}: {ex.Message}";
                    }
                }
                if (problem != null) ShowToast(problem, durationMs: 6000);
                else ShowToast(updated == 1 ? "1 widget updated" : $"{updated} widgets updated");
            }
            catch (Exception ex)
            {
                ShowToast($"Update failed: {ex.Message}", durationMs: 6000);
            }
            finally
            {
                _updatingSnapDeckWidgets = false;
            }
        }

        private void ShowNextHandoverPopover()
        {
            if (_pendingHandoverIndex < 0 || _pendingHandoverIndex >= _pendingHandovers.Count)
            {
                ClosePopover();
                if (_settings.ShowRenameNotice) ShowRenameNoticePopover();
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
                Text = $"Move {item.DisplayName} into PopDeck? PopDeck will link its existing settings folder"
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

            var moveBtn = UiHelpers.CreateFluentPillButton("Move into PopDeck", isPrimary: true);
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
                    ? $"{item.DisplayName} moved into PopDeck"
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

            var popItem = new MenuItem { Header = mod.IsPoppedOut ? "↙ Dock Back into PopDeck" : "↗ Pop Out to Floating Window" };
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

        private IntPtr _beforeShortcut; // the program that was active when a widget was opened by its shortcut

        /// <summary>After another program was used, Windows knows better which one comes next.</summary>
        private void OnAppDeactivated(object? sender, EventArgs e) => _beforeShortcut = IntPtr.Zero;

        private bool IsOwnWindow(IntPtr hwnd) =>
            hwnd == new WindowInteropHelper(this).Handle ||
            _modules.Any(m => m.PopoutWindow != null && hwnd == new WindowInteropHelper(m.PopoutWindow).Handle);

        /// <summary>
        /// A widget's own shortcut opens it, and hides it when it is open. Some widgets stay open until the cursor is where
        /// one types (StaysOpenOnShortcut). Once hidden, the program from before is active again.
        /// </summary>
        private void OnModuleShortcut(string moduleId)
        {
            var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (mod == null) return;
            IntPtr active = UiHelpers.GetForegroundWindow();
            bool stays = false;
            try { stays = mod.Module?.StaysOpenOnShortcut == true; } catch { }

            if (stays && IsOpenInDrawer(mod))
            {
                EnsureShown();
                if (_moduleSettingsOpen) ToggleModuleSettings(mod.Id);
            }
            else FocusOrToggleModule(mod.Id, forceOpen: stays && mod.IsPoppedOut);

            if (mod.PopoutWindow is { } own ? own.IsVisible : IsVisible && IsOpenInDrawer(mod))
            {
                if (stays) mod.PopoutWindow?.LeaveSettings();
                if (!IsOwnWindow(active)) _beforeShortcut = active;
                try { mod.Module?.OnOpenedByShortcut(); } catch { }
            }
            else
            {
                IntPtr before = IsOwnWindow(active) ? _beforeShortcut : active;
                if (before != IntPtr.Zero && !_isSelfTest && UiHelpers.GetForegroundWindow() != before) UiHelpers.SetForegroundWindow(before);
                _beforeShortcut = IntPtr.Zero;
            }
        }

        private bool IsOpenInDrawer(LoadedModuleInstance mod) =>
            !mod.IsPoppedOut && !_settingsOpen && IsDrawerVisible &&
            string.Equals(_settings.ActiveRailTab, mod.Id, StringComparison.OrdinalIgnoreCase);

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
                    _lockedSettingsHeightDip = SavedDeckHeight() ?? DefaultDrawerHeight;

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
                            CloseSecondarySideDrawerInternal();
                            ApplySavedDeckSize();
                            RenderAllDockedView();
                        }
                        else
                        {
                            var mod = _modules.FirstOrDefault(m =>
                                string.Equals(m.Id, _settings.ActiveRailTab, StringComparison.OrdinalIgnoreCase));
                            if (mod == null)
                            {
                                _settings.ActiveRailTab = "all";
                                CloseSecondarySideDrawerInternal();
                                ApplySavedDeckSize();
                                RenderAllDockedView();
                            }
                            else
                            {
                                RenderSingleModuleView(mod); // first: it decides whether the side panel stays open
                                ApplySavedDeckSize();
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

        // Each deck (every All Docked preset and every app's own view) keeps its own drawer size.
        private bool IsBoardShown => IsDrawerVisible && !_settingsOpen && IsBoardDeck;

        private bool IsBoardDeck => string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase);

        private ModuleEntry? ActiveDeckEntry() =>
            IsBoardDeck || string.IsNullOrWhiteSpace(_settings.ActiveRailTab)
                ? null
                : SettingsManager.GetOrCreateModuleEntry(_settings, _settings.ActiveRailTab);

        private double? SavedDeckHeight() =>
            IsBoardDeck ? GetActiveDashboardPreset().DrawerHeightDip : ActiveDeckEntry()?.DrawerHeightDip;

        private void RememberDeckHeight(double? height)
        {
            if (IsBoardDeck) GetActiveDashboardPreset().DrawerHeightDip = height;
            else if (ActiveDeckEntry() is ModuleEntry entry) entry.DrawerHeightDip = height;
        }

        private void RememberDeckWidth(double width)
        {
            if (!_settingsOpen && IsBoardDeck) GetActiveDashboardPreset().DrawerWidthDip = width;
            else if (!_settingsOpen && ActiveDeckEntry() is ModuleEntry entry) entry.DrawerWidthDip = width;
            else _settings.DrawerWidthDip = width;
        }

        private void ApplySavedDeckSize()
        {
            double width = IsBoardDeck
                ? GetActiveDashboardPreset().DrawerWidthDip
                : ActiveDeckEntry()?.DrawerWidthDip ?? _settings.DrawerWidthDip;
            _drawerBorder.Width = Math.Clamp(width, MinDrawerWidth, GetMaxAllowedDrawerWidthDip(IsBoardDeck));
            _drawerBorder.Height = SavedDeckHeight() ?? (IsBoardDeck ? DefaultDrawerHeight : double.NaN);
        }

        private void DetachAllHostedViewsFromDrawer(bool preserveOpenSidecar = false)
        {
            _drawerCenterTitle.Visibility = Visibility.Collapsed;
            UiHelpers.DetachFromParent(_boardPresetRow);
            _boardPresetRow = null;
            foreach (var m in _modules)
            {
                if (!m.IsPoppedOut)
                {
                    UiHelpers.DetachFromParent(m.MainView);
                    UiHelpers.DetachFromParent(m.SettingsView);
                    if (!preserveOpenSidecar)
                        m.ReleaseSideDrawerView();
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

            AddHeaderName(UiHelpers.CreateModuleIconVisual(mod, 20) as FrameworkElement, mod.DisplayName);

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
                    var dockBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateDockBackIcon(), "Dock back into PopDeck");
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
                    // An open side panel shares the screen with the drawer, so the rail is never pushed off the edge
                    if (_secondarySideDrawerOpen) avail -= SideDrawerWidthDip + DrawerGapDip;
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
            int cols = norm switch
            {
                "Stack1Col" => 1,
                "Bento2Col" => 2,
                "Board3Col" => 3,
                _ => drawerWidthDip < 560.0 ? 1 : (drawerWidthDip < 880.0 ? 2 : 3)
            };
            // Drop columns that would not fit rather than cutting cards off at the edge
            int fit = (int)Math.Floor((drawerWidthDip - BoardSideInsetDip + CanvasLayout.Gap) / (CanvasLayout.MinColumnWidth + CanvasLayout.Gap));
            return Math.Clamp(cols, 1, Math.Max(1, fit));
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
            SaveSettings();

            ExecuteWithZeroRailShift(() =>
            {
                if (_settingsOpen || !IsBoardDeck) return;
                ApplySavedDeckSize();
                RenderAllDockedView();
            });

            if (showToast) ShowToast($"Applied preset \"{preset.Name}\"");
        }

        private void ToggleCardSpan(string moduleId)
        {
            var preset = GetActiveDashboardPreset();
            int cur = GetCardSpanForActivePreset(moduleId, _allDockedRenderedCols);
            int next = cur >= 2 ? 1 : 2;
            preset.CardSpans[moduleId.ToLowerInvariant()] = next;
            SaveSettings();
            if (DashboardPreset.IsPanelCard(moduleId))
            {
                PackAllDockedCardsInPlace(animate: true);
                if (next == 2 && _allDockedCardMap.TryGetValue(moduleId, out var panel)) ScrollCardIntoView(panel);
            }
            else RebuildModuleCard(moduleId);
        }

        private void TidyAllDockedCanvas()
        {
            if (_allDockedCanvas == null) return;
            var before = CanvasLayout.Stack(BuildCanvasBoxes());
            var undo = CaptureBoard();
            GetActiveDashboardPreset().CardCanvasPositions.Clear();
            PackAllDockedCardsInPlace(animate: true);
            SaveSettings();
            if (SameLayout(before, CanvasLayout.Stack(BuildCanvasBoxes())))
            {
                ShowToast("Board is already tidy");
                return;
            }
            PushBoardUndo(undo);
            ShowToast("Board tidied", "Undo", () => UndoBoardChange(), 4500);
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
            RebuildModuleCard(moduleId);
        }

        /// <summary>
        /// Rebuilds one app's card where it stands. The other cards are left alone, so live video keeps running
        /// and the board keeps its scroll position.
        /// </summary>
        private void RebuildModuleCard(string moduleId)
        {
            var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (mod == null || !_allDockedCardMap.TryGetValue(moduleId, out var old) || old.Parent is not Panel board)
            {
                RenderAllDockedView();
                return;
            }
            CancelCardDrag();
            int at = board.Children.IndexOf(old);
            UiHelpers.DetachFromParent(mod.MainView);
            board.Children.RemoveAt(at);
            var card = CreateAllDockedModuleCard(mod, _allDockedRenderedCols);
            AddCardToBoard(mod.Id, card, at, glide: true);
            if (_allDockedCanvas != null)
            {
                Canvas.SetLeft(card, Canvas.GetLeft(old));
                Canvas.SetTop(card, Canvas.GetTop(old));
            }
            PackAllDockedCardsInPlace(animate: true);
        }

        private void AddCardToBoard(string cardId, Border card, int at = -1, bool glide = false)
        {
            Panel? board = _allDockedCanvas ?? (Panel?)_allDockedBoardGrid;
            if (board == null) return;
            if (_allDockedCanvas != null)
            {
                card.Margin = new Thickness(0);
                card.SizeChanged += (_, ev) =>
                {
                    if (ev.HeightChanged) ApplyCanvasLayout(animate: glide || ev.PreviousSize.Height > 0);
                };
            }
            _allDockedCardMap[cardId] = card;
            if (at < 0) board.Children.Add(card);
            else board.Children.Insert(at, card);
        }

        #region Side panels as cards on the board (live video, agenda)

        /// <summary>
        /// Every card on the board: each app, followed by its side panel when that is open. A panel card has no
        /// place in _allDockedVisibleOrder, which stays the order of the apps.
        /// </summary>
        private IEnumerable<string> ShownCardIds()
        {
            foreach (string modId in _allDockedVisibleOrder)
            {
                yield return modId;
                string panelId = DashboardPreset.PanelCardId(modId);
                if (_allDockedCardMap.ContainsKey(panelId)) yield return panelId;
            }
        }

        /// <summary>The open panel that still sits right under its app, and so moves along with it.</summary>
        private string? AttachedPanelOf(string? cardId)
        {
            if (cardId == null || DashboardPreset.IsPanelCard(cardId)) return null;
            string panelId = DashboardPreset.PanelCardId(cardId);
            return _allDockedCardMap.ContainsKey(panelId) && !GetActiveDashboardPreset().CardCanvasPositions.ContainsKey(panelId)
                ? panelId : null;
        }

        /// <summary>A panel without a place of its own sorts right after its app.</summary>
        private CardBox UnderItsApp(CardBox panel, CardBox app) =>
            panel with { X = ColumnLeftAt(app.X, _allDockedCardMap[panel.Id]), Y = app.Y + 0.001 };

        /// <summary>Drops a card into the others; a panel attached to it lands right under it.</summary>
        private List<CardBox> PlaceCard(CardBox target, List<CardBox> others, CardBox? attached)
        {
            var layout = CanvasLayout.Place(target, others);
            return attached is CardBox panel
                ? CanvasLayout.Stack(layout.Append(UnderItsApp(panel, layout.First(b => IsCard(b, target.Id)))))
                : layout;
        }

        private bool SitsUnderItsApp(CardBox panel, List<CardBox> layout)
        {
            var app = layout.FirstOrDefault(b => IsCard(b, DashboardPreset.ModuleOfCard(panel.Id)));
            if (app.Id == null || panel.Y <= app.Y || Math.Abs(UnderItsApp(panel, app).X - panel.X) > 0.01) return false;
            return !layout.Any(b => !IsCard(b, panel.Id) && !IsCard(b, app.Id) &&
                                    CanvasLayout.SharesColumn(b, panel) && b.Y > app.Y && b.Y < panel.Y);
        }

        private bool TryAddPanelCard(LoadedModuleInstance mod, bool glide = false)
        {
            if (mod.IsPoppedOut || mod.LoadStatus != ModuleLoadStatus.Loaded || !mod.SupportsSideDrawer) return false;
            var view = mod.TakeSideDrawerViewForCard();
            if (view == null) return false;
            AddCardToBoard(DashboardPreset.PanelCardId(mod.Id), CreatePanelCard(mod, view), glide: glide);
            return true;
        }

        private void SetPanelCardOpen(LoadedModuleInstance mod, bool open)
        {
            if (!_allDockedCardMap.ContainsKey(mod.Id)) return;
            CancelCardDrag();
            string panelId = DashboardPreset.PanelCardId(mod.Id);
            if (open)
            {
                if (_allDockedCardMap.ContainsKey(panelId) || !TryAddPanelCard(mod, glide: true)) return;
                PackAllDockedCardsInPlace(animate: true);
                ScrollCardIntoView(_allDockedCardMap[panelId]);
            }
            else
            {
                if (!_allDockedCardMap.Remove(panelId, out var card)) return;
                (card.Parent as Panel)?.Children.Remove(card);
                mod.ReleaseSideDrawerView();
                PackAllDockedCardsInPlace(animate: true);
            }
            GetActiveDashboardPreset().SetPanelOpen(mod.Id, open);
            SaveSettings();
        }

        /// <summary>Scrolls only as far as needed to show the card, and never past its top edge.</summary>
        private void ScrollCardIntoView(Border card)
        {
            if (_allDockedScroller is not { Content: FrameworkElement board } sv) return;
            UpdateLayout();
            double top = card.TranslatePoint(new Point(0, 0), board).Y;
            double bottom = top + card.ActualHeight + CanvasLayout.Gap;
            double offset = Math.Max(sv.VerticalOffset, bottom - sv.ViewportHeight);
            offset = Math.Min(offset, top);
            if (Math.Abs(offset - sv.VerticalOffset) > 0.5) sv.ScrollToVerticalOffset(offset);
        }

        private Border CreatePanelCard(LoadedModuleInstance mod, FrameworkElement view)
        {
            bool isMultiCol = _allDockedRenderedCols > 1;
            bool isVideo = string.Equals(mod.Id, SettingsManager.CameraModuleId, StringComparison.OrdinalIgnoreCase);
            string panelId = DashboardPreset.PanelCardId(mod.Id);
            string name = isVideo ? "Live video" : mod.Id.ToLowerInvariant() == "calquick" ? "Agenda" : $"{mod.DisplayName} panel";

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 0, 8),
                Tag = panelId
            };
            card.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
            card.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");
            System.Windows.Automation.AutomationProperties.SetName(card, name);

            var hdr = CreateCardHeader(panelId, "Drag to rearrange (or Alt+Arrow keys)");
            var left = CreateCardHeaderLeft(mod);
            var title = new TextBlock
            {
                Text = name,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            left.Children.Add(title);
            hdr.Children.Add(left);

            if (isMultiCol)
            {
                bool Wide() => GetCardSpanForActivePreset(panelId, _allDockedRenderedCols) >= 2;
                string Tip() => Wide() ? "Reset to 1× column width" : "Span 2 columns";
                var spanBtn = CreateCardHeaderToggleButton("↔", Wide(), Tip());
                spanBtn.Click += (_, _) =>
                {
                    ToggleCardSpan(panelId);
                    StyleCardHeaderToggle(spanBtn, Wide(), Tip());
                };
                Grid.SetColumn(spanBtn, 1);
                hdr.Children.Add(spanBtn);
            }

            var sp = new StackPanel();
            sp.Children.Add(hdr);
            sp.Children.Add(new SidePanelHost(isVideo) { Child = view }); // the panel brings its own ✕
            card.Child = sp;
            return card;
        }

        #endregion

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
            _allDockedScroller = null;
            CloseBoardLayoutMenu();

            var activePreset = GetActiveDashboardPreset();
            string activeMode = SettingsManager.NormalizeLayoutMode(activePreset.LayoutMode);
            _settings.AllDockedLayoutMode = activeMode;
            int cols = ResolveEffectiveAllDockedColumns(activeMode, _drawerBorder.Width);
            _allDockedRenderedCols = cols;
            activePreset.UseCanvasColumns(cols);

            var rootStack = new Grid();

            var appPng = UiHelpers.LoadEmbeddedPng("PopDeck.assets.popdeck.png");
            AddHeaderName(appPng == null ? null : new Image { Source = appPng, Width = 20, Height = 20 }, "PopDeck");

            // The presets share the row with the name when there is room, see FitBoardHeaderToWidth
            var presetRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            _boardPresetRow = presetRow;
            foreach (var preset in _settings.DashboardPresets)
            {
                presetRow.Children.Add(CreateDashboardPresetPill(preset));
            }
            var savePresetBtn = UiHelpers.CreateFluentPillButton(string.Empty, isPrimary: false, height: 28);
            savePresetBtn.Content = UiHelpers.CreateBookmarkIcon(13);
            savePresetBtn.Width = 30;
            savePresetBtn.Padding = new Thickness(0);
            savePresetBtn.Margin = new Thickness(0, 0, 0, 5);
            savePresetBtn.ToolTip = "Save this board as a preset";
            System.Windows.Automation.AutomationProperties.SetName(savePresetBtn, "Save this board as a preset");
            savePresetBtn.Click += (_, _) => OpenSavePresetPopover();
            presetRow.Children.Add(savePresetBtn);
            _boardLayoutBtn = CreateBoardLayoutButton(activeMode, () => ToggleBoardLayoutMenu(rootStack, activeMode, cols > 1));
            _boardLayoutBtn.Margin = new Thickness(6, 2, 4, 0);
            _drawerActionsStack.Children.Add(_boardLayoutBtn);

            var catalogBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreatePlusIcon(13), "Module Catalog & Updates");
            catalogBtn.Click += (_, _) => OpenCatalogPopover();
            _drawerActionsStack.Children.Add(catalogBtn);

            var collapseBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateCloseIcon(), "Collapse Drawer");
            collapseBtn.Click += (_, _) => CollapseDrawer();
            _drawerActionsStack.Children.Add(collapseBtn);
            FitBoardHeaderToWidth();

            var sv = UiHelpers.CreateSlimScrollViewer();
            _allDockedScroller = sv;
            var visibleModules = GetModulesForActivePreset();
            // The scrollbar lives in the drawer's right padding, so both side margins stay equal
            if (visibleModules.Count > 0) sv.Margin = new Thickness(0, 0, -BoardScrollGutterDip, 0);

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
                var boardGrid = new Grid { Width = GetCanvasInnerWidth(), HorizontalAlignment = HorizontalAlignment.Left };
                boardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                _allDockedBoardGrid = boardGrid;

                foreach (var mod in visibleModules)
                {
                    _allDockedVisibleOrder.Add(mod.Id);
                    AddCardToBoard(mod.Id, CreateAllDockedModuleCard(mod, cols));
                    if (activePreset.IsPanelOpen(mod.Id)) TryAddPanelCard(mod);
                }

                PackAllDockedCardsInPlace();
                sv.Content = boardGrid;
            }
            else
            {
                var canvas = new Canvas
                {
                    Width = GetCanvasInnerWidth(),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top, // Stretch would centre a short board and leave a strip above it
                    Background = Brushes.Transparent,
                    ClipToBounds = false
                };
                _allDockedCanvas = canvas;

                foreach (var mod in visibleModules)
                {
                    _allDockedVisibleOrder.Add(mod.Id);
                    AddCardToBoard(mod.Id, CreateAllDockedModuleCard(mod, cols));
                    if (activePreset.IsPanelOpen(mod.Id)) TryAddPanelCard(mod);
                }

                PackAllDockedCardsInPlace();
                sv.Content = canvas;
            }

            rootStack.Children.Add(sv);
            _drawerBodyHost.Children.Add(rootStack);
        }

        private void UpdateAllDockedCanvasHeight(double extraBottomDip = 12.0)
        {
            if (_allDockedCanvas == null) return;
            double maxBottom = 160.0;
            foreach (string modId in ShownCardIds())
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

        private void PackAllDockedCardsInPlace(bool animate = false)
        {
            int cols = Math.Max(1, _allDockedRenderedCols);
            var preset = GetActiveDashboardPreset();

            if (cols == 1 && _allDockedBoardGrid != null)
            {
                _allDockedBoardGrid.RowDefinitions.Clear();
                int row = 0;
                foreach (string modId in ShownCardIds())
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

            double canvasW = _allDockedCanvas.Width;
            double gutter = CanvasLayout.Gap;
            double colW = GetCanvasColumnWidth();

            foreach (string modId in ShownCardIds())
            {
                if (!_allDockedCardMap.TryGetValue(modId, out var card)) continue;
                var mod = _modules.FirstOrDefault(m => string.Equals(m.Id, DashboardPreset.ModuleOfCard(modId), StringComparison.OrdinalIgnoreCase));
                int span = (mod != null && !mod.IsPoppedOut) ? Math.Clamp(GetCardSpanForActivePreset(modId, cols), 1, cols) : 1;
                double cardW = span >= 2 ? Math.Min(canvasW, colW * span + gutter * (span - 1)) : colW;

                card.Width = cardW;
                Grid.SetColumnSpan(card, span); // Keep Grid.ColumnSpan metadata synced for tests
                card.Measure(new Size(cardW, double.PositiveInfinity));
                Panel.SetZIndex(card, 2);
            }

            // Seed column bottoms from already-saved positions so newly added cards go below them.
            // Saved Y is only an order, so it must also be greater than every Y saved so far.
            double[] colBottomY = new double[cols];
            var saved = BuildCanvasBoxes();
            double orderY = saved.Count > 0 ? saved.Max(b => b.Y) + 1 : 0;
            foreach (var box in CanvasLayout.Stack(saved))
            {
                int startCol = CanvasLayout.ColumnAt(box.X, colW, cols, 1);
                int endCol = Math.Min(cols, startCol + Grid.GetColumnSpan(_allDockedCardMap[box.Id]));
                for (int c = startCol; c < endCol; c++)
                    colBottomY[c] = Math.Max(colBottomY[c], CanvasLayout.Below(box));
            }

            // Place any unpositioned cards in the shortest column
            foreach (string modId in _allDockedVisibleOrder)
            {
                if (!_allDockedCardMap.TryGetValue(modId, out var card)) continue;
                string key = modId.ToLowerInvariant();
                if (preset.CardCanvasPositions.ContainsKey(key)) continue;

                int span = Grid.GetColumnSpan(card);
                double measuredH = GetCanvasCardHeight(card);

                int bestCol = 0;
                double y = double.MaxValue;
                for (int c = 0; c + span <= cols; c++)
                {
                    double top = colBottomY.Skip(c).Take(span).Max();
                    if (top < y) { y = top; bestCol = c; }
                }
                double x = bestCol * (colW + gutter);
                for (int c = bestCol; c < bestCol + span; c++) colBottomY[c] = y + measuredH + gutter;

                preset.CardCanvasPositions[key] = new CanvasCardPos(x, Math.Max(y, orderY), card.Width) { ColumnWidth = colW };
                if (orderY > 0) orderY = Math.Max(y, orderY) + 1;
            }

            ApplyCanvasLayout(animate);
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

        private static readonly (string Id, string Label, string MenuText)[] BoardLayouts =
        {
            ("Auto", "Auto", "Auto"),
            ("Stack1Col", "1-Col", "1 column"),
            ("Bento2Col", "2-Col", "2 columns"),
            ("Board3Col", "3-Col", "3 columns")
        };

        private Button CreateBoardLayoutButton(string activeMode, Action onClick)
        {
            string label = BoardLayouts.First(l => l.Id == activeMode).Label;
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(UiHelpers.CreateColumnsIcon(activeMode == "Stack1Col" ? 1 : activeMode == "Board3Col" ? 3 : 2, 13));
            _boardLayoutLabel = new TextBlock { Text = label, FontSize = 11.5, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            _boardLayoutLabel.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            content.Children.Add(_boardLayoutLabel);
            var chevron = UiHelpers.CreateVectorIcon("M 0,0 L 4,4 L 8,0", 7);
            chevron.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            chevron.Margin = new Thickness(7, 1, 0, 0);
            content.Children.Add(chevron);

            var btn = UiHelpers.CreateFluentPillButton(string.Empty, isPrimary: false, height: 28);
            btn.Content = content;
            btn.Padding = new Thickness(9, 0, 9, 0);
            btn.VerticalAlignment = VerticalAlignment.Top;
            btn.ToolTip = "Board layout";
            System.Windows.Automation.AutomationProperties.SetName(btn, $"Board layout: {label}");
            btn.Click += (_, _) => onClick();
            return btn;
        }

        /// <summary>
        /// Puts the presets beside the app name, or on a row of their own when they do not all fit there.
        /// In a narrow drawer the layout button shows only its icon.
        /// </summary>
        private void FitBoardHeaderToWidth()
        {
            if (_boardLayoutLabel != null)
                _boardLayoutLabel.Visibility = _drawerBorder.Width >= 460.0 ? Visibility.Visible : Visibility.Collapsed;
            if (_boardPresetRow == null) return;

            // The bottom margins take back the 5 px under the last row of pills
            if (!ReferenceEquals(_boardPresetRow.Parent, _drawerTitleStack))
            {
                UiHelpers.DetachFromParent(_boardPresetRow);
                _boardPresetRow.Margin = new Thickness(14, 0, 0, -5);
                _drawerTitleStack.Children.Add(_boardPresetRow);
            }
            var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
            _drawerTitleStack.Measure(unlimited);
            _drawerActionsStack.Measure(unlimited);
            double room = _drawerBorder.Width - 2 - _drawerHeaderGrid.Margin.Left - _drawerHeaderGrid.Margin.Right;
            if (_drawerTitleStack.DesiredSize.Width + _drawerActionsStack.DesiredSize.Width > room)
            {
                _drawerTitleStack.Children.Remove(_boardPresetRow);
                _boardPresetRow.Margin = new Thickness(0, 4, 0, -5);
                Grid.SetRow(_boardPresetRow, 1);
                Grid.SetColumnSpan(_boardPresetRow, 2);
                _drawerHeaderGrid.Children.Add(_boardPresetRow);
            }
            _drawerHeaderGrid.InvalidateMeasure();
        }

        /// <summary>Icon and name at the left of the header, in the sizes all apps of the suite use.</summary>
        private void AddHeaderName(FrameworkElement? icon, string name)
        {
            if (icon != null)
            {
                icon.Margin = new Thickness(0, 0, 9, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                _drawerTitleStack.Children.Add(icon);
            }
            var title = new TextBlock
            {
                Text = name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            _drawerTitleStack.Children.Add(title);
        }

        private void ToggleBoardLayoutMenu(Grid host, string activeMode, bool canTidy)
        {
            if (_boardLayoutMenu != null)
            {
                CloseBoardLayoutMenu();
                return;
            }

            var items = new StackPanel { Width = 176 };
            KeyboardNavigation.SetDirectionalNavigation(items, KeyboardNavigationMode.Cycle);
            Button? current = null;
            foreach (var (id, _, text) in BoardLayouts)
            {
                bool active = id == activeMode;
                var item = CreateBoardMenuItem(text, active ? "✓" : id == "Auto" ? "fits the width" : "", active, () => SetAllDockedLayoutMode(id));
                if (active) current = item;
                items.Children.Add(item);
            }
            if (canTidy)
            {
                var line = new Border { Height = 1, Margin = new Thickness(4, 5, 4, 5) };
                line.SetResourceReference(Border.BackgroundProperty, "BrushCardBorder");
                items.Children.Add(line);
                items.Children.Add(CreateBoardMenuItem("Tidy cards", "", false, TidyAllDockedCanvas));
            }

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(5),
                Child = items,
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 16, ShadowDepth = 3, Opacity = _isLightTheme ? 0.2 : 0.45 }
            };
            card.SetResourceReference(Border.BackgroundProperty, "BrushPopoverBg");
            card.SetResourceReference(Border.BorderBrushProperty, "BrushCardBorder");

            // A Canvas takes no space of its own, so opening the menu cannot resize the drawer or move a card
            _boardLayoutMenu = new Canvas();
            var corner = _boardLayoutBtn!.TranslatePoint(new Point(_boardLayoutBtn.ActualWidth, _boardLayoutBtn.ActualHeight), host);
            Canvas.SetRight(card, host.ActualWidth - corner.X);
            Canvas.SetTop(card, corner.Y + 4);
            _boardLayoutMenu.Children.Add(card);
            Panel.SetZIndex(_boardLayoutMenu, 60);
            host.Children.Add(_boardLayoutMenu);
            _boardLayoutBtn?.SetResourceReference(Control.BorderBrushProperty, "BrushAccent");
            host.UpdateLayout();
            current?.Focus();
        }

        private void CloseBoardLayoutMenu()
        {
            if (_boardLayoutMenu == null) return;
            (_boardLayoutMenu.Parent as Panel)?.Children.Remove(_boardLayoutMenu);
            _boardLayoutMenu = null;
            _boardLayoutBtn?.SetResourceReference(Control.BorderBrushProperty, "BrushControlBorder");
        }

        private Button CreateBoardMenuItem(string text, string note, bool active, Action onClick)
        {
            var row = new Grid { Width = 156 };
            var label = new TextBlock { Text = text, FontSize = 12, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, active ? "BrushAccent" : "BrushTextPrimary");
            row.Children.Add(label);
            var side = new TextBlock { Text = note, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            side.SetResourceReference(TextBlock.ForegroundProperty, active ? "BrushAccent" : "BrushTextSecondary");
            row.Children.Add(side);

            var btn = UiHelpers.CreateFluentIconButton(row, string.Empty, 30, 6);
            btn.ToolTip = null;
            btn.Width = double.NaN;
            btn.Margin = new Thickness(0, 1, 0, 1);
            if (active) btn.SetResourceReference(Control.BackgroundProperty, "BrushAccentBg");
            System.Windows.Automation.AutomationProperties.SetName(btn, active ? $"{text}, selected" : text);
            btn.Click += (_, _) =>
            {
                CloseBoardLayoutMenu();
                onClick();
            };
            return btn;
        }

        private static bool IsWithin(DependencyObject? node, DependencyObject? ancestor)
        {
            while (node != null && !ReferenceEquals(node, ancestor))
                node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
            return node != null;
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
                if (_settingsOpen || !IsBoardDeck) return;
                if (wasActive) ApplySavedDeckSize();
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
                    if (orderedIds.Contains(DashboardPreset.ModuleOfCard(kv.Key), StringComparer.OrdinalIgnoreCase))
                        spansCopy[kv.Key.ToLowerInvariant()] = Math.Clamp(kv.Value, 1, 2);
                }
                var cardIds = orderedIds.Concat(orderedIds.Select(DashboardPreset.PanelCardId)).ToList();
                var canvasPosCopy = DashboardPreset.CopyPositions(active.CardCanvasPositions, cardIds);
                var columnLayoutsCopy = active.CopySavedColumnLayouts(cardIds);
                var panelsCopy = active.OpenPanelIds.Where(id => orderedIds.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList();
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
                    active.DrawerHeightDip = SavedDeckHeight();
                    active.ModuleIds = orderedIds;
                    active.CardSpans = spansCopy;
                    active.CardCanvasPositions = canvasPosCopy;
                    active.SavedColumnLayouts = columnLayoutsCopy;
                    active.FullModuleIds = fullCopy;
                    active.OpenPanelIds = panelsCopy;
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
                        DrawerHeightDip = active.DrawerHeightDip,
                        ModuleIds = orderedIds,
                        CardSpans = spansCopy,
                        CardCanvasPositions = canvasPosCopy,
                        CanvasColumns = active.CanvasColumns,
                        SavedColumnLayouts = columnLayoutsCopy,
                        FullModuleIds = fullCopy,
                        OpenPanelIds = panelsCopy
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
            var hdr = CreateCardHeader(mod.Id, "Drag to rearrange (or Alt+Arrow keys) · Double-click for Full/Compact");
            var left = CreateCardHeaderLeft(mod);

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

            sp.Children.Add(hdr);

            if (mod.LoadStatus != ModuleLoadStatus.Loaded)
            {
                var err = new TextBlock { Text = mod.ErrorMessage ?? "Failed to load", FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
                bool madeForSnapDeck = mod.LoadStatus == ModuleLoadStatus.MadeForSnapDeck;
                err.SetResourceReference(TextBlock.ForegroundProperty, madeForSnapDeck ? "BrushTextPrimary" : "BrushError");
                sp.Children.Add(err);
                if (madeForSnapDeck)
                {
                    var updateBtn = UiHelpers.CreateFluentPillButton("Update", isPrimary: true);
                    updateBtn.HorizontalAlignment = HorizontalAlignment.Left;
                    updateBtn.Margin = new Thickness(0, 10, 0, 0);
                    updateBtn.Click += (_, _) => _ = UpdateSnapDeckWidgetsAsync();
                    sp.Children.Add(updateBtn);
                }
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

        private Grid CreateCardHeader(string dragModId, string tooltip)
        {
            var hdr = new Grid
            {
                Margin = new Thickness(0, 0, 0, 6),
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                Focusable = true,
                ToolTip = tooltip,
                Tag = dragModId
            };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Wire drag-and-drop & double-click Compact/Full & Alt+Arrow keyboard reordering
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
                            Key.Left => (-1, 0),
                            Key.Right => (1, 0),
                            Key.Up => (0, -1),
                            Key.Down => (0, 1),
                            _ => (0, 0)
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
                            MoveCardInActivePreset(DashboardPreset.ModuleOfCard(dragModId), delta);
                            ev.Handled = true;
                        }
                    }
                }
            };
            return hdr;
        }

        private static StackPanel CreateCardHeaderLeft(LoadedModuleInstance mod)
        {
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var grip = new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 11,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.55
            };
            grip.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            left.Children.Add(grip);

            var icon = UiHelpers.CreateModuleIconVisual(mod, 16);
            if (icon is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 6, 0);
            left.Children.Add(icon);
            return left;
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
                Cursor = Cursors.Hand,
                Focusable = true,
                BorderThickness = new Thickness(1)
            };
            btn.Template = UiHelpers.CreatePillButtonTemplate(6);
            StyleCardHeaderToggle(btn, active, tooltip);
            return btn;
        }

        private static void StyleCardHeaderToggle(Button btn, bool active, string tooltip)
        {
            btn.ToolTip = tooltip;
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
        }

        private void OnCardHeaderMouseDown(string modId, FrameworkElement hdr, MouseButtonEventArgs e)
        {
            _cardDragSwallowMouseUp = false;
            if (IsInteractiveDragExclusion(e.OriginalSource as DependencyObject, hdr)) return;
            if (e.ClickCount == 2)
            {
                // Double-clicking the card header toggles Compact / Full mode in place
                if (!DashboardPreset.IsPanelCard(modId)) ToggleCardCompactMode(modId);
                e.Handled = true;
                return;
            }
            IInputElement? surface = _allDockedCanvas ?? (IInputElement?)_allDockedBoardGrid;
            if (surface == null || (_allDockedRenderedCols <= 1 && _allDockedVisibleOrder.Count <= 1)) return;
            // With one column a panel stays right under its app, so dragging it moves the pair
            PressCard(_allDockedCanvas == null ? DashboardPreset.ModuleOfCard(modId) : modId, hdr, e.GetPosition(surface));
        }

        private void PressCard(string modId, FrameworkElement? hdr, Point pt)
        {
            FinishCardDrag(commit: true); // in case the previous release never reached us
            _cardDragModId = modId;
            _cardDragHeader = hdr;
            _cardDragStartPt = pt;
            _cardDragActive = false;
            _cardDragMoved = false;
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
                // Begin first: CaptureMouse raises a nested mouse move before it returns
                BeginCardDrag();
                hdr.CaptureMouse();
            }

            if (_allDockedCanvas != null) UpdateCanvasCardDrag(pt);
            else UpdateStackCardDrag(pt);
        }

        private void BeginCardDrag()
        {
            if (_cardDragActive || _cardDragModId == null ||
                !_allDockedCardMap.TryGetValue(_cardDragModId, out var card)) return;
            _cardDragActive = true;
            _cardDragLastPt = _cardDragStartPt;
            _cardDragUndo = CaptureBoard();
            StartCardDragScroll();
            card.SetResourceReference(Border.BorderBrushProperty, "BrushAccent");
            Panel.SetZIndex(card, 50);
            if (_allDockedCanvas == null)
            {
                card.BorderThickness = new Thickness(1.8);
                return;
            }

            // Pick the card up where it is on screen, even if it is still gliding from an earlier move
            var tt = GetCardTranslate(card);
            _cardDragOriginLeft = Canvas.GetLeft(card) + tt.X;
            _cardDragOriginTop = Canvas.GetTop(card) + tt.Y;
            StopCardGlide(tt);
            tt.X = _cardDragOriginLeft - Canvas.GetLeft(card);
            tt.Y = _cardDragOriginTop - Canvas.GetTop(card);

            // Cards are nearly transparent at rest, so give the lifted one a solid fill and a light shadow
            var p = _isLightTheme ? ThemePalette.Light : ThemePalette.Dark;
            var solid = new SolidColorBrush(FlattenColor(p.SectionBg.Color, p.CardBg.Color));
            solid.Freeze();
            card.Background = solid;
            card.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 14,
                ShadowDepth = 3,
                Opacity = _isLightTheme ? 0.22 : 0.45,
                RenderingBias = RenderingBias.Performance
            };
            // The drawer shadow covers everything inside the drawer, so any movement would re-blur all of it
            _drawerBorder.Effect = null;

            _cardLandingOutline = new Border
            {
                CornerRadius = card.CornerRadius,
                BorderThickness = new Thickness(1.5),
                Opacity = 0.75,
                IsHitTestVisible = false
            };
            _cardLandingOutline.SetResourceReference(Border.BorderBrushProperty, "BrushAccent");
            Panel.SetZIndex(_cardLandingOutline, 1);
            _allDockedCanvas.Children.Add(_cardLandingOutline);

            CaptureCardDragNeighbours();
        }

        /// <summary>Remembers the board as it rests, and how the other cards sit once the dragged one is taken out.</summary>
        private void CaptureCardDragNeighbours()
        {
            _cardDragRest = CanvasLayout.Stack(BuildCanvasBoxes());
            string? attached = AttachedPanelOf(_cardDragModId);
            _cardDragAttached = _cardDragRest.Where(b => IsCard(b, attached)).Select(b => (CardBox?)b).FirstOrDefault();
            _cardDragNeighbours = CanvasLayout.Stack(_cardDragRest.Where(b => !IsCard(b, _cardDragModId) && !IsCard(b, attached)));
            _cardDragLayout = null;
        }

        private static bool IsCard(CardBox box, string? modId) => string.Equals(box.Id, modId, StringComparison.OrdinalIgnoreCase);

        private static bool SameLayout(List<CardBox> a, List<CardBox> b) => a.Count == b.Count && a.All(b.Contains);

        /// <summary>
        /// The dragged card follows the pointer 1:1 through a render transform (no layout pass per move).
        /// The other cards only move when the landing slot changes.
        /// </summary>
        private void UpdateCanvasCardDrag(Point pt)
        {
            if (_allDockedCanvas == null || _cardDragModId == null ||
                !_allDockedCardMap.TryGetValue(_cardDragModId, out var card)) return;

            _cardDragLastPt = pt;
            double maxX = Math.Max(0, _allDockedCanvas.Width - card.Width);
            double rawX = Math.Clamp(_cardDragOriginLeft + (pt.X - _cardDragStartPt.X), 0, maxX);
            double rawY = Math.Max(0, _cardDragOriginTop + (pt.Y - _cardDragStartPt.Y));
            var tt = GetCardTranslate(card);
            tt.X = rawX - Canvas.GetLeft(card);
            tt.Y = rawY - Canvas.GetTop(card);
            _cardDragMoved = true;

            // Close to where it started nothing changes, so a small slip of the mouse never rearranges the board
            var target = new CardBox(_cardDragModId, ColumnLeftAt(rawX, card), rawY, card.Width, GetCanvasCardHeight(card));
            bool atHome = _cardDragRest.Any(b => IsCard(b, _cardDragModId) &&
                Math.Abs(b.X - target.X) < 0.01 && Math.Abs(b.Y - rawY) < CardHomeZoneDip);
            var layout = atHome ? _cardDragRest : PlaceCard(target, _cardDragNeighbours, _cardDragAttached);
            if (_cardDragLayout != null && _cardDragLayout.SequenceEqual(layout)) return;
            _cardDragLayout = layout;

            double bottom = 0;
            foreach (var box in layout)
            {
                bottom = Math.Max(bottom, box.Bottom);
                if (!IsCard(box, _cardDragModId))
                {
                    if (_allDockedCardMap.TryGetValue(box.Id, out var other)) MoveCardTo(other, box.X, box.Y, animate: true);
                }
                else if (_cardLandingOutline != null)
                {
                    _cardLandingOutline.Width = box.W;
                    _cardLandingOutline.Height = box.H;
                    Canvas.SetLeft(_cardLandingOutline, box.X);
                    Canvas.SetTop(_cardLandingOutline, box.Y);
                }
            }

            // Grow only, and in coarse steps, so the drawer does not re-measure on every slot change
            double needed = bottom + 64;
            if (needed > _allDockedCanvas.Height)
                _allDockedCanvas.Height = Math.Ceiling(needed / 96.0) * 96.0;
        }

        private void StartCardDragScroll()
        {
            if (_allDockedScroller == null) return;
            _cardDragStartViewY = _cardDragStartPt.Y - _allDockedScroller.VerticalOffset;
            if (_cardDragScrollTimer == null)
            {
                _cardDragScrollTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
                _cardDragScrollTimer.Tick += (_, _) =>
                {
                    if (_cardDragActive && _allDockedScroller != null && Mouse.LeftButton == MouseButtonState.Pressed)
                        AutoScrollCardDrag(Mouse.GetPosition(_allDockedScroller).Y);
                };
            }
            _cardDragScrollTimer.Start();
        }

        /// <summary>Scrolls the board while a card is held near its top or bottom edge, faster the closer it gets.</summary>
        private void AutoScrollCardDrag(double viewY)
        {
            var sv = _allDockedScroller;
            if (sv == null || !_cardDragActive || sv.ViewportHeight < EdgeScrollZoneDip * 3) return;

            double into = 0;
            // Only when heading for that edge: picking up a card that already sits there must not scroll
            if (viewY < EdgeScrollZoneDip && viewY < _cardDragStartViewY - 4) into = viewY - EdgeScrollZoneDip;
            else if (viewY > sv.ViewportHeight - EdgeScrollZoneDip && viewY > _cardDragStartViewY + 4)
                into = viewY - (sv.ViewportHeight - EdgeScrollZoneDip);
            if (into == 0) return;

            double before = sv.VerticalOffset;
            double step = Math.Clamp(into / EdgeScrollZoneDip, -1, 1) * EdgeScrollMaxStepDip;
            double next = Math.Clamp(before + step, 0, sv.ScrollableHeight);
            if (Math.Abs(next - before) < 0.01) return;
            sv.ScrollToVerticalOffset(next);
            sv.UpdateLayout();

            // The pointer stands still while the board moves under it
            var pt = new Point(_cardDragLastPt.X, _cardDragLastPt.Y + sv.VerticalOffset - before);
            if (_allDockedCanvas != null) UpdateCanvasCardDrag(pt);
            else UpdateStackCardDrag(pt);
        }

        private BoardSnapshot CaptureBoard()
        {
            var preset = GetActiveDashboardPreset();
            return new BoardSnapshot(preset.Id, _allDockedRenderedCols, _allDockedVisibleOrder.ToList(),
                DashboardPreset.CopyPositions(preset.CardCanvasPositions));
        }

        private void PushBoardUndo(BoardSnapshot snapshot)
        {
            _boardUndo.Add(snapshot);
            if (_boardUndo.Count > MaxBoardUndo) _boardUndo.RemoveAt(0);
        }

        /// <summary>Takes back the last card move or Tidy made in the preset and column count on screen.</summary>
        private bool UndoBoardChange()
        {
            bool boardShown = !_settingsOpen && string.Equals(_settings.ActiveRailTab, "all", StringComparison.OrdinalIgnoreCase);
            if (!boardShown || _cardDragActive) return false;
            var preset = GetActiveDashboardPreset();
            int idx = _boardUndo.FindLastIndex(s => s.PresetId == preset.Id && s.Columns == _allDockedRenderedCols);
            if (idx < 0) return false;
            var undo = _boardUndo[idx];
            _boardUndo.RemoveAt(idx);

            var order = undo.Order.Where(id => _allDockedVisibleOrder.Contains(id, StringComparer.OrdinalIgnoreCase))
                .Concat(_allDockedVisibleOrder).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _allDockedVisibleOrder.Clear();
            _allDockedVisibleOrder.AddRange(order);
            preset.CardCanvasPositions = undo.Positions;
            PackAllDockedCardsInPlace(animate: true);
            SyncOrderAfterCardMove();
            SaveSettings();
            RebuildRailModuleButtons();
            HideToast();
            return true;
        }

        /// <summary>Height of an app's card in the one-column stack, with its open panel underneath.</summary>
        private double StackHeight(string modId)
        {
            double h = _allDockedCardMap.TryGetValue(modId, out var card) ? card.ActualHeight : 0;
            if (_allDockedCardMap.TryGetValue(DashboardPreset.PanelCardId(modId), out var panel))
                h += panel.Margin.Bottom + panel.ActualHeight;
            return h;
        }

        private void UpdateStackCardDrag(Point pt)
        {
            // 1-Col Stack mode: live vertical swap
            if (_allDockedBoardGrid == null) return;
            _cardDragLastPt = pt;
            int draggedIdx = _allDockedVisibleOrder.FindIndex(id => string.Equals(id, _cardDragModId, StringComparison.OrdinalIgnoreCase));
            if (draggedIdx < 0) return;

            for (int i = 0; i < _allDockedVisibleOrder.Count; i++)
            {
                if (i == draggedIdx) continue;
                string otherId = _allDockedVisibleOrder[i];
                if (!_allDockedCardMap.TryGetValue(otherId, out var otherCard)) continue;
                if (otherCard.ActualWidth < 10 || otherCard.ActualHeight < 10) continue;

                Point topLeft = otherCard.TranslatePoint(new Point(0, 0), _allDockedBoardGrid);
                var rect = new Rect(topLeft, new Size(otherCard.ActualWidth, StackHeight(otherId)));
                // Swap only once the dragged card would end up under the pointer, or the two would swap back and forth
                double mine = StackHeight(_allDockedVisibleOrder[draggedIdx]);
                if (rect.Contains(pt) && (i > draggedIdx ? pt.Y > rect.Bottom - mine : pt.Y < rect.Top + mine))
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
            if (_cardDragSwallowMouseUp)
            {
                // Releasing after Esc must not count as a click on the card title
                _cardDragSwallowMouseUp = false;
                e.Handled = true;
                return;
            }
            if (!ReferenceEquals(_cardDragHeader, hdr)) return;
            bool wasDragging = _cardDragActive;
            FinishCardDrag(commit: true);
            if (wasDragging) e.Handled = true;
        }

        private void CancelCardDrag() => FinishCardDrag(commit: false);

        private void FinishCardDrag(bool commit)
        {
            string? draggedId = _cardDragModId;
            if (draggedId == null) return;
            bool wasActive = _cardDragActive;
            bool didMove = _cardDragMoved;
            var hdr = _cardDragHeader;
            var layout = _cardDragLayout;
            var undo = _cardDragUndo;

            // Cleared first: releasing capture re-enters this method through LostMouseCapture
            _cardDragModId = null;
            _cardDragHeader = null;
            _cardDragActive = false;
            _cardDragMoved = false;
            _cardDragLayout = null;
            _cardDragUndo = null;
            _cardDragScrollTimer?.Stop();
            if (!wasActive) return;

            if (hdr != null && hdr.IsMouseCaptured) hdr.ReleaseMouseCapture();

            _drawerBorder.Effect = _drawerShadow;
            if (_cardLandingOutline != null)
            {
                _allDockedCanvas?.Children.Remove(_cardLandingOutline);
                _cardLandingOutline = null;
            }
            if (_allDockedCardMap.TryGetValue(draggedId, out var card))
            {
                card.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
                card.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");
                card.BorderThickness = new Thickness(1);
                card.Effect = null;
                Panel.SetZIndex(card, 2);
            }

            if (_allDockedCanvas != null)
            {
                didMove = didMove && layout != null && !SameLayout(layout, _cardDragRest);
                if (commit && didMove)
                    CommitCanvasLayout(layout!, animate: true);
                else
                    ApplyCanvasLayout(animate: true);
            }
            _cardDragNeighbours = new List<CardBox>();
            _cardDragRest = new List<CardBox>();

            if (commit && didMove)
            {
                SaveSettings();
                RebuildRailModuleButtons();
                if (undo != null)
                {
                    PushBoardUndo(undo);
                    ShowToast("Card moved", "Undo", () => UndoBoardChange(), 4000);
                }
            }
        }

        private static Color FlattenColor(Color top, Color under)
        {
            double a = top.A / 255.0;
            byte Mix(byte t, byte u) => (byte)Math.Round(t * a + u * (1 - a));
            return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
        }

        private static TranslateTransform GetCardTranslate(Border card)
        {
            if (card.RenderTransform is TranslateTransform tt && !tt.IsFrozen) return tt;
            tt = new TranslateTransform();
            card.RenderTransform = tt;
            return tt;
        }

        private static void StopCardGlide(TranslateTransform tt)
        {
            tt.BeginAnimation(TranslateTransform.XProperty, null);
            tt.BeginAnimation(TranslateTransform.YProperty, null);
        }

        /// <summary>Places a card at once in layout, then glides it there visually from where it was.</summary>
        private static void MoveCardTo(Border card, double x, double y, bool animate)
        {
            var tt = GetCardTranslate(card);
            double left = Canvas.GetLeft(card);
            double top = Canvas.GetTop(card);
            bool hadPosition = !double.IsNaN(left) && !double.IsNaN(top);
            bool sameTarget = hadPosition && Math.Abs(left - x) < 0.01 && Math.Abs(top - y) < 0.01;
            if (sameTarget && animate && tt.HasAnimatedProperties) return; // already on its way

            double fromX = hadPosition ? left + tt.X - x : 0;
            double fromY = hadPosition ? top + tt.Y - y : 0;
            StopCardGlide(tt);
            tt.X = 0;
            tt.Y = 0;
            Canvas.SetLeft(card, x);
            Canvas.SetTop(card, y);

            if (!animate || !SystemParameters.ClientAreaAnimation) return;
            if (Math.Abs(fromX) < 0.5 && Math.Abs(fromY) < 0.5) return;
            DoubleAnimation Glide(double from) => new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            tt.BeginAnimation(TranslateTransform.XProperty, Glide(fromX));
            tt.BeginAnimation(TranslateTransform.YProperty, Glide(fromY));
        }

        /// <summary>Drawer border plus the padding on both sides of the board.</summary>
        private const double BoardSideInsetDip = 26.0;
        private const double BoardScrollGutterDip = 10.0;

        private double GetCanvasInnerWidth() => Math.Max(MinDrawerWidth, _drawerBorder.Width) - BoardSideInsetDip;

        private double GetCanvasColumnWidth()
        {
            int cols = Math.Max(1, _allDockedRenderedCols);
            double canvasW = _allDockedCanvas?.Width ?? GetCanvasInnerWidth();
            return Math.Max(CanvasLayout.MinColumnWidth, Math.Floor((canvasW - (cols - 1) * CanvasLayout.Gap) / cols));
        }

        private double ColumnLeftAt(double x, Border card)
        {
            double colW = GetCanvasColumnWidth();
            return CanvasLayout.ColumnAt(x, colW, _allDockedRenderedCols, Grid.GetColumnSpan(card)) * (colW + CanvasLayout.Gap);
        }

        private static double GetCanvasCardHeight(Border card) =>
            Math.Max(68.0, Math.Ceiling((card.DesiredSize.Height > 1 ? card.DesiredSize.Height : card.ActualHeight) - 0.01));

        /// <summary>
        /// Visible cards at their saved positions, before they are stacked. X becomes the nearest column, measured
        /// with the column width in use when it was saved, so cards keep their column at any drawer width.
        /// </summary>
        private List<CardBox> BuildCanvasBoxes()
        {
            var boxes = new List<CardBox>();
            if (_allDockedCanvas == null) return boxes;
            var preset = GetActiveDashboardPreset();
            double colW = GetCanvasColumnWidth();
            foreach (string modId in ShownCardIds())
            {
                if (!_allDockedCardMap.TryGetValue(modId, out var card)) continue;
                if (!preset.CardCanvasPositions.TryGetValue(modId.ToLowerInvariant(), out var saved) || saved == null)
                {
                    int app = DashboardPreset.IsPanelCard(modId) ? boxes.FindIndex(b => IsCard(b, DashboardPreset.ModuleOfCard(modId))) : -1;
                    if (app >= 0) boxes.Add(UnderItsApp(new CardBox(modId, 0, 0, card.Width, GetCanvasCardHeight(card)), boxes[app]));
                    continue;
                }

                // Layouts saved before v1.9 have no ColumnWidth; their card width gives it away
                double savedColW = saved.ColumnWidth ?? (saved.Width is double w
                    ? (GetCardSpanForActivePreset(modId, _allDockedRenderedCols) >= 2 ? (w - CanvasLayout.Gap) / 2 : w)
                    : colW);
                if (savedColW < 100) savedColW = colW;
                double x = ColumnLeftAt(saved.X * (colW + CanvasLayout.Gap) / (savedColW + CanvasLayout.Gap), card);
                boxes.Add(new CardBox(modId, x, Math.Max(0, saved.Y), card.Width, GetCanvasCardHeight(card)));
            }
            return boxes;
        }

        /// <summary>
        /// Shows the saved layout, stacked upwards. Saved positions are left alone, so a card pushed down by
        /// a neighbour expanding to Full returns when that neighbour goes back to Compact.
        /// </summary>
        private void ApplyCanvasLayout(bool animate)
        {
            if (_allDockedCanvas == null) return;
            if (_cardDragActive)
            {
                // A card changed size mid-drag: refresh the resting layout and settle around the same pointer
                CaptureCardDragNeighbours();
                UpdateCanvasCardDrag(_cardDragLastPt);
                return;
            }
            foreach (var box in CanvasLayout.Stack(BuildCanvasBoxes()))
            {
                if (_allDockedCardMap.TryGetValue(box.Id, out var card)) MoveCardTo(card, box.X, box.Y, animate);
            }
            UpdateAllDockedCanvasHeight();
        }

        /// <summary>Saves the given positions as the user's layout after a drop or keyboard nudge.</summary>
        private void CommitCanvasLayout(List<CardBox> boxes, bool animate)
        {
            var preset = GetActiveDashboardPreset();
            double colW = GetCanvasColumnWidth();
            foreach (var box in boxes)
            {
                // A panel right under its app needs no place of its own, so it keeps following that app
                if (DashboardPreset.IsPanelCard(box.Id) && SitsUnderItsApp(box, boxes))
                    preset.CardCanvasPositions.Remove(box.Id);
                else
                    preset.CardCanvasPositions[box.Id.ToLowerInvariant()] = new CanvasCardPos(box.X, box.Y, box.W) { ColumnWidth = colW };
            }
            ApplyCanvasLayout(animate);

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

        private void SetCardCanvasPosition(string modId, double x, double y)
        {
            if (_allDockedCanvas == null || !_allDockedCardMap.TryGetValue(modId, out var card)) return;
            var target = new CardBox(modId, ColumnLeftAt(x, card), Math.Max(0, y), card.Width, GetCanvasCardHeight(card));
            var rest = CanvasLayout.Stack(BuildCanvasBoxes());
            string? attached = AttachedPanelOf(modId);
            var others = CanvasLayout.Stack(rest.Where(b => !IsCard(b, modId) && !IsCard(b, attached)));
            CommitCanvasLayout(PlaceCard(target, others, attached == null ? null : rest.First(b => IsCard(b, attached))), animate: true);
        }

        /// <summary>Alt+Arrow: one column left or right, or past the next card above or below.</summary>
        private void NudgeCardOnCanvas(string modId, int columns, int rows)
        {
            if (_allDockedCanvas == null || !_allDockedCardMap.TryGetValue(modId, out var card)) return;
            string? attached = AttachedPanelOf(modId);
            var rest = CanvasLayout.Stack(BuildCanvasBoxes()).Where(b => !IsCard(b, attached)).ToList();
            int at = rest.FindIndex(b => IsCard(b, modId));
            if (at < 0) return;
            var me = rest[at];
            double x = me.X, y = me.Y;
            if (columns != 0)
            {
                x = ColumnLeftAt(me.X + columns * (GetCanvasColumnWidth() + CanvasLayout.Gap), card);
                if (Math.Abs(x - me.X) < 0.01) return;
            }
            else
            {
                var next = rest.Where(b => !IsCard(b, modId) && CanvasLayout.SharesColumn(b, me) && (rows < 0 ? b.Y < me.Y : b.Y > me.Y))
                    .OrderBy(b => Math.Abs(b.Y - me.Y)).ToList();
                if (next.Count == 0) return;
                var other = CanvasLayout.Stack(rest.Where(b => !IsCard(b, modId))).First(b => IsCard(b, next[0].Id));
                y = rows < 0 ? other.Y : other.Y + other.H / 2 + 0.5;
            }
            var undo = CaptureBoard();
            SetCardCanvasPosition(modId, x, y);
            PushBoardUndo(undo);
            SaveSettings();
            RebuildRailModuleButtons();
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

            PushBoardUndo(CaptureBoard());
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
            var png = UiHelpers.LoadEmbeddedPng("PopDeck.assets.popdeck.png");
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
                Text = "Welcome to PopDeck",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            sp.Children.Add(heading);

            var desc = new TextBlock
            {
                Text = "Small tools in a drawer at the edge of your screen.\n\nNo widget modules are installed yet. Install AudioRoute, CamTune, CalQuick, TimePulse, or JotPad from the Module Catalog or import a local *.PopDeck.dll.",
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

            var importBtn = UiHelpers.CreateFluentPillButton("Import local .PopDeck.dll…", isPrimary: false, height: 28, fontSize: 11.5);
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
            bool madeForSnapDeck = mod.LoadStatus == ModuleLoadStatus.MadeForSnapDeck;
            card.SetResourceReference(Border.BackgroundProperty, madeForSnapDeck ? "BrushSectionBg" : "BrushErrorBg");
            card.SetResourceReference(Border.BorderBrushProperty, madeForSnapDeck ? "BrushSectionBorder" : "BrushError");

            var sp = new StackPanel();
            var title = new TextBlock
            {
                Text = madeForSnapDeck ? $"{mod.DisplayName} needs an update"
                    : mod.LoadStatus == ModuleLoadStatus.IncompatibleApi ? "Incompatible Module API" : "Module Failed to Load",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, madeForSnapDeck ? "BrushTextPrimary" : "BrushError");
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
            var retryBtn = UiHelpers.CreateFluentPillButton(madeForSnapDeck ? "Update" : "Retry Load", madeForSnapDeck);
            retryBtn.Margin = new Thickness(0, 0, 8, 0);
            retryBtn.Click += (_, _) =>
            {
                if (madeForSnapDeck) _ = UpdateSnapDeckWidgetsAsync();
                else ReloadOrAddModuleDll(mod.DllPath);
            };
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

        /// <summary>Same page order and controls as the other apps: Back, own content first, toggles, UI size, appearance, Reset and Quit.</summary>
        private void RenderDeckSettingsView()
        {
            // Redrawing after a change must not scroll the page away from the control under the pointer
            double scrollOffset = _deckSettingsScroll != null && _drawerBodyHost.Children.Contains(_deckSettingsScroll)
                ? _deckSettingsScroll.VerticalOffset
                : 0;

            DetachAllHostedViewsFromDrawer();
            _drawerTitleStack.Children.Clear();
            _drawerActionsStack.Children.Clear();

            var backBtn = UiHelpers.CreateFluentPillButton("← Back", false, 26, 11.5);
            backBtn.Padding = new Thickness(8, 0, 8, 0);
            backBtn.ToolTip = "Back (Esc)";
            backBtn.Click += (_, _) => ToggleSettingsMode();
            _drawerTitleStack.Children.Add(backBtn);
            _drawerCenterTitle.Visibility = Visibility.Visible;

            var sp = new StackPanel { Margin = new Thickness(0, 0, 6, 4) };
            sp.Children.Add(CreateInstalledModulesCard());
            sp.Children.Add(CreateDeckTogglesCard());
            sp.Children.Add(CreateUiSizeCard());
            sp.Children.Add(CreateAppearanceCard());
            sp.Children.Add(CreateSafetyAndStorageCard());

            var bottomRow = new UniformGrid { Columns = 2, Margin = new Thickness(0, 2, 0, 0) };
            var resetBtn = UiHelpers.CreateFluentPillButton("Reset Position & Size", false, 30, 11.5);
            resetBtn.Margin = new Thickness(0, 0, 4, 0);
            resetBtn.Click += (_, _) => ResetLayoutAndPosition();
            var quitBtn = UiHelpers.CreateFluentPillButton("Quit App", false, 30, 11.5);
            quitBtn.Margin = new Thickness(4, 0, 0, 0);
            quitBtn.SetResourceReference(Control.ForegroundProperty, "BrushError");
            quitBtn.Click += (_, _) => QuitApplication();
            bottomRow.Children.Add(resetBtn);
            bottomRow.Children.Add(quitBtn);
            sp.Children.Add(bottomRow);
            sp.Children.Add(CreateVersionLine());

            _deckSettingsScroll = UiHelpers.CreateSlimScrollViewer();
            _deckSettingsScroll.Content = sp;
            _drawerBodyHost.Children.Add(_deckSettingsScroll);
            if (scrollOffset > 0)
            {
                _deckSettingsScroll.UpdateLayout();
                _deckSettingsScroll.ScrollToVerticalOffset(scrollOffset);
            }
        }

        /// <summary>Last line of Settings: the version that is running.</summary>
        private static string VersionText => $"PopDeck version {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";

        private static TextBlock CreateVersionLine()
        {
            var line = new TextBlock
            {
                Text = VersionText,
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0)
            };
            line.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
            return line;
        }

        private Border CreateInstalledModulesCard()
        {
            var stack = new StackPanel();
            stack.Children.Add(CreateSettingsCardHeader("INSTALLED MODULES", $"{_modules.Count} installed"));
            stack.Children.Add(CreateSettingsDivider());

            if (_modules.Count == 0)
            {
                var none = new TextBlock
                {
                    Text = "No modules yet. Open the catalog to install one.",
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 7, 0, 7)
                };
                none.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                stack.Children.Add(none);
            }
            foreach (var mod in _modules) stack.Children.Add(CreateInstalledModuleRow(mod));
            stack.Children.Add(CreateSettingsDivider());

            var actions = new Grid { Margin = new Thickness(0, 8, 0, 1) };
            void AddAction(double share, string text, bool primary, Thickness margin, bool enabled, Action onClick)
            {
                var btn = UiHelpers.CreateFluentPillButton(text, primary, 26, 10.5);
                btn.Padding = new Thickness(2, 0, 2, 0);
                btn.Margin = margin;
                btn.IsEnabled = enabled;
                btn.Click += (_, _) => onClick();
                Grid.SetColumn(btn, actions.ColumnDefinitions.Count);
                actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
                actions.Children.Add(btn);
            }
            AddAction(1.4, "Catalog & Updates", true, new Thickness(0, 0, 3, 0), true, OpenCatalogPopover);
            AddAction(1, "Import .dll…", false, new Thickness(3, 0, 3, 0), true, PromptImportLocalDll);
            AddAction(0.9, "Sort A–Z", false, new Thickness(3, 0, 0, 0), _modules.Count > 1, SortModulesAlphabetically);
            stack.Children.Add(actions);
            return WrapSettingsCard(stack);
        }

        private Grid CreateInstalledModuleRow(LoadedModuleInstance mod)
        {
            var row = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (UiHelpers.CreateModuleIconVisual(mod, 26) is FrameworkElement icon)
            {
                icon.Margin = new Thickness(0, 0, 9, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(icon);
            }

            bool loaded = mod.LoadStatus == ModuleLoadStatus.Loaded;
            var info = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent,
                ToolTip = $"Settings folder: {mod.ActiveDataDir}"
            };
            var nameTb = new TextBlock
            {
                Text = mod.DisplayName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            info.Children.Add(nameTb);

            string state = !loaded ? "Not loaded"
                : mod.IsPoppedOut ? "Popped out"
                : mod.SignatureStatus == AuthenticodeStatus.SignedValid ? "Signed" : "Unsigned";
            var subTb = new TextBlock
            {
                Text = $"v{mod.Version} · {state}",
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            subTb.SetResourceReference(TextBlock.ForegroundProperty, loaded ? "BrushTextSecondary" : "BrushWarning");
            info.Children.Add(subTb);
            Grid.SetColumn(info, 1);
            row.Children.Add(info);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            void AddButton(UIElement glyph, string tip, bool enabled, Action onClick)
            {
                var btn = UiHelpers.CreateFluentIconButton(glyph, tip, 26, 6);
                System.Windows.Automation.AutomationProperties.SetName(btn, $"{tip}: {mod.DisplayName}");
                btn.IsEnabled = enabled;
                btn.Click += (_, _) => onClick();
                btns.Children.Add(btn);
            }
            int index = _modules.IndexOf(mod);
            AddButton(UiHelpers.CreateChevronIcon(up: true), "Move up", index > 0, () => MoveModuleOrder(mod, -1));
            AddButton(UiHelpers.CreateChevronIcon(up: false), "Move down", index < _modules.Count - 1, () => MoveModuleOrder(mod, +1));
            AddButton(mod.IsPoppedOut ? UiHelpers.CreateDockBackIcon(12) : UiHelpers.CreatePopoutIcon(12),
                mod.IsPoppedOut ? "Dock back into PopDeck" : "Pop out to floating window", loaded, () =>
                {
                    if (mod.IsPoppedOut) mod.PopoutWindow?.DockBack();
                    else PopOutModule(mod);
                    if (_settingsOpen) RenderDeckSettingsView();
                });
            AddButton(UiHelpers.CreateFolderIcon(), "Choose settings folder", true, () => LinkModuleDataDir(mod));
            AddButton(UiHelpers.CreateCloseIcon(10), "Remove module", true, () => RemoveModule(mod));
            Grid.SetColumn(btns, 2);
            row.Children.Add(btns);
            return row;
        }

        private Border CreateDeckTogglesCard()
        {
            var stack = new StackPanel();
            void AddRow(UIElement row)
            {
                if (stack.Children.Count > 0) stack.Children.Add(CreateSettingsDivider());
                stack.Children.Add(row);
            }

            AddRow(CreateSegmentedRow("Pinned Edge", new[] { "Left", "Right" }, _settings.PinnedEdge, val =>
            {
                _settings.PinnedEdge = val;
                SaveSettings();
                RebuildHorizontalOrder();
                RestoreRailAnchorPosition();
                RenderDeckSettingsView();
            }));

            AddRow(CreateSwitchRow("Auto-Hide at Edge", "Shrink to a thin handle while the drawer is closed", _settings.EdgeAutoHidePeek, v =>
            {
                _settings.EdgeAutoHidePeek = v;
                SaveSettings();
            }));

            AddRow(CreateSwitchRow("Collapse on Outside Click", "Close the drawer when you click elsewhere", _settings.CollapseOnOutsideClick, v =>
            {
                _settings.CollapseOnOutsideClick = v;
                SaveSettings();
            }));

            AddRow(CreateSwitchRow("Always on Top", null, _settings.AlwaysOnTop, v =>
            {
                _settings.AlwaysOnTop = v;
                Topmost = v;
                _pinRailBtn.Content = UiHelpers.CreatePinIcon(v);
                SaveSettings();
            }));

            AddRow(CreateSwitchRow("Start with Windows", null, SettingsManager.IsStartWithWindowsEnabled(), v =>
            {
                SettingsManager.SetStartWithWindows(v);
            }));

            AddRow(CreateSwitchRow("Start Minimized to Tray", "Start hidden in tray; otherwise remember last state", _settings.StartMinimized, v =>
            {
                _settings.StartMinimized = v;
                SaveSettings();
            }));

            AddRow(CreateSwitchRow("Global Hotkeys", "Ctrl+Alt+D for PopDeck, plus one for each module", _settings.HotkeysEnabled, v =>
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
                stack.Children.Add(confTb);
            }
            return WrapSettingsCard(stack);
        }

        private Border CreateUiSizeCard()
        {
            var stack = new StackPanel();
            stack.Children.Add(CreateSettingsCardHeader("UI SIZE (THIS MONITOR)",
                FormatFriendlyMonitorName(UiHelpers.GetMonitorKey(this)), bottomMargin: 7));

            int curPct = (int)Math.Round(_uiScale * 100);
            var stepper = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            void AddStep(int column, string text, string tip, Action onClick)
            {
                var btn = UiHelpers.CreateFluentPillButton(text, false, 32, column == 1 ? 13 : 16);
                btn.FontWeight = FontWeights.SemiBold;
                btn.Padding = new Thickness(0);
                btn.ToolTip = tip;
                if (column == 1)
                {
                    btn.Margin = new Thickness(6, 0, 6, 0);
                    btn.Background = Brushes.Transparent;
                    System.Windows.Documents.Typography.SetNumeralAlignment(btn, FontNumeralAlignment.Tabular);
                }
                btn.Click += (_, _) => onClick();
                Grid.SetColumn(btn, column);
                stepper.Children.Add(btn);
            }
            AddStep(0, "−", "Smaller (Ctrl -)", () => AdjustMonitorScaleDelta(-10));
            AddStep(1, $"{curPct}%", "Reset to 100% (Ctrl 0)", () => SetMonitorScalePercent(100));
            AddStep(2, "+", "Larger (Ctrl +)", () => AdjustMonitorScaleDelta(+10));
            stack.Children.Add(stepper);

            stack.Children.Add(CreateSegmentGrid(
                new[] { "100% Normal", "125% Touch", "145% Large" },
                Array.IndexOf(new[] { 100, 125, 145 }, curPct), 26, 10.5,
                i => SetMonitorScalePercent(new[] { 100, 125, 145 }[i])));
            return WrapSettingsCard(stack);
        }

        private Border CreateAppearanceCard()
        {
            var stack = new StackPanel();
            string themeText = string.Equals(_settings.ThemePreference, "Auto", StringComparison.OrdinalIgnoreCase)
                ? (_isLightTheme ? "Windows Light" : "Windows Dark")
                : _settings.ThemePreference;
            stack.Children.Add(CreateSettingsCardHeader("APPEARANCE", themeText, bottomMargin: 7));

            string[] modes = { "Auto", "Dark", "Light" };
            stack.Children.Add(CreateSegmentGrid(modes,
                Array.FindIndex(modes, m => string.Equals(m, _settings.ThemePreference, StringComparison.OrdinalIgnoreCase)), 28, 11.5,
                i =>
                {
                    _settings.ThemePreference = modes[i];
                    SaveSettings();
                    ApplyTheme(ThemePalette.ResolveIsLight(modes[i]));
                    RenderDeckSettingsView();
                }));
            return WrapSettingsCard(stack);
        }

        private Border CreateSafetyAndStorageCard()
        {
            var stack = new StackPanel();
            stack.Children.Add(CreateSettingsCardHeader("SAFETY & STORAGE", null, bottomMargin: 2));
            stack.Children.Add(CreateSwitchRow("Signed Modules Only", "Block modules without a valid signature", _settings.RequireSignedModules, v =>
            {
                _settings.RequireSignedModules = v;
                SaveSettings();
                ShowToast(v ? "Signed-only mode enabled" : "Unsigned local/GitHub modules allowed");
            }));
            stack.Children.Add(CreateSettingsDivider());

            var openBtn = UiHelpers.CreateFluentPillButton("Open", false, 24, 11);
            openBtn.Click += (_, _) =>
            {
                try
                {
                    Directory.CreateDirectory(SettingsManager.ActiveModulesDir);
                    Process.Start(new ProcessStartInfo("explorer.exe", SettingsManager.ActiveModulesDir) { UseShellExecute = true });
                }
                catch { }
            };
            var folderRow = CreateSettingsRow("Modules Folder", SettingsManager.ActiveModulesDir, openBtn, wrapDetail: false);
            folderRow.ToolTip = SettingsManager.ActiveModulesDir;
            stack.Children.Add(folderRow);
            return WrapSettingsCard(stack);
        }

        private static Grid CreateSettingsCardHeader(string title, string? tag, double bottomMargin = 6)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, bottomMargin) };
            var titleTb = new TextBlock { Text = title, FontSize = 10.5, FontWeight = FontWeights.SemiBold };
            titleTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushAccent");
            g.Children.Add(titleTb);
            if (tag != null)
            {
                var tagTb = new TextBlock { Text = tag, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
                tagTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                g.Children.Add(tagTb);
            }
            return g;
        }

        private static Border CreateSettingsDivider()
        {
            var line = new Border { Height = 1 };
            line.SetResourceReference(Border.BackgroundProperty, "BrushSectionBorder");
            return line;
        }

        private static Border WrapSettingsCard(UIElement content)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Child = content
            };
            b.SetResourceReference(Border.BackgroundProperty, "BrushSectionBg");
            b.SetResourceReference(Border.BorderBrushProperty, "BrushSectionBorder");
            return b;
        }

        private static Grid CreateSettingsRow(string label, string? detail, UIElement control, bool wrapDetail = true)
        {
            var g = new Grid { Margin = new Thickness(0, 7, 0, 7) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var tb = new TextBlock { Text = label, FontSize = 12 };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            text.Children.Add(tb);
            if (detail != null)
            {
                var sub = new TextBlock
                {
                    Text = detail,
                    FontSize = 10.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = wrapDetail ? TextWrapping.Wrap : TextWrapping.NoWrap
                };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
                text.Children.Add(sub);
            }
            g.Children.Add(text);
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        private static Grid CreateSwitchRow(string label, string? detail, bool value, Action<bool> onChange)
        {
            var sw = UiHelpers.CreateFluentToggleSwitch(value, onChange);
            System.Windows.Automation.AutomationProperties.SetName(sw, label);
            return CreateSettingsRow(label, detail, sw);
        }

        private static Grid CreateSegmentedRow(string label, string[] options, string current, Action<string> onSelect)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (string opt in options)
            {
                var btn = UiHelpers.CreateFluentPillButton(opt, string.Equals(opt, current, StringComparison.OrdinalIgnoreCase), 24, 11);
                btn.Margin = new Thickness(4, 0, 0, 0);
                btn.Click += (_, _) => onSelect(opt);
                sp.Children.Add(btn);
            }
            return CreateSettingsRow(label, null, sp);
        }

        private UniformGrid CreateSegmentGrid(string[] labels, int active, double height, double fontSize, Action<int> onSelect)
        {
            var grid = new UniformGrid { Columns = labels.Length };
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var btn = CreateSuiteEqualSegmentButton(labels[i], i == active, height, fontSize);
                btn.Margin = new Thickness(i == 0 ? 0 : 3, 0, i == labels.Length - 1 ? 0 : 3, 0);
                btn.Click += (_, _) => onSelect(index);
                grid.Children.Add(btn);
            }
            return grid;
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

        /// <summary>
        /// Ctrl with + or - changes the UI size by 10, Ctrl with 0 sets 100%; also from a widget in its own window.
        /// Shift may be down, as + needs it on many keyboards. Not with Alt: Ctrl+Alt is AltGr, which types characters such as } and ~.
        /// </summary>
        private bool OnSizeKey(Key key, ModifierKeys down)
        {
            if ((down & (ModifierKeys.Control | ModifierKeys.Alt)) != ModifierKeys.Control) return false;
            if (key is Key.OemPlus or Key.Add) AdjustMonitorScaleDelta(+10);
            else if (key is Key.OemMinus or Key.Subtract) AdjustMonitorScaleDelta(-10);
            else if (key is Key.D0 or Key.NumPad0) SetMonitorScalePercent(100);
            else return false;
            string message = $"UI Size: {Math.Round(_uiScale * 100)}%";
            ShowToast(message);
            _modules.FirstOrDefault(m => m.PopoutWindow is { IsActive: true })?.PopoutWindow!.ShowToast(message);
            return true;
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

                string verLabel = installed?.LoadStatus == ModuleLoadStatus.MadeForSnapDeck
                    ? (canUpdate ? $"  SnapDeck version → {info.LatestTag}" : "  SnapDeck version")
                    : installed != null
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

            var importBtn = UiHelpers.CreateFluentPillButton("+ Import local .PopDeck.dll…", false, 26, 11);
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
                Title = "Import PopDeck Widget Module (*.PopDeck.dll)",
                Filter = "PopDeck Modules (*.PopDeck.dll)|*.PopDeck.dll|All Files (*.*)|*.*",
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

            if (IsBoardShown)
            {
                SetPanelCardOpen(mod, open: !_allDockedCardMap.ContainsKey(DashboardPreset.PanelCardId(mod.Id)));
                return;
            }

            if (_secondarySideDrawerOpen && ReferenceEquals(_sideDrawerContent.Content, mod.SideDrawerView))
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
                    FitDrawerWidthToScreen();
                });
            }
        }

        private void CloseSecondarySideDrawer()
        {
            if (!_secondarySideDrawerOpen) return;
            ExecuteWithZeroRailShift(() =>
            {
                CloseSecondarySideDrawerInternal();
                FitDrawerWidthToScreen();
            });
        }

        /// <summary>The drawer's saved width, or less while a side panel needs part of the screen.</summary>
        private void FitDrawerWidthToScreen()
        {
            if (!IsDrawerVisible || _settingsOpen) return;
            double height = _drawerBorder.Height;
            ApplySavedDeckSize();
            _drawerBorder.Height = height;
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
            _railPushedRightPx = 0;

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
                RememberDeckWidth(Math.Round(nextW));
                if (isBoard) FitBoardHeaderToWidth();
            });

            if (isBoard && prevCols != nextCols)
            {
                RenderAllDockedView();
            }
            else if (isBoard && _allDockedCanvas != null)
            {
                _allDockedCanvas.Width = GetCanvasInnerWidth();
                PackAllDockedCardsInPlace();
            }
            else if (isBoard && _allDockedBoardGrid != null)
            {
                _allDockedBoardGrid.Width = GetCanvasInnerWidth();
            }
        }

        private void OnDrawerCornerResizeDelta(object sender, DragDeltaEventArgs e)
        {
            OnDrawerBottomResizeDelta(sender, e);
            OnDrawerEdgeResizeDelta(sender, e);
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
                RememberDeckHeight(Math.Round(nextH));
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
                ? "PopDeck • No modules installed"
                : popCount > 0
                    ? $"PopDeck • {loadedCount} modules ({popCount} popped out)"
                    : $"PopDeck • {loadedCount} modules";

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
            foreach (var preset in _settings.DashboardPresets) preset.DrawerHeightDip = null;
            foreach (var entry in _settings.Modules) entry.DrawerWidthDip = entry.DrawerHeightDip = null;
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
            // Otherwise closing the window counts as hiding it, and PopDeck starts hidden after a Windows restart
            _isShuttingDown = true;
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
            if (!_isSelfTest && Application.Current != null) Application.Current.Deactivated -= OnAppDeactivated;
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
                SetCardCanvasPosition(_modules[0].Id, 19.0, 3.0);
                var snappedPos = GetActiveDashboardPreset().CardCanvasPositions[_modules[0].Id.ToLowerInvariant()];
                Check(snappedPos.X == 0 && snappedPos.Y == 0, "v2.0: A card placed off-grid snaps to its column and closes the gap above it");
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

            RunCanvasDragSelfTest(Check);
            RunShortcutSelfTest(Check);
            RunPanelCardSelfTest(Check);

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
            Check(_drawerTitleStack.Children.OfType<Button>().Any(b => b.Content as string == "← Back") &&
                  _drawerCenterTitle.Visibility == Visibility.Visible && _drawerActionsStack.Children.Count == 0,
                "v2.2: Settings has the suite header with a Back button on the left and no Done button");
            Check(ContainsTextVisual(_drawerBodyHost, "INSTALLED MODULES") &&
                  _modules.All(m => ContainsTextVisual(_drawerBodyHost, m.DisplayName)),
                "v2.2: Installed Modules lists every module");
            Check(ContainsTextVisual(_drawerBodyHost, VersionText), $"Settings ends with the version ({VersionText})");
            double settingsHeight = _drawerBorder.Height;
            _drawerBorder.Height = MinDrawerHeight;
            UpdateLayout();
            _deckSettingsScroll!.ScrollToVerticalOffset(120);
            _deckSettingsScroll.UpdateLayout();
            double scrolled = _deckSettingsScroll.VerticalOffset;
            RenderDeckSettingsView();
            UpdateLayout();
            Check(scrolled > 0 && Math.Abs(_deckSettingsScroll.VerticalOffset - scrolled) < 1.0,
                $"v2.2: Changing a setting keeps the scroll position ({scrolled:F0} -> {_deckSettingsScroll.VerticalOffset:F0})");
            _drawerBorder.Height = settingsHeight;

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

            // 6. Verify dynamically loaded native *.PopDeck.dll plugins + QA defect regression checks (SD-01..SD-16)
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
                    ShowAndOpenTab(firstLoaded.Id);
                    RememberDeckHeight(null);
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
                    RememberDeckHeight(null);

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
                        $"DockBack seamlessly returned {firstLoaded.DisplayName} to PopDeck");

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

            // 7. Verify PopDeck rail window position save & restore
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

        /// <summary>v2.4: side panels as cards on the board, driven with stand-in apps so no real camera is involved.</summary>
        private void RunPanelCardSelfTest(Action<bool, string> check)
        {
            DetachAllHostedViewsFromDrawer();
            var realModules = _modules.ToList();
            string realPreset = _settings.ActiveDashboardPresetId;
            string? realTab = _settings.ActiveRailTab;
            var realAnchor = (_settings.HasPixelPosition, _settings.RailAnchorLeftPx, _settings.RailAnchorTopPx);
            UiHelpers.GetWindowRect(new WindowInteropHelper(this).Handle, out var realRect);
            _modules.Clear();
            int liveShown = 0, liveHidden = 0;
            LoadedModuleInstance Fake(string id, double height, FrameworkElement? side)
            {
                var module = new PanelTestModule(id, side);
                return new LoadedModuleInstance { Id = id, DisplayName = "Test " + id, Module = module, MainView = new Border { Height = height } };
            }
            var live = new Border { MinHeight = 320, Background = Brushes.Black };
            live.IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) liveShown++; else liveHidden++; };
            var agendaList = new StackPanel();
            for (int i = 0; i < 5; i++) agendaList.Children.Add(new Border { Height = 40 });
            var agenda = new Border { Child = new ScrollViewer { Content = agendaList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            var cam = Fake("camtune", 120, live);
            var cal = Fake("calquick", 260, agenda);
            _modules.AddRange(new[] { cam, cal, Fake("test-c", 90, null), Fake("test-d", 150, null) });
            var preset = new DashboardPreset { Id = "test-panels", Name = "Panels", LayoutMode = "Bento2Col", DrawerHeightDip = 420, ModuleIds = _modules.Select(m => m.Id).ToList() };
            _settings.DashboardPresets.Add(preset);
            _settings.ActiveDashboardPresetId = preset.Id;
            ShowAndOpenTab("all");
            ApplyDashboardPreset(preset.Id);
            UpdateLayout();

            const string LiveCard = "camtune:side", AgendaCard = "calquick:side";
            List<CardBox> Shown() => ShownCardIds().Select(id =>
            {
                var c = _allDockedCardMap[id];
                return new CardBox(id, Canvas.GetLeft(c), Canvas.GetTop(c), c.Width, GetCanvasCardHeight(c));
            }).ToList();
            CardBox Box(string id) => Shown().First(b => b.Id == id);
            bool Clean()
            {
                var now = Shown();
                var stacked = CanvasLayout.Stack(now).ToDictionary(b => b.Id);
                return !CanvasLayout.HasConflicts(now) && _allDockedCanvas!.Children.Count == now.Count &&
                       now.All(b => Math.Abs(stacked[b.Id].Y - b.Y) < 1.01 && b.X >= 0 && b.Right <= _allDockedCanvas!.Width + 0.01);
            }
            bool Same(List<CardBox> x, List<CardBox> y) => x.Count == y.Count && x.All(b => y.Any(o => o.Id == b.Id && o.X == b.X && Math.Abs(o.Y - b.Y) < 0.01));
            bool Under(string panel, string app) => Box(panel).X == Box(app).X && Math.Abs(Box(panel).Y - Box(app).Bottom - CanvasLayout.Gap) < 0.01;
            void Drag(string id, double dx, double dy)
            {
                PressCard(id, null, new Point(0, 0));
                BeginCardDrag();
                UpdateCanvasCardDrag(new Point(dx, dy));
                FinishCardDrag(commit: true);
                UpdateLayout();
            }
            void Toggle(string id) { ToggleModuleSideDrawer(id); UpdateLayout(); }

            var closed = Shown();
            string orderBefore = string.Join(",", preset.CardCanvasPositions.OrderBy(p => p.Key).Select(p => $"{p.Key}:{p.Value.X}:{p.Value.Y}"));
            double deckW = _drawerBorder.ActualWidth, windowW = ActualWidth;
            int liveBefore = liveShown;
            Toggle("camtune");
            Toggle("calquick");
            check(live.IsVisible && agenda.IsVisible && Under(LiveCard, "camtune") && Under(AgendaCard, "calquick") && Clean(),
                "v2.4: Live video and Agenda open together, each right under its app");
            check(_drawerBorder.ActualWidth == deckW && ActualWidth == windowW && !_secondarySideDrawerOpen,
                "v2.4: Opening them never changes the deck or window width");
            check(Box("camtune").Y == closed.First(b => b.Id == "camtune").Y && Box("calquick").Y == closed.First(b => b.Id == "calquick").Y &&
                  orderBefore == string.Join(",", preset.CardCanvasPositions.OrderBy(p => p.Key).Select(p => $"{p.Key}:{p.Value.X}:{p.Value.Y}")),
                "v2.4: The app clicked stays put and the saved layout is untouched");
            check(Math.Abs(((FrameworkElement)live.Parent).ActualHeight - Math.Max(SidePanelHost.MinVideoHeight, ((FrameworkElement)live.Parent).ActualWidth * 9 / 16)) < 2 &&
                  Math.Abs(live.ActualHeight - ((FrameworkElement)live.Parent).ActualHeight) < 1 &&
                  ((FrameworkElement)agenda.Parent).ActualHeight >= 199 && ((FrameworkElement)agenda.Parent).ActualHeight <= 201,
                "v2.4: Live video is 16:9 and the agenda is as tall as its list");

            for (int i = 0; i < 20; i++) agendaList.Children.Add(new Border { Height = 40 });
            UpdateLayout();
            check(Math.Abs(((FrameworkElement)agenda.Parent).ActualHeight - SidePanelHost.MaxListHeight) < 1 && Clean(),
                "v2.4: A long agenda stops growing and scrolls inside its card");
            agendaList.Children.RemoveRange(5, 20);
            UpdateLayout();

            ToggleCardCompactMode("test-c");
            ToggleCardSpan("test-d");
            ToggleCardSpan("test-d");
            ToggleCardCompactMode("calquick");
            cam.Badge = new WidgetBadgeState { Severity = WidgetBadgeSeverity.Active, PillText = "LIVE" };
            OnModuleBadgeUpdated(cam);
            UpdateLayout();
            check(liveShown == liveBefore + 1 && live.IsVisible && Clean() && _allDockedCardPills["camtune"].Text.Text == "LIVE",
                "v2.4: Resizing other cards and badge changes never restart live video");

            var tidy = Shown();
            ToggleCardSpan(LiveCard);
            UpdateLayout();
            var wide = Box(LiveCard);
            check(wide.W > Box("camtune").W * 1.9 && Clean() && Math.Abs(((FrameworkElement)live.Parent).ActualHeight - ((FrameworkElement)live.Parent).ActualWidth * 9 / 16) < 2,
                "v2.4: ↔ makes live video two columns wide");
            check(_allDockedScroller!.VerticalOffset >= Math.Min(wide.Y, wide.Bottom - _allDockedScroller.ViewportHeight) - 1,
                "v2.4: The wider video is scrolled into view");
            ToggleCardSpan(LiveCard);
            UpdateLayout();
            check(Same(tidy, Shown()) && liveShown == liveBefore + 1, "v2.4: ↔ again puts every card back, without restarting the video");

            double other = Box("calquick").X - Box("camtune").X;
            var beforeDrag = Shown();
            Drag("camtune", other, 2000);
            check(Box("camtune").X != beforeDrag.First(b => b.Id == "camtune").X && Under(LiveCard, "camtune") && Clean() && !preset.CardCanvasPositions.ContainsKey(LiveCard),
                "v2.4: Moving an app takes its panel along");
            UndoBoardChange();
            UpdateLayout();
            check(Same(beforeDrag, Shown()), "v2.4: Undo puts the app and its panel back");

            Drag(LiveCard, other, -2000);
            var moved = Box(LiveCard);
            Toggle("camtune");
            bool stopped = !live.IsVisible && live.MinHeight == 320 && !preset.IsPanelOpen("camtune");
            check(stopped && Clean(), "v2.4: Closing the card hides the video and closes the gap");
            Toggle("camtune");
            check(moved.Y == 0 && moved.X == Box("calquick").X && Box(LiveCard) == moved && Clean(), "v2.4: A panel moved elsewhere opens there next time");
            Drag(LiveCard, -other, Box("camtune").Bottom + 1);
            check(Under(LiveCard, "camtune") && !preset.CardCanvasPositions.ContainsKey(LiveCard), "v2.4: Dropped back under its app, it follows that app again");

            bool clean = true;
            var rng = new Random(11);
            for (int i = 0; i < 80; i++)
            {
                var ids = ShownCardIds().ToList();
                string id = ids[rng.Next(ids.Count)];
                var want = new Point(rng.Next(-700, 700), rng.Next(-600, 600));
                PressCard(id, null, new Point(0, 0));
                BeginCardDrag();
                UpdateCanvasCardDrag(want);
                var promised = _cardDragLayout!;
                FinishCardDrag(commit: true);
                UpdateLayout();
                clean &= Clean() && Same(promised, Shown());
                NudgeCardOnCanvas(id, rng.Next(-1, 2), rng.Next(-1, 2));
                if (i % 7 == 0) Toggle(rng.Next(2) == 0 ? "camtune" : "calquick");
                if (i % 9 == 0) ToggleCardSpan(rng.Next(2) == 0 ? LiveCard : "test-c");
                UpdateLayout();
                clean &= Clean() && _allDockedVisibleOrder.Count == 4 && preset.ModuleIds.Count == 4;
            }
            check(clean, "v2.4: 80 random moves with panels open land where the outline showed, with no overlap or gap");

            preset.CardSpans.Clear();
            foreach (string id in new[] { "camtune", "calquick" })
                if (!preset.IsPanelOpen(id)) Toggle(id);
            TidyAllDockedCanvas();
            UpdateLayout();
            check(Under(LiveCard, "camtune") && Under(AgendaCard, "calquick") && Clean(), "v2.4: Tidy puts both panels back under their apps");

            Toggle("calquick");
            _allDockedScroller!.ScrollToVerticalOffset(0);
            UpdateLayout();
            Toggle("calquick");
            var sv = _allDockedScroller;
            check(sv.ScrollableHeight > 0 && Box(AgendaCard).Y >= sv.VerticalOffset - 1 &&
                  (Box(AgendaCard).Bottom <= sv.VerticalOffset + sv.ViewportHeight + 1 || Math.Abs(Box(AgendaCard).Y - sv.VerticalOffset) < 1),
                "v2.4: A panel opened out of view is scrolled into view");

            int shownBefore = liveShown, hiddenBefore = liveHidden;
            CollapseDrawer();
            UpdateLayout();
            bool offWhileHidden = !live.IsVisible && liveHidden == hiddenBefore + 1;
            ShowAndOpenTab("all");
            UpdateLayout();
            check(offWhileHidden && live.IsVisible && liveShown == shownBefore + 1 && agenda.IsVisible && Clean(),
                "v2.4: Video stops while the deck is closed, and open panels return with it");

            // Same app on its own: the side panel is beside the drawer again, and everything fits the screen
            ShowAndOpenTab("camtune");
            UpdateLayout();
            check(!live.IsVisible, "v2.4: Opening an app on its own does not carry the video along");
            var hwnd = new WindowInteropHelper(this).Handle;
            var dpi = UiHelpers.GetWindowDpi(this);
            // Scaled so that the screen has room for the widest drawer or the side panel, but not for both
            _uiScale = UiHelpers.GetMonitorInfoForWindow(this).rcWork.Width / (dpi.DpiScaleX * 1000.0);
            _rootGrid.LayoutTransform = new ScaleTransform(_uiScale, _uiScale);
            SettingsManager.GetOrCreateModuleEntry(_settings, "camtune").DrawerWidthDip = MaxDrawerWidth;
            SyncDrawerToState(initialLayout: false);
            UpdateLayout();
            double alone = _drawerBorder.Width;
            double px = _uiScale * dpi.DpiScaleX;
            string edgeBefore = _settings.PinnedEdge;
            _settings.PinnedEdge = "Right";
            RebuildHorizontalOrder();
            var work = UiHelpers.GetMonitorInfoForWindow(this).rcWork;
            _settings.HasPixelPosition = true;
            _settings.RailAnchorLeftPx = work.Right - (int)Math.Round((RailWidthDip + 6) * px);
            _settings.RailAnchorTopPx = work.Top + 60;
            RestoreRailAnchorPosition();
            UpdateLayout();
            UiHelpers.GetWindowRect(hwnd, out var r0);
            Toggle("camtune");
            UiHelpers.GetWindowRect(hwnd, out var r1);
            bool fits = _drawerBorder.Width < alone && r1.Right <= work.Right + ShadowPad * px + 1;
            check(_secondarySideDrawerOpen && live.IsVisible && live.MinHeight == 320 && fits && Math.Abs(r1.Right - r0.Right) <= 2,
                $"v2.4: The side panel beside a wide drawer leaves the rail on screen ({alone:0} to {_drawerBorder.Width:0} wide)");
            Toggle("camtune");
            UiHelpers.GetWindowRect(hwnd, out var r2);
            check(!_secondarySideDrawerOpen && Math.Abs(_drawerBorder.Width - alone) < 0.01 && Math.Abs(r2.Right - r0.Right) <= 2,
                "v2.4: Closing it gives the drawer its own width back");
            _settings.PinnedEdge = edgeBefore;
            RebuildHorizontalOrder();
            ApplyScaleForCurrentMonitor();

            ShowAndOpenTab("all");
            UpdateLayout();
            PopOutModule(cam);
            UpdateLayout();
            bool poppedOk = !_allDockedCardMap.ContainsKey(LiveCard) && !preset.IsPanelOpen("camtune") && live.MinHeight == 320 && Clean();
            cam.PopoutWindow?.DockBack();
            UpdateLayout();
            check(poppedOk && cam.PopoutWindow == null && !live.IsVisible && !_allDockedCardMap.ContainsKey(LiveCard) && Clean(),
                "v2.4: Popping CamTune out closes its live card, and docking it back never turns the camera on");

            // One column
            Toggle("camtune");
            SetAllDockedLayoutMode("Stack1Col");
            UpdateLayout();
            string Stack() => string.Join(",", ShownCardIds().OrderBy(id => Grid.GetRow(_allDockedCardMap[id])));
            check(_allDockedCanvas == null && live.IsVisible && agenda.IsVisible &&
                  Stack().Contains("camtune,camtune:side") && Stack().Contains("calquick,calquick:side"), "v2.4: With one column each panel is right under its app");
            string first = _allDockedVisibleOrder[0], second = _allDockedVisibleOrder[1];
            MoveCardInActivePreset(first, +1);
            UpdateLayout();
            check(_allDockedVisibleOrder[0] == second && _allDockedVisibleOrder[1] == first && Stack().Contains("camtune,camtune:side") &&
                  !preset.ModuleIds.Any(DashboardPreset.IsPanelCard), "v2.4: Moving an app in one column moves its panel too");
            var below = _allDockedCardMap[_allDockedVisibleOrder[1]];
            PressCard(_allDockedVisibleOrder[0], null, new Point(20, 10));
            BeginCardDrag();
            string swapped = _allDockedVisibleOrder[1];
            double endY = below.TranslatePoint(new Point(0, 0), _allDockedBoardGrid).Y + StackHeight(swapped) - 3;
            UpdateStackCardDrag(new Point(20, endY));
            bool didSwap = _allDockedVisibleOrder[0] == swapped;
            UpdateStackCardDrag(new Point(20, endY));
            check(didSwap && _allDockedVisibleOrder[0] == swapped, "v2.4: Dragging in one column swaps once and stays there");
            FinishCardDrag(commit: true);

            var loaded = new DeckSettings { DashboardPresets = new List<DashboardPreset> { preset.Clone() } };
            loaded.DashboardPresets[0].OpenPanelIds = new List<string> { "camtune", "CalQuick", "calquick" };
            SettingsManager.Normalize(loaded);
            var reopened = loaded.DashboardPresets.First(p => p.Id == preset.Id);
            check(preset.Clone().IsPanelOpen("calquick") && reopened.OpenPanelIds.SequenceEqual(new[] { "calquick" }),
                "v2.4: After a restart the agenda is open again, but live video stays closed");

            DetachAllHostedViewsFromDrawer();
            _settings.Modules.RemoveAll(m => m.Id.StartsWith("test-", StringComparison.Ordinal) ||
                                             !realModules.Any(r => string.Equals(r.Id, m.Id, StringComparison.OrdinalIgnoreCase)));
            _modules.Clear();
            _modules.AddRange(realModules);
            _settings.DashboardPresets.Remove(preset);
            _boardUndo.RemoveAll(s => s.PresetId == preset.Id);
            _settings.ActiveDashboardPresetId = realPreset;
            _settings.ActiveRailTab = realTab;
            SyncDrawerToState(initialLayout: false);
            UpdateLayout();
            (_settings.HasPixelPosition, _settings.RailAnchorLeftPx, _settings.RailAnchorTopPx) = realAnchor;
            _railPushedRightPx = 0;
            UiHelpers.GetWindowRect(hwnd, out var endRect);
            UiHelpers.MoveWindowAtomicPx(this, realRect.Right - endRect.Width, realRect.Top);
        }

        private sealed class PanelTestModule : IPopWidgetModule
        {
            private readonly FrameworkElement? _side;
            public PanelTestModule(string id, FrameworkElement? side) { Id = id; _side = side; }
            public int ContractApiVersion => PopContractVersion.Current;
            public string Id { get; }
            public string DisplayName => "Test " + Id;
            public string Version => "1.0.0";
            public string DefaultHotkey => string.Empty;
            public string AccentColorHex => "#60CDFF";
            public bool SupportsSideDrawer => _side != null;
            public ImageSource? GetIcon() => null;
            public void Initialize(IPopHostContext host) { }
            public FrameworkElement CreateMainView() => new Border();
            public FrameworkElement? CreateSideDrawer() => _side;
            public FrameworkElement? CreateSettingsView() => null;
            public void ApplyTheme(bool isLight) { }
            public event Action<WidgetBadgeState>? BadgeChanged { add { } remove { } }
            public void Dispose() { }
        }

        /// <summary>A widget where one types: it stays open until the cursor is in its box, and keeps Esc while it has use for it.</summary>
        private sealed class TypingTestModule : IPopWidgetModule
        {
            public readonly TextBox Box = new() { Height = 24 };
            public readonly Button Other = new() { Height = 24 };
            public int Opened;
            public bool WantsEsc;
            public int ContractApiVersion => PopContractVersion.Current;
            public string Id => "test-typing";
            public string DisplayName => "Test typing";
            public string Version => "1.0.0";
            public string DefaultHotkey => string.Empty;
            public string AccentColorHex => "#60CDFF";
            public bool SupportsSideDrawer => false;
            public ImageSource? GetIcon() => null;
            public void Initialize(IPopHostContext host) { }
            public FrameworkElement CreateMainView() => new StackPanel { Children = { Box, Other } };
            public FrameworkElement? CreateSideDrawer() => null;
            public FrameworkElement? CreateSettingsView() => new Border { Height = 100 };
            public void ApplyTheme(bool isLight) { }
            public void OnOpenedByShortcut() { Opened++; Box.Focus(); }
            public bool StaysOpenOnShortcut => !Box.IsKeyboardFocused;
            public void OnPreviewKeyDown(KeyEventArgs e)
            {
                if (!WantsEsc || e.Key != Key.Escape) return;
                WantsEsc = false;
                e.Handled = true;
            }
            public event Action<WidgetBadgeState>? BadgeChanged { add { } remove { } }
            public void Dispose() { }
        }

        private void RunShortcutSelfTest(Action<bool, string> check)
        {
            DetachAllHostedViewsFromDrawer();
            var realModules = _modules.ToList();
            string? realTab = _settings.ActiveRailTab;
            var typing = new TypingTestModule();
            var plain = new PanelTestModule("plain", null);
            LoadedModuleInstance Put(IPopWidgetModule m) => new() { Id = m.Id.ToLowerInvariant(), DisplayName = m.DisplayName, Module = m, MainView = m.CreateMainView() };
            var mod = Put(typing);
            var other = Put(plain);
            void Settle()
            {
                UpdateLayout();
                Dispatcher.Invoke(() => { }, DispatcherPriority.Input);
            }
            KeyEventArgs Esc() => new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            try
            {
                _modules.Clear();
                _modules.Add(mod);
                _modules.Add(other);
                CollapseDrawer();
                Settle();

                OnModuleShortcut(mod.Id);
                Settle();
                bool opened = IsOpenInDrawer(mod) && typing.Opened == 1 && typing.Box.IsKeyboardFocused;
                typing.Other.Focus();
                OnModuleShortcut(mod.Id);
                Settle();
                bool stayed = IsOpenInDrawer(mod) && typing.Opened == 2 && typing.Box.IsKeyboardFocused;
                OnModuleShortcut(mod.Id);
                Settle();
                check(opened && stayed && !IsDrawerVisible && typing.Opened == 2,
                    "Shortcut: opens a widget, stays until its cursor is where one types, then hides it");

                OnModuleShortcut(mod.Id);
                ToggleModuleSettings(mod.Id);
                Settle();
                bool inSettings = _moduleSettingsOpen;
                OnModuleShortcut(mod.Id);
                Settle();
                check(inSettings && !_moduleSettingsOpen && IsOpenInDrawer(mod) && typing.Box.IsKeyboardFocused, "Shortcut: leads from a widget's Settings back to the widget");

                typing.WantsEsc = true;
                OnMainWindowPreviewKeyDown(this, Esc());
                bool kept = IsDrawerVisible && !typing.WantsEsc;
                OnMainWindowPreviewKeyDown(this, Esc());
                Settle();
                check(kept && !IsDrawerVisible, "Esc: a widget can use it first; otherwise it closes the drawer");

                OnModuleShortcut(other.Id);
                Settle();
                bool shown = IsOpenInDrawer(other);
                OnModuleShortcut(other.Id);
                Settle();
                check(shown && !IsDrawerVisible, "Shortcut: a widget without these wishes opens and hides as before");

                OnModuleShortcut(mod.Id);
                PopOutModule(mod, save: false);
                var window = mod.PopoutWindow!;
                window.Activate();
                typing.Other.Focus();
                OnModuleShortcut(mod.Id);
                Settle();
                bool up = window.IsVisible && typing.Box.IsKeyboardFocused;
                OnModuleShortcut(mod.Id);
                Settle();
                bool down = !window.IsVisible;
                OnModuleShortcut(mod.Id);
                Settle();
                check(up && down && window.IsVisible, "Shortcut: the same for a widget in its own window");

                string monitor = UiHelpers.GetMonitorKey(this);
                bool had = _settings.MonitorScalePercent.TryGetValue(monitor, out int before);
                SetMonitorScalePercent(100);
                double narrow = window.ActualWidth;
                bool Sizes(Func<Key, ModifierKeys, bool> press)
                {
                    bool larger = press(Key.OemPlus, ModifierKeys.Control) && press(Key.Add, ModifierKeys.Control) && press(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Shift) && _uiScale == 1.3;
                    UpdateLayout();
                    window.UpdateLayout();
                    bool grown = window.ActualWidth > narrow * 1.2;
                    bool smaller = press(Key.OemMinus, ModifierKeys.Control) && press(Key.Subtract, ModifierKeys.Control) && _uiScale == 1.1;
                    bool typed = !press(Key.D0, ModifierKeys.Control | ModifierKeys.Alt) && !press(Key.OemPlus, ModifierKeys.None) && _uiScale == 1.1;
                    return larger && grown && smaller && typed && press(Key.D0, ModifierKeys.Control) && _uiScale == 1.0;
                }
                check(Sizes(OnSizeKey), "Ctrl + - 0: change the UI size here and of a widget in its own window; AltGr types as usual");
                check(Sizes(window.OnSizeKey), "Ctrl + - 0: the same when pressed in a widget's own window");
                if (had) SetMonitorScalePercent(before);
                else
                {
                    _settings.MonitorScalePercent.Remove(monitor);
                    ApplyScaleForCurrentMonitor();
                }
            }
            finally
            {
                mod.PopoutWindow?.CloseWithoutDocking();
                mod.PopoutWindow = null;
                DetachAllHostedViewsFromDrawer();
                _settings.Modules.RemoveAll(m => m.Id.StartsWith("test-", StringComparison.Ordinal) || m.Id == "plain");
                _modules.Clear();
                _modules.AddRange(realModules);
                _settings.ActiveRailTab = realTab;
                SyncDrawerToState(initialLayout: false);
                UpdateLayout();
            }
        }

        /// <summary>
        /// v1.9: drives real card drags on placeholder modules, so CI (which has no modules installed) covers them too.
        /// </summary>
        private void RunCanvasDragSelfTest(Action<bool, string> check)
        {
            DetachAllHostedViewsFromDrawer();
            var realModules = _modules.ToList();
            string realPreset = _settings.ActiveDashboardPresetId;
            _modules.Clear();
            foreach (var (id, height) in new[] { ("a", 120.0), ("b", 200.0), ("c", 90.0), ("d", 150.0) })
                _modules.Add(new LoadedModuleInstance { Id = "test-" + id, DisplayName = "Test " + id, MainView = new Border { Height = height } });
            var preset = new DashboardPreset
            {
                Id = "test-canvas",
                Name = "Canvas Test",
                LayoutMode = "Bento2Col",
                ModuleIds = _modules.Select(m => m.Id).ToList()
            };
            _settings.DashboardPresets.Add(preset);
            ApplyDashboardPreset("test-canvas");
            UpdateLayout();

            List<CardBox> Shown() => _allDockedVisibleOrder.Select(id =>
            {
                var c = _allDockedCardMap[id];
                return new CardBox(id, Canvas.GetLeft(c), Canvas.GetTop(c), c.Width, GetCanvasCardHeight(c));
            }).ToList();
            CardBox Box(string id) => Shown().First(b => b.Id == id);
            // Clean: no overlaps, every card on a column start, and no gap above any card
            bool Clean()
            {
                var now = Shown();
                double pitch = GetCanvasColumnWidth() + CanvasLayout.Gap;
                var stacked = CanvasLayout.Stack(now).ToDictionary(b => b.Id);
                // Windows rounds real sizes to whole screen pixels, so they may differ from the plan by under 1 DIP
                return now.Count == 4 && !CanvasLayout.HasConflicts(now) &&
                       now.All(b => Math.Abs(_allDockedCardMap[b.Id].ActualWidth - b.W) < 1 && Math.Abs(_allDockedCardMap[b.Id].ActualHeight - b.H) < 1) &&
                       now.All(b => Math.Abs(b.X / pitch - Math.Round(b.X / pitch)) < 0.001 && Math.Abs(stacked[b.Id].Y - b.Y) < 1.01 &&
                                    b.Right <= _allDockedCanvas!.Width + 0.01);
            }
            bool SamePlaces(List<CardBox> x, List<CardBox> y) => x.All(b => y.Any(o => o.Id == b.Id && o.X == b.X && o.Y == b.Y));
            void Press(string id)
            {
                PressCard(id, null, new Point(0, 0));
                BeginCardDrag();
            }

            check(Clean() && _allDockedRenderedCols == 2, "v1.9: Initial masonry layout has no overlapping cards");

            var start = Shown();
            var a0 = Box("test-a");
            var b0 = Box("test-b");
            Press("test-a");
            var cardA = _allDockedCardMap["test-a"];
            UpdateCanvasCardDrag(new Point(13, 5));
            var tt = GetCardTranslate(cardA);
            check(Math.Abs(tt.X - 13) < 0.01 && Math.Abs(tt.Y - 5) < 0.01 && Canvas.GetLeft(cardA) == a0.X,
                "v1.9: Dragged card follows the pointer 1:1 (no 8 px stepping)");
            check(ReferenceEquals(_allDockedCanvas!.Background, Brushes.Transparent) &&
                  cardA.Background is SolidColorBrush { Color.A: 255 } && _drawerBorder.Effect == null && _cardLandingOutline != null,
                "v1.9: Drag shows no board background; card is solid with a landing outline");

            UpdateCanvasCardDrag(new Point(b0.X - a0.X, 10));
            UpdateLayout();
            var outline = new CardBox("slot", Canvas.GetLeft(_cardLandingOutline!), Canvas.GetTop(_cardLandingOutline!), a0.W, a0.H);
            var othersMid = Shown().Where(b => b.Id != "test-a").ToList();
            check(outline.X == b0.X && outline.Y == b0.Y && Box("test-b").Y > b0.Y && !CanvasLayout.HasConflicts(othersMid.Append(outline).ToList()),
                "v1.9: Cards under the landing slot are pushed down while dragging");

            UpdateCanvasCardDrag(new Point(0, 0));
            check(SamePlaces(start, Shown()), "v1.9: Pushed cards return when the dragged card moves away");

            UpdateCanvasCardDrag(new Point(b0.X - a0.X, 10));
            CancelCardDrag();
            check(SamePlaces(start, Shown()) && _cardLandingOutline == null && ReferenceEquals(_drawerBorder.Effect, _drawerShadow),
                "v1.9: Cancelling a drag restores every card, the outline and the drawer shadow");

            Press("test-a");
            UpdateCanvasCardDrag(new Point(b0.X - a0.X, 10));
            FinishCardDrag(commit: true);
            UpdateLayout();
            var dropped = Shown();
            check(Box("test-a").X == b0.X && Box("test-a").Y == b0.Y && Clean(), "v1.9: Drop lands on the outlined slot with no overlap");
            RenderAllDockedView();
            UpdateLayout();
            check(SamePlaces(dropped, Shown()), "v1.9: Dropped layout is identical after re-rendering");

            // Regression: a drag that starts twice, or a press with no release before it, must not strand an outline
            int BoardChildren() => _allDockedCanvas!.Children.Count;
            Press("test-a");
            UpdateCanvasCardDrag(new Point(6, 6));
            BeginCardDrag();
            UpdateCanvasCardDrag(new Point(40, 60));
            int whileDragging = BoardChildren();
            Press("test-b");
            UpdateCanvasCardDrag(new Point(-30, 40));
            int afterLostRelease = BoardChildren();
            FinishCardDrag(commit: true);
            UpdateLayout();
            check(whileDragging == 5 && afterLostRelease == 5 && BoardChildren() == 4 && _cardLandingOutline == null && Clean(),
                "v1.9: Only one landing outline exists while dragging, and none after the drop");

            bool dragsClean = true;
            var rng = new Random(7);
            for (int i = 0; i < 60; i++)
            {
                string id = _allDockedVisibleOrder[rng.Next(4)];
                Press(id);
                UpdateCanvasCardDrag(new Point(rng.Next(-700, 700), rng.Next(-500, 500)));
                UpdateCanvasCardDrag(new Point(rng.Next(-700, 700), rng.Next(-500, 500)));
                FinishCardDrag(commit: true);
                NudgeCardOnCanvas(id, rng.Next(-1, 2), rng.Next(-1, 2));
                UpdateLayout();
                dragsClean &= BoardChildren() == 4 && Clean() && Shown().All(b => b.X >= 0 && b.Y >= 0 && b.Right <= _allDockedCanvas!.Width + 0.01);
            }
            check(dragsClean, "v2.0: 60 random drags and Alt+Arrow moves leave no overlap, no gap and no card off the board");

            TidyAllDockedCanvas();
            UpdateLayout();
            var tidy = Shown();
            var top = _modules.First(m => m.Id == tidy.OrderBy(b => b.Y).ThenBy(b => b.X).First().Id);
            double h = top.MainView!.Height;
            top.MainView.Height = h + 300;
            UpdateLayout();
            check(Clean() && !SamePlaces(tidy, Shown()), "v1.9: A card that grows (Compact to Full) pushes the cards below it");
            top.MainView.Height = h;
            UpdateLayout();
            check(SamePlaces(tidy, Shown()), "v1.9: Cards return when it shrinks back to Compact");

            ToggleCardSpan("test-c");
            UpdateLayout();
            bool spanClean = Clean();
            ToggleCardSpan("test-c");
            UpdateLayout();
            check(spanClean && SamePlaces(tidy, Shown()), "v1.9: 2x width never overlaps, and switching back restores the layout");

            double drawerW = _drawerBorder.Width;
            double edge = IsRightPinned ? 1 : -1;
            OnDrawerEdgeResizeDelta(this, new DragDeltaEventArgs(edge * 120, 0));
            UpdateLayout();
            bool narrowOk = Clean() && Shown().All(b => b.Right <= _allDockedCanvas!.Width + 0.01) &&
                            Shown().Select(b => b.X).Distinct().Count() == 2;
            OnDrawerEdgeResizeDelta(this, new DragDeltaEventArgs(edge * (_drawerBorder.Width - drawerW), 0));
            UpdateLayout();
            check(narrowOk && SamePlaces(tidy, Shown()), "v1.9: Resizing the drawer keeps two clean columns and is reversible");

            foreach (string id in _allDockedVisibleOrder)
                preset.CardCanvasPositions[id] = new CanvasCardPos(8, 16, Box(id).W);
            RenderAllDockedView();
            UpdateLayout();
            check(Clean(), "v1.9: A saved layout with overlapping cards opens without overlaps");

            TidyAllDockedCanvas();
            double drawerH = _drawerBorder.Height;
            _drawerBorder.Height = 900;
            UpdateLayout();
            var scroller = (ScrollViewer)_allDockedCanvas!.Parent;
            check(_allDockedCanvas.ActualHeight < scroller.ViewportHeight &&
                  Math.Abs(_allDockedCanvas.TranslatePoint(new Point(0, 0), scroller).Y) < 0.01 && Shown().Min(b => b.Y) == 0,
                "v1.9: A board shorter than the drawer sits at the top with no empty strip above it");

            var leftCol = Shown().Where(b => b.X == 0).OrderBy(b => b.Y).ToList();
            double col1 = GetCanvasColumnWidth() + CanvasLayout.Gap;
            Press(leftCol[1].Id);
            UpdateCanvasCardDrag(new Point(0, 14 - leftCol[1].Y));
            FinishCardDrag(commit: true);
            UpdateLayout();
            check(leftCol.Count >= 2 && Box(leftCol[1].Id).Y == 0 && Clean(), "v1.9: A card dropped near the top lands flush with the top");

            // Move-up, column snapping and undo
            TidyAllDockedCanvas();
            UpdateLayout();
            var beforeMove = Shown();
            var orderBefore = _allDockedVisibleOrder.ToList();
            var first = beforeMove.First(b => b.X == 0 && b.Y == 0);
            string under = beforeMove.Where(b => b.X == 0 && b.Y > 0).OrderBy(b => b.Y).First().Id;
            Press(first.Id);
            UpdateCanvasCardDrag(new Point(col1 * 0.6, 2000));
            double frameX = Canvas.GetLeft(_cardLandingOutline!), frameY = Canvas.GetTop(_cardLandingOutline!);
            bool closedLive = Canvas.GetTop(_allDockedCardMap[under]) == 0;
            FinishCardDrag(commit: true);
            UpdateLayout();
            check(closedLive && Box(under).Y == 0 && Clean(), "v2.0: Cards below move up when the card above them leaves the column");
            check(frameX == col1 && Box(first.Id).X == frameX && Box(first.Id).Y == frameY,
                "v2.0: A card dropped between columns lands in the nearest one, exactly where the frame showed");
            _toastActionCallback?.Invoke();
            UpdateLayout();
            check(SamePlaces(beforeMove, Shown()) && orderBefore.SequenceEqual(_allDockedVisibleOrder), "v2.0: Undo takes back a card move");

            NudgeCardOnCanvas(first.Id, 0, 1);
            UpdateLayout();
            bool nudgedDown = Box(under).Y == 0 && Box(first.Id).X == 0 && Box(first.Id).Y > 0;
            NudgeCardOnCanvas(first.Id, 1, 0);
            UpdateLayout();
            bool nudgedRight = Box(first.Id).X == col1 && Clean();
            var custom = Shown();
            TidyAllDockedCanvas();
            UpdateLayout();
            bool tidied = !SamePlaces(custom, Shown());
            UndoBoardChange();
            UpdateLayout();
            check(nudgedDown && nudgedRight, "v2.0: Alt+Arrow moves a card past its neighbour and into the next column");
            check(tidied && SamePlaces(custom, Shown()), "v2.0: Undo takes back Tidy");

            int undoDepth = _boardUndo.Count;
            Press(first.Id);
            UpdateCanvasCardDrag(new Point(9, 7));
            FinishCardDrag(commit: true);
            UpdateLayout();
            check(_boardUndo.Count == undoDepth && SamePlaces(custom, Shown()), "v2.0: A small slip of the mouse changes nothing");

            // Each column count keeps its own layout
            SetAllDockedLayoutMode("Board3Col");
            UpdateLayout();
            bool threeUsed = Shown().Select(b => b.X).Distinct().Count() == 3 && Clean();
            SetCardCanvasPosition(first.Id, 0, 2000);
            UpdateLayout();
            var three = Shown();
            SetAllDockedLayoutMode("Bento2Col");
            UpdateLayout();
            bool twoBack = SamePlaces(custom, Shown());
            SetAllDockedLayoutMode("Board3Col");
            UpdateLayout();
            bool threeBack = SamePlaces(three, Shown());
            check(threeUsed, "v2.0: Switching to 3-Col spreads the cards over all three columns");
            var copy = System.Text.Json.JsonSerializer.Deserialize<DeckSettings>(System.Text.Json.JsonSerializer.Serialize(_settings))!;
            SettingsManager.Normalize(copy);
            var saved3 = copy.DashboardPresets.First(p => p.Id == preset.Id);
            check(twoBack && threeBack && saved3.CanvasColumns == 3 && saved3.CardCanvasPositions.Count == 4 && saved3.SavedColumnLayouts["2"].Count == 4,
                "v2.0: 2-Col and 3-Col layouts are remembered separately and survive a save");
            SetAllDockedLayoutMode("Bento2Col");
            UpdateLayout();

            OnDrawerEdgeResizeDelta(this, new DragDeltaEventArgs(edge * 2000, 0));
            UpdateLayout();
            bool narrowOneCol = _allDockedRenderedCols == 1 && _allDockedCanvas == null;
            OnDrawerEdgeResizeDelta(this, new DragDeltaEventArgs(edge * (_drawerBorder.Width - drawerW), 0));
            UpdateLayout();
            check(narrowOneCol && SamePlaces(custom, Shown()), "v2.0: A drawer too narrow for two columns stacks the cards, and widening it restores them");

            // Widening and then shrinking by more must not leave the rail behind
            UiHelpers.GetWindowRect(new WindowInteropHelper(this).Handle, out var railBefore);
            SetAllDockedLayoutMode("Board3Col");
            SetAllDockedLayoutMode("Stack1Col");
            UiHelpers.GetWindowRect(new WindowInteropHelper(this).Handle, out var railAfter);
            SetAllDockedLayoutMode("Bento2Col");
            UpdateLayout();
            check(IsRightPinned ? Math.Abs(railBefore.Right - railAfter.Right) <= 3 : Math.Abs(railBefore.Left - railAfter.Left) <= 3,
                "v2.0: The rail stays put from 2-Col to 3-Col to 1-Col");

            // One-row top bar with the layout menu
            var bodyRoot = (Grid)_drawerBodyHost.Children[0];
            double boardTop = _allDockedCanvas!.TranslatePoint(new Point(0, 0), _drawerBorder).Y;
            Size drawerSize = _drawerBorder.RenderSize;
            void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            List<Button> MenuItems() => ((StackPanel)((Border)_boardLayoutMenu!.Children[0]).Child).Children.OfType<Button>().ToList();
            Click(_boardLayoutBtn!);
            UpdateLayout();
            var menuCard = (FrameworkElement)_boardLayoutMenu!.Children[0];
            double menuRight = menuCard.TranslatePoint(new Point(menuCard.ActualWidth, 0), _boardLayoutBtn!).X;
            double menuTop = menuCard.TranslatePoint(new Point(0, 0), _boardLayoutBtn!).Y;
            check(boardTop <= 48 && Math.Abs(menuTop - _boardLayoutBtn!.ActualHeight - 4) < 1 && MenuItems().Count == 5 && drawerSize == _drawerBorder.RenderSize && Math.Abs(menuRight - _boardLayoutBtn!.ActualWidth) < 1 &&
                  _allDockedCanvas.TranslatePoint(new Point(0, 0), _drawerBorder).Y == boardTop,
                "v2.4: The whole top area is one row of 48 px or less, and its layout menu opens without moving anything");
            Click(_boardLayoutBtn!);
            bool toggledShut = _boardLayoutMenu == null && bodyRoot.Children.OfType<Canvas>().Count() == 0;
            Click(_boardLayoutBtn!);
            Click(MenuItems()[3]);
            UpdateLayout();
            bool picked = _boardLayoutMenu == null && _allDockedRenderedCols == 3;
            Click(_boardLayoutBtn!);
            Click(MenuItems()[2]);
            UpdateLayout();
            bool pickedBack = _allDockedRenderedCols == 2 && SamePlaces(custom, Shown());
            Click(_boardLayoutBtn!);
            Click(MenuItems()[4]);
            UpdateLayout();
            bool tidiedByMenu = !SamePlaces(custom, Shown());
            UndoBoardChange();
            UpdateLayout();
            check(toggledShut && picked && pickedBack && tidiedByMenu && SamePlaces(custom, Shown()), "v2.1: The layout menu switches columns and tidies, then closes");
            bool besideName = ReferenceEquals(_boardPresetRow!.Parent, _drawerTitleStack);
            bool labelWide = _boardLayoutLabel!.Visibility == Visibility.Visible;
            OnDrawerEdgeResizeDelta(this, new DragDeltaEventArgs(edge * (_drawerBorder.Width - 430), 0));
            bool labelNarrow = _boardLayoutLabel!.Visibility == Visibility.Collapsed;
            UpdateLayout();
            FrameworkElement NameText() => _drawerTitleStack.Children.OfType<TextBlock>().Single(x => x.Text == "PopDeck" && x.FontSize == 13);
            check(besideName && ReferenceEquals(_boardPresetRow!.Parent, _drawerHeaderGrid) && CardsTop() <= 80 && NameText().ActualWidth > 40 &&
                  _boardPresetRow.TranslatePoint(new Point(0, 0), _drawerBorder).Y >= NameText().TranslatePoint(new Point(0, NameText().ActualHeight), _drawerBorder).Y,
                "v2.4: The name always shows; presets that do not fit beside it move to a second row");
            // Presets that do not fit wrap, and never run under the buttons on the right
            int realPresets = _settings.DashboardPresets.Count;
            for (int i = 0; i < 6; i++)
                _settings.DashboardPresets.Add(new DashboardPreset { Id = "test-wrap" + i, Name = "Long preset " + i, LayoutMode = "Bento2Col" });
            RenderAllDockedView();
            UpdateLayout();
            var pills = _boardPresetRow!;
            double drawerRight = _drawerBorder.ActualWidth - 10;
            check(pills.ActualHeight > 60 && CardsTop() > 100 && pills.Children.Cast<FrameworkElement>().All(p =>
                      p.TranslatePoint(new Point(p.ActualWidth, 0), _drawerBorder).X <= drawerRight &&
                      p.TranslatePoint(new Point(0, p.ActualHeight), _drawerBorder).Y <= CardsTop() + 0.5),
                "v2.4: Many presets wrap into more rows, inside the drawer and clear of the cards");
            _settings.DashboardPresets.RemoveRange(realPresets, 6);
            RenderAllDockedView();
            double CardsTop() => _allDockedScroller!.TranslatePoint(new Point(0, 0), _drawerBorder).Y;
            OnDrawerEdgeResizeDelta(this, new DragDeltaEventArgs(edge * (_drawerBorder.Width - drawerW), 0));
            UpdateLayout();
            check(labelWide && labelNarrow && _boardLayoutLabel!.Visibility == Visibility.Visible, "v2.1: The layout button shrinks to its icon in a narrow drawer");

            // Side margins and edge scrolling
            _drawerBorder.Height = 320;
            UpdateLayout();
            scroller = (ScrollViewer)_allDockedCanvas!.Parent;
            double leftGap = _allDockedCanvas.TranslatePoint(new Point(0, 0), _drawerBorder).X;
            double rightGap = _drawerBorder.ActualWidth - _allDockedCanvas.TranslatePoint(new Point(Shown().Max(b => b.Right), 0), _drawerBorder).X;
            check(scroller.ScrollableHeight > 0 && Math.Abs(leftGap - rightGap) <= 1.01 && scroller.ViewportWidth >= _allDockedCanvas.Width,
                $"v2.0: Left and right margins match, and the scrollbar covers no card ({leftGap:F1} / {rightGap:F1})");

            Press(first.Id);
            UpdateCanvasCardDrag(new Point(0, 30));
            AutoScrollCardDrag(scroller.ViewportHeight / 2);
            bool stillInMiddle = scroller.VerticalOffset == 0;
            var lifted = _allDockedCardMap[first.Id];
            double viewBefore = lifted.TranslatePoint(new Point(0, 0), scroller).Y;
            for (int i = 0; i < 5; i++) AutoScrollCardDrag(scroller.ViewportHeight - 2);
            double viewAfter = lifted.TranslatePoint(new Point(0, 0), scroller).Y;
            double scrolled = scroller.VerticalOffset;
            _cardDragStartViewY = 200;
            for (int i = 0; i < 200; i++) AutoScrollCardDrag(1);
            bool backUp = scroller.VerticalOffset == 0;
            CancelCardDrag();
            UpdateLayout();
            check(stillInMiddle && scrolled > 20 && backUp && Math.Abs(viewAfter - viewBefore) < 0.6 && SamePlaces(custom, Shown()),
                "v2.0: Holding a card near the top or bottom edge scrolls the board and the card stays under the pointer");

            _drawerBorder.Height = 500;
            UpdateLayout();
            UiHelpers.GetWindowRect(new WindowInteropHelper(this).Handle, out var beforeCorner);
            double cornerW = _drawerBorder.Width;
            bool freeCorner = _drawerResizeCornerThumb.HorizontalAlignment == (IsRightPinned ? HorizontalAlignment.Left : HorizontalAlignment.Right);
            OnDrawerCornerResizeDelta(this, new DragDeltaEventArgs(edge * 60, 40));
            UpdateLayout();
            UiHelpers.GetWindowRect(new WindowInteropHelper(this).Handle, out var afterCorner);
            bool railSteady = IsRightPinned ? Math.Abs(beforeCorner.Right - afterCorner.Right) <= 2 : Math.Abs(beforeCorner.Left - afterCorner.Left) <= 2;
            check(freeCorner && Math.Abs(_drawerBorder.Width - (cornerW - 60)) < 0.6 &&
                  Math.Abs(_drawerBorder.Height - 540) < 0.6 && railSteady && Clean(),
                "v1.9: Corner grip resizes width and height together and the rail stays put");
            _drawerBorder.Height = drawerH;
            RememberDeckHeight(null);

            // Let the glide finish: cards must end exactly on their layout position
            SetCardCanvasPosition(_allDockedVisibleOrder[3], 0, 0);
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            check(_allDockedCardMap.Values.All(c => GetCardTranslate(c).X == 0 && GetCardTranslate(c).Y == 0),
                "v1.9: Glide animation settles exactly on the grid");

            // v2.2: every deck keeps its own width and height
            void Resize(double w, double h)
            {
                double side = IsRightPinned ? -1 : 1;
                OnDrawerCornerResizeDelta(this, new DragDeltaEventArgs(side * (w - _drawerBorder.Width), h - _drawerBorder.ActualHeight));
                UpdateLayout();
            }
            bool HasSize(double w, double h) => Math.Abs(_drawerBorder.Width - w) < 1.0 && Math.Abs(_drawerBorder.Height - h) < 1.0;
            UiHelpers.GetWindowRect(new WindowInteropHelper(this).Handle, out var beforeSwitch);
            ShowAndOpenTab("all"); UpdateLayout(); Resize(700, 500);
            ShowAndOpenTab("test-a"); UpdateLayout(); Resize(420, 300);
            ShowAndOpenTab("test-b"); UpdateLayout(); Resize(520, 640);
            ShowAndOpenTab("all"); UpdateLayout(); bool boardKept = HasSize(700, 500);
            ShowAndOpenTab("test-a"); UpdateLayout(); bool aKept = HasSize(420, 300);
            ShowAndOpenTab("test-b"); UpdateLayout(); bool bKept = HasSize(520, 640);
            UiHelpers.GetWindowRect(new WindowInteropHelper(this).Handle, out var afterSwitch);
            check(boardKept && aKept && bKept,
                $"v2.2: All Docked and each app reopen at their own size (board={boardKept}, a={aKept}, b={bKept})");
            check(!IsRightPinned || Math.Abs(beforeSwitch.Right - afterSwitch.Right) <= 2,
                "v2.2: The rail stays put while decks of different sizes are switched");

            ToggleSettingsMode(); UpdateLayout(); Resize(460, 400);
            ToggleSettingsMode(); UpdateLayout();
            check(HasSize(520, 640), "v2.2: Resizing the Settings page leaves the deck behind it unchanged");
            ShowAndOpenTab("test-c"); UpdateLayout();
            check(double.IsNaN(_drawerBorder.Height), "v2.2: An app that was never resized still fits its content");

            string otherPreset = realPreset;
            ShowAndOpenTab("all");
            ApplyDashboardPreset(otherPreset); UpdateLayout(); Resize(620, 420);
            ApplyDashboardPreset(preset.Id); UpdateLayout(); boardKept = HasSize(700, 500);
            ApplyDashboardPreset(otherPreset); UpdateLayout();
            check(boardKept && HasSize(620, 420), "v2.2: Each All Docked preset keeps its own size");
            RememberDeckHeight(null);
            _settings.Modules.RemoveAll(m => m.Id.StartsWith("test-", StringComparison.Ordinal));

            DetachAllHostedViewsFromDrawer();
            _modules.Clear();
            _modules.AddRange(realModules);
            _settings.DashboardPresets.Remove(preset);
            ApplyDashboardPreset(realPreset);
            RebuildRailModuleButtons();
            UpdateLayout();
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
            SaveShot("popdeck-all-dark.png");

            // 2. Dark Mode — Single Module (TimePulse or first loaded)
            var tp = _modules.FirstOrDefault(m => string.Equals(m.Id, "timepulse", StringComparison.OrdinalIgnoreCase)) ?? _modules.FirstOrDefault();
            if (tp != null)
            {
                ShowAndOpenTab(tp.Id);
                SaveShot("popdeck-single-dark.png");
            }

            // 3. Light Mode — All Docked + 48 px Pinned Edge Rail
            ApplyTheme(true);
            ShowAndOpenTab("all");
            SaveShot("popdeck-all-light.png");

            // 4. Dark Mode — Module Catalog Popover
            ApplyTheme(false);
            RenderCatalogPopoverContent(isLoading: false, releaseInfos: null);
            _drawerScrim.Visibility = Visibility.Visible;
            SaveShot("popdeck-catalog-dark.png");
            ClosePopover();

            _isShuttingDown = true;
            Close();
        }

        #endregion
    }
}
