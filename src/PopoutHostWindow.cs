using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using PopDeck.Contracts;

namespace PopDeck
{
    /// <summary>
    /// Independent, borderless Windows 11 Fluent floating host window for any popped-out
    /// IPopWidgetModule. Re-parents the live MainView (and optional SideDrawerView / SettingsView)
    /// without resetting widget state, persists physical-pixel coordinates, and docks seamlessly back.
    /// </summary>
    public sealed class PopoutHostWindow : Window
    {
        private const double ShadowPad = 14.0;
        private const double SideDrawerWidthDip = 300.0;
        private const double SideDrawerGapDip = 8.0;
        private const double MinCardWidth = 340.0;
        private const double MaxCardWidth = 760.0;
        private const double MinCardHeight = 230.0;
        private const double MaxCardHeight = 980.0;

        private readonly LoadedModuleInstance _instance;
        private readonly ModuleEntry _entry;
        private readonly Action<LoadedModuleInstance> _onDockRequested;
        private readonly Action _onSettingsChanged;

        private readonly Grid _rootGrid;
        private readonly StackPanel _horizontalHost;
        private readonly Border _mainCardBorder;
        private readonly DropShadowEffect _mainShadow;
        private readonly Border _sideDrawerCard;
        private readonly DropShadowEffect _sideShadow;
        private readonly ContentControl _sideDrawerContent;
        private readonly ContentControl _bodyHost;
        private readonly ScrollViewer _settingsScroller;
        private readonly Border _pillBorder;
        private readonly TextBlock _pillText;
        private readonly Button _pinButton;
        private readonly Button? _sideDrawerButton;
        private readonly Button? _settingsButton;
        private readonly Border _toastBorder;
        private readonly TextBlock _toastText;
        private readonly Button _toastActionBtn;
        private readonly DispatcherTimer _toastTimer;
        private Action? _toastActionCallback;

        private double _uiScale = 1.0;
        private bool _sideDrawerOpen;
        private bool _sideDrawerOnLeft = true;
        private int _sideAppliedLeftShiftPx;
        private bool _settingsOpen;
        private bool _suppressDockOnClose;

        public LoadedModuleInstance ModuleInstance => _instance;

        /// <summary>Ctrl with +, - or 0: the UI size belongs to PopDeck, for all its windows.</summary>
        internal Func<Key, ModifierKeys, bool> OnSizeKey { get; }

        public PopoutHostWindow(
            LoadedModuleInstance instance,
            ModuleEntry entry,
            bool isLightTheme,
            double uiScale,
            Action<LoadedModuleInstance> onDockRequested,
            Action onSettingsChanged,
            Func<Key, ModifierKeys, bool> onSizeKey)
        {
            OnSizeKey = onSizeKey;
            _instance = instance;
            _entry = entry;
            _uiScale = Math.Clamp(uiScale, 0.85, 1.60);
            _onDockRequested = onDockRequested;
            _onSettingsChanged = onSettingsChanged;

            Title = $"PopDeck — {instance.DisplayName}";
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Topmost = entry.PopoutAlwaysOnTop;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            _mainShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 5,
                Opacity = isLightTheme ? ThemePalette.Light.ShadowOpacity : ThemePalette.Dark.ShadowOpacity
            };

            _sideShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 5,
                Opacity = _mainShadow.Opacity
            };

            _rootGrid = new Grid
            {
                Margin = new Thickness(ShadowPad),
                LayoutTransform = new ScaleTransform(_uiScale, _uiScale)
            };

            _horizontalHost = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Top
            };

            // Optional secondary sidecar card
            _sideDrawerContent = new ContentControl { Focusable = false };
            _sideDrawerCard = new Border
            {
                Width = SideDrawerWidthDip,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                Effect = _sideShadow,
                Padding = new Thickness(12),
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Top,
                Child = _sideDrawerContent
            };
            _sideDrawerCard.SetResourceReference(Border.BackgroundProperty, "BrushCardBg");
            _sideDrawerCard.SetResourceReference(Border.BorderBrushProperty, "BrushCardBorder");

            // Main pop-out card
            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body

            // Header bar (draggable)
            var headerGrid = new Grid
            {
                Height = 42,
                Background = Brushes.Transparent,
                Margin = new Thickness(12, 6, 8, 2)
            };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titlePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var iconVisual = UiHelpers.CreateModuleIconVisual(instance, 20);
            if (iconVisual is FrameworkElement feIcon)
                feIcon.Margin = new Thickness(0, 0, 9, 0);
            titlePanel.Children.Add(iconVisual);

            var titleTb = new TextBlock
            {
                Text = instance.DisplayName,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleTb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            titlePanel.Children.Add(titleTb);

            // Clickable alert/status pill
            _pillText = new TextBlock
            {
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _pillBorder = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed,
                Child = _pillText
            };
            _pillBorder.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                try { _instance.Module?.OnHeaderPillClicked(); } catch { }
            };
            titlePanel.Children.Add(_pillBorder);

            Grid.SetColumn(titlePanel, 0);
            headerGrid.Children.Add(titlePanel);

            // Drag handle area
            var dragRegion = new Border { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
            Grid.SetColumn(dragRegion, 1);
            headerGrid.Children.Add(dragRegion);

            // Header action buttons (32x32 DIP)
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            if (instance.SupportsSideDrawer)
            {
                _sideDrawerButton = UiHelpers.CreateFluentIconButton(UiHelpers.CreateSideDrawerIcon(), "Toggle side panel");
                _sideDrawerButton.Click += (_, _) => ToggleSideDrawer();
                actions.Children.Add(_sideDrawerButton);
            }

            var dockBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateDockBackIcon(), "Dock back into PopDeck");
            dockBtn.Click += (_, _) => DockBack();
            actions.Children.Add(dockBtn);

            _pinButton = UiHelpers.CreateFluentIconButton(UiHelpers.CreatePinIcon(Topmost), "Always on Top");
            _pinButton.Click += (_, _) =>
            {
                Topmost = !Topmost;
                _entry.PopoutAlwaysOnTop = Topmost;
                _pinButton.Content = UiHelpers.CreatePinIcon(Topmost);
                _onSettingsChanged();
            };
            actions.Children.Add(_pinButton);

            if (instance.Module != null)
            {
                _settingsButton = UiHelpers.CreateFluentIconButton(UiHelpers.CreateGearIcon(), $"{instance.DisplayName} settings");
                _settingsButton.Click += (_, _) => ToggleSettingsView();
                actions.Children.Add(_settingsButton);
            }

            var closeBtn = UiHelpers.CreateFluentIconButton(UiHelpers.CreateCloseIcon(), "Close pop-out and dock back");
            closeBtn.Click += (_, _) => DockBack();
            actions.Children.Add(closeBtn);

            Grid.SetColumn(actions, 2);
            headerGrid.Children.Add(actions);

            headerGrid.MouseLeftButtonDown += OnHeaderMouseDown;
            headerGrid.MouseMove += OnHeaderMouseMove;
            headerGrid.MouseLeftButtonUp += OnHeaderMouseUp;

            Grid.SetRow(headerGrid, 0);
            cardGrid.Children.Add(headerGrid);

            // Body content + Locked-height Settings scroller
            var bodyLayer = new Grid { Margin = new Thickness(10, 2, 10, 10) };
            _bodyHost = new ContentControl { Focusable = false };
            _settingsScroller = UiHelpers.CreateSlimScrollViewer();
            _settingsScroller.Visibility = Visibility.Collapsed;

            bodyLayer.Children.Add(_bodyHost);
            bodyLayer.Children.Add(_settingsScroller);

            // Non-resizing floating toast (Layer 30)
            var toastPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _toastText = new TextBlock
            {
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 250
            };
            _toastText.SetResourceReference(TextBlock.ForegroundProperty, "BrushToastText");
            _toastActionBtn = UiHelpers.CreateFluentPillButton("Action", isPrimary: false, height: 22, fontSize: 10.5);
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
                Margin = new Thickness(0, 0, 0, 6),
                Visibility = Visibility.Collapsed,
                Child = toastPanel
            };
            _toastBorder.SetResourceReference(Border.BackgroundProperty, "BrushToastBg");
            Panel.SetZIndex(_toastBorder, 30);
            bodyLayer.Children.Add(_toastBorder);

            Grid.SetRow(bodyLayer, 1);
            cardGrid.Children.Add(bodyLayer);

            // 2-axis resize thumbs
            var rightThumb = CreateResizeThumb(Cursors.SizeWE, HorizontalAlignment.Right, VerticalAlignment.Stretch, 6, double.NaN);
            rightThumb.DragDelta += (_, e) => ResizeCard(e.HorizontalChange, 0);
            rightThumb.DragCompleted += (_, _) => PersistBounds();

            var bottomThumb = CreateResizeThumb(Cursors.SizeNS, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 6);
            bottomThumb.DragDelta += (_, e) => ResizeCard(0, e.VerticalChange);
            bottomThumb.DragCompleted += (_, _) => PersistBounds();

            var cornerThumb = CreateResizeThumb(Cursors.SizeNWSE, HorizontalAlignment.Right, VerticalAlignment.Bottom, 12, 12);
            cornerThumb.DragDelta += (_, e) => ResizeCard(e.HorizontalChange, e.VerticalChange);
            cornerThumb.DragCompleted += (_, _) => PersistBounds();

            var cardOuterGrid = new Grid();
            cardOuterGrid.Children.Add(cardGrid);
            cardOuterGrid.Children.Add(rightThumb);
            cardOuterGrid.Children.Add(bottomThumb);
            cardOuterGrid.Children.Add(cornerThumb);

            _mainCardBorder = new Border
            {
                Width = Math.Clamp(entry.PopoutWidthDip, MinCardWidth, MaxCardWidth),
                MinWidth = MinCardWidth,
                MaxWidth = MaxCardWidth,
                MinHeight = MinCardHeight,
                MaxHeight = MaxCardHeight,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                Effect = _mainShadow,
                VerticalAlignment = VerticalAlignment.Top,
                Child = cardOuterGrid
            };
            if (entry.PopoutHeightDip.HasValue)
            {
                _mainCardBorder.Height = Math.Clamp(entry.PopoutHeightDip.Value, MinCardHeight, MaxCardHeight);
            }
            _mainCardBorder.SetResourceReference(Border.BackgroundProperty, "BrushCardBg");
            _mainCardBorder.SetResourceReference(Border.BorderBrushProperty, "BrushCardBorder");

            _horizontalHost.Children.Add(_sideDrawerCard);
            _horizontalHost.Children.Add(_mainCardBorder);
            _rootGrid.Children.Add(_horizontalHost);
            Content = _rootGrid;

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2300) };
            _toastTimer.Tick += (_, _) => HideToast();

            UiHelpers.ApplyGlobalSlimScrollBarStyle(this);
            ThemePalette.ApplyToResources(Resources, isLightTheme);
            AttachViews();
            UpdateBadge(instance.Badge);

            PreviewKeyDown += (_, e) =>
            {
                try { if (_instance.HasCursor) _instance.Module?.OnPreviewKeyDown(e); } catch { }
                if (e.Handled) return;
                if (OnSizeKey(e.Key, Keyboard.Modifiers)) e.Handled = true;
                else if (e.Key == Key.Escape)
                {
                    if (_settingsOpen) { ToggleSettingsView(); e.Handled = true; }
                    else if (_sideDrawerOpen) { ToggleSideDrawer(); e.Handled = true; }
                }
            };
            SourceInitialized += (_, _) => RestorePosition();
            Loaded += (_, _) =>
            {
                UpdateLayout();
                RestorePosition();
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RestorePosition));
            };
            Closing += (_, _) =>
            {
                PersistBoundsNow();
                _toastTimer.Stop();
                DetachViews();
                if (!_suppressDockOnClose)
                {
                    _onDockRequested(_instance);
                }
            };
        }

        private static Thumb CreateResizeThumb(Cursor cursor, HorizontalAlignment ha, VerticalAlignment va, double width, double height)
        {
            var t = new Thumb
            {
                Cursor = cursor,
                HorizontalAlignment = ha,
                VerticalAlignment = va,
                Opacity = 0.01,
                Background = Brushes.Transparent
            };
            if (!double.IsNaN(width)) t.Width = width;
            if (!double.IsNaN(height)) t.Height = height;
            Panel.SetZIndex(t, 25);
            return t;
        }

        private void ResizeCard(double dx, double dy)
        {
            if (Math.Abs(dx) > 0.1)
            {
                double nextW = Math.Clamp(_mainCardBorder.ActualWidth + dx, MinCardWidth, MaxCardWidth);
                _mainCardBorder.Width = nextW;
                _entry.PopoutWidthDip = Math.Round(nextW);
            }
            if (Math.Abs(dy) > 0.1)
            {
                double curH = double.IsNaN(_mainCardBorder.Height) ? _mainCardBorder.ActualHeight : _mainCardBorder.Height;
                double nextH = Math.Clamp(curH + dy, MinCardHeight, MaxCardHeight);
                _mainCardBorder.Height = nextH;
                _entry.PopoutHeightDip = Math.Round(nextH);
            }
        }

        private void AttachViews()
        {
            UiHelpers.DetachFromParent(_instance.MainView);
            _bodyHost.Content = _instance.MainView;

            if (_instance.SideDrawerView != null)
            {
                UiHelpers.DetachFromParent(_instance.SideDrawerView);
                _sideDrawerContent.Content = _instance.SideDrawerView;
            }
        }

        public void DetachViews()
        {
            _bodyHost.Content = null;
            _settingsScroller.Content = null;
            _sideDrawerContent.Content = null;
            UiHelpers.DetachFromParent(_instance.MainView);
            UiHelpers.DetachFromParent(_instance.SideDrawerView);
            UiHelpers.DetachFromParent(_instance.SettingsView);
        }

        public void ApplyTheme(bool isLight)
        {
            var p = ThemePalette.ApplyToResources(Resources, isLight);
            _mainShadow.Opacity = p.ShadowOpacity;
            _sideShadow.Opacity = p.ShadowOpacity;
        }

        public void SetUiScale(double scale)
        {
            _uiScale = Math.Clamp(scale, 0.85, 1.60);
            _rootGrid.LayoutTransform = new ScaleTransform(_uiScale, _uiScale);
        }

        public void UpdateBadge(WidgetBadgeState? badge)
        {
            if (badge == null || string.IsNullOrWhiteSpace(badge.PillText))
            {
                _pillBorder.Visibility = Visibility.Collapsed;
                return;
            }

            _pillText.Text = badge.PillText;
            _pillBorder.ToolTip = badge.Tooltip ?? badge.PillText;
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
            _pillBorder.SetResourceReference(Border.BackgroundProperty, bgKey);
            _pillText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            _pillBorder.Visibility = Visibility.Visible;
        }

        public void ToggleSideDrawer()
        {
            var sideView = _instance.EnsureSideDrawerView();
            if (sideView == null) return;

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            UiHelpers.GetWindowRect(hwnd, out var rectBefore);
            var dpi = UiHelpers.GetWindowDpi(this);
            double shiftDip = SideDrawerWidthDip + SideDrawerGapDip;
            int shiftPx = (int)Math.Round(shiftDip * _uiScale * dpi.DpiScaleX);

            if (!_sideDrawerOpen)
            {
                var mi = UiHelpers.GetMonitorInfoForWindow(this);
                int center = (rectBefore.Left + rectBefore.Right) / 2;
                int monCenter = (mi.rcWork.Left + mi.rcWork.Right) / 2;
                _sideDrawerOnLeft = center >= monCenter;

                _horizontalHost.Children.Clear();
                if (_sideDrawerOnLeft)
                {
                    _sideDrawerCard.Margin = new Thickness(0, 0, SideDrawerGapDip, 0);
                    _horizontalHost.Children.Add(_sideDrawerCard);
                    _horizontalHost.Children.Add(_mainCardBorder);
                }
                else
                {
                    _sideDrawerCard.Margin = new Thickness(SideDrawerGapDip, 0, 0, 0);
                    _horizontalHost.Children.Add(_mainCardBorder);
                    _horizontalHost.Children.Add(_sideDrawerCard);
                }

                UiHelpers.DetachFromParent(sideView);
                _sideDrawerContent.Content = sideView;
                _sideDrawerCard.Visibility = Visibility.Visible;
                _sideDrawerOpen = true;

                if (_sideDrawerOnLeft)
                {
                    int targetX = Math.Max(mi.rcWork.Left, rectBefore.Left - shiftPx);
                    _sideAppliedLeftShiftPx = rectBefore.Left - targetX;
                    UiHelpers.MoveWindowAtomicPx(this, targetX, rectBefore.Top);
                }
                else
                {
                    _sideAppliedLeftShiftPx = 0;
                }
            }
            else
            {
                _sideDrawerCard.Visibility = Visibility.Collapsed;
                _sideDrawerContent.Content = null;
                _sideDrawerOpen = false;

                if (_sideDrawerOnLeft && _sideAppliedLeftShiftPx > 0)
                {
                    UiHelpers.MoveWindowAtomicPx(this, rectBefore.Left + _sideAppliedLeftShiftPx, rectBefore.Top);
                }
                _sideAppliedLeftShiftPx = 0;
            }
        }

        /// <summary>Back from Settings to the widget itself.</summary>
        public void LeaveSettings()
        {
            if (_settingsOpen) ToggleSettingsView();
        }

        public void ToggleSettingsView()
        {
            var setView = _instance.EnsureSettingsView();
            if (setView == null) return;
            _settingsOpen = !_settingsOpen;
            if (_settingsOpen)
            {
                // Locked-height invariant: preserve current height while inside Settings
                if (double.IsNaN(_mainCardBorder.Height) && _mainCardBorder.ActualHeight >= MinCardHeight)
                {
                    _mainCardBorder.Height = _mainCardBorder.ActualHeight;
                }
                UiHelpers.DetachFromParent(setView);
                _settingsScroller.Content = setView;
                _bodyHost.Visibility = Visibility.Collapsed;
                _settingsScroller.Visibility = Visibility.Visible;
            }
            else
            {
                _settingsScroller.Visibility = Visibility.Collapsed;
                _bodyHost.Visibility = Visibility.Visible;
                if (!_entry.PopoutHeightDip.HasValue)
                {
                    _mainCardBorder.Height = double.NaN;
                }
            }
        }

        public void ShowToast(string message, string? actionLabel = null, Action? actionCallback = null, int durationMs = 2300)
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

        public void DockBack()
        {
            PersistBoundsNow();
            Close();
        }

        public void CloseWithoutDocking()
        {
            PersistBoundsNow();
            _suppressDockOnClose = true;
            try { Close(); } catch { }
        }

        public void PersistBoundsNow() => PersistBounds();

        private void RestorePosition()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            var mi = _entry.HasPopoutPosition
                ? UiHelpers.GetMonitorInfoForPoint(_entry.PopoutLeftPx, _entry.PopoutTopPx)
                : UiHelpers.GetMonitorInfoForWindow(this);

            var dpi = UiHelpers.GetWindowDpi(this);
            int curW = (int)Math.Round((_mainCardBorder.Width + ShadowPad * 2) * _uiScale * dpi.DpiScaleX);
            int curH = (int)Math.Round(((double.IsNaN(_mainCardBorder.Height) ? 420.0 : _mainCardBorder.Height) + ShadowPad * 2) * _uiScale * dpi.DpiScaleY);
            if (hwnd != IntPtr.Zero && UiHelpers.GetWindowRect(hwnd, out var curRect) && curRect.Width > 80 && curRect.Height > 80)
            {
                curW = curRect.Width;
                curH = curRect.Height;
            }

            int x, y;
            if (_entry.HasPopoutPosition)
            {
                int minX = mi.rcWork.Left - 80;
                int maxX = Math.Max(minX, mi.rcWork.Right - 140);
                int minY = mi.rcWork.Top - 24;
                int maxY = Math.Max(minY, mi.rcWork.Bottom - 100);
                x = Math.Clamp(_entry.PopoutLeftPx, minX, maxX);
                y = Math.Clamp(_entry.PopoutTopPx, minY, maxY);
            }
            else
            {
                x = Math.Max(mi.rcWork.Left + 24, mi.rcWork.Right - curW - 72);
                y = Math.Max(mi.rcWork.Top + 24, mi.rcWork.Top + (mi.rcWork.Height - curH) / 3);
            }

            if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
            {
                Left = x / dpi.DpiScaleX;
                Top = y / dpi.DpiScaleY;
            }
            UiHelpers.MoveWindowAtomicPx(this, x, y);
        }

        private void PersistBounds()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero && UiHelpers.GetWindowRect(hwnd, out var r))
                {
                    int x = r.Left;
                    if (_sideDrawerOpen && _sideDrawerOnLeft && _sideAppliedLeftShiftPx > 0)
                    {
                        x += _sideAppliedLeftShiftPx;
                    }
                    _entry.PopoutLeftPx = x;
                    _entry.PopoutTopPx = r.Top;
                    _entry.HasPopoutPosition = true;
                }
                _onSettingsChanged();
            }
            catch { }
        }

        private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            // Don't start drag on buttons or pills
            if (e.OriginalSource is DependencyObject dep)
            {
                DependencyObject? cur = dep;
                while (cur != null && cur != sender)
                {
                    if (cur is Button || cur == _pillBorder) return;
                    cur = VisualTreeHelper.GetParent(cur);
                }
            }

            try { DragMove(); } catch { }
            PersistBounds();
            e.Handled = true;
        }

        private void OnHeaderMouseMove(object sender, MouseEventArgs e) { }

        private void OnHeaderMouseUp(object sender, MouseButtonEventArgs e) { }
    }
}
