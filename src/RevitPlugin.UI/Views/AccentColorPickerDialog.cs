using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    public sealed class AccentColorPickerDialog : Window
    {
        private readonly Canvas _saturationValue = new Canvas { Width = 260, Height = 176, ClipToBounds = true };
        private readonly Slider _hue = new Slider { Minimum = 0, Maximum = 360, Value = 210, TickFrequency = 30, IsSnapToTickEnabled = false };
        private readonly TextBox _hex = new TextBox { Width = 92, MaxLength = 7, Text = "#2463A6" };
        private readonly Ellipse _marker = new Ellipse { Width = 14, Height = 14, StrokeThickness = 2, IsHitTestVisible = false };
        private readonly Border _preview;
        private Color _selected = Color.FromRgb(36, 99, 166);
        private double _saturation = 0.78;
        private double _value = 0.65;
        private bool _updatingHex;

        public Color SelectedColor { get; private set; }

        public AccentColorPickerDialog(Color initialColor)
        {
            _selected = initialColor;
            SelectedColor = initialColor;
            Title = "Выбор акцентного цвета";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var root = new StackPanel { Margin = new Thickness(18), Width = 320 };
            root.Children.Add(new TextBlock
            {
                Text = "Цветовой спектр",
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 10)
            });

            BuildSaturationValueCanvas();
            root.Children.Add(_saturationValue);
            _hue.Margin = new Thickness(0, 10, 0, 8);
            _hue.Background = CreateHueBrush();
            root.Children.Add(_hue);

            var colorRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            colorRow.Children.Add(new TextBlock { Text = "HEX", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            colorRow.Children.Add(_hex);
            _preview = new Border
            {
                Width = 54,
                Height = 26,
                Margin = new Thickness(10, 0, 0, 0),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5)
            };
            _preview.SetResourceReference(Border.BorderBrushProperty, "PluginBorderBrush");
            colorRow.Children.Add(_preview);
            root.Children.Add(colorRow);

            root.Children.Add(new TextBlock
            {
                Text = "Готовые цвета",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 14, 0, 6)
            });
            var palette = new WrapPanel { ItemWidth = 28, ItemHeight = 26 };
            AddPaletteColors(palette);
            root.Children.Add(palette);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            var cancel = new Button { Content = "Отмена", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            var apply = new Button { Content = "Применить", IsDefault = true };
            cancel.Click += (s, e) => { DialogResult = false; };
            apply.Click += (s, e) => ApplyHex();
            buttons.Children.Add(cancel);
            buttons.Children.Add(apply);
            root.Children.Add(buttons);

            Content = root;
            ThemeManager.Register(this);
            _preview.Background = new SolidColorBrush(_selected);
            _hue.Value = HueFromColor(_selected);
            ColorToHsv(_selected, out _saturation, out _value);
            UpdateFromColor(_selected, false);

            _hue.ValueChanged += (s, e) => UpdateFromHsv();
            _hex.TextChanged += (s, e) => { if (!_updatingHex) UpdatePreviewFromHex(); };
            _saturationValue.MouseLeftButtonDown += (s, e) => PickSaturationValue(e);
            _saturationValue.MouseMove += (s, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed) PickSaturationValue(e);
            };
            _saturationValue.MouseLeftButtonUp += (s, e) => _saturationValue.ReleaseMouseCapture();
            _saturationValue.SizeChanged += (s, e) => PositionMarker();
            UpdateFromHsv();
        }

        private void BuildSaturationValueCanvas()
        {
            _saturationValue.Children.Add(new Rectangle
            {
                Width = 260,
                Height = 176,
                Fill = new SolidColorBrush(HsvToColor(_hue.Value, 1, 1))
            });
            _saturationValue.Children.Add(new Rectangle
            {
                Width = 260,
                Height = 176,
                Fill = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Colors.White, 0),
                        new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
                    }, new Point(0, 0.5), new Point(1, 0.5))
            });
            _saturationValue.Children.Add(new Rectangle
            {
                Width = 260,
                Height = 176,
                Fill = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(0, 0, 0, 0), 0),
                        new GradientStop(Colors.Black, 1)
                    }, new Point(0.5, 0), new Point(0.5, 1))
            });
            _marker.Stroke = Brushes.White;
            _marker.Fill = Brushes.Transparent;
            _saturationValue.Children.Add(_marker);
        }

        private static LinearGradientBrush CreateHueBrush()
        {
            var stops = new GradientStopCollection();
            for (int i = 0; i <= 6; i++)
                stops.Add(new GradientStop(HsvToColor(i * 60, 1, 1), i / 6.0));
            return new LinearGradientBrush(stops, new Point(0, 0.5), new Point(1, 0.5));
        }

        private void PickSaturationValue(MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && !_saturationValue.IsMouseCaptured)
                _saturationValue.CaptureMouse();
            Point point = e.GetPosition(_saturationValue);
            _saturation = Clamp(point.X / _saturationValue.ActualWidth, 0, 1);
            _value = 1 - Clamp(point.Y / _saturationValue.ActualHeight, 0, 1);
            UpdateFromHsv();
        }

        private void UpdateFromHsv()
        {
            if (_saturationValue.Children.Count > 0 && _saturationValue.Children[0] is Rectangle hueLayer)
                hueLayer.Fill = new SolidColorBrush(HsvToColor(_hue.Value, 1, 1));
            UpdateFromColor(HsvToColor(_hue.Value, _saturation, _value), true);
            PositionMarker();
        }

        private void UpdateFromColor(Color color, bool setHex)
        {
            _selected = color;
            SelectedColor = color;
            _preview.Background = new SolidColorBrush(color);
            if (setHex)
            {
                _updatingHex = true;
                _hex.Text = ToHex(color);
                _updatingHex = false;
            }
        }

        private void UpdatePreviewFromHex()
        {
            if (TryParseHex(_hex.Text, out Color color))
            {
                _preview.Background = new SolidColorBrush(color);
                _selected = color;
            }
        }

        private void ApplyHex()
        {
            if (!TryParseHex(_hex.Text, out Color color))
            {
                MessageBox.Show(this, "Введите цвет в формате #RRGGBB.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                _hex.Focus();
                return;
            }
            SelectedColor = color;
            DialogResult = true;
        }

        private void AddPaletteColors(Panel palette)
        {
            for (int hue = 0; hue < 360; hue += 20)
            {
                AddSwatch(palette, HsvToColor(hue, 0.82, 0.95));
                AddSwatch(palette, HsvToColor(hue, 1.0, 0.72));
            }
            foreach (byte value in new byte[] { 45, 80, 120, 160, 200, 235 })
                AddSwatch(palette, Color.FromRgb(value, value, value));
        }

        private void AddSwatch(Panel palette, Color color)
        {
            var button = new Button
            {
                Width = 22,
                Height = 20,
                Margin = new Thickness(2),
                Padding = new Thickness(0),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(120, 126, 134)),
                BorderThickness = new Thickness(1),
                ToolTip = ToHex(color)
            };
            button.Click += (s, e) =>
            {
                _hue.Value = HueFromColor(color);
                ColorToHsv(color, out _saturation, out _value);
                UpdateFromColor(color, true);
                PositionMarker();
            };
            palette.Children.Add(button);
        }

        private void PositionMarker()
        {
            if (_saturationValue.ActualWidth <= 0 || _saturationValue.ActualHeight <= 0) return;
            Canvas.SetLeft(_marker, _saturation * _saturationValue.ActualWidth - _marker.Width / 2);
            Canvas.SetTop(_marker, (1 - _value) * _saturationValue.ActualHeight - _marker.Height / 2);
        }

        private static Color HsvToColor(double hue, double saturation, double value)
        {
            double chroma = value * saturation;
            double x = chroma * (1 - Math.Abs(hue / 60.0 % 2 - 1));
            double m = value - chroma;
            double r = 0, g = 0, b = 0;
            if (hue < 60) { r = chroma; g = x; }
            else if (hue < 120) { r = x; g = chroma; }
            else if (hue < 180) { g = chroma; b = x; }
            else if (hue < 240) { g = x; b = chroma; }
            else if (hue < 300) { r = x; b = chroma; }
            else { r = chroma; b = x; }
            return Color.FromRgb(ToByte((r + m) * 255), ToByte((g + m) * 255), ToByte((b + m) * 255));
        }

        private static void ColorToHsv(Color color, out double saturation, out double value)
        {
            double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            value = max;
            saturation = max == 0 ? 0 : (max - min) / max;
        }

        private static double HueFromColor(Color color)
        {
            double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;
            if (delta == 0) return 0;
            double hue = max == r ? 60 * (((g - b) / delta) % 6)
                : max == g ? 60 * ((b - r) / delta + 2)
                : 60 * ((r - g) / delta + 4);
            return hue < 0 ? hue + 360 : hue;
        }

        private static byte ToByte(double value) => (byte)Math.Round(Clamp(value, 0, 255));
        private static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
        private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        private static bool TryParseHex(string text, out Color color)
        {
            color = Colors.Transparent;
            if (text == null || text.Length != 7 || text[0] != '#') return false;
            if (!byte.TryParse(text.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)
                || !byte.TryParse(text.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)
                || !byte.TryParse(text.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
                return false;
            color = Color.FromRgb(r, g, b);
            return true;
        }
    }
}
