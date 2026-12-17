using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RevitPlugin.FrogChairs.Core;
using RevitPlugin.UI.Geometry;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    /// <summary>Армирование выбранной плиты: сетки, опоры, превью и документация.</summary>
    public class FrogChairsDialog : Window
    {
        private const double CanvasWidth = 440;
        private const double CanvasHeight = 340;

        private Polygon2D _outer = new Polygon2D { Vertices = { new Point2D(0, 0), new Point2D(6000, 0), new Point2D(6000, 4000), new Point2D(0, 4000) } };
        private List<Polygon2D> _openings = new List<Polygon2D>();
        private double _bottomZ;
        private readonly RevitActionRunner _runner;
        private readonly SelectionStrip _selectionStrip;
        private readonly FloorSelector _floorSelector;
        private readonly FrogChairCalculator _calculator = new FrogChairCalculator();

        private readonly ComboBox _standard = new ComboBox();
        private readonly ComboBox _support = new ComboBox();
        private readonly TextBox _thickness = new TextBox();
        private readonly TextBox _coverTop = new TextBox { Text = "25" };
        private readonly TextBox _coverBottom = new TextBox { Text = "25" };
        private readonly TextBox _topMain = new TextBox { Text = "12" };
        private readonly TextBox _topSecondary = new TextBox { Text = "12" };
        private readonly TextBox _bottomMain = new TextBox { Text = "12" };
        private readonly TextBox _bottomSecondary = new TextBox { Text = "12" };
        private readonly TextBox _frogDiameter = new TextBox { Text = "8" };
        private readonly TextBox _stepX = new TextBox { Text = "600" };
        private readonly TextBox _stepY = new TextBox { Text = "600" };
        private readonly TextBox _edgeOffset = new TextBox { Text = "250" };
        private readonly TextBox _openingOffset = new TextBox { Text = "250" };
        private readonly CheckBox _staggered = new CheckBox { Content = "Шахматный порядок", IsChecked = true };
        private readonly TextBox _bottomXSpacing = new TextBox { Text = "200" };
        private readonly TextBox _bottomYSpacing = new TextBox { Text = "200" };
        private readonly TextBox _topXSpacing = new TextBox { Text = "200" };
        private readonly TextBox _topYSpacing = new TextBox { Text = "200" };
        private readonly TextBox _barEdgeOffset = new TextBox { Text = "40" };
        private readonly TextBox _barOpeningOffset = new TextBox { Text = "50" };
        private readonly CheckBox _bottomXEnabled = new CheckBox { Content = "Низ: направление X", IsChecked = true };
        private readonly CheckBox _bottomYEnabled = new CheckBox { Content = "Низ: направление Y", IsChecked = true };
        private readonly CheckBox _topXEnabled = new CheckBox { Content = "Верх: направление X", IsChecked = true };
        private readonly CheckBox _topYEnabled = new CheckBox { Content = "Верх: направление Y", IsChecked = true };
        private readonly CheckBox _createFrogs = new CheckBox { Content = "Создавать лягушки в модели", IsChecked = true };
        private readonly CheckBox _uBarsEnabled = new CheckBox { Content = "П-образные скобы по краям плиты" };
        private readonly CheckBox _uBarsOpenings = new CheckBox { Content = "Скобы также по краям проёмов" };
        private readonly TextBox _uBarDiameter = new TextBox { Text = "10" };
        private readonly TextBox _uBarSpacing = new TextBox { Text = "200" };
        private readonly TextBox _uBarLeg = new TextBox { Text = "400" };
        private readonly TextBox _uBarSideCover = new TextBox { Text = "25" };
        private readonly ProfileBar _profiles;
        private readonly ComboBox _frogShape = new ComboBox();
        private readonly TextBox _lapPhases = new TextBox { Text = "2" };
        private readonly TextBox _meshAngle = new TextBox { Text = "0" };
        private readonly CheckBox _splitBars = new CheckBox { Content = "Резать стержни сеток по длине прутка с нахлёстом" };
        private readonly TextBox _stockLength = new TextBox { Text = "11700" };
        private readonly TextBox _lapFactor = new TextBox { Text = "40" };
        private readonly TextBox _wastePercent = new TextBox { Text = "10" };

        private SortedDictionary<double, double> _consumption = new SortedDictionary<double, double>();
        private double _wasteApplied;
        private SlabUBarSpec? _uSpec;
        private List<SlabUBarPlacement> _uBars = new List<SlabUBarPlacement>();
        private readonly CheckBox _replaceSlabRebar = new CheckBox { Content = "Перед созданием удалить всю арматуру на выбранной плите" };

        private readonly Canvas _canvas = new Canvas { Width = CanvasWidth, Height = CanvasHeight, Background = Brushes.White };
        private readonly TextBlock _summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.Gray };

        private List<FrogChairInstanceLocation> _points = new List<FrogChairInstanceLocation>();
        private List<SlabBarSegment> _slabSegments = new List<SlabBarSegment>();
        private List<Autodesk.Revit.DB.ElementId> _selectedFloorIds = new List<Autodesk.Revit.DB.ElementId>();
        private int _row;
        private bool _ready;

        public FrogChairsDialog(RevitActionRunner runner)
        {
            _runner = runner;
            _floorSelector = new FloorSelector(runner, this, "Армирование плиты", ApplyFloors);
            _selectionStrip = new SelectionStrip(source => _floorSelector.Select(source), true, "Плита не выбрана (показан условный контур 6×4 м)");

            _profiles = new ProfileBar("SlabReinforcement", CaptureProfile, ApplyProfile);

            Title = "Kushon BIM Suite — Армирование плиты";
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            _thickness.Text = "200";

            AddItem(_standard, "СП 63 (Россия)", ReinforcementStandard.SP63_Russia);
            AddItem(_standard, "ШНК 2.03.01-24 (Узбекистан)", ReinforcementStandard.SHNK_Uzbekistan);
            AddItem(_standard, "КМК 2.03.01-96 (Узбекистан)", ReinforcementStandard.KMK_Uzbekistan);
            AddItem(_standard, "Международный", ReinforcementStandard.Global_EurocodeACI);
            _standard.SelectedIndex = 0;

            AddItem(_support, "Опирание на нижнюю арматуру", ChairFootSupportLevel.OnBottomRebar);
            AddItem(_support, "Опирание на опалубку", ChairFootSupportLevel.OnFormworkSlabLevel);
            _support.SelectedIndex = 0;

            AddItem(_frogShape, "Пространственная (ножки в стороны)", 0);
            AddItem(_frogShape, "Плоская (стандартная форма)", 1);
            _frogShape.SelectedIndex = 0;

            // ---- левая колонка: параметры
            var left = new Grid { Margin = new Thickness(16, 16, 8, 16) };
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            AddRow(left, "Стандарт:", _standard);
            AddRow(left, "Опирание лягушек:", _support);
            _support.ToolTip = "Где стоят ножки лягушки: на нижней арматуре или на опалубке (уровне низа плиты).";
            AddRow(left, "Толщина плиты, мм:", _thickness);
            AddRow(left, "Защитный слой верх, мм:", _coverTop);
            AddRow(left, "Защитный слой низ, мм:", _coverBottom);
            AddRow(left, "Арматура лягушки, ⌀:", _frogDiameter);
            AddRow(left, "Шаг по X, мм:", _stepX);
            AddRow(left, "Шаг по Y, мм:", _stepY);
            AddRow(left, "Отступ от края, мм:", _edgeOffset);
            AddRow(left, "Отступ от проёма, мм:", _openingOffset);
            AddRow(left, "", _staggered);
            AddHeader(left, "Рабочая арматура плиты");
            AddRow(left, "", _bottomXEnabled);
            AddRow(left, "Диаметр ⌀ / шаг, мм:", Pair(_bottomMain, _bottomXSpacing));
            AddRow(left, "", _bottomYEnabled);
            AddRow(left, "Диаметр ⌀ / шаг, мм:", Pair(_bottomSecondary, _bottomYSpacing));
            AddRow(left, "", _topXEnabled);
            AddRow(left, "Диаметр ⌀ / шаг, мм:", Pair(_topMain, _topXSpacing));
            AddRow(left, "", _topYEnabled);
            AddRow(left, "Диаметр ⌀ / шаг, мм:", Pair(_topSecondary, _topYSpacing));
            AddRow(left, "Отступ от контура, мм:", _barEdgeOffset);
            AddRow(left, "Отступ от проёмов, мм:", _barOpeningOffset);
            AddHeader(left, "Вспомогательная арматура");
            AddRow(left, "", _createFrogs);
            AddRow(left, "Форма лягушки:", _frogShape);
            _frogShape.ToolTip = "Пространственная: полка и ножки в разные стороны (создаётся как свободная форма). Плоская: все сегменты в одной плоскости (стандартная форма Revit).";
            AddRow(left, "", _uBarsEnabled);
            AddRow(left, "Скоба ⌀ / шаг, мм:", Pair(_uBarDiameter, _uBarSpacing));
            _uBarSpacing.ToolTip = "Шаг скоб вдоль края, мм";
            AddRow(left, "Длина полок скобы, мм:", _uBarLeg);
            _uBarLeg.ToolTip = "От торца плиты внутрь. По умолчанию 400 мм (≈40⌀). Проверьте длину анкеровки/нахлёста по ШНК 2.03.01-24 или КМК 2.03.01-96.";
            AddRow(left, "Защитный слой с торца, мм:", _uBarSideCover);
            AddRow(left, "", _uBarsOpenings);
            AddHeader(left, "Направление сетки");
            var angleButton = new Button { Content = "По длинной стороне", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
            angleButton.Click += (s, e) => AutoAngle();
            var anglePanel = new StackPanel { Orientation = Orientation.Horizontal };
            _meshAngle.Width = 70;
            anglePanel.Children.Add(_meshAngle);
            anglePanel.Children.Add(angleButton);
            AddRow(left, "Угол сетки к оси X, °:", anglePanel);
            _meshAngle.ToolTip = "Поворот основных сеток и лягушек. 0 — по осям X и Y; для повёрнутой плиты нажмите «По длинной стороне».";
            AddHeader(left, "Нарезка стержней и расход");
            AddRow(left, "", _splitBars);
            AddRow(left, "Длина прутка, мм / нахлёст ×⌀:", Pair(_stockLength, _lapFactor));
            AddRow(left, "Разбежка стыков (1–4):", _lapPhases);
            _lapPhases.ToolTip = "На сколько частей разносятся стыки соседних стержней по длине (1 — все стыки в одном сечении, 2 — не более половины в сечении)";
            _lapFactor.ToolTip = "Нахлёст в диаметрах (по ШНК/КМК — по расчёту длины нахлёста, часто 40⌀)";
            AddRow(left, "Запас на отходы, %:", _wastePercent);
            AddRow(left, "", _replaceSlabRebar);

            // ---- правая колонка: превью, итоги, кнопки
            var right = new Grid { Margin = new Thickness(8, 16, 16, 16) };
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(_canvas, 0);
            right.Children.Add(_canvas);

            _summary.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(_summary, 1);
            right.Children.Add(_summary);

            _status.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(_status, 2);
            right.Children.Add(_status);

            var buttons = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var export = new Button { Content = "Экспорт точек в CSV", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            export.Click += (s, e) => ExportCsv();
            Grid.SetColumn(export, 1);
            buttons.Children.Add(export);

            var createRebar = new Button { Content = "Создать арматуру плиты", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            createRebar.Click += (s, e) => CreateSlabReinforcement();
            Grid.SetColumn(createRebar, 3);
            buttons.Children.Add(createRebar);

            var documentation = new Button { Content = "Документация плиты", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            documentation.Click += (s, e) => CreateSlabDocumentation();
            Grid.SetColumn(documentation, 2);
            buttons.Children.Add(documentation);

            var close = new Button { Content = "Закрыть", Width = 90, IsCancel = true };
            close.Click += (s, e) => Close();
            Grid.SetColumn(close, 4);
            buttons.Children.Add(close);

            Grid.SetRow(buttons, 3);
            right.Children.Add(buttons);

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            root.Children.Add(left);
            root.Children.Add(right);
            var profileRow = new Grid { Margin = new Thickness(16, 12, 16, 0) };
            profileRow.Children.Add(_profiles.Element);
            var selectionRow = new Grid { Margin = new Thickness(16, 12, 16, 0) };
            selectionRow.Children.Add(_selectionStrip.Element);

            var outerGrid = new Grid();
            outerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(profileRow, 0);
            Grid.SetRow(selectionRow, 1);
            Grid.SetRow(root, 2);
            outerGrid.Children.Add(profileRow);
            outerGrid.Children.Add(selectionRow);
            outerGrid.Children.Add(root);
            DialogChrome.Setup(this, outerGrid, "FrogChairs");

            foreach (var box in new[] { _thickness, _coverTop, _coverBottom, _topMain, _topSecondary, _bottomMain, _bottomSecondary, _frogDiameter, _stepX, _stepY, _edgeOffset, _openingOffset,
                _bottomXSpacing, _bottomYSpacing, _topXSpacing, _topYSpacing, _barEdgeOffset, _barOpeningOffset,
                _uBarDiameter, _uBarSpacing, _uBarLeg, _uBarSideCover,
                _stockLength, _lapFactor, _wastePercent, _meshAngle, _lapPhases })
                box.TextChanged += (s, e) => Recalculate();
            _standard.SelectionChanged += (s, e) => Recalculate();
            _support.SelectionChanged += (s, e) => Recalculate();
            _staggered.Checked += (s, e) => Recalculate();
            _staggered.Unchecked += (s, e) => Recalculate();
            foreach (CheckBox check in new[] { _bottomXEnabled, _bottomYEnabled, _topXEnabled, _topYEnabled, _replaceSlabRebar, _createFrogs, _uBarsEnabled, _uBarsOpenings, _splitBars })
            {
                check.Checked += (s, e) => Recalculate();
                check.Unchecked += (s, e) => Recalculate();
            }

            _ready = true;
            Recalculate();
            _profiles.LoadLast();
        }

        // ---------- профили

        private Dictionary<string, TextBox> ProfileTextBoxes() => new Dictionary<string, TextBox>
        {
            ["coverTop"] = _coverTop, ["coverBottom"] = _coverBottom, ["topMain"] = _topMain, ["topSecondary"] = _topSecondary,
            ["bottomMain"] = _bottomMain, ["bottomSecondary"] = _bottomSecondary, ["frogDiameter"] = _frogDiameter,
            ["stepX"] = _stepX, ["stepY"] = _stepY, ["edgeOffset"] = _edgeOffset, ["openingOffset"] = _openingOffset,
            ["bottomXSpacing"] = _bottomXSpacing, ["bottomYSpacing"] = _bottomYSpacing, ["topXSpacing"] = _topXSpacing,
            ["topYSpacing"] = _topYSpacing, ["barEdgeOffset"] = _barEdgeOffset, ["barOpeningOffset"] = _barOpeningOffset,
            ["uBarDiameter"] = _uBarDiameter, ["uBarSpacing"] = _uBarSpacing, ["uBarLeg"] = _uBarLeg, ["uBarSideCover"] = _uBarSideCover,
            ["stockLength"] = _stockLength, ["lapFactor"] = _lapFactor, ["wastePercent"] = _wastePercent, ["meshAngle"] = _meshAngle, ["lapPhases"] = _lapPhases
        };

        private Dictionary<string, CheckBox> ProfileChecks() => new Dictionary<string, CheckBox>
        {
            ["staggered"] = _staggered, ["bottomX"] = _bottomXEnabled, ["bottomY"] = _bottomYEnabled, ["topX"] = _topXEnabled,
            ["topY"] = _topYEnabled, ["replace"] = _replaceSlabRebar, ["createFrogs"] = _createFrogs,
            ["uBars"] = _uBarsEnabled, ["uBarsOpenings"] = _uBarsOpenings,
            ["splitBars"] = _splitBars
        };

        private Dictionary<string, string> CaptureProfile()
        {
            var values = new Dictionary<string, string>();
            foreach (KeyValuePair<string, TextBox> pair in ProfileTextBoxes()) values[pair.Key] = pair.Value.Text;
            foreach (KeyValuePair<string, CheckBox> pair in ProfileChecks()) values[pair.Key] = pair.Value.IsChecked == true ? "1" : "0";
            values["standard"] = _standard.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            values["support"] = _support.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            values["frogShape"] = _frogShape.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            return values;
        }

        private void ApplyProfile(Dictionary<string, string> values)
        {
            bool was = _ready;
            _ready = false;
            try
            {
                foreach (KeyValuePair<string, TextBox> pair in ProfileTextBoxes())
                    if (values.TryGetValue(pair.Key, out string? text)) pair.Value.Text = text;
                foreach (KeyValuePair<string, CheckBox> pair in ProfileChecks())
                    if (values.TryGetValue(pair.Key, out string? flag)) pair.Value.IsChecked = flag == "1";
                if (values.TryGetValue("standard", out string? standard) && int.TryParse(standard, out int standardIndex)
                    && standardIndex >= 0 && standardIndex < _standard.Items.Count) _standard.SelectedIndex = standardIndex;
                if (values.TryGetValue("frogShape", out string? frogShape) && int.TryParse(frogShape, out int frogShapeIndex)
                    && frogShapeIndex >= 0 && frogShapeIndex < _frogShape.Items.Count) _frogShape.SelectedIndex = frogShapeIndex;
                if (values.TryGetValue("support", out string? support) && int.TryParse(support, out int supportIndex)
                    && supportIndex >= 0 && supportIndex < _support.Items.Count) _support.SelectedIndex = supportIndex;
            }
            finally { _ready = was; }
            Recalculate();
        }

        /// <summary>Вызывается после выбора плит: читает контур, проёмы и толщину из модели (превью — по первой плите).</summary>
        private void ApplyFloors(List<Autodesk.Revit.DB.Floor> floors)
        {
            var valid = new List<Autodesk.Revit.DB.Floor>();
            FloorBoundaryReader.FloorGeometry? first = null;
            string? firstError = null;
            int skipped = 0;
            foreach (Autodesk.Revit.DB.Floor floor in floors)
            {
                try
                {
                    FloorBoundaryReader.FloorGeometry geometry = FloorBoundaryReader.Read(floor);
                    if (first == null) first = geometry;
                    valid.Add(floor);
                }
                catch (InvalidOperationException ex)
                {
                    skipped++;
                    if (firstError == null) firstError = ex.Message;
                }
            }

            if (first == null)
            {
                Autodesk.Revit.UI.TaskDialog.Show("Армирование плиты", firstError ?? "Не удалось прочитать выбранные плиты.");
                return;
            }

            _selectedFloorIds = valid.Select(floor => floor.Id).ToList();
            _outer = first.Outer;
            _openings = first.Openings;
            _bottomZ = first.BottomZMm;
            if (first.ThicknessMm > 0.0) _thickness.Text = first.ThicknessMm.ToString("0", CultureInfo.CurrentCulture);

            string text = valid.Count == 1
                ? $"Плита выбрана: контур {_outer.Vertices.Count} вершин, проёмов {_openings.Count}"
                : $"Выбрано плит: {valid.Count}. Превью — по первой: контур {_outer.Vertices.Count} вершин, проёмов {_openings.Count}";
            if (skipped > 0) text += $". Пропущено плит: {skipped} (наклонные или без верхней грани)";
            _selectionStrip.SetCount(text);
            Recalculate();
        }

        private void CreateSlabDocumentation()
        {
            if (_selectedFloorIds.Count == 0)
            {
                MessageBox.Show(this, "Сначала выберите плиту с созданной арматурой.", "Документация плиты", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            MessageBoxResult answer = MessageBox.Show(this,
                "Создать 3D-вид, спецификацию и лист для выбранных плит?\n"
                + "Для спецификации к комментариям стержней добавится служебная отметка; существующий текст сохраняется.",
                "Документация плиты", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK) return;

            List<Autodesk.Revit.DB.ElementId> floorIds = new List<Autodesk.Revit.DB.ElementId>(_selectedFloorIds);
            _runner.Run(app =>
            {
                try
                {
                    var floors = new List<Autodesk.Revit.DB.Element>();
                    foreach (Autodesk.Revit.DB.ElementId floorId in floorIds)
                    {
                        Autodesk.Revit.DB.Element? floor = app.ActiveUIDocument.Document.GetElement(floorId);
                        if (floor != null) floors.Add(floor);
                    }
                    if (floors.Count == 0) throw new InvalidOperationException("Выбранные плиты не найдены в активном документе.");
                    ReinforcementDocumentationCreator.Result result = ReinforcementDocumentationCreator.Create(
                        app.ActiveUIDocument.Document, floors, new ReinforcementDocumentationCreator.Options());
                    Autodesk.Revit.UI.TaskDialog.Show("Документация плиты", string.Join(Environment.NewLine, result.Messages));
                }
                catch (Exception ex)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("Документация плиты", "Не удалось создать документацию: " + ex.Message);
                }
            });
        }

        private static void AddItem(ComboBox combo, string text, object value)
        {
            combo.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        }

        private static T SelectedValue<T>(ComboBox combo) => (T)((ComboBoxItem)combo.SelectedItem).Tag;

        private void AddHeader(Grid grid, string title)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };
            Grid.SetRow(header, row);
            Grid.SetColumnSpan(header, 2);
            grid.Children.Add(header);
            _row++;
        }

        private static UIElement Pair(UIElement first, UIElement second)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            if (first is FrameworkElement firstElement) firstElement.Width = 70;
            if (second is FrameworkElement secondElement)
            {
                secondElement.Width = 80;
                secondElement.Margin = new Thickness(6, 0, 0, 0);
                secondElement.ToolTip = "Шаг сетки, мм";
            }
            panel.Children.Add(first);
            panel.Children.Add(second);
            return panel;
        }

        private void AddRow(Grid grid, string label, UIElement control)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 12, 3) };
            Grid.SetRow(text, _row);
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            if (control is FrameworkElement element) element.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetRow(control, _row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            _row++;
        }

        private static bool TryNumber(TextBox box, string name, out double value, out string error)
        {
            error = "";
            if (!double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || value < 0.0 || double.IsNaN(value) || double.IsInfinity(value))
            {
                error = $"Поле «{name}»: введите неотрицательное число.";
                return false;
            }
            return true;
        }

        private bool TryReadParameters(out FrogChairParameters p, out string error)
        {
            p = new FrogChairParameters();
            double thickness, coverTop, coverBottom, topMain, topSecondary, bottomMain, bottomSecondary, frog, stepX, stepY, edge, opening;
            if (!TryNumber(_thickness, "Толщина плиты", out thickness, out error)) return false;
            if (!TryNumber(_coverTop, "Защитный слой верх", out coverTop, out error)) return false;
            if (!TryNumber(_coverBottom, "Защитный слой низ", out coverBottom, out error)) return false;
            if (!TryNumber(_topMain, "Верх. арматура осн.", out topMain, out error)) return false;
            if (!TryNumber(_topSecondary, "Верх. арматура доп.", out topSecondary, out error)) return false;
            if (!TryNumber(_bottomMain, "Ниж. арматура осн.", out bottomMain, out error)) return false;
            if (!TryNumber(_bottomSecondary, "Ниж. арматура доп.", out bottomSecondary, out error)) return false;
            if (!TryNumber(_frogDiameter, "Арматура лягушки", out frog, out error)) return false;
            if (!TryNumber(_stepX, "Шаг по X", out stepX, out error)) return false;
            if (!TryNumber(_stepY, "Шаг по Y", out stepY, out error)) return false;
            if (!TryNumber(_edgeOffset, "Отступ от края", out edge, out error)) return false;
            if (!TryNumber(_openingOffset, "Отступ от проёма", out opening, out error)) return false;

            p.SlabThicknessMm = thickness;
            p.ConcreteCoverTopMm = coverTop;
            p.ConcreteCoverBottomMm = coverBottom;
            p.TopMainRebarDiameterMm = topMain;
            p.TopSecondaryRebarDiameterMm = topSecondary;
            p.BottomMainRebarDiameterMm = bottomMain;
            p.BottomSecondaryRebarDiameterMm = bottomSecondary;
            p.FrogBarDiameterMm = frog;
            p.GridStepXMm = stepX;
            p.GridStepYMm = stepY;
            p.EdgeOffsetMm = edge;
            p.OpeningOffsetMm = opening;
            p.SupportLevel = SelectedValue<ChairFootSupportLevel>(_support);
            p.UseStaggeredPattern = _staggered.IsChecked == true;
            return true;
        }

        private void Recalculate()
        {
            if (!_ready) return;

            if (!TryReadParameters(out FrogChairParameters p, out string error))
            {
                ShowError(error);
                return;
            }

            var standard = SelectedValue<ReinforcementStandard>(_standard);
            try
            {
                FrogChairDimensions dims = _calculator.CalculateDimensions(p, standard);
                double angleRad = ReadAngleRad();
                _uSpec = _uBarsEnabled.IsChecked == true ? BuildUBarSpec(p, _bottomZ) : null;
                // лягушки не ставим там, где проходят полки П-образных скоб
                if (_uSpec != null) p.EdgeOffsetMm = Math.Max(p.EdgeOffsetMm, FrogEdgeClearance(_uSpec, dims));
                _points = PlaceFrogs(p, _outer, _openings, _bottomZ, standard, angleRad);
                _slabSegments = SlabRebarLayout.Generate(_outer, _openings, BuildSlabLayers(p, _bottomZ), angleRad);
                _uBars = _uSpec != null ? SlabAuxRebar.GenerateUBars(_outer, _openings, _uSpec) : new List<SlabUBarPlacement>();
                ReadSplit(out double stockMm, out double lapFactor);
                if (stockMm > 0.0) _slabSegments = SlabBarSplitter.Split(_slabSegments, stockMm, lapFactor, LapPhases);
                string uLine = "";
                if (_uSpec != null)
                {
                    double perBarMm = 2.0 * (_uSpec.LegMm - _uSpec.SideCoverMm - _uSpec.DiameterMm / 2.0) + (_uSpec.ZTopMm - _uSpec.ZBottomMm);
                    double uWeightKg = _uBars.Count * Math.PI * _uSpec.DiameterMm * _uSpec.DiameterMm / 4.0 * perBarMm * 7.85e-6;
                    uLine = $"П-образные скобы: {_uBars.Count} шт., ≈{uWeightKg:0.#} кг.\n";
                }

                double totalWeight = _points.Count * dims.WeightKg;
                double totalLengthM = _points.Count * dims.TotalCutLengthMm / 1000.0;
                double slabBarLengthM = _slabSegments.Sum(segment =>
                    Math.Sqrt(Math.Pow(segment.EndXmm - segment.StartXmm, 2.0) + Math.Pow(segment.EndYmm - segment.StartYmm, 2.0))) / 1000.0;
                double slabBarWeightKg = _slabSegments.Sum(segment =>
                    Math.PI * segment.DiameterMm * segment.DiameterMm / 4.0
                    * Math.Sqrt(Math.Pow(segment.EndXmm - segment.StartXmm, 2.0) + Math.Pow(segment.EndYmm - segment.StartYmm, 2.0))
                    * 7.85e-6);

                double wastePercent = ReadNumber(_wastePercent, "Запас на отходы", true);
                _wasteApplied = wastePercent;
                _consumption = new SortedDictionary<double, double>();
                void AddUse(double diameter, double lengthMm)
                {
                    double key = Math.Round(diameter, 1);
                    _consumption.TryGetValue(key, out double sum);
                    _consumption[key] = sum + lengthMm;
                }
                foreach (SlabBarSegment segment in _slabSegments) AddUse(segment.DiameterMm, SegmentLength(segment));
                AddUse(dims.FrogBarDiameterMm, _points.Count * dims.TotalCutLengthMm);
                if (_uSpec != null && _uBars.Count > 0)
                    AddUse(_uSpec.DiameterMm, _uBars.Count * (2.0 * (_uSpec.LegMm - _uSpec.SideCoverMm - _uSpec.DiameterMm / 2.0) + (_uSpec.ZTopMm - _uSpec.ZBottomMm)));

                double allKg = 0.0;
                var usageParts = new List<string>();
                foreach (KeyValuePair<double, double> use in _consumption)
                {
                    double withWasteMm = use.Value * (1.0 + wastePercent / 100.0);
                    double kg = Math.PI * use.Key * use.Key / 4.0 * withWasteMm * 7.85e-6;
                    allKg += kg;
                    usageParts.Add($"⌀{use.Key:0.#}: {withWasteMm / 1000.0:0.#} м.п., {kg:0.#} кг");
                }
                string consumptionLine = $"Расход с запасом {wastePercent:0.#} %: " + string.Join("; ", usageParts) + $". Всего ≈{allKg:0.#} кг.";

                _summary.SetResourceReference(TextBlock.ForegroundProperty, "PluginTextBrush");
                _summary.Text =
                    $"Сетки плиты: {_slabSegments.Count} стержней, {slabBarLengthM:0.#} м.п., ≈{slabBarWeightKg:0.#} кг.\n" + uLine +
                    $"Количество лягушек: {_points.Count} шт.\n" +
                    $"Высота: {dims.TotalHeightMm:0.#} мм, полка: {dims.TopShelfLengthMm:0.#} мм, лапка: {dims.FootLengthMm:0.#} мм\n" +
                    $"Длина заготовки: {dims.TotalCutLengthMm:0.#} мм, масса: {dims.WeightKg:0.###} кг/шт.\n" +
                    $"Итого лягушек: {totalWeight:0.#} кг, {totalLengthM:0.#} м.п. ⌀{dims.FrogBarDiameterMm:0.#}\n" + consumptionLine;
                _status.Text = $"Контур плиты: {_outer.Vertices.Count} вершин, проёмов: {_openings.Count}. Превью сеток условное. Перед выпуском проверьте расчёт, анкеровку и защитный слой.";
                Draw();
            }
            catch (ArgumentException ex)
            {
                ShowError(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                ShowError(ex.Message);
            }
        }

        private void ShowError(string message)
        {
            _points = new List<FrogChairInstanceLocation>();
            _slabSegments = new List<SlabBarSegment>();
            _uBars = new List<SlabUBarPlacement>();
            _uSpec = null;
            _consumption = new SortedDictionary<double, double>();
            _canvas.Children.Clear();
            _summary.Foreground = Brushes.Firebrick;
            _summary.Text = message;
        }

        private void Draw()
        {
            _canvas.Children.Clear();
            _outer.GetBoundingBox(out double minX, out double maxX, out double minY, out double maxY);
            double width = maxX - minX, height = maxY - minY;
            if (width <= 0.0 || height <= 0.0) return;

            const double pad = 10.0;
            double scale = Math.Min((CanvasWidth - 2 * pad) / width, (CanvasHeight - 2 * pad) / height);

            Point Map(double x, double y) => new Point(pad + (x - minX) * scale, CanvasHeight - pad - (y - minY) * scale);

            AddPolygon(_outer, Brushes.LightGray, Brushes.DimGray, Map);
            foreach (Polygon2D opening in _openings)
                AddPolygon(opening, Brushes.White, Brushes.Firebrick, Map);

            foreach (SlabBarSegment segment in _slabSegments)
            {
                Point start = Map(segment.StartXmm, segment.StartYmm);
                Point end = Map(segment.EndXmm, segment.EndYmm);
                _canvas.Children.Add(new Line
                {
                    X1 = start.X,
                    Y1 = start.Y,
                    X2 = end.X,
                    Y2 = end.Y,
                    Stroke = LayerBrush(segment.LayerName),
                    StrokeThickness = 1.2
                });
            }

            if (_uSpec != null)
            {
                foreach (SlabUBarPlacement bar in _uBars)
                {
                    Point start = Map(bar.EdgeXmm + bar.NormalX * _uSpec.SideCoverMm, bar.EdgeYmm + bar.NormalY * _uSpec.SideCoverMm);
                    Point end = Map(bar.EdgeXmm + bar.NormalX * _uSpec.LegMm, bar.EdgeYmm + bar.NormalY * _uSpec.LegMm);
                    _canvas.Children.Add(new Line { X1 = start.X, Y1 = start.Y, X2 = end.X, Y2 = end.Y, Stroke = Brushes.Magenta, StrokeThickness = 1.5 });
                }
            }

            foreach (FrogChairInstanceLocation chair in _points)
            {
                Point at = Map(chair.Coordinates.X, chair.Coordinates.Y);
                var dot = new Ellipse { Width = 4, Height = 4, Fill = Brushes.SteelBlue };
                Canvas.SetLeft(dot, at.X - 2);
                Canvas.SetTop(dot, at.Y - 2);
                _canvas.Children.Add(dot);
            }
        }

        private void AddPolygon(Polygon2D polygon, Brush fill, Brush stroke, Func<double, double, Point> map)
        {
            var shape = new Polygon { Fill = fill, Stroke = stroke, StrokeThickness = 1.0 };
            foreach (Point2D vertex in polygon.Vertices)
                shape.Points.Add(map(vertex.X, vertex.Y));
            _canvas.Children.Add(shape);
        }

        private List<SlabBarLayer> BuildSlabLayers(FrogChairParameters p, double bottomZ)
        {
            double bottomXStep = ReadNumber(_bottomXSpacing, "Шаг нижней арматуры X");
            double bottomYStep = ReadNumber(_bottomYSpacing, "Шаг нижней арматуры Y");
            double topXStep = ReadNumber(_topXSpacing, "Шаг верхней арматуры X");
            double topYStep = ReadNumber(_topYSpacing, "Шаг верхней арматуры Y");
            double edgeOffset = ReadNumber(_barEdgeOffset, "Отступ арматуры от края", true);
            double openingOffset = ReadNumber(_barOpeningOffset, "Отступ арматуры от проёмов", true);
            bool bottomX = _bottomXEnabled.IsChecked == true;
            bool bottomY = _bottomYEnabled.IsChecked == true;
            bool topX = _topXEnabled.IsChecked == true;
            bool topY = _topYEnabled.IsChecked == true;
            if (!bottomX && !bottomY && !topX && !topY)
                throw new ArgumentException("Выберите хотя бы один слой арматуры плиты.");

            double bottomStack = (bottomX ? p.BottomMainRebarDiameterMm : 0.0) + (bottomY ? p.BottomSecondaryRebarDiameterMm : 0.0);
            double topStack = (topX ? p.TopMainRebarDiameterMm : 0.0) + (topY ? p.TopSecondaryRebarDiameterMm : 0.0);
            if (p.SlabThicknessMm < p.ConcreteCoverBottomMm + p.ConcreteCoverTopMm + bottomStack + topStack)
                throw new ArgumentException("Толщины плиты не хватает для выбранных сеток и защитных слоёв. Проверьте диаметры и толщину.");

            double bx = p.BottomMainRebarDiameterMm;
            double by = p.BottomSecondaryRebarDiameterMm;
            double tx = p.TopMainRebarDiameterMm;
            double ty = p.TopSecondaryRebarDiameterMm;
            double bottomXCenter = bottomZ + p.ConcreteCoverBottomMm + bx / 2.0;
            double bottomYCenter = bottomZ + p.ConcreteCoverBottomMm + (bottomX ? bx : 0.0) + by / 2.0;
            double topXCenter = bottomZ + p.SlabThicknessMm - p.ConcreteCoverTopMm - tx / 2.0;
            double topYCenter = bottomZ + p.SlabThicknessMm - p.ConcreteCoverTopMm - (topX ? tx : 0.0) - ty / 2.0;

            return new List<SlabBarLayer>
            {
                Layer(bottomX, true, bx, bottomXStep, bottomXCenter, p.ConcreteCoverBottomMm, edgeOffset, openingOffset, "Нижняя X"),
                Layer(bottomY, false, by, bottomYStep, bottomYCenter, p.ConcreteCoverBottomMm, edgeOffset, openingOffset, "Нижняя Y"),
                Layer(topX, true, tx, topXStep, topXCenter, p.ConcreteCoverTopMm, edgeOffset, openingOffset, "Верхняя X"),
                Layer(topY, false, ty, topYStep, topYCenter, p.ConcreteCoverTopMm, edgeOffset, openingOffset, "Верхняя Y")
            };
        }

        /// <summary>Параметры П-образных скоб для плиты с низом на отметке bottomZ; ArgumentException — неверные данные.</summary>
        private SlabUBarSpec BuildUBarSpec(FrogChairParameters p, double bottomZ)
        {
            double diameter = ReadNumber(_uBarDiameter, "Диаметр скобы");
            double spacing = ReadNumber(_uBarSpacing, "Шаг скоб");
            double leg = ReadNumber(_uBarLeg, "Длина полок скобы");
            double sideCover = ReadNumber(_uBarSideCover, "Защитный слой с торца");

            double bottomStack = (_bottomXEnabled.IsChecked == true ? p.BottomMainRebarDiameterMm : 0.0)
                + (_bottomYEnabled.IsChecked == true ? p.BottomSecondaryRebarDiameterMm : 0.0);
            double topStack = (_topXEnabled.IsChecked == true ? p.TopMainRebarDiameterMm : 0.0)
                + (_topYEnabled.IsChecked == true ? p.TopSecondaryRebarDiameterMm : 0.0);

            // полки скобы лежат между сетками: верхняя под верхней сеткой, нижняя над нижней
            double zTop = bottomZ + p.SlabThicknessMm - p.ConcreteCoverTopMm - topStack - diameter / 2.0;
            double zBottom = bottomZ + p.ConcreteCoverBottomMm + bottomStack + diameter / 2.0;
            if (zTop - zBottom < diameter)
                throw new ArgumentException("Для П-образных скоб не хватает места между верхней и нижней сетками. Уменьшите диаметр скобы или отключите её.");
            if (leg < sideCover + diameter + 50.0)
                throw new ArgumentException("Длина полок скобы слишком мала: она должна быть больше защитного слоя с торца плюс диаметр.");

            return new SlabUBarSpec
            {
                DiameterMm = diameter,
                SpacingMm = spacing,
                LegMm = leg,
                SideCoverMm = sideCover,
                CornerOffsetMm = sideCover + diameter,
                ZTopMm = zTop,
                ZBottomMm = zBottom,
                AtOpenings = _uBarsOpenings.IsChecked == true
            };
        }

        private static double SegmentLength(SlabBarSegment s)
            => Math.Sqrt(Math.Pow(s.EndXmm - s.StartXmm, 2.0) + Math.Pow(s.EndYmm - s.StartYmm, 2.0));

        /// <summary>Угол сетки из поля окна в радианах (допускается от −180° до 180°).</summary>
        private double ReadAngleRad()
        {
            if (!double.TryParse(_meshAngle.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double degrees)
                || double.IsNaN(degrees) || Math.Abs(degrees) > 180.0)
                throw new ArgumentException("Поле «Угол сетки»: введите число от −180 до 180.");
            return degrees * Math.PI / 180.0;
        }

        /// <summary>Угол по самой длинной стороне контура плиты, приведённый к диапазону (−90°; 90°].</summary>
        private void AutoAngle()
        {
            double longest = 0.0, angle = 0.0;
            int n = _outer.Vertices.Count;
            for (int i = 0; i < n; i++)
            {
                Point2D a = _outer.Vertices[i], b = _outer.Vertices[(i + 1) % n];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length > longest)
                {
                    longest = length;
                    angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                }
            }
            while (angle > 90.0) angle -= 180.0;
            while (angle <= -90.0) angle += 180.0;
            _meshAngle.Text = angle.ToString("0.##", CultureInfo.CurrentCulture);
        }

        /// <summary>Лягушки по сетке, повёрнутой на angleRad: раскладка в повёрнутой системе координат и возврат точек обратно.</summary>
        private List<FrogChairInstanceLocation> PlaceFrogs(FrogChairParameters p, Polygon2D outer, List<Polygon2D> openings,
            double bottomZ, ReinforcementStandard standard, double angleRad)
        {
            if (Math.Abs(angleRad) < 1e-9)
                return _calculator.GeneratePlacementPoints(p, outer, openings, bottomZ, standard);

            Polygon2D localOuter = SlabRebarLayout.Rotate(outer, -angleRad);
            List<Polygon2D> localOpenings = openings.Select(opening => SlabRebarLayout.Rotate(opening, -angleRad)).ToList();
            double cos = Math.Cos(angleRad), sin = Math.Sin(angleRad), degrees = angleRad * 180.0 / Math.PI;
            return _calculator.GeneratePlacementPoints(p, localOuter, localOpenings, bottomZ, standard)
                .Select(location => new FrogChairInstanceLocation(
                    new Point3D(location.Coordinates.X * cos - location.Coordinates.Y * sin,
                        location.Coordinates.X * sin + location.Coordinates.Y * cos, location.Coordinates.Z),
                    location.RotationAngle + degrees))
                .ToList();
        }

        /// <summary>Число фаз разбежки стыков из поля окна (1–4); неверное значение — 2.</summary>
        private int LapPhases
            => int.TryParse(_lapPhases.Text.Trim(), out int phases) && phases >= 1 && phases <= 4 ? phases : 2;

        private void ReadSplit(out double stockMm, out double lapFactor)
        {
            stockMm = 0.0;
            lapFactor = 0.0;
            if (_splitBars.IsChecked != true) return;
            stockMm = ReadNumber(_stockLength, "Длина прутка");
            lapFactor = ReadNumber(_lapFactor, "Нахлёст, ×⌀", true);
        }

        private static double FrogEdgeClearance(SlabUBarSpec spec, FrogChairDimensions dims)
            => spec.LegMm + dims.TopShelfLengthMm / 2.0 + dims.FootLengthMm;

        private static SlabBarLayer Layer(bool enabled, bool alongX, double diameter, double spacing, double z, double cover,
            double edgeOffset, double openingOffset, string name)
        {
            return new SlabBarLayer
            {
                Enabled = enabled,
                AlongX = alongX,
                DiameterMm = diameter,
                SpacingMm = spacing,
                CenterZmm = z,
                EdgeClearanceMm = Math.Max(edgeOffset, cover + diameter / 2.0),
                OpeningClearanceMm = Math.Max(openingOffset, cover + diameter / 2.0),
                Name = name
            };
        }

        private static double ReadNumber(TextBox field, string name, bool allowZero = false)
        {
            if (!double.TryParse(field.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || value < 0.0 || (!allowZero && value == 0.0) || double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException($"Поле «{name}»: введите {(allowZero ? "неотрицательное" : "положительное")} число.");
            return value;
        }

        private static Brush LayerBrush(string layer)
        {
            if (layer.StartsWith("Нижняя X", StringComparison.Ordinal)) return Brushes.DodgerBlue;
            if (layer.StartsWith("Нижняя Y", StringComparison.Ordinal)) return Brushes.RoyalBlue;
            if (layer.StartsWith("Верхняя X", StringComparison.Ordinal)) return Brushes.OrangeRed;
            return Brushes.DarkOrange;
        }

        private void CreateSlabReinforcement()
        {
            if (_selectedFloorIds.Count == 0)
            {
                MessageBox.Show(this, "Сначала выберите плиту кнопкой «Выбрать ▾» в верхней строке окна.",
                    "Kushon BIM Suite", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!TryReadParameters(out FrogChairParameters parameters, out string error))
            {
                ShowError(error);
                return;
            }

            bool uOn = _uBarsEnabled.IsChecked == true;
            bool frogsOn = _createFrogs.IsChecked == true;
            bool spatialFrogs = _frogShape.SelectedIndex == 0;
            var standard = SelectedValue<ReinforcementStandard>(_standard);
            double stockMm = 0.0, lapFactor = 0.0, angleRad = 0.0;
            try
            {
                BuildSlabLayers(parameters, _bottomZ);
                if (uOn) BuildUBarSpec(parameters, _bottomZ);
                ReadSplit(out stockMm, out lapFactor);
                angleRad = ReadAngleRad();
            }
            catch (ArgumentException ex) { ShowError(ex.Message); return; }

            bool replace = _replaceSlabRebar.IsChecked == true;
            if (replace && MessageBox.Show(this,
                "Будут удалены все существующие стержни, у которых выбранные плиты являются хостом. Продолжить?",
                "Замена арматуры плиты", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return;
            if (MessageBox.Show(this,
                "Создать выбранные прямые сетки арматуры в выбранных плитах (" + _selectedFloorIds.Count + " шт.)? Это не расчёт несущей способности и не проверка по норме; схему и анкеровку должен проверить проектировщик.",
                "Создание арматуры плиты", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return;

            List<Autodesk.Revit.DB.ElementId> floorIds = new List<Autodesk.Revit.DB.ElementId>(_selectedFloorIds);
            _runner.Run(app =>
            {
                Autodesk.Revit.DB.Document doc = app.ActiveUIDocument.Document;
                bool many = floorIds.Count > 1;
                double baseThickness = parameters.SlabThicknessMm;
                int created = 0, failed = 0, doneFloors = 0, createdFrogs = 0, createdUBars = 0;
                double baseEdge = parameters.EdgeOffsetMm;
                var messages = new List<string>();

                foreach (Autodesk.Revit.DB.ElementId floorId in floorIds)
                {
                    string label = "Плита " + floorId.GetIdValue();
                    if (!(doc.GetElement(floorId) is Autodesk.Revit.DB.Floor floor))
                    {
                        messages.Add(label + ": больше не найдена в активном документе.");
                        continue;
                    }

                    try
                    {
                        FloorBoundaryReader.FloorGeometry geometry = FloorBoundaryReader.Read(floor);
                        // для одной плиты берём толщину из поля окна (её можно править), для нескольких — свою у каждой
                        parameters.SlabThicknessMm = many && geometry.ThicknessMm > 0.0 ? geometry.ThicknessMm : baseThickness;
                        List<SlabBarLayer> layers = BuildSlabLayers(parameters, geometry.BottomZMm);
                        SlabRebarCreator.Result creation = SlabRebarCreator.Create(doc, floor, geometry.Outer, geometry.Openings, layers, replace, stockMm, lapFactor, angleRad, LapPhases);
                        created += creation.CreatedBars;
                        failed += creation.FailedBars;
                        doneFloors++;

                        // вспомогательная арматура: лягушки и П-образные скобы
                        SlabUBarSpec? uSpec = uOn ? BuildUBarSpec(parameters, geometry.BottomZMm) : null;
                        FrogChairDimensions? frogDims = null;
                        var frogs = new List<FrogChairInstanceLocation>();
                        if (frogsOn)
                        {
                            frogDims = _calculator.CalculateDimensions(parameters, standard);
                            parameters.EdgeOffsetMm = uSpec != null ? Math.Max(baseEdge, FrogEdgeClearance(uSpec, frogDims)) : baseEdge;
                            frogs = PlaceFrogs(parameters, geometry.Outer, geometry.Openings, geometry.BottomZMm, standard, angleRad);
                        }
                        List<SlabUBarPlacement> uBars = uSpec != null
                            ? SlabAuxRebar.GenerateUBars(geometry.Outer, geometry.Openings, uSpec)
                            : new List<SlabUBarPlacement>();
                        if (frogs.Count > 0 || uBars.Count > 0)
                        {
                            SlabAuxRebar.Result aux = SlabAuxRebar.Create(doc, floor, frogs, frogDims, uBars, uSpec, spatialFrogs: spatialFrogs);
                            createdFrogs += aux.CreatedFrogs;
                            createdUBars += aux.CreatedUBars;
                            failed += aux.Failed;
                            foreach (string note in aux.Messages)
                                if (messages.Count < 12) messages.Add(many ? label + ": " + note : note);
                        }
                        foreach (string note in creation.Messages)
                            if (messages.Count < 12) messages.Add(many ? label + ": " + note : note);
                    }
                    catch (Exception ex)
                    {
                        if (messages.Count < 12) messages.Add(label + ": " + ex.Message);
                    }
                }

                parameters.SlabThicknessMm = baseThickness;
                parameters.EdgeOffsetMm = baseEdge;
                string report = (many ? $"Плит обработано: {doneFloors} из {floorIds.Count}. " : "")
                    + $"Создано стержней: {created}; ошибок: {failed}."
                    + (createdFrogs + createdUBars > 0 ? $" Лягушек: {createdFrogs}; П-образных скоб: {createdUBars}." : "")
                    + (messages.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, messages));
                Dispatcher.Invoke(() => _status.Text = report);
                Autodesk.Revit.UI.TaskDialog.Show("Kushon BIM Suite — Армирование плиты", report);
            });
        }

        private void ExportCsv()
        {
            if (_points.Count == 0 && _consumption.Count == 0)
            {
                _status.Text = "Нет данных для экспорта.";
                return;
            }

            try
            {
                string file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "frog_chairs.csv");
                var sb = new StringBuilder("X_mm;Y_mm;Z_mm;Angle_deg\r\n");
                foreach (FrogChairInstanceLocation c in _points)
                    sb.AppendLine(string.Join(";",
                        c.Coordinates.X.ToString("0.#", CultureInfo.CurrentCulture),
                        c.Coordinates.Y.ToString("0.#", CultureInfo.CurrentCulture),
                        c.Coordinates.Z.ToString("0.#", CultureInfo.CurrentCulture),
                        c.RotationAngle.ToString("0", CultureInfo.CurrentCulture)));
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
                _status.Foreground = Brushes.Gray;
                string usageFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "rebar_consumption.csv");
                var usage = new StringBuilder("Diameter_mm;Length_m;Waste_percent;Length_with_waste_m;Mass_kg_with_waste\r\n");
                foreach (KeyValuePair<double, double> use in _consumption)
                {
                    double withWasteMm = use.Value * (1.0 + _wasteApplied / 100.0);
                    double kg = Math.PI * use.Key * use.Key / 4.0 * withWasteMm * 7.85e-6;
                    usage.AppendLine(string.Join(";",
                        use.Key.ToString("0.#", CultureInfo.CurrentCulture),
                        (use.Value / 1000.0).ToString("0.##", CultureInfo.CurrentCulture),
                        _wasteApplied.ToString("0.#", CultureInfo.CurrentCulture),
                        (withWasteMm / 1000.0).ToString("0.##", CultureInfo.CurrentCulture),
                        kg.ToString("0.##", CultureInfo.CurrentCulture)));
                }
                File.WriteAllText(usageFile, usage.ToString(), new UTF8Encoding(true));
                _status.Text = "Сохранено: " + file + "; " + usageFile;
            }
            catch (Exception ex)
            {
                _status.Text = "Не удалось сохранить файл: " + ex.Message;
            }
        }
    }
}

