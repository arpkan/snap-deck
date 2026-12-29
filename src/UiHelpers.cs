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

namespace SnapDeck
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

        public static Button CreateFluentIconButton(object content, string tooltip, double size = 32, double cornerRadius = 8)
        {
            var btn = new Button
            {
                Content = content,
                Width = size,
                Height = size,
                ToolTip = tooltip,
                Cursor = Cursors.Hand,
                Focusable = false,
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
                Focusable = false,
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

        private static ControlTemplate CreatePillButtonTemplate(double cornerRadius)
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
                Focusable = false,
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
        /// Application.Current.Resources so every ScrollViewer inside SnapDeck and every
        /// dynamically hosted *.Module.dll (AudioRoute, CamTune, CalQuick, TimePulse) uses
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

        /// <summary>Smooth 8-tooth Fluent Settings gear matching AudioRoute, CamTune, CalQuick & TimePulse.</summary>
        public static UIElement CreateGearIcon(double size = 15)
        {
            var g = new Canvas { Width = 16, Height = 16 };
            var outer = new Path
            {
                Data = Geometry.Parse("M 6.9,1.2 L 9.1,1.2 L 9.5,2.9 A 5.4,5.4 0 0 1 11.1,3.6 L 12.6,2.6 L 14.1,4.1 L 13.1,5.6 A 5.4,5.4 0 0 1 13.8,7.2 L 15.5,7.6 L 15.5,9.8 L 13.8,10.2 A 5.4,5.4 0 0 1 13.1,11.8 L 14.1,13.3 L 12.6,14.8 L 11.1,13.8 A 5.4,5.4 0 0 1 9.5,14.5 L 9.1,16.2 L 6.9,16.2 L 6.5,14.5 A 5.4,5.4 0 0 1 4.9,13.8 L 3.4,14.8 L 1.9,13.3 L 2.9,11.8 A 5.4,5.4 0 0 1 2.2,10.2 L 0.5,9.8 L 0.5,7.6 L 2.2,7.2 A 5.4,5.4 0 0 1 2.9,5.6 L 1.9,4.1 L 3.4,2.6 L 4.9,3.6 A 5.4,5.4 0 0 1 6.5,2.9 Z"),
                StrokeThickness = 1.25,
                StrokeLineJoin = PenLineJoin.Round
            };
            outer.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");

            var inner = new Ellipse { Width = 4.6, Height = 4.6, StrokeThickness = 1.25 };
            inner.SetResourceReference(Shape.StrokeProperty, "BrushTextSecondary");
            Canvas.SetLeft(inner, 5.7);
            Canvas.SetTop(inner, 6.4);

            g.Children.Add(outer);
            g.Children.Add(inner);

            return new Viewbox { Width = size, Height = size, Child = g };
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
            string letter = string.IsNullOrWhiteSpace(displayName) ? "?" : displayName.Trim().Substring(0, 1).ToUpperInvariant();
            var bg = ThemePalette.BrushFromHex(accentHex, 48);
            var border = ThemePalette.BrushFromHex(accentHex, 190);
            var fg = ThemePalette.BrushFromHex(accentHex, 255);

            return new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(Math.Max(4, size * 0.28)),
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = letter,
                    FontSize = Math.Max(9.5, size * 0.54),
                    FontWeight = FontWeights.Bold,
                    Foreground = fg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        #endregion
    }
}
