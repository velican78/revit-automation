using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    public sealed class PluginSettingsDialog : Window
    {
        private readonly ComboBox _theme = new ComboBox();
        private readonly ComboBox _accent = new ComboBox();
        private readonly ComboBox _visualStyle = new ComboBox();
        private readonly ComboBox _language = new ComboBox();
        private readonly Border _colorPreview = new Border
        {
            Width = 34,
            Height = 26,
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1)
        };
        private readonly TextBlock _hexLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        private PluginAccent _selectedAccent;
        private string? _customAccentHex;
        private bool _ready;

        public PluginSettingsDialog()
        {
            Title = "Kushon BIM Suite — Оформление";
            Width = 600;
            SizeToContent = SizeToContent.Height;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            PluginThemeSettings current = ThemeManager.Settings;
            _selectedAccent = current.Accent;
            _customAccentHex = current.CustomAccentHex;

            AddItem(_theme, "Авто — как в Windows", PluginThemeMode.Automatic);
            AddItem(_theme, "Светлая", PluginThemeMode.Light);
            AddItem(_theme, "Тёмная", PluginThemeMode.Dark);
            _theme.SelectedValuePath = "Tag";
            _theme.SelectedValue = current.Mode;

            AddItem(_accent, "Синий", PluginAccent.Blue);
            AddItem(_accent, "Бирюзовый", PluginAccent.Teal);
            AddItem(_accent, "Янтарный", PluginAccent.Amber);
            AddItem(_accent, "Фиолетовый", PluginAccent.Violet);
            _accent.Items.Add(new ComboBoxItem { Content = "Пользовательский цвет…", Tag = "Custom" });
            _accent.SelectedValuePath = "Tag";
            _accent.SelectedValue = _customAccentHex == null ? (object)_selectedAccent : "Custom";

            AddItem(_visualStyle, "Технический — карточки и ясная иерархия", PluginVisualStyle.Technical);
            AddItem(_visualStyle, "Индустриальный — графит и чёткие границы", PluginVisualStyle.Industrial);
            AddItem(_visualStyle, "Минималистичный — чистые поверхности", PluginVisualStyle.Minimal);
            _visualStyle.SelectedValuePath = "Tag";
            _visualStyle.SelectedValue = current.VisualStyle;

            _language.SelectedValuePath = "Tag";
            foreach (PluginLanguage language in Enum.GetValues(typeof(PluginLanguage)))
                AddItem(_language, LocalizationManager.LanguageName(language), language);
            _language.SelectedValue = current.Language;

            var root = new StackPanel { Margin = new Thickness(22), Width = 540 };
            root.Children.Add(new TextBlock
            {
                Text = "НАСТРОЙТЕ СВОЙ ИНТЕРФЕЙС",
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(2, 0, 0, 4)
            });
            root.Children.Add(new TextBlock
            {
                Text = "Оформление Kushon BIM Suite",
                FontSize = 12,
                Margin = new Thickness(2, 0, 0, 14)
            });

            Border appearanceCard = Card("ТЕМА И СТИЛЬ");
            StackPanel appearance = (StackPanel)appearanceCard.Child;
            appearance.Children.Add(Row("Цветовая тема", _theme));
            appearance.Children.Add(Row("Стиль интерфейса", _visualStyle));
            appearance.Children.Add(Row("Язык плагина", _language));
            root.Children.Add(appearanceCard);

            Border accentCard = Card("АКЦЕНТ И ЦВЕТОВАЯ ПАЛИТРА");
            StackPanel accentContent = (StackPanel)accentCard.Child;
            var accentRow = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            accentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            accentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            accentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            accentRow.Children.Add(new TextBlock { Text = "Акцентный цвет", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(_accent, 1);
            accentRow.Children.Add(_accent);
            var picker = new Button
            {
                Content = "Спектр и HEX…",
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(10, 5, 10, 5)
            };
            picker.Click += (s, e) => ChooseCustomColor();
            Grid.SetColumn(picker, 2);
            accentRow.Children.Add(picker);
            accentContent.Children.Add(accentRow);

            var previewRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(130, 0, 0, 2) };
            _colorPreview.SetResourceReference(Border.BorderBrushProperty, "PluginBorderBrush");
            previewRow.Children.Add(_colorPreview);
            _hexLabel.Margin = new Thickness(10, 0, 0, 0);
            previewRow.Children.Add(_hexLabel);
            accentContent.Children.Add(previewRow);
            accentContent.Children.Add(new TextBlock
            {
                Text = "Выберите готовый оттенок или откройте спектр: можно задать тон, насыщенность, яркость и точный HEX-код.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(130, 8, 0, 0)
            });
            root.Children.Add(accentCard);

            root.Children.Add(new TextBlock
            {
                Text = "Выбор применяется сразу ко всем открытым окнам и сохраняется для следующих запусков.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 12, 2, 8)
            });
            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var close = new Button { Content = "Готово", MinWidth = 100, IsDefault = true, IsCancel = true };
            close.Click += (s, e) => Close();
            footer.Children.Add(close);
            root.Children.Add(footer);

            DialogChrome.Setup(this, root, "PluginSettings");
            _theme.SelectionChanged += (s, e) => Save();
            _accent.SelectionChanged += OnAccentChanged;
            _visualStyle.SelectionChanged += (s, e) => Save();
            _language.SelectionChanged += (s, e) => Save();
            Loaded += (s, e) => { _ready = true; RefreshPreview(); };
        }

        private void ChooseCustomColor()
        {
            Color initial = ThemeManager.ResolveAccent(_selectedAccent, _customAccentHex);
            var picker = new AccentColorPickerDialog(initial) { Owner = this };
            if (picker.ShowDialog() != true)
            {
                if (_customAccentHex == null) _accent.SelectedValue = _selectedAccent;
                return;
            }
            _customAccentHex = ToHex(picker.SelectedColor);
            _accent.SelectedValue = "Custom";
            Save();
        }

        private void OnAccentChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (!_ready || !(_accent.SelectedItem is ComboBoxItem item)) return;
            if (item.Tag is PluginAccent accent)
            {
                _selectedAccent = accent;
                _customAccentHex = null;
                Save();
            }
            else if (Equals(item.Tag, "Custom") && _customAccentHex == null)
            {
                ChooseCustomColor();
            }
        }

        private void Save()
        {
            if (!_ready || !(_theme.SelectedItem is ComboBoxItem themeItem && themeItem.Tag is PluginThemeMode mode)
                || !(_visualStyle.SelectedItem is ComboBoxItem styleItem && styleItem.Tag is PluginVisualStyle style))
                return;
            if (!(_language.SelectedItem is ComboBoxItem languageItem && languageItem.Tag is PluginLanguage language))
                return;
            try
            {
                ThemeManager.Update(new PluginThemeSettings
                {
                    Mode = mode,
                    Accent = _selectedAccent,
                    VisualStyle = style,
                    Language = language,
                    CustomAccentHex = _customAccentHex
                });
                RefreshPreview();
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                MessageBox.Show(this, "Не удалось сохранить оформление: " + ex.Message,
                    "Kushon BIM Suite", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void RefreshPreview()
        {
            Color color = ThemeManager.ResolveAccent(_selectedAccent, _customAccentHex);
            _colorPreview.Background = new SolidColorBrush(color);
            _hexLabel.Text = ToHex(color);
            _accent.SelectedValue = _customAccentHex == null ? (object)_selectedAccent : "Custom";
        }

        private static Border Card(string title)
        {
            var panel = new StackPanel { Margin = new Thickness(16) };
            var heading = new TextBlock
            {
                Text = title,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "PluginSectionHeaderBrush");
            panel.Children.Add(heading);
            var border = new Border
            {
                Child = panel,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 10)
            };
            border.SetResourceReference(Border.BackgroundProperty, "PluginSurfaceBrush");
            border.SetResourceReference(Border.BorderBrushProperty, "PluginBorderBrush");
            return border;
        }

        private static Grid Row(string label, FrameworkElement control)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            return row;
        }

        private static void AddItem<T>(ComboBox combo, string label, T value)
        {
            combo.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        }

        private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }
}
