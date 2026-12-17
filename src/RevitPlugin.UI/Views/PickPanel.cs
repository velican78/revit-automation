using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace RevitPlugin.UI.Views
{
    /// <summary>
    /// Панель с крупными кнопками «Готово» и «Отмена», которая показывается поверх Revit, пока пользователь выбирает элементы на модели.
    /// Панель не забирает фокус у Revit: кнопки отправляют ему Enter (завершить выбор) и Esc (отмена).
    /// ПРАВИЛО ПРОЕКТА: любой выбор элементов на модели в плагине должен идти через эту панель (см. ElementPicker).
    /// </summary>
    public sealed class PickPanel : Window, IDisposable
    {
        private const int GwlExStyle = -20;
        private const int WsExNoActivate = 0x08000000;
        private const int WsExToolWindow = 0x00000080;
        private const byte VkReturn = 0x0D;
        private const byte VkEscape = 0x1B;
        private const uint KeyEventKeyUp = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect32 { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int newLong);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extraInfo);

        private readonly IntPtr _revit;

        private PickPanel(IntPtr revitHandle, string title, string hint, bool multiple)
        {
            _revit = revitHandle;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            Background = Brushes.White;

            var finish = MakeButton("✓", multiple ? "Завершить (Enter)" : "", Brushes.LightGreen);
            var cancel = MakeButton("✕", "Отмена (Esc)", Brushes.LightCoral);
            finish.Click += (s, e) => PressKey(VkReturn);
            cancel.Click += (s, e) => PressKey(VkEscape);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            if (multiple) buttons.Children.Add(finish);
            buttons.Children.Add(cancel);

            var titleText = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold };
            var hintText = new TextBlock { Text = hint, FontSize = 12, Foreground = Brushes.DimGray, MaxWidth = 330, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            var multipleText = new TextBlock { Text = multiple ? "☑ Можно выбрать несколько" : "Достаточно одного клика", FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };

            var stack = new StackPanel { Margin = new Thickness(12) };
            stack.Children.Add(titleText);
            stack.Children.Add(hintText);
            stack.Children.Add(multipleText);
            stack.Children.Add(buttons);

            Content = new Border { BorderBrush = Brushes.SteelBlue, BorderThickness = new Thickness(2), Child = stack };

            Loaded += (s, e) => PlaceUnderRibbon();
        }

        /// <summary>Показывает панель и возвращает её; Dispose закрывает. Использовать в блоке using вокруг PickObject(s).</summary>
        public static PickPanel Open(IntPtr revitHandle, string title, string hint, bool multiple)
        {
            var panel = new PickPanel(revitHandle, title, hint, multiple);
            new WindowInteropHelper(panel).Owner = revitHandle;
            panel.Show();
            return panel;
        }

        public void Dispose()
        {
            try { Close(); } catch (InvalidOperationException) { }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // не забирать фокус у Revit при клике по кнопкам, иначе Enter/Esc уйдут не туда
            IntPtr handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle) | WsExNoActivate | WsExToolWindow);
        }

        private static Button MakeButton(string glyph, string caption, Brush background)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = glyph, FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center });
            if (caption.Length > 0) content.Children.Add(new TextBlock { Text = caption, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
            return new Button { Content = content, Background = background, MinWidth = 120, Height = 72, Margin = new Thickness(0, 0, 8, 0) };
        }

        private void PressKey(byte key)
        {
            SetForegroundWindow(_revit);
            keybd_event(key, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, KeyEventKeyUp, UIntPtr.Zero);
        }

        /// <summary>Ставит панель в левый верхний угол окна Revit, под вкладками ленты.</summary>
        private void PlaceUnderRibbon()
        {
            if (!GetWindowRect(_revit, out Rect32 rect)) return;

            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            Left = (rect.Left + 20) / dpi.DpiScaleX;
            Top = (rect.Top + 70) / dpi.DpiScaleY;
        }
    }
}
