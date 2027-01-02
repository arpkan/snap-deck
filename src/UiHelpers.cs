using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PopDeck
{
    public static class UiHelpers
    {
        #region Win32 Monitor & Atomic Positioning

        public const uint SwpNoSize = 0x0001;
        public const uint SwpNoMove = 0x0002;
        public const uint SwpNoZOrder = 0x0004;
        public const uint SwpNoActivate = 0x0010;
        public const uint MonitorDefaultToNearest = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        public static MONITORINFOEX GetMonitorInfoForWindow(Window window)
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            IntPtr hMon = hwnd != IntPtr.Zero
                ? MonitorFromWindow(hwnd, MonitorDefaultToNearest)
                : MonitorFromPoint(new POINT { X = 0, Y = 0 }, MonitorDefaultToNearest);

            if (!GetMonitorInfo(hMon, ref mi))
            {
                mi.rcWork = new RECT { Left = 0, Top = 0, Right = (int)SystemParameters.WorkArea.Width, Bottom = (int)SystemParameters.WorkArea.Height };
                mi.rcMonitor = mi.rcWork;
                mi.szDevice = "PRIMARY";
            }
            return mi;
        }

        public static MONITORINFOEX GetMonitorInfoForPoint(int x, int y)
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            IntPtr hMon = MonitorFromPoint(new POINT { X = x, Y = y }, MonitorDefaultToNearest);
            if (!GetMonitorInfo(hMon, ref mi))
            {
                mi.rcWork = new RECT { Left = 0, Top = 0, Right = (int)SystemParameters.WorkArea.Width, Bottom = (int)SystemParameters.WorkArea.Height };
                mi.rcMonitor = mi.rcWork;
                mi.szDevice = "PRIMARY";
            }
            return mi;
        }

        public static string GetMonitorKey(Window window)
        {
            var mi = GetMonitorInfoForWindow(window);
            return string.IsNullOrWhiteSpace(mi.szDevice) ? "PRIMARY" : mi.szDevice.Trim();
        }

        public static DpiScale GetWindowDpi(Window window)
        {
            try
            {
                return VisualTreeHelper.GetDpi(window);
            }
            catch
            {
                return new DpiScale(1.0, 1.0);
            }
        }

        public static void MoveWindowAtomicPx(Window window, int xPx, int yPx)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, IntPtr.Zero, xPx, yPx, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
        }

        public static void SetWindowBoundsAtomicPx(Window window, int xPx, int yPx, int wPx, int hPx)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, IntPtr.Zero, xPx, yPx, wPx, hPx, SwpNoZOrder | SwpNoActivate);
        }

        #endregion

        #region Safe WPF Re-Parenting

        /// <summary>
        /// Safely detaches a live module FrameworkElement from its current logical host
        /// (ContentControl, Decorator, or Panel) before attaching it to a new host window or card.
        /// </summary>
        public static void DetachFromParent(FrameworkElement? element)
        {
            if (element == null) return;
            DependencyObject? parent = element.Parent ?? LogicalTreeHelper.GetParent(element);
            if (parent == null) return;

            if (parent is ContentControl cc && ReferenceEquals(cc.Content, element))
            {
                cc.Content = null;
            }
            else if (parent is ContentPresenter cp && ReferenceEquals(cp.Content, element))
            {
                cp.Content = null;
            }
            else if (parent is Decorator dec && ReferenceEquals(dec.Child, element))
            {
                dec.Child = null;
            }
            else if (parent is Panel panel)
            {
                panel.Children.Remove(element);
            }
        }

        #endregion

        #region Embedded Assets & Fluent Controls

        public static BitmapImage? LoadEmbeddedPng(string resourceName)
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
                if (stream == null) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private static Style CreateFocusVisualStyle(double cornerRadius = 8)
        {
            var s = new Style();
            var tpl = new ControlTemplate();
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(2));
            bd.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension("BrushFocusRing"));
            bd.SetValue(FrameworkElement.MarginProperty, new Thickness(-1));
            tpl.VisualTree = bd;
            s.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return s;
        }

        public static Button CreateFluentIconButton(object content, string tooltip, double size = 32, double cornerRadius = 8)
        {
            var btn = new Button
            {
                Content = content,
                Width = size,
                Height = size,
                ToolTip = tooltip,
                Cursor = Cursors.Hand,
                Focusable = true,
                FocusVisualStyle = CreateFocusVisualStyle(cornerRadius),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0)
            };
            btn.SetResourceReference(Control.ForegroundProperty, "BrushTextSecondary");
            btn.Template = CreateRoundedButtonTemplate(cornerRadius);
            return btn;
        }

        public static Button CreateFluentPillButton(string text, bool isPrimary = false, double height = 28, double fontSize = 11.5)
        {
            var btn = new Button
            {
                Content = text,
                Height = height,
                Padding = new Thickness(11, 0, 11, 0),
                FontSize = fontSize,
                FontWeight = isPrimary ? FontWeights.SemiBold : FontWeights.Medium,
                Cursor = Cursors.Hand,
                Focusable = true,
                FocusVisualStyle = CreateFocusVisualStyle(7),
                BorderThickness = new Thickness(1)
            };

            if (isPrimary)
            {
                btn.SetResourceReference(Control.BackgroundProperty, "BrushAccent");
                btn.SetResourceReference(Control.ForegroundProperty, "BrushAccentFg");
                btn.SetResourceReference(Control.BorderBrushProperty, "BrushAccent");
            }
            else
            {
                btn.SetResourceReference(Control.BackgroundProperty, "BrushControlBg");
                btn.SetResourceReference(Control.ForegroundProperty, "BrushTextPrimary");
                btn.SetResourceReference(Control.BorderBrushProperty, "BrushControlBorder");
            }

            btn.Template = CreatePillButtonTemplate(7);
            return btn;
        }

        public static ControlTemplate CreateRoundedButtonTemplate(double cornerRadius)
        {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "Bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var hover = new FrameworkElementFactory(typeof(Border));
            hover.Name = "HoverLayer";
            hover.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            hover.SetValue(Border.BackgroundProperty, Brushes.Transparent);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            hover.AppendChild(cp);
            bd.AppendChild(hover);
            tpl.VisualTree = bd;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BrushHoverOverlay"), "HoverLayer"));
            tpl.Triggers.Add(hoverTrigger);

            var pressTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BrushPressOverlay"), "HoverLayer"));
            tpl.Triggers.Add(pressTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            tpl.Triggers.Add(disabledTrigger);

            return tpl;
        }

        public static ControlTemplate CreatePillButtonTemplate(double cornerRadius)
        {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "Bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var hover = new FrameworkElementFactory(typeof(Border));
            hover.Name = "HoverLayer";
            hover.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
            hover.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            hover.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            hover.AppendChild(cp);
            bd.AppendChild(hover);
            tpl.VisualTree = bd;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BrushHoverOverlay"), "HoverLayer"));
            tpl.Triggers.Add(hoverTrigger);

            var pressTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BrushPressOverlay"), "HoverLayer"));
            tpl.Triggers.Add(pressTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            tpl.Triggers.Add(disabledTrigger);

            return tpl;
        }

        public static CheckBox CreateFluentToggleSwitch(bool initialValue, Action<bool> onChanged)
        {
            var cb = new CheckBox
            {
                IsChecked = initialValue,
                Cursor = Cursors.Hand,
                Focusable = true,
                FocusVisualStyle = CreateFocusVisualStyle(10),
                VerticalAlignment = VerticalAlignment.Center
            };

            var tpl = new ControlTemplate(typeof(CheckBox));
            var track = new FrameworkElementFactory(typeof(Border));
            track.Name = "Track";
            track.SetValue(FrameworkElement.WidthProperty, 36.0);
            track.SetValue(FrameworkElement.HeightProperty, 19.0);
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(9.5));
            track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            track.SetValue(Border.BackgroundProperty, new DynamicResourceExtension("BrushSwitchTrackOff"));
            track.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension("BrushSwitchBorderOff"));

            var knob = new FrameworkElementFactory(typeof(Ellipse));
            knob.Name = "Knob";
            knob.SetValue(FrameworkElement.WidthProperty, 13.0);
            knob.SetValue(FrameworkElement.HeightProperty, 13.0);
            knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            knob.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            knob.SetValue(FrameworkElement.MarginProperty, new Thickness(2.5, 0, 0, 0));
            knob.SetValue(Shape.FillProperty, new DynamicResourceExtension("BrushSwitchKnobOff"));

            track.AppendChild(knob);
            tpl.VisualTree = track;

            var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BrushAccent"), "Track"));
            checkedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("BrushAccent"), "Track"));
            checkedTrigger.Setters.Add(new Setter(Shape.FillProperty, new DynamicResourceExtension("BrushAccentFg"), "Knob"));
            checkedTrigger.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "Knob"));
            checkedTrigger.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 2.5, 0), "Knob"));
            tpl.Triggers.Add(checkedTrigger);

            cb.Template = tpl;
            cb.Checked += (_, _) => onChanged(true);
            cb.Unchecked += (_, _) => onChanged(false);
            return cb;
        }

        public static Style CreateSlimScrollBarStyle()
        {
            const string xaml = @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='ScrollBar'>
  <Setter Property='Width' Value='8'/>
  <Setter Property='MinWidth' Value='8'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='ThumbBd' CornerRadius='3.5' Margin='1,2,1,2'
                            Background='{DynamicResource BrushScrollThumb}'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='ThumbBd' Property='Background' Value='{DynamicResource BrushScrollThumbHover}'/>
                      </Trigger>
                      <Trigger Property='IsDragging' Value='True'>
                        <Setter TargetName='ThumbBd' Property='Background' Value='{DynamicResource BrushScrollThumbDrag}'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
  <Style.Triggers>
    <Trigger Property='Orientation' Value='Horizontal'>
      <Setter Property='Width' Value='Auto'/>
      <Setter Property='MinWidth' Value='0'/>
      <Setter Property='Height' Value='8'/>
      <Setter Property='MinHeight' Value='8'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='ScrollBar'>
            <Grid Background='Transparent'>
              <Track x:Name='PART_Track' IsDirectionReversed='False'>
                <Track.Thumb>
                  <Thumb>
                    <Thumb.Template>
                      <ControlTemplate TargetType='Thumb'>
                        <Border x:Name='ThumbBd' CornerRadius='3.5' Margin='2,1,2,1'
                                Background='{DynamicResource BrushScrollThumb}'/>
                        <ControlTemplate.Triggers>
                          <Trigger Property='IsMouseOver' Value='True'>
                            <Setter TargetName='ThumbBd' Property='Background' Value='{DynamicResource BrushScrollThumbHover}'/>
                          </Trigger>
                          <Trigger Property='IsDragging' Value='True'>
                            <Setter TargetName='ThumbBd' Property='Background' Value='{DynamicResource BrushScrollThumbDrag}'/>
                          </Trigger>
                        </ControlTemplate.Triggers>
                      </ControlTemplate>
                    </Thumb.Template>
                  </Thumb>
                </Track.Thumb>
              </Track>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Trigger>
  </Style.Triggers>
</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        /// <summary>
        /// Registers the slim Fluent ScrollBar style globally on both the host Window and
        /// Application.Current.Resources so every ScrollViewer inside PopDeck and every
        /// dynamically hosted *.PopDeck.dll (AudioRoute, CamTune, CalQuick, TimePulse) uses
        /// the exact matching Dark/Light themed scrollbar instead of the classic Windows bar.
        /// </summary>
        public static void ApplyGlobalSlimScrollBarStyle(Window window)
        {
            var style = CreateSlimScrollBarStyle();
            window.Resources[typeof(ScrollBar)] = style;
            if (Application.Current != null)
            {
                Application.Current.Resources[typeof(ScrollBar)] = style;
            }
        }

        /// <summary>Invisible resize edge that shows a thin accent line while hovered or dragged.</summary>
        public static ControlTemplate CreateResizeEdgeTemplate(bool vertical)
        {
            var line = new FrameworkElementFactory(typeof(Border)) { Name = "Line" };
            line.SetValue(vertical ? FrameworkElement.WidthProperty : FrameworkElement.HeightProperty, 2.0);
            line.SetValue(Border.CornerRadiusProperty, new CornerRadius(1));
            line.SetValue(FrameworkElement.MarginProperty, vertical ? new Thickness(0, 12, 0, 20) : new Thickness(20, 0, 20, 0));
            line.SetValue(UIElement.OpacityProperty, 0.0);
            line.SetResourceReference(Border.BackgroundProperty, "BrushAccent");
            return CreateHoverThumbTemplate(line, 0.8);
        }

        /// <summary>Diagonal corner grip, shown in whichever bottom corner is away from the rail.</summary>
        public static ControlTemplate CreateResizeCornerTemplate(bool bottomLeft)
        {
            var lines = new FrameworkElementFactory(typeof(Path)) { Name = "Line" };
            lines.SetValue(Path.DataProperty, Geometry.Parse(bottomLeft ? "M6,4 L20,18 M6,11 L13,18" : "M18,4 L4,18 M18,11 L11,18"));
            lines.SetValue(Shape.StrokeThicknessProperty, 2.0);
            lines.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
            lines.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
            lines.SetValue(UIElement.OpacityProperty, 0.8);
            lines.SetResourceReference(Shape.StrokeProperty, "BrushAccent");
            return CreateHoverThumbTemplate(lines, 1.0);
        }

        private static ControlTemplate CreateHoverThumbTemplate(FrameworkElementFactory mark, double activeOpacity)
        {
            var root = new FrameworkElementFactory(typeof(Grid));
            root.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            root.AppendChild(mark);
            var template = new ControlTemplate(typeof(Thumb)) { VisualTree = root };
            foreach (var prop in new[] { UIElement.IsMouseOverProperty, Thumb.IsDraggingProperty })
            {
                var trigger = new Trigger { Property = prop, Value = true };
                trigger.Setters.Add(new Setter(UIElement.OpacityProperty, activeOpacity, "Line"));
                template.Triggers.Add(trigger);
            }
            return template;
        }

        public static ScrollViewer CreateSlimScrollViewer()
        {
            var sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false,
                PanningMode = PanningMode.VerticalOnly
            };
            sv.Resources.Add(typeof(ScrollBar), CreateSlimScrollBarStyle());
            return sv;
        }

        #endregion

        #region Crisp Fluent Vector Icons

        public static Path CreateVectorIcon(string geometryData, double size = 15, double strokeThickness = 1.5, bool filled = false)
        {
            var p = new Path
            {
                Data = Geometry.Parse(geometryData),
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                SnapsToDevicePixels = false
            };

            if (filled)
            {
                p.SetResourceReference(Shape.FillProperty, "BrushTextPrimary");
            }
            else
            {
                p.StrokeThickness = strokeThickness;
                p.SetResourceReference(Shape.StrokeProperty, "BrushTextPrimary");
            }
            return p;
        }

        /// <summary>Smooth 8-tooth Fluent Settings gear matching AudioRoute, CamTune, CalQuick & TimePulse (Spec §2.1).</summary>
        public static UIElement CreateGearIcon(double size = 15)
        {
            var p = new Path
            {
                Data = Geometry.Parse("M12,8.8 A3.2,3.2 0 1,0 12,15.2 A3.2,3.2 0 1,0 12,8.8 Z M19.4,15 a1.65,1.65 0 0,0 .33,1.82 l.06,.06 a2,2 0 1,1 -2.83,2.83 l-.06,-.06 a1.65,1.65 0 0,0 -1.82,-.33 a1.65,1.65 0 0,0 -1,1.51 V21 a2,2 0 1,1 -4,0 v-.09 A1.65,1.65 0 0,0 9,19.4 a1.65,1.65 0 0,0 -1.82,.33 l-.06,.06 a2,2 0 1,1 -2.83,-2.83 l.06,-.06 a1.65,1.65 0 0,0 .33,-1.82 a1.65,1.65 0 0,0 -1.51,-1 H3 a2,2 0 1,1 0,-4 h.09 A1.65,1.65 0 0,0 4.6,9 a1.65,1.65 0 0,0 -.33,-1.82 l-.06,-.06 a2,2 0 1,1 2.83,-2.83 l.06,.06 a1.65,1.65 0 0,0 1.82,.33 h.01 a1.65,1.65 0 0,0 1,-1.51 V3 a2,2 0 1,1 4,0 v.09 a1.65,1.65 0 0,0 1,1.51 h.01 a1.65,1.65 0 0,0 1.82,-.33 l.06,-.06 a2,2 0 1,1 2.83,2.83 l-.06,.06 a1.65,1.65 0 0,0 -.33,1.82 v.01 a1.65,1.65 0 0,0 1.51,1 H21 a2,2 0 1,1 0,4 h-.09 a1.65,1.65 0 0,0 -1.51,1 Z"),
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.55,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreatePinIcon(bool pinned, double size = 14)
        {
            var p = new Path
            {
                Data = Geometry.Parse("M 9,2 L 14,7 L 12.2,8.8 L 11.3,8.1 L 8.2,11.2 L 8.6,13.2 L 7.4,14.4 L 5.1,12.1 L 2,15.2 L 0.8,14 L 3.9,10.9 L 1.6,8.6 L 2.8,7.4 L 4.8,7.8 L 7.9,4.7 L 7.2,3.8 Z"),
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.25,
                StrokeLineJoin = PenLineJoin.Round
            };
            if (pinned)
            {
                p.SetResourceReference(Shape.FillProperty, "BrushAccent");
                p.SetResourceReference(Shape.StrokeProperty, "BrushAccent");
            }
            else
            {
                p.Fill = Brushes.Transparent;
                p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            }
            return p;
        }

        public static Path CreateHideIcon(double size = 13)
        {
            var p = CreateVectorIcon("M 2,8 L 14,8", size, 1.6);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreateCloseIcon(double size = 12)
        {
            var p = CreateVectorIcon("M 3,3 L 13,13 M 13,3 L 3,13", size, 1.6);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreatePopoutIcon(double size = 13)
        {
            var p = CreateVectorIcon("M 9,2 L 14,2 L 14,7 M 14,2 L 7,9 M 12,10 L 12,13.5 A 0.5,0.5 0 0 1 11.5,14 L 2.5,14 A 0.5,0.5 0 0 1 2,13.5 L 2,4.5 A 0.5,0.5 0 0 1 2.5,4 L 6,4", size, 1.45);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreateDockBackIcon(double size = 13)
        {
            var p = CreateVectorIcon("M 7,14 L 2,14 L 2,9 M 2,14 L 9,7 M 4,6 L 4,2.5 A 0.5,0.5 0 0 1 4.5,2 L 13.5,2 A 0.5,0.5 0 0 1 14,2.5 L 14,11.5 A 0.5,0.5 0 0 1 13.5,12 L 10,12", size, 1.45);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreateSideDrawerIcon(double size = 14)
        {
            var p = CreateVectorIcon("M 2,3 L 14,3 A 1,1 0 0 1 15,4 L 15,12 A 1,1 0 0 1 14,13 L 2,13 A 1,1 0 0 1 1,12 L 1,4 A 1,1 0 0 1 2,3 Z M 6,3 L 6,13", size, 1.4);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreateAllGridIcon(double size = 15)
        {
            var p = CreateVectorIcon("M 2,2 L 6.5,2 L 6.5,6.5 L 2,6.5 Z M 9.5,2 L 14,2 L 14,6.5 L 9.5,6.5 Z M 2,9.5 L 6.5,9.5 L 6.5,14 L 2,14 Z M 9.5,9.5 L 14,9.5 L 14,14 L 9.5,14 Z", size, 1.4);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextPrimary");
            return p;
        }

        public static Path CreateBookmarkIcon(double size = 13)
        {
            var p = CreateVectorIcon("M 3,1.5 L 13,1.5 L 13,14.5 L 8,10.5 L 3,14.5 Z", size, 1.4);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        /// <summary>A small board outline divided into 1, 2 or 3 columns.</summary>
        public static Path CreateColumnsIcon(int columns, double size = 13)
        {
            string dividers = columns switch { 2 => " M 8,2.5 L 8,13.5", 3 => " M 5.9,2.5 L 5.9,13.5 M 10.1,2.5 L 10.1,13.5", _ => "" };
            var p = CreateVectorIcon("M 1.5,2.5 L 14.5,2.5 L 14.5,13.5 L 1.5,13.5 Z" + dividers, size, 1.3);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreateChevronIcon(bool up, double size = 10)
        {
            var p = CreateVectorIcon(up ? "M 2,10.5 L 8,5 L 14,10.5" : "M 2,5 L 8,10.5 L 14,5", size, 1.6);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreateFolderIcon(double size = 13)
        {
            var p = CreateVectorIcon("M 1.5,3 L 6,3 L 7.5,5 L 14.5,5 L 14.5,13 L 1.5,13 Z", size, 1.4);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static Path CreatePlusIcon(double size = 14)
        {
            var p = CreateVectorIcon("M 8,2.5 L 8,13.5 M 2.5,8 L 13.5,8", size, 1.65);
            p.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            return p;
        }

        public static UIElement CreateModuleIconVisual(LoadedModuleInstance mod, double size = 20)
        {
            ImageSource? img = null;
            try { img = mod.Module?.GetIcon(); } catch { }
            if (img != null)
            {
                return new Image
                {
                    Source = img,
                    Width = size,
                    Height = size,
                    Stretch = Stretch.Uniform,
                    SnapsToDevicePixels = true
                };
            }
            return CreateModuleMonogram(mod.DisplayName, mod.AccentColorHex, size);
        }

        public static UIElement CreateModuleMonogram(string displayName, string accentHex, double size = 20)
        {
            string trimmed = (displayName ?? "?").Trim();
            string code;
            if (trimmed.Length <= 2)
            {
                code = trimmed.ToUpperInvariant();
            }
            else
            {
                // Extract CamelCase / word initials (e.g. AudioRoute -> AR, CamTune -> CT, CalQuick -> CQ, TimePulse -> TP)
                var uppers = new System.Text.StringBuilder();
                uppers.Append(char.ToUpperInvariant(trimmed[0]));
                for (int i = 1; i < trimmed.Length && uppers.Length < 2; i++)
                {
                    if (char.IsUpper(trimmed[i]) || (trimmed[i - 1] == ' ' && char.IsLetterOrDigit(trimmed[i])))
                        uppers.Append(char.ToUpperInvariant(trimmed[i]));
                }
                code = uppers.Length >= 2 ? uppers.ToString() : trimmed.Substring(0, 2).ToUpperInvariant();
            }

            var bg = ThemePalette.BrushFromHex(accentHex, 48);
            var border = ThemePalette.BrushFromHex(accentHex, 190);
            var fg = ThemePalette.BrushFromHex(accentHex, 255);

            return new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(Math.Max(5, size * 0.28)),
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = code,
                    FontSize = Math.Max(8.5, size * 0.42),
                    FontWeight = FontWeights.Bold,
                    Foreground = fg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        #endregion
    }

    /// <summary>
    /// Holds an app's side panel inside a card on the board. Live video keeps a 16:9 shape at any card width;
    /// a list takes the height it needs, up to a limit, and scrolls beyond that.
    /// </summary>
    internal sealed class SidePanelHost : Decorator
    {
        public const double MinVideoHeight = 150.0;
        public const double MinListHeight = 120.0;
        public const double MaxListHeight = 400.0;

        private readonly bool _isVideo;

        public SidePanelHost(bool isVideo)
        {
            _isVideo = isVideo;
            ClipToBounds = true;
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsFinite(available.Width) ? available.Width : 300.0;
            double height = _isVideo ? Math.Max(MinVideoHeight, Math.Round(width * 9.0 / 16.0)) : MaxListHeight;
            Child?.Measure(new Size(width, height));
            if (!_isVideo) height = Math.Clamp(Child?.DesiredSize.Height ?? 0, MinListHeight, MaxListHeight);
            return new Size(width, height);
        }

        /// <summary>A panel that has nothing left to scroll passes the wheel on, so the board keeps scrolling.</summary>
        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            base.OnPreviewMouseWheel(e);
            if (e.Handled) return;
            for (var el = e.OriginalSource as DependencyObject; el != null && !ReferenceEquals(el, this);
                 el = el is Visual ? VisualTreeHelper.GetParent(el) : LogicalTreeHelper.GetParent(el))
            {
                if (el is ScrollViewer sv && (e.Delta > 0 ? sv.VerticalOffset > 0.5 : sv.VerticalOffset < sv.ScrollableHeight - 0.5))
                    return;
            }
            e.Handled = true;
            (VisualTreeHelper.GetParent(this) as UIElement)?.RaiseEvent(
                new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = this });
        }
    }
}
