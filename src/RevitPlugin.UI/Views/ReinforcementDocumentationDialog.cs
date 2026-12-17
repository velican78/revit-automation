using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.UI;
using Microsoft.Win32;
using RevitPlugin.UI.Geometry;
using RevitPlugin.UI.Infrastructure;
using ComboBox = System.Windows.Controls.ComboBox;

namespace RevitPlugin.UI.Views
{
    public sealed class ReinforcementDocumentationDialog : Window
    {
        private readonly RevitActionRunner _runner;
        private readonly ComboBox _source = new ComboBox();
        private readonly CheckBox _beams = new CheckBox { Content = "Балки", IsChecked = true };
        private readonly CheckBox _columns = new CheckBox { Content = "Колонны", IsChecked = true };
        private readonly CheckBox _slabs = new CheckBox { Content = "Плиты", IsChecked = true };
        private readonly CheckBox _views = new CheckBox { Content = "3D-виды с областью элемента", IsChecked = true };
        private readonly CheckBox _schedules = new CheckBox { Content = "Спецификации арматуры", IsChecked = true };
        private readonly CheckBox _sheets = new CheckBox { Content = "Листы", IsChecked = true };
        private readonly CheckBox _csv = new CheckBox { Content = "Ведомость CSV", IsChecked = false };
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 540 };

        public ReinforcementDocumentationDialog(RevitActionRunner runner)
        {
            _runner = runner;
            Title = "Kushon BIM Suite — Документация армирования";
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            AddSource("Выбрать вручную", PickSource.Manual);
            AddSource("Использовать текущее выделение", PickSource.CurrentSelection);
            AddSource("Все подходящие на активном виде", PickSource.ActiveView);
            AddSource("Все подходящие в проекте", PickSource.WholeProject);
            _source.SelectedIndex = 0;

            var content = new StackPanel { Margin = new Thickness(18), Width = 560 };
            content.Children.Add(Label("Документировать уже армированные элементы"));
            content.Children.Add(Label("Типы элементов"));
            content.Children.Add(Row(_beams, _columns, _slabs));
            content.Children.Add(Label("Источник элементов"));
            content.Children.Add(_source);
            content.Children.Add(Label("Результаты"));
            content.Children.Add(_views);
            content.Children.Add(_schedules);
            content.Children.Add(_sheets);
            content.Children.Add(_csv);
            content.Children.Add(new TextBlock
            {
                Text = "Для спецификаций к комментариям стержней добавляется служебная отметка Kushon BIM Suite. "
                    + "CSV содержит Revit ElementId и UniqueId для сверки строк с элементами этой модели. "
                    + "Для обмена со сметой АВС используйте официальный плагин АВС и АВС-Рекомпозитор; CSV Kushon не является форматом .rcfr. "
                    + "Геометрия арматуры не изменяется. Листы требуют основной надписи в проекте.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 8)
            });
            _status.Margin = new Thickness(0, 6, 0, 8);
            content.Children.Add(_status);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var create = new Button { Content = "Создать документацию", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
            create.Click += (s, e) => CreateDocumentation();
            var close = new Button { Content = "Закрыть", Padding = new Thickness(12, 5, 12, 5), IsCancel = true };
            close.Click += (s, e) => Close();
            buttons.Children.Add(create);
            buttons.Children.Add(close);
            content.Children.Add(buttons);
            DialogChrome.Setup(this, content, "ReinforcementDocumentation");
        }

        private void CreateDocumentation()
        {
            if (_beams.IsChecked != true && _columns.IsChecked != true && _slabs.IsChecked != true)
            {
                MessageBox.Show(this, "Выберите хотя бы один тип элементов.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string? csvPath = null;
            if (_csv.IsChecked == true)
            {
                var save = new SaveFileDialog
                {
                    Filter = "CSV для Excel (*.csv)|*.csv",
                    FileName = "Kushon_ведомость_армирования.csv"
                };
                if (save.ShowDialog(this) != true) return;
                csvPath = save.FileName;
            }
            if (_views.IsChecked != true && _schedules.IsChecked != true && _sheets.IsChecked != true && csvPath == null)
            {
                MessageBox.Show(this, "Выберите хотя бы один результат.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_sheets.IsChecked == true && _views.IsChecked != true && _schedules.IsChecked != true)
            {
                MessageBox.Show(this, "Для листов необходимо выбрать виды или спецификации.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string outputs = string.Join(", ", new[]
            {
                _views.IsChecked == true ? "3D-виды" : null,
                _schedules.IsChecked == true ? "спецификации" : null,
                _sheets.IsChecked == true ? "листы" : null,
                csvPath != null ? "CSV" : null
            }.Where(value => value != null));
            MessageBoxResult answer = MessageBox.Show(this,
                "Создать: " + outputs + "?\n\n"
                + (_schedules.IsChecked == true
                    ? "В комментарии каждой арматуры будет добавлена служебная отметка; существующий текст сохраняется.\n"
                    : "")
                + "Изменения можно отменить в Revit командой Ctrl+Z.",
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK) return;

            var options = new ReinforcementDocumentationCreator.Options
            {
                CreateViews = _views.IsChecked == true,
                CreateSchedules = _schedules.IsChecked == true,
                CreateSheets = _sheets.IsChecked == true,
                CsvPath = csvPath
            };
            bool beams = _beams.IsChecked == true;
            bool columns = _columns.IsChecked == true;
            bool slabs = _slabs.IsChecked == true;
            PickSource source = (PickSource)((ComboBoxItem)_source.SelectedItem).Tag;
            Hide();
            _runner.Run(app =>
            {
                try
                {
                    System.Collections.Generic.List<Autodesk.Revit.DB.Element> hosts;
                    while (true)
                    {
                        try
                        {
                            hosts = ElementPicker.PickReinforcementHosts(app, source, beams, columns, slabs);
                            break;
                        }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                        {
                            if (ElementPicker.ConfirmCancel("Документация армирования")) return;
                            if (source != PickSource.Manual) return;
                        }
                    }

                    if (hosts.Count == 0)
                    {
                        TaskDialog.Show("Документация армирования", "Подходящие армированные элементы не найдены. Проверьте типы, источник выбора и наличие Rebar в модели.");
                        return;
                    }
                    ReinforcementDocumentationCreator.Result result =
                        ReinforcementDocumentationCreator.Create(app.ActiveUIDocument.Document, hosts, options);
                    string report = string.Join(Environment.NewLine, result.Messages);
                    TaskDialog.Show("Документация армирования", report);
                    Dispatcher.Invoke(() => _status.Text = report);
                }
                catch (Exception ex)
                {
                    TaskDialog.Show("Документация армирования", "Не удалось создать документацию: " + ex.Message);
                    Dispatcher.Invoke(() => _status.Text = "Ошибка: " + ex.Message);
                }
                finally
                {
                    Dispatcher.Invoke(() => { Show(); Activate(); });
                }
            });
        }

        private void AddSource(string text, PickSource source)
        {
            _source.Items.Add(new ComboBoxItem { Content = text, Tag = source });
        }

        private static TextBlock Label(string text) => new TextBlock
        {
            Text = text,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 10, 0, 4)
        };

        private static UIElement Row(params FrameworkElement[] elements)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (FrameworkElement element in elements)
            {
                element.Margin = new Thickness(0, 0, 18, 0);
                panel.Children.Add(element);
            }
            return panel;
        }
    }
}
