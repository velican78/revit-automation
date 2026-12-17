using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace RevitPlugin.UI.Infrastructure
{
    public enum PluginThemeMode
    {
        Light,
        Dark,
        Automatic
    }

    public enum PluginAccent
    {
        Blue,
        Teal,
        Amber,
        Violet
    }

    public enum PluginVisualStyle
    {
        Technical,
        Industrial,
        Minimal
    }

    public sealed class PluginThemeSettings
    {
        public PluginThemeMode Mode { get; set; } = PluginThemeMode.Automatic;
        public PluginAccent Accent { get; set; } = PluginAccent.Blue;
        public PluginVisualStyle VisualStyle { get; set; } = PluginVisualStyle.Technical;
        public PluginLanguage Language { get; set; } = PluginLanguage.Russian;
        public string? CustomAccentHex { get; set; }
    }

    public static class ThemeManager
    {
        private static readonly List<WeakReference<Window>> Windows = new List<WeakReference<Window>>();
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TY_Extensions", "theme-settings.txt");

        public static PluginThemeSettings Settings { get; private set; } = Load();

        public static void Register(Window window)
        {
            Windows.RemoveAll(reference => !reference.TryGetTarget(out _));
            if (!Windows.Exists(reference => reference.TryGetTarget(out Window? target) && ReferenceEquals(target, window)))
                Windows.Add(new WeakReference<Window>(window));
            Apply(window);
        }

        public static void Update(PluginThemeSettings settings)
        {
            if (!Enum.IsDefined(typeof(PluginThemeMode), settings.Mode))
                throw new ArgumentOutOfRangeException(nameof(settings.Mode));
            if (!Enum.IsDefined(typeof(PluginAccent), settings.Accent))
                throw new ArgumentOutOfRangeException(nameof(settings.Accent));
            if (!Enum.IsDefined(typeof(PluginVisualStyle), settings.VisualStyle))
                throw new ArgumentOutOfRangeException(nameof(settings.VisualStyle));
            if (!Enum.IsDefined(typeof(PluginLanguage), settings.Language))
                throw new ArgumentOutOfRangeException(nameof(settings.Language));
            if (settings.CustomAccentHex != null && !TryParseHex(settings.CustomAccentHex, out _))
                throw new ArgumentException("Произвольный акцентный цвет должен быть задан в формате #RRGGBB.", nameof(settings));

            string directory = Path.GetDirectoryName(SettingsPath)!;
            Directory.CreateDirectory(directory);
            string customHex = settings.CustomAccentHex == null ? "" : settings.CustomAccentHex.ToUpperInvariant();
            File.WriteAllText(SettingsPath, string.Join("|", (int)settings.Mode, (int)settings.Accent,
                (int)settings.VisualStyle, customHex, (int)settings.Language));
            Settings = new PluginThemeSettings
            {
                Mode = settings.Mode,
                Accent = settings.Accent,
                VisualStyle = settings.VisualStyle,
                Language = settings.Language,
                CustomAccentHex = customHex.Length == 0 ? null : customHex
            };

            Windows.RemoveAll(reference => !reference.TryGetTarget(out _));
            foreach (WeakReference<Window> reference in Windows)
                if (reference.TryGetTarget(out Window? window)) Apply(window);
        }

        public static Color ResolveAccent(PluginAccent accent, string? customHex = null)
        {
            bool dark = Settings.Mode == PluginThemeMode.Dark
                || Settings.Mode == PluginThemeMode.Automatic && IsWindowsDarkTheme();
            return customHex != null && TryParseHex(customHex, out Color customColor)
                ? customColor
                : AccentColor(accent, dark);
        }

        private static PluginThemeSettings Load()
        {
            if (!File.Exists(SettingsPath)) return new PluginThemeSettings();
            try
            {
                string[] values = File.ReadAllText(SettingsPath).Split('|');
                if ((values.Length == 2 || values.Length == 4 || values.Length == 5)
                    && int.TryParse(values[0], out int mode)
                    && int.TryParse(values[1], out int accent)
                    && Enum.IsDefined(typeof(PluginThemeMode), mode)
                    && Enum.IsDefined(typeof(PluginAccent), accent))
                {
                    var settings = new PluginThemeSettings { Mode = (PluginThemeMode)mode, Accent = (PluginAccent)accent };
                    if (values.Length == 4
                        || values.Length == 5)
                    {
                        if (int.TryParse(values[2], out int visualStyle)
                            && Enum.IsDefined(typeof(PluginVisualStyle), visualStyle))
                            settings.VisualStyle = (PluginVisualStyle)visualStyle;
                        if (values.Length >= 4 && values[3].Length > 0 && TryParseHex(values[3], out _))
                            settings.CustomAccentHex = values[3].ToUpperInvariant();
                        if (values.Length == 5 && int.TryParse(values[4], out int language)
                            && Enum.IsDefined(typeof(PluginLanguage), language))
                            settings.Language = (PluginLanguage)language;
                    }
                    return settings;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            return new PluginThemeSettings();
        }

        private static void Apply(Window window)
        {
            bool dark = Settings.Mode == PluginThemeMode.Dark
                || Settings.Mode == PluginThemeMode.Automatic && IsWindowsDarkTheme();
            GetSurfaceColors(dark, Settings.VisualStyle, out Color background, out Color surface,
                out Color foreground, out Color muted, out Color border);
            Color accent = Settings.CustomAccentHex != null && TryParseHex(Settings.CustomAccentHex, out Color customAccent)
                ? customAccent
                : AccentColor(Settings.Accent, dark);
            Color accentForeground = ContrastText(accent);
            Color sectionAccent = EnsureContrast(accent, background, dark);
            var accentBrush = new SolidColorBrush(accent);
            var accentForegroundBrush = new SolidColorBrush(accentForeground);

            window.Background = new SolidColorBrush(background);
            window.Foreground = new SolidColorBrush(foreground);
            var textStyle = new Style(typeof(TextBlock));
            textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(foreground)));
            window.Resources[typeof(TextBlock)] = textStyle;
            window.Resources[typeof(TextBox)] = MakeStyle<TextBox>(foreground, surface, border);
            Style itemStyle = MakeComboBoxItemStyle(foreground, surface, border, accentForeground, accent);
            window.Resources[typeof(ComboBoxItem)] = itemStyle;

            Style comboStyle = MakeStyle<ComboBox>(foreground, surface, border);
            comboStyle.Setters.Add(new Setter(ComboBox.ItemContainerStyleProperty, itemStyle));
            comboStyle.Setters.Add(new Setter(Control.TemplateProperty, MakeComboBoxTemplate()));
            window.Resources[typeof(ComboBox)] = comboStyle;
            window.Resources[typeof(CheckBox)] = MakeStyle<CheckBox>(foreground);
            window.Resources[typeof(RadioButton)] = MakeStyle<RadioButton>(foreground);
            window.Resources[typeof(Button)] = MakeButtonStyle(foreground, surface, border, accent, accentForeground, Settings.VisualStyle);
            window.Resources["PluginTextBrush"] = new SolidColorBrush(foreground);
            window.Resources["PluginSurfaceBrush"] = new SolidColorBrush(surface);
            window.Resources["PluginMutedBrush"] = new SolidColorBrush(muted);
            window.Resources["PluginBorderBrush"] = new SolidColorBrush(border);
            window.Resources["PluginAccentBrush"] = accentBrush;
            window.Resources["PluginSectionHeaderBrush"] = new SolidColorBrush(sectionAccent);
            LocalizationManager.Apply(window);
        }

        private static void GetSurfaceColors(bool dark, PluginVisualStyle style, out Color background,
            out Color surface, out Color foreground, out Color muted, out Color border)
        {
            switch (style)
            {
                case PluginVisualStyle.Industrial:
                    background = dark ? Color.FromRgb(25, 28, 33) : Color.FromRgb(239, 238, 232);
                    surface = dark ? Color.FromRgb(39, 44, 51) : Color.FromRgb(250, 250, 247);
                    foreground = dark ? Color.FromRgb(245, 246, 248) : Color.FromRgb(34, 36, 39);
                    muted = dark ? Color.FromRgb(187, 194, 203) : Color.FromRgb(83, 87, 91);
                    border = dark ? Color.FromRgb(100, 111, 124) : Color.FromRgb(178, 179, 174);
                    break;
                case PluginVisualStyle.Minimal:
                    background = dark ? Color.FromRgb(37, 39, 43) : Color.FromRgb(249, 250, 252);
                    surface = dark ? Color.FromRgb(45, 48, 53) : Colors.White;
                    foreground = dark ? Color.FromRgb(237, 239, 242) : Color.FromRgb(32, 38, 46);
                    muted = dark ? Color.FromRgb(177, 184, 193) : Color.FromRgb(91, 101, 114);
                    border = dark ? Color.FromRgb(67, 71, 78) : Color.FromRgb(222, 227, 234);
                    break;
                default:
                    background = dark ? Color.FromRgb(32, 36, 43) : Color.FromRgb(246, 248, 251);
                    surface = dark ? Color.FromRgb(45, 51, 60) : Colors.White;
                    foreground = dark ? Color.FromRgb(237, 241, 246) : Color.FromRgb(34, 41, 50);
                    muted = dark ? Color.FromRgb(177, 187, 200) : Color.FromRgb(91, 101, 114);
                    border = dark ? Color.FromRgb(83, 93, 107) : Color.FromRgb(202, 210, 220);
                    break;
            }
        }

        private static Style MakeButtonStyle(Color foreground, Color surface, Color border,
            Color accent, Color accentForeground, PluginVisualStyle visualStyle)
        {
            double radius = visualStyle == PluginVisualStyle.Technical ? 6.0
                : visualStyle == PluginVisualStyle.Minimal ? 10.0 : 1.0;
            Color buttonBackground = visualStyle == PluginVisualStyle.Minimal ? surface : accent;
            Color buttonForeground = visualStyle == PluginVisualStyle.Minimal ? foreground : accentForeground;
            Color buttonBorder = visualStyle == PluginVisualStyle.Minimal ? border : accent;
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(buttonForeground)));
            style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(buttonBackground)));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(buttonBorder)));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty,
                new Thickness(visualStyle == PluginVisualStyle.Industrial ? 2 : 1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 5, 12, 5)));
            style.Setters.Add(new Setter(Control.FontWeightProperty,
                visualStyle == PluginVisualStyle.Industrial ? FontWeights.SemiBold : FontWeights.Normal));

            var template = new ControlTemplate(typeof(Button));
            var chrome = new FrameworkElementFactory(typeof(Border));
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            chrome.SetBinding(Border.BackgroundProperty, TemplatedBinding(nameof(Control.Background)));
            chrome.SetBinding(Border.BorderBrushProperty, TemplatedBinding(nameof(Control.BorderBrush)));
            chrome.SetBinding(Border.BorderThicknessProperty, TemplatedBinding(nameof(Control.BorderThickness)));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetBinding(ContentPresenter.ContentProperty, TemplatedBinding(nameof(ContentControl.Content)));
            content.SetBinding(ContentPresenter.ContentTemplateProperty, TemplatedBinding(nameof(ContentControl.ContentTemplate)));
            content.SetBinding(ContentPresenter.MarginProperty, TemplatedBinding(nameof(Control.Padding)));
            content.SetBinding(FrameworkElement.HorizontalAlignmentProperty, TemplatedBinding(nameof(Control.HorizontalContentAlignment)));
            content.SetBinding(FrameworkElement.VerticalAlignmentProperty, TemplatedBinding(nameof(Control.VerticalContentAlignment)));
            chrome.AppendChild(content);
            template.VisualTree = chrome;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            style.Triggers.Add(hover);
            var pressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.72));
            style.Triggers.Add(pressed);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5));
            style.Triggers.Add(disabled);
            return style;
        }

        /// <summary>
        /// Шаблон выпадающего списка в цветах темы: стандартный шаблон Windows рисует светлую кнопку
        /// независимо от Background, из-за чего светлый текст выбранного значения на тёмной теме не виден.
        /// </summary>
        private static ControlTemplate MakeComboBoxTemplate()
        {
            const string xaml =
                "<ControlTemplate TargetType=\"ComboBox\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" +
                "<Grid>" +
                "<ToggleButton Focusable=\"False\" ClickMode=\"Press\" Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" Foreground=\"{TemplateBinding Foreground}\" IsChecked=\"{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}\">" +
                "<ToggleButton.Template>" +
                "<ControlTemplate TargetType=\"ToggleButton\">" +
                "<Border Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"1\">" +
                "<Path HorizontalAlignment=\"Right\" VerticalAlignment=\"Center\" Margin=\"0,0,8,0\" Data=\"M 0 0 L 4 4 L 8 0 Z\" Fill=\"{TemplateBinding Foreground}\"/>" +
                "</Border>" +
                "</ControlTemplate>" +
                "</ToggleButton.Template>" +
                "</ToggleButton>" +
                "<ContentPresenter x:Name=\"ContentSite\" IsHitTestVisible=\"False\" Margin=\"7,3,26,3\" VerticalAlignment=\"Center\" HorizontalAlignment=\"Left\" Content=\"{TemplateBinding SelectionBoxItem}\" ContentTemplate=\"{TemplateBinding SelectionBoxItemTemplate}\" ContentStringFormat=\"{TemplateBinding SelectionBoxItemStringFormat}\"/>" +
                "<TextBox x:Name=\"PART_EditableTextBox\" Visibility=\"Collapsed\" Focusable=\"True\" IsReadOnly=\"{TemplateBinding IsReadOnly}\" Margin=\"1,1,24,1\" VerticalContentAlignment=\"Center\" HorizontalAlignment=\"Stretch\" VerticalAlignment=\"Stretch\" Background=\"Transparent\" BorderThickness=\"0\" Padding=\"6,0,0,0\" Foreground=\"{TemplateBinding Foreground}\" CaretBrush=\"{TemplateBinding Foreground}\"/>" +
                "<Popup Placement=\"Bottom\" IsOpen=\"{TemplateBinding IsDropDownOpen}\" AllowsTransparency=\"True\" Focusable=\"False\" PopupAnimation=\"Slide\">" +
                "<Border MinWidth=\"{TemplateBinding ActualWidth}\" MaxHeight=\"{TemplateBinding MaxDropDownHeight}\" Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" BorderThickness=\"1\">" +
                "<ScrollViewer><ItemsPresenter KeyboardNavigation.DirectionalNavigation=\"Contained\"/></ScrollViewer>" +
                "</Border>" +
                "</Popup>" +
                "</Grid>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter Property=\"Opacity\" Value=\"0.5\"/></Trigger>" +
                "<Trigger Property=\"IsEditable\" Value=\"True\"><Setter TargetName=\"PART_EditableTextBox\" Property=\"Visibility\" Value=\"Visible\"/><Setter TargetName=\"ContentSite\" Property=\"Visibility\" Value=\"Collapsed\"/></Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";
            return (ControlTemplate)XamlReader.Parse(xaml);
        }

        private static Style MakeComboBoxItemStyle(Color foreground, Color surface, Color border,
            Color accentForeground, Color accent)
        {
            var style = new Style(typeof(ComboBoxItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(foreground)));
            style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(surface)));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(border)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 4, 7, 4)));
            var template = new ControlTemplate(typeof(ComboBoxItem));
            var chrome = new FrameworkElementFactory(typeof(Border));
            chrome.SetBinding(Border.BackgroundProperty, TemplatedBinding(nameof(Control.Background)));
            chrome.SetBinding(Border.BorderBrushProperty, TemplatedBinding(nameof(Control.BorderBrush)));
            chrome.SetBinding(Border.BorderThicknessProperty, TemplatedBinding(nameof(Control.BorderThickness)));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetBinding(ContentPresenter.ContentProperty, TemplatedBinding(nameof(ContentControl.Content)));
            content.SetBinding(ContentPresenter.ContentTemplateProperty, TemplatedBinding(nameof(ContentControl.ContentTemplate)));
            content.SetBinding(ContentPresenter.MarginProperty, TemplatedBinding(nameof(Control.Padding)));
            content.SetBinding(FrameworkElement.HorizontalAlignmentProperty, TemplatedBinding(nameof(Control.HorizontalContentAlignment)));
            content.SetBinding(FrameworkElement.VerticalAlignmentProperty, TemplatedBinding(nameof(Control.VerticalContentAlignment)));
            chrome.AppendChild(content);
            template.VisualTree = chrome;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));

            var highlighted = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
            highlighted.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(accentForeground)));
            highlighted.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(accent)));
            style.Triggers.Add(highlighted);
            return style;
        }

        private static Binding TemplatedBinding(string path)
            => new Binding(path) { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) };

        private static Color EnsureContrast(Color color, Color background, bool dark)
        {
            double target = 4.5;
            for (int step = 0; step < 100 && ContrastRatio(color, background) < target; step++)
            {
                color = dark
                    ? Color.FromRgb((byte)(color.R + (255 - color.R) * 0.08),
                        (byte)(color.G + (255 - color.G) * 0.08), (byte)(color.B + (255 - color.B) * 0.08))
                    : Color.FromRgb((byte)(color.R * 0.92), (byte)(color.G * 0.92), (byte)(color.B * 0.92));
            }
            return color;
        }

        private static Color ContrastText(Color background)
            => RelativeLuminance(background) > 0.179 ? Color.FromRgb(24, 28, 34) : Colors.White;

        private static double ContrastRatio(Color first, Color second)
        {
            double a = RelativeLuminance(first);
            double b = RelativeLuminance(second);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        private static double RelativeLuminance(Color color)
        {
            double Linear(byte channel)
            {
                double value = channel / 255.0;
                return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        private static Style MakeStyle<T>(Color foreground, Color? background = null, Color? border = null) where T : Control
        {
            var style = new Style(typeof(T));
            style.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(foreground)));
            if (background.HasValue) style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(background.Value)));
            if (border.HasValue) style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(border.Value)));
            return style;
        }

        private static Color AccentColor(PluginAccent accent, bool dark)
        {
            switch (accent)
            {
                case PluginAccent.Teal: return dark ? Color.FromRgb(91, 213, 200) : Color.FromRgb(0, 111, 108);
                case PluginAccent.Amber: return dark ? Color.FromRgb(255, 195, 91) : Color.FromRgb(145, 82, 0);
                case PluginAccent.Violet: return dark ? Color.FromRgb(194, 162, 255) : Color.FromRgb(100, 63, 145);
                default: return dark ? Color.FromRgb(126, 190, 255) : Color.FromRgb(0, 91, 165);
            }
        }

        private static bool TryParseHex(string text, out Color color)
        {
            color = Colors.Transparent;
            if (text == null || text.Length != 7 || text[0] != '#') return false;
            if (!byte.TryParse(text.Substring(1, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r)
                || !byte.TryParse(text.Substring(3, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g)
                || !byte.TryParse(text.Substring(5, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
                return false;
            color = Color.FromRgb(r, g, b);
            return true;
        }

        private static bool IsWindowsDarkTheme()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
            }
            catch (System.Security.SecurityException)
            {
                return false;
            }
        }
    }
}
