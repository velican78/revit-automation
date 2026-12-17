using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RevitPlugin.BeamReinforcement.Core;
using RevitPlugin.UI.Geometry;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    /// <summary>
    /// Узлы балок в плане: Г-, Т-образные и пересечения. Балки разных этажей (отметок) не смешиваются:
    /// узлы ищутся на каждом этаже отдельно. Для каждого узла отдельно включается усиление (клик по узлу).
    /// Пока только расчёт и превью.
    /// </summary>
    public class BeamJointsDialog : Window
    {
        private const double CanvasWidth = 480;
        private const double CanvasHeight = 380;
        private const double NodeRadiusPx = 9;

        private IReadOnlyList<BeamAxis> _beams = new List<BeamAxis>();
        private Dictionary<string, BeamAxis> _beamsById = new Dictionary<string, BeamAxis>();
        private string _notes = "Нажмите «Выбрать» и укажите балки каркаса.";
        private readonly SelectionStrip _selectionStrip;
        private readonly BeamSelector _selector;

        private readonly TextBox _tolerance = new TextBox { Text = "100" };
        private readonly TextBox _elevationTolerance = new TextBox { Text = "150" };
        private readonly ComboBox _level = new ComboBox();

        // способы усиления по типам узлов
        private readonly CheckBox _cornerStirrups = new CheckBox { Content = "Хомуты" };
        private readonly CheckBox _cornerL = new CheckBox { Content = "Г-образные", IsChecked = true };
        private readonly CheckBox _cornerStraight = new CheckBox { Content = "Прямые" };
        private readonly CheckBox _teeStirrups = new CheckBox { Content = "Хомуты" };
        private readonly CheckBox _teeL = new CheckBox { Content = "Г-образные", IsChecked = true };
        private readonly CheckBox _teeStraight = new CheckBox { Content = "Прямые" };
        private readonly CheckBox _crossStirrups = new CheckBox { Content = "Хомуты" };
        private readonly CheckBox _crossL = new CheckBox { Content = "Г-образные", IsChecked = true };
        private readonly CheckBox _crossStraight = new CheckBox { Content = "Прямые" };

        private readonly TextBox _stirrupsPerArm = new TextBox { Text = "3" };
        private readonly TextBox _stirrupDiameter = new TextBox { Text = "8" };
        private readonly TextBox _stirrupCover = new TextBox { Text = "25" };

        private readonly TextBox _lCount = new TextBox { Text = "2" };
        private readonly TextBox _lDiameter = new TextBox { Text = "12" };
        private readonly TextBox _lLegA = new TextBox { Text = "600" };
        private readonly TextBox _lLegB = new TextBox { Text = "600" };

        private readonly TextBox _straightCount = new TextBox { Text = "2" };
        private readonly TextBox _straightDiameter = new TextBox { Text = "16" };
        private readonly TextBox _straightLength = new TextBox { Text = "1000" };

        private readonly ComboBox _quantity = new ComboBox();
        private readonly ComboBox _output = new ComboBox();

        private readonly Canvas _canvas = new Canvas { Width = CanvasWidth, Height = CanvasHeight, Background = Brushes.White };
        private readonly TextBlock _summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        private readonly TextBlock _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.Gray };

        private List<LevelJoints> _levels = new List<LevelJoints>();
        private int _levelIndex;
        private readonly HashSet<(int Level, int Node)> _included = new HashSet<(int, int)>();
        private JointNode? _lastClicked;
        private double _lastTolerance = -1.0;
        private double _lastElevationTolerance = -1.0;
        private bool _ready;
        private bool _rebuildingLevels;
        private int _row;

        // отображение плана на холсте
        private double _scale = 1.0;
        private double _minX;
        private double _minY;
        private double _offX;
        private double _offY;

        public BeamJointsDialog(RevitActionRunner runner)
        {
            _selector = new BeamSelector(runner, this, "Узлы балок", ApplyBeams);
            _selectionStrip = new SelectionStrip(source => _selector.Select(source));

            Title = "Kushon BIM Suite — Узлы балок";
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            _quantity.Items.Add(new ComboBoxItem { Content = "Штучно", Tag = QuantityDisplay.Pieces });
            _quantity.Items.Add(new ComboBoxItem { Content = "Погонные метры", Tag = QuantityDisplay.RunningMeters });
            _quantity.Items.Add(new ComboBoxItem { Content = "Штучно и погонные метры", Tag = QuantityDisplay.Both });
            _quantity.SelectedIndex = 2;

            _output.Items.Add(new ComboBoxItem { Content = "Арматура Revit (Rebar)", Tag = 0 });
            _output.Items.Add(new ComboBoxItem { Content = "Семейство", Tag = 1 });
            _output.Items.Add(new ComboBoxItem { Content = "Только расчёт", Tag = 2 });
            _output.SelectedIndex = 2;

            // ---- левая колонка: параметры
            var left = new Grid { Margin = new Thickness(16, 16, 8, 16) };
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            AddHeader(left, "Поиск узлов");
            AddRow(left, "Допуск по плану, мм:", _tolerance);
            AddRow(left, "Допуск по высоте (этаж), мм:", _elevationTolerance);

            AddHeader(left, "Способ усиления (можно несколько)");
            AddRow(left, "Г-узлы (1 угол):", Strip(_cornerStirrups, _cornerL, _cornerStraight));
            AddRow(left, "Т-узлы (2 угла):", Strip(_teeStirrups, _teeL, _teeStraight));
            AddRow(left, "Пересечения (4 угла):", Strip(_crossStirrups, _crossL, _crossStraight));

            AddHeader(left, "Г-образные стержни");
            AddRow(left, "Стержней в каждом углу:", _lCount);
            AddRow(left, "Диаметр, мм:", _lDiameter);
            AddRow(left, "Полка A, мм:", _lLegA);
            AddRow(left, "Полка B, мм:", _lLegB);

            AddHeader(left, "Дополнительные хомуты");
            AddRow(left, "Хомутов в каждой балке:", _stirrupsPerArm);
            AddRow(left, "Диаметр, мм:", _stirrupDiameter);
            AddRow(left, "Защитный слой, мм:", _stirrupCover);

            AddHeader(left, "Дополнительные прямые стержни");
            AddRow(left, "Стержней по каждой балке:", _straightCount);
            AddRow(left, "Диаметр, мм:", _straightDiameter);
            AddRow(left, "Длина стержня, мм:", _straightLength);

            AddHeader(left, "Результат");
            AddRow(left, "Создавать:", _output);
            AddRow(left, "Учёт материала:", _quantity);

            // ---- правая колонка
            var right = new Grid { Margin = new Thickness(8, 16, 16, 16) };
            for (int i = 0; i < 6; i++) right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddRight(right, 0, Strip(_selectionStrip.Element, new TextBlock { Text = "Этаж (отметка):", VerticalAlignment = VerticalAlignment.Center }, _level));
            _canvas.Margin = new Thickness(0, 6, 0, 0);
            AddRight(right, 1, _canvas);

            _hint.Margin = new Thickness(0, 4, 0, 0);
            _hint.Text = "Клик по узлу включает или отключает его. Синий — Г, оранжевый — Т, красный — пересечение, серый — сложный узел (5 и более лучей). Пустой кружок — узел отключён. Кнопки ниже действуют на показанный этаж.";
            AddRight(right, 2, _hint);

            var selectors = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            AddSelector(selectors, 0, "Все", n => true);
            AddSelector(selectors, 1, "Никакие", n => false);
            AddSelector(selectors, 2, "Только Г", n => n.Type == JointType.Corner);
            AddSelector(selectors, 3, "Только Т", n => n.Type == JointType.Tee);
            AddSelector(selectors, 4, "Только пересечения", n => n.Type == JointType.Cross);
            AddRight(right, 3, selectors);

            _summary.Margin = new Thickness(0, 8, 0, 0);
            AddRight(right, 4, _summary);

            var buttons = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var create = new Button { Content = "Создать в модели (следующий шаг)", IsEnabled = false, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            Grid.SetColumn(create, 1);
            buttons.Children.Add(create);

            var close = new Button { Content = "Закрыть", Width = 90, IsCancel = true, IsDefault = true };
            close.Click += (s, e) => Close();
            Grid.SetColumn(close, 2);
            buttons.Children.Add(close);
            AddRight(right, 5, buttons);

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            root.Children.Add(left);
            root.Children.Add(right);
            DialogChrome.Setup(this, root, "BeamJoints");

            foreach (var box in new[] { _tolerance, _elevationTolerance, _stirrupsPerArm, _stirrupDiameter, _stirrupCover, _lCount, _lDiameter, _lLegA, _lLegB, _straightCount, _straightDiameter, _straightLength })
                box.TextChanged += (s, e) => Recalculate();
            foreach (var check in new[] { _cornerStirrups, _cornerL, _cornerStraight, _teeStirrups, _teeL, _teeStraight, _crossStirrups, _crossL, _crossStraight })
            {
                check.Checked += (s, e) => Recalculate();
                check.Unchecked += (s, e) => Recalculate();
            }
            _level.SelectionChanged += (s, e) =>
            {
                if (_rebuildingLevels || _level.SelectedIndex < 0) return;
                _levelIndex = _level.SelectedIndex;
                _lastClicked = null;
                Recalculate();
            };
            _quantity.SelectionChanged += (s, e) => Recalculate();
            _output.SelectionChanged += (s, e) => Recalculate();
            _canvas.MouseLeftButtonDown += (s, e) => OnCanvasClick(e.GetPosition(_canvas));

            _ready = true;
            Recalculate();
        }

        /// <summary>Вызывается после выбора балок: оси, отметки и поиск узлов по этажам.</summary>
        private void ApplyBeams(List<Autodesk.Revit.DB.FamilyInstance> beams)
        {
            List<BeamAxis> axes = BeamAxisCollector.Collect(beams, out string notes);
            _selectionStrip.SetCount($"Выбрано балок: {beams.Count}");
            if (axes.Count < 2)
            {
                _summary.Foreground = Brushes.Firebrick;
                _summary.Text = "Для поиска узлов нужно минимум две прямолинейные балки. Найдено: " + axes.Count + ".";
                return;
            }

            _beams = axes;
            _beamsById = axes.ToDictionary(a => a.Id);
            _notes = notes;
            _lastTolerance = -1.0;
            Recalculate();
        }

        // ---------- построение формы

        private static Grid Strip(params UIElement[] items)
        {
            var strip = new Grid();
            for (int i = 0; i < items.Length; i++)
            {
                strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                if (items[i] is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 10, 0);
                Grid.SetColumn(items[i], i);
                strip.Children.Add(items[i]);
            }
            return strip;
        }

        private static void AddRight(Grid grid, int row, UIElement element)
        {
            Grid.SetRow(element, row);
            grid.Children.Add(element);
        }

        private void AddSelector(Grid grid, int column, string text, Func<JointNode, bool> predicate)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var button = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
            button.Click += (s, e) =>
            {
                if (_levels.Count == 0) return;
                _included.RemoveWhere(k => k.Level == _levelIndex);
                foreach (JointNode node in _levels[_levelIndex].Nodes.Where(predicate)) _included.Add((_levelIndex, node.Number));
                Recalculate();
            };
            Grid.SetColumn(button, column);
            grid.Children.Add(button);
        }

        private void AddHeader(Grid grid, string text)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) };
            Grid.SetRow(header, _row);
            Grid.SetColumn(header, 0);
            Grid.SetColumnSpan(header, 2);
            grid.Children.Add(header);
            _row++;
        }

        private void AddRow(Grid grid, string label, UIElement control)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 12, 2) };
            Grid.SetRow(text, _row);
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            if (control is FrameworkElement element) element.Margin = new Thickness(0, 2, 0, 2);
            Grid.SetRow(control, _row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            _row++;
        }

        // ---------- логика

        private static double Number(TextBox box, string name)
        {
            if (!double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value < 0.0)
                throw new FormatException($"Поле «{name}»: введите неотрицательное число.");
            return value;
        }

        private static JointMethod Methods(CheckBox stirrups, CheckBox lBars, CheckBox straight)
        {
            JointMethod m = JointMethod.None;
            if (stirrups.IsChecked == true) m |= JointMethod.ExtraStirrups;
            if (lBars.IsChecked == true) m |= JointMethod.LBars;
            if (straight.IsChecked == true) m |= JointMethod.StraightBars;
            return m;
        }

        private JointOptions ReadOptions()
        {
            return new JointOptions
            {
                CornerMethods = Methods(_cornerStirrups, _cornerL, _cornerStraight),
                TeeMethods = Methods(_teeStirrups, _teeL, _teeStraight),
                CrossMethods = Methods(_crossStirrups, _crossL, _crossStraight),
                StirrupsPerArm = (int)Number(_stirrupsPerArm, "Хомутов в каждой балке"),
                StirrupDiameterMm = Number(_stirrupDiameter, "Диаметр хомута"),
                StirrupCoverMm = Number(_stirrupCover, "Защитный слой хомута"),
                LBarCountPerCorner = (int)Number(_lCount, "Стержней в каждом углу"),
                LBarDiameterMm = Number(_lDiameter, "Диаметр Г-образного стержня"),
                LBarLegAMm = Number(_lLegA, "Полка A"),
                LBarLegBMm = Number(_lLegB, "Полка B"),
                StraightBarCountPerBeam = (int)Number(_straightCount, "Стержней по каждой балке"),
                StraightBarDiameterMm = Number(_straightDiameter, "Диаметр прямого стержня"),
                StraightBarLengthMm = Number(_straightLength, "Длина прямого стержня")
            };
        }

        private void Redetect(double tolerance, double elevationTolerance)
        {
            _levels = JointDetector.DetectByLevel(_beams, tolerance, elevationTolerance);
            _included.Clear();
            foreach (LevelJoints level in _levels)
                foreach (JointNode node in level.Nodes) _included.Add((level.Index, node.Number));
            _lastTolerance = tolerance;
            _lastElevationTolerance = elevationTolerance;
            _lastClicked = null;

            // по умолчанию показываем этаж с наибольшим числом балок
            _levelIndex = _levels.Count == 0 ? 0 : _levels.OrderByDescending(l => l.Beams.Count).First().Index;

            _rebuildingLevels = true;
            _level.Items.Clear();
            foreach (LevelJoints level in _levels) _level.Items.Add(new ComboBoxItem { Content = level.Label, Tag = level.Index });
            if (_levels.Count > 0) _level.SelectedIndex = _levelIndex;
            _rebuildingLevels = false;
        }

        private void Recalculate()
        {
            if (!_ready) return;

            try
            {
                double tolerance = Number(_tolerance, "Допуск по плану");
                double elevationTolerance = Number(_elevationTolerance, "Допуск по высоте");
                if (Math.Abs(tolerance - _lastTolerance) > 1e-9 || Math.Abs(elevationTolerance - _lastElevationTolerance) > 1e-9)
                    Redetect(tolerance, elevationTolerance);

                JointOptions options = ReadOptions();
                var display = (QuantityDisplay)((ComboBoxItem)_quantity.SelectedItem).Tag;

                var lines = new List<QuantityLine>();
                foreach (LevelJoints level in _levels)
                    foreach (JointNode node in level.Nodes.Where(n => _included.Contains((level.Index, n.Number))))
                        lines.AddRange(JointCalculator.Calculate(node, _beamsById, options));
                List<QuantityLine> total = JointCalculator.Aggregate(lines);

                Draw();

                IEnumerable<JointNode> allNodes = _levels.SelectMany(l => l.Nodes);
                int corner = allNodes.Count(n => n.Type == JointType.Corner);
                int tee = allNodes.Count(n => n.Type == JointType.Tee);
                int cross = allNodes.Count(n => n.Type == JointType.Cross);
                int complex = allNodes.Count(n => n.Type == JointType.Complex);

                var sb = new StringBuilder();
                sb.AppendLine($"Балок: {_beams.Count}, этажей (отметок): {_levels.Count}. Узлов всего: {allNodes.Count()} (Г: {corner}, Т: {tee}, пересечений: {cross}, сложных: {complex}), включено: {_included.Count}");
                if (_levels.Count > 0)
                {
                    LevelJoints current = _levels[_levelIndex];
                    sb.AppendLine($"На показанном этаже: {current.Nodes.Count} узлов, включено {_included.Count(k => k.Level == _levelIndex)}.");
                }
                if (total.Count == 0) sb.AppendLine("Усиление не назначено (нет включённых узлов или все виды усиления отключены).");
                foreach (QuantityLine line in total) sb.AppendLine(line.Format(display));
                if (total.Count > 0) sb.AppendLine($"Всего ≈ {total.Sum(l => l.MassKg):0.#} кг");
                if (complex > 0)
                    sb.AppendLine("⚠ Узлы из 5 и более лучей автоматически не армируются: " + string.Join("; ", _levels.Where(l => l.Nodes.Any(n => n.Type == JointType.Complex)).Select(l => $"этаж {l.ElevationMm:0} мм — №" + string.Join(", ", l.Nodes.Where(n => n.Type == JointType.Complex).Select(n => n.Number)))));
                sb.AppendLine("Нормативные требования КМК/ШНК к усилению узлов в плагине не проверены: способ и размеры задаёт пользователь.");
                if (_lastClicked != null)
                {
                    string kind = _lastClicked.Type == JointType.Corner ? "Г-образный" : _lastClicked.Type == JointType.Tee ? "Т-образный" : _lastClicked.Type == JointType.Cross ? "пересечение" : "сложный";
                    sb.AppendLine($"Узел №{_lastClicked.Number}: {kind}, лучей {_lastClicked.Arms.Count}. " + string.Join(" ", _lastClicked.Details));
                }
                sb.AppendLine(_notes);

                _summary.SetResourceReference(TextBlock.ForegroundProperty, "PluginTextBrush");
                _summary.Text = sb.ToString().TrimEnd();
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
            {
                _summary.Foreground = Brushes.Firebrick;
                _summary.Text = ex.Message;
            }
        }

        private void OnCanvasClick(Point click)
        {
            if (_levels.Count == 0) return;

            JointNode? hit = null;
            double best = NodeRadiusPx + 4.0;
            foreach (JointNode node in _levels[_levelIndex].Nodes)
            {
                Point p = ToCanvas(node.X, node.Y);
                double d = Math.Sqrt((p.X - click.X) * (p.X - click.X) + (p.Y - click.Y) * (p.Y - click.Y));
                if (d <= best) { hit = node; best = d; }
            }
            if (hit == null) return;

            _lastClicked = hit;
            var key = (_levelIndex, hit.Number);
            if (!_included.Remove(key)) _included.Add(key);
            Recalculate();
        }

        // ---------- рисование

        private Point ToCanvas(double x, double y)
            => new Point(_offX + (x - _minX) * _scale, CanvasHeight - _offY - (y - _minY) * _scale);

        private void Draw()
        {
            _canvas.Children.Clear();
            if (_levels.Count == 0) return;

            LevelJoints level = _levels[_levelIndex];
            if (level.Beams.Count == 0) return;

            double minX = level.Beams.Min(b => Math.Min(b.X1, b.X2)), maxX = level.Beams.Max(b => Math.Max(b.X1, b.X2));
            double minY = level.Beams.Min(b => Math.Min(b.Y1, b.Y2)), maxY = level.Beams.Max(b => Math.Max(b.Y1, b.Y2));
            double width = Math.Max(maxX - minX, 1.0), height = Math.Max(maxY - minY, 1.0);

            const double pad = 24.0;
            _scale = Math.Min((CanvasWidth - 2 * pad) / width, (CanvasHeight - 2 * pad) / height);
            _minX = minX;
            _minY = minY;
            _offX = (CanvasWidth - width * _scale) / 2.0;
            _offY = (CanvasHeight - height * _scale) / 2.0;

            foreach (BeamAxis beam in level.Beams)
            {
                Point a = ToCanvas(beam.X1, beam.Y1), b = ToCanvas(beam.X2, beam.Y2);
                _canvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = Brushes.DimGray, StrokeThickness = Math.Max(2.0, beam.WidthMm * _scale) });
            }

            foreach (JointNode node in level.Nodes)
            {
                Point p = ToCanvas(node.X, node.Y);
                Brush color = node.Type == JointType.Corner ? Brushes.SteelBlue
                            : node.Type == JointType.Tee ? Brushes.DarkOrange
                            : node.Type == JointType.Cross ? Brushes.Firebrick
                            : Brushes.Gray;
                bool on = _included.Contains((level.Index, node.Number));

                var dot = new Ellipse { Width = NodeRadiusPx * 2, Height = NodeRadiusPx * 2, Fill = on ? color : Brushes.White, Stroke = color, StrokeThickness = 2.0 };
                Canvas.SetLeft(dot, p.X - NodeRadiusPx);
                Canvas.SetTop(dot, p.Y - NodeRadiusPx);
                _canvas.Children.Add(dot);

                var label = new TextBlock { Text = node.Number.ToString(CultureInfo.InvariantCulture), FontSize = 10, Foreground = Brushes.Black };
                Canvas.SetLeft(label, p.X + NodeRadiusPx);
                Canvas.SetTop(label, p.Y - NodeRadiusPx - 6);
                _canvas.Children.Add(label);
            }
        }
    }
}
