using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using RevitPlugin.FrogChairs.Core;
using RevitPlugin.UI.Geometry;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    /// <summary>
    /// Усиление выбранных плит: локальные усиливающие сетки в местах, которые задаёт пользователь
    /// (по колоннам, по точкам, по двум углам, по координатам или на всю плиту), и надопорные стержни вдоль балок.
    /// Основные сетки не создаёт и не меняет: усиление добавляется внутрь основных сеток.
    /// </summary>
    public class SlabExtraReinforcementDialog : Window
    {
        private const double CanvasWidth = 440;
        private const double CanvasHeight = 340;
        private const double MmToFeetInv = 304.8;

        private Polygon2D _outer = new Polygon2D { Vertices = { new Point2D(0, 0), new Point2D(6000, 0), new Point2D(6000, 4000), new Point2D(0, 4000) } };
        private List<Polygon2D> _openings = new List<Polygon2D>();
        private double _bottomZ;
        private List<Autodesk.Revit.DB.ElementId> _floorIds = new List<Autodesk.Revit.DB.ElementId>();

        private readonly RevitActionRunner _runner;
        private readonly SelectionStrip _selectionStrip;
        private readonly FloorSelector _floorSelector;
        private readonly ProfileBar _profiles;
        private bool _ready;

        private readonly TextBox _thickness = new TextBox { Text = "200" };
        private readonly TextBox _coverTop = new TextBox { Text = "25" };
        private readonly TextBox _coverBottom = new TextBox { Text = "25" };
        private readonly TextBox _bottomMain = new TextBox { Text = "12" };
        private readonly TextBox _bottomSecondary = new TextBox { Text = "12" };
        private readonly TextBox _topMain = new TextBox { Text = "12" };
        private readonly TextBox _topSecondary = new TextBox { Text = "12" };
        private readonly TextBox _edgeOffset = new TextBox { Text = "40" };
        private readonly TextBox _openingOffset = new TextBox { Text = "50" };

        private readonly ComboBox _layer = new ComboBox();
        private readonly TextBox _zoneD = new TextBox { Text = "16" };
        private readonly TextBox _zoneStep = new TextBox { Text = "200" };
        private readonly TextBox _rectX = new TextBox { Text = "0" };
        private readonly TextBox _rectY = new TextBox { Text = "0" };
        private readonly TextBox _rectW = new TextBox { Text = "2600" };
        private readonly TextBox _rectH = new TextBox { Text = "2600" };
        private readonly TextBox _beamHalfWidth = new TextBox { Text = "800" };
        private List<Polygon2D> _allOuters = new List<Polygon2D>();
        private readonly ListBox _rectList = new ListBox { Height = 80 };
        private readonly ListBox _zoneList = new ListBox { Height = 70 };

        private readonly CheckBox _suEnabled = new CheckBox { Content = "Надопорные стержни вдоль балок" };
        private readonly TextBox _suD = new TextBox { Text = "10" };
        private readonly TextBox _suStep = new TextBox { Text = "200" };
        private readonly TextBox _suLen = new TextBox { Text = "1600" };
        private readonly TextBlock _beamCount = new TextBlock { Text = "Балок выбрано: 0" };

        private readonly CheckBox _openEnabled = new CheckBox { Content = "Армировать проёмы плиты" };
        private readonly TextBox _openMin = new TextBox { Text = "300" };
        private readonly CheckBox _openBottom = new CheckBox { Content = "Дополнительные стержни: низ", IsChecked = true };
        private readonly CheckBox _openTop = new CheckBox { Content = "Дополнительные стержни: верх", IsChecked = true };
        private readonly TextBox _openD = new TextBox { Text = "12" };
        private readonly TextBox _openCount = new TextBox { Text = "2" };
        private readonly TextBox _openSpacing = new TextBox { Text = "50" };
        private readonly TextBox _openOffset = new TextBox { Text = "50" };
        private readonly TextBox _openAnchor = new TextBox { Text = "40" };
        private readonly CheckBox _diagBottom = new CheckBox { Content = "Угловые диагональные стержни: низ", IsChecked = true };
        private readonly CheckBox _diagTop = new CheckBox { Content = "Угловые диагональные стержни: верх", IsChecked = true };
        private readonly TextBox _diagD = new TextBox { Text = "12" };
        private readonly TextBox _diagLen = new TextBox { Text = "600" };
        private readonly TextBox _diagOffset = new TextBox { Text = "50" };
        private readonly CheckBox _stirEnabled = new CheckBox { Content = "Хомуты по сторонам проёма", IsChecked = true };
        private readonly TextBox _stirD = new TextBox { Text = "8" };
        private readonly TextBox _stirStep = new TextBox { Text = "200" };
        private readonly TextBlock _openingLabel = new TextBlock { Text = "Проёмов вручную: 0" };

        private readonly CheckBox _deleteOld = new CheckBox { Content = "Удалить ранее созданное этим окном усиление" };
        private readonly CheckBox _splitBars = new CheckBox { Content = "Резать стержни по длине прутка с нахлёстом" };
        private readonly TextBox _lapPhases = new TextBox { Text = "2" };
        private readonly TextBox _stockLength = new TextBox { Text = "11700" };
        private readonly TextBox _lapFactor = new TextBox { Text = "40" };
        private readonly TextBox _wastePercent = new TextBox { Text = "10" };

        private readonly Canvas _canvas = new Canvas { Width = CanvasWidth, Height = CanvasHeight, Background = Brushes.White };
        private readonly TextBlock _summary = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = CanvasWidth };
        private readonly TextBlock _status = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = CanvasWidth };

        private List<SlabPatchRect> _rects = new List<SlabPatchRect>();
        private List<SlabZoneDef> _zones = new List<SlabZoneDef>();
        private List<SlabBeamLine> _beams = new List<SlabBeamLine>();
        private List<SlabBarSegment> _extraSegments = new List<SlabBarSegment>();
        private List<Polygon2D> _manualOpenings = new List<Polygon2D>();
        private List<SlabUBarPlacement> _stirrups = new List<SlabUBarPlacement>();
        private SlabOpeningSpec? _openingSpec;
        private readonly List<string> _notes = new List<string>();

        private sealed class ExtraPart
        {
            public SlabExtraSpec Spec { get; set; } = new SlabExtraSpec();
            public List<SlabPatchRect> Rects { get; set; } = new List<SlabPatchRect>();
            public List<SlabBeamLine> Beams { get; set; } = new List<SlabBeamLine>();
        }

        public SlabExtraReinforcementDialog(RevitActionRunner runner)
        {
            _runner = runner;
            _floorSelector = new FloorSelector(runner, this, "Усиление плиты", ApplyFloors);
            _selectionStrip = new SelectionStrip(source => _floorSelector.Select(source), true, "Плита не выбрана (показан условный контур 6×4 м)");
            _profiles = new ProfileBar("SlabExtraReinforcement", CaptureProfile, ApplyProfile);

            Title = "Kushon BIM Suite — Усиление плиты";
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            AddItem(_layer, "Низ", 0);
            AddItem(_layer, "Верх", 1);
            AddItem(_layer, "Низ и верх", 2);
            _layer.SelectedIndex = 0;

            foreach (ListBox list in new[] { _rectList, _zoneList })
            {
                list.SetResourceReference(Control.BackgroundProperty, "PluginSurfaceBrush");
                list.SetResourceReference(Control.ForegroundProperty, "PluginTextBrush");
            }

            // ---- левая колонка
            var left = new Grid { Margin = new Thickness(16, 16, 8, 16) };
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var note = new TextBlock
            {
                Text = "Усиление добавляется к уже созданным основным сеткам и ложится внутрь них: нижнее — над нижней сеткой, верхнее — под верхней. Основные сетки не меняются.",
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440,
                Margin = new Thickness(0, 0, 0, 6)
            };
            note.SetResourceReference(TextBlock.ForegroundProperty, "PluginMutedBrush");
            AddWide(left, note);

            AddHeader(left, "Основные сетки плиты (уже созданные)");
            AddRow(left, "Толщина плиты, мм:", _thickness);
            AddRow(left, "Защитный слой верх / низ, мм:", Pair(_coverTop, _coverBottom));
            AddRow(left, "Низ: ⌀ X / ⌀ Y, мм:", Pair(_bottomMain, _bottomSecondary));
            AddRow(left, "Верх: ⌀ X / ⌀ Y, мм:", Pair(_topMain, _topSecondary));
            _bottomMain.ToolTip = _topMain.ToolTip = "Диаметр основной арматуры по X; 0 — слоя нет";
            _bottomSecondary.ToolTip = _topSecondary.ToolTip = "Диаметр основной арматуры по Y; 0 — слоя нет";
            AddRow(left, "Отступ от края / проёма, мм:", Pair(_edgeOffset, _openingOffset));

            AddHeader(left, "Усиливающие сетки");
            AddRow(left, "Слой:", _layer);
            AddRow(left, "Сетка ⌀ / шаг, мм:", Pair(_zoneD, _zoneStep));
            AddRow(left, "Центр X / Y, мм:", Pair(_rectX, _rectY));
            _rectX.ToolTip = "Координата X центра места усиления, мм (как в модели)";
            _rectY.ToolTip = "Координата Y центра места усиления, мм (как в модели)";
            AddRow(left, "Размер X × Y, мм:", Pair(_rectW, _rectH));
            _rectW.ToolTip = "Размер места усиления по X, мм";
            _rectH.ToolTip = "Размер места усиления по Y, мм";
            AddRow(left, "Места:", Buttons(
                SmallButton("По координатам", AddManualRect),
                SmallButton("Вся плита", AddWholeSlab),
                SmallButton("По колоннам", () => PickPlaces(0))));
            AddRow(left, "", Buttons(
                SmallButton("По точкам", () => PickPlaces(1)),
                SmallButton("По 2 углам", () => PickPlaces(2))));
            AddRow(left, "Над ригелем от оси ±, мм:", _beamHalfWidth);
            _beamHalfWidth.ToolTip = "Ширина полосы усиления в каждую сторону от оси ригеля; часть вне плиты автоматически срезается";
            AddRow(left, "", Buttons(SmallButton("По ригелям (балкам)", PickBeamZones)));
            AddRow(left, "Центры пролётов:", Buttons(
                SmallButton("По осям", () => AutoSpans(0)),
                SmallButton("По балкам и колоннам", () => AutoSpans(1))));
            AddRow(left, "Места в зоне:", _rectList);
            AddRow(left, "", Buttons(
                SmallButton("Удалить место", RemoveRect),
                SmallButton("Очистить места", () => { _rects.Clear(); RefreshLists(); Recalculate(); })));
            AddRow(left, "Список зон:", _zoneList);
            AddRow(left, "", Buttons(
                SmallButton("Добавить зону в список", CommitZone),
                SmallButton("Удалить зону", RemoveZone)));

            AddHeader(left, "Надопорные стержни");
            AddRow(left, "", _suEnabled);
            AddRow(left, "⌀ / шаг, мм:", Pair(_suD, _suStep));
            AddRow(left, "Длина стержня, мм:", _suLen);
            _suLen.ToolTip = "Длина стержня перпендикулярно оси балки, симметрично относительно оси";
            AddRow(left, "Балки:", Buttons(
                SmallButton("Выбрать балки", PickBeams),
                SmallButton("Очистить", () => { _beams.Clear(); RefreshLists(); Recalculate(); })));
            AddRow(left, "", _beamCount);

            AddHeader(left, "Проёмы плиты");
            AddRow(left, "", _openEnabled);
            _openEnabled.ToolTip = "Проёмы берутся из выбранной плиты автоматически (вырезы в контуре плиты и «Проём»). Для проёмов-семейств, не вырезающих плиту, используйте кнопки ниже.";
            AddRow(left, "Проёмы от размера, мм:", _openMin);
            _openMin.ToolTip = "Проёмы, у которых меньший размер меньше этого значения, не армируются";
            AddRow(left, "", _openBottom);
            AddRow(left, "", _openTop);
            AddRow(left, "Доп. стержни ⌀ / кол-во:", Pair(_openD, _openCount));
            _openCount.ToolTip = "Количество дополнительных стержней с каждой стороны проёма";
            AddRow(left, "Шаг / от грани проёма, мм:", Pair(_openSpacing, _openOffset));
            _openSpacing.ToolTip = "Шаг между дополнительными стержнями, мм";
            _openOffset.ToolTip = "От грани проёма до оси первого дополнительного стержня, мм";
            AddRow(left, "Заведение за угол, ×⌀:", _openAnchor);
            _openAnchor.ToolTip = "На сколько стержень заходит за угол проёма, в диаметрах; проверьте по ШНК/КМК (анкеровка/нахлёст)";
            AddRow(left, "", _diagBottom);
            AddRow(left, "", _diagTop);
            AddRow(left, "Диагональные ⌀ / длина, мм:", Pair(_diagD, _diagLen));
            _diagLen.ToolTip = "Длина диагонального стержня, мм";
            AddRow(left, "Смещение от угла, мм:", _diagOffset);
            _diagOffset.ToolTip = "Середина стержня смещается от угла проёма наружу по биссектрисе угла";
            AddRow(left, "", _stirEnabled);
            AddRow(left, "Хомуты ⌀ / шаг, мм:", Pair(_stirD, _stirStep));
            _stirStep.ToolTip = "Шаг хомутов вдоль стороны проёма, мм";
            AddRow(left, "Проёмы вручную:", Buttons(
                SmallButton("По 2 углам", PickOpeningCorners),
                SmallButton("Из семейств", PickOpeningFamilies),
                SmallButton("Очистить", () => { _manualOpenings.Clear(); RefreshLists(); Recalculate(); })));
            AddRow(left, "", _openingLabel);

            AddHeader(left, "Нарезка стержней и расход");
            AddRow(left, "", _deleteOld);
            _deleteOld.ToolTip = "Удаляет в выбранных плитах только арматуру, созданную этим окном (по комментарию). Основные сетки и лягушки не затрагиваются.";
            AddRow(left, "", _splitBars);
            AddRow(left, "Длина прутка, мм / нахлёст ×⌀:", Pair(_stockLength, _lapFactor));
            AddRow(left, "Разбежка стыков (1–4):", _lapPhases);
            _lapPhases.ToolTip = "На сколько частей разносятся стыки соседних стержней по длине (1 — все стыки в одном сечении, 2 — не более половины в сечении)";
            _lapFactor.ToolTip = "Нахлёст в диаметрах стержня; значение проверьте по ШНК/КМК для вашего бетона и арматуры";
            AddRow(left, "Запас на отходы, %:", _wastePercent);

            var leftScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 640, Content = left };

            // ---- правая колонка
            var right = new Grid { Margin = new Thickness(8, 16, 16, 16) };
            for (int i = 0; i < 4; i++) right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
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
            var create = new Button { Content = "Создать усиление", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            create.Click += (s, e) => CreateReinforcement();
            Grid.SetColumn(create, 1);
            buttons.Children.Add(create);
            var close = new Button { Content = "Закрыть", Width = 90, IsCancel = true };
            close.Click += (s, e) => Close();
            Grid.SetColumn(close, 2);
            buttons.Children.Add(close);
            Grid.SetRow(buttons, 3);
            right.Children.Add(buttons);

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(leftScroll, 0);
            Grid.SetColumn(right, 1);
            root.Children.Add(leftScroll);
            root.Children.Add(right);

            var profileRow = new Grid { Margin = new Thickness(16, 12, 16, 0) };
            profileRow.Children.Add(_profiles.Element);
            var selectionRow = new Grid { Margin = new Thickness(16, 12, 16, 0) };
            selectionRow.Children.Add(_selectionStrip.Element);
            var outerGrid = new Grid();
            for (int i = 0; i < 3; i++) outerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(profileRow, 0);
            Grid.SetRow(selectionRow, 1);
            Grid.SetRow(root, 2);
            outerGrid.Children.Add(profileRow);
            outerGrid.Children.Add(selectionRow);
            outerGrid.Children.Add(root);
            DialogChrome.Setup(this, outerGrid, "SlabExtra");

            foreach (TextBox box in new[] { _thickness, _coverTop, _coverBottom, _bottomMain, _bottomSecondary, _topMain, _topSecondary,
                _edgeOffset, _openingOffset, _zoneD, _zoneStep, _suD, _suStep, _suLen, _stockLength, _lapFactor, _wastePercent, _lapPhases,
                _openMin, _openD, _openCount, _openSpacing, _openOffset, _openAnchor, _diagD, _diagLen, _diagOffset, _stirD, _stirStep })
                box.TextChanged += (s, e) => Recalculate();
            _layer.SelectionChanged += (s, e) => Recalculate();
            foreach (CheckBox check in new[] { _suEnabled, _splitBars, _deleteOld, _openEnabled, _openBottom, _openTop, _diagBottom, _diagTop, _stirEnabled })
            {
                check.Checked += (s, e) => Recalculate();
                check.Unchecked += (s, e) => Recalculate();
            }

            _ready = true;
            RefreshLists();
            Recalculate();
            _profiles.LoadLast();
        }

        // ---------- профили

        private Dictionary<string, TextBox> ProfileTextBoxes() => new Dictionary<string, TextBox>
        {
            ["beamHalfWidth"] = _beamHalfWidth, ["coverTop"] = _coverTop, ["coverBottom"] = _coverBottom, ["bottomMain"] = _bottomMain, ["bottomSecondary"] = _bottomSecondary,
            ["topMain"] = _topMain, ["topSecondary"] = _topSecondary, ["edgeOffset"] = _edgeOffset, ["openingOffset"] = _openingOffset,
            ["zoneD"] = _zoneD, ["zoneStep"] = _zoneStep, ["rectW"] = _rectW, ["rectH"] = _rectH,
            ["suD"] = _suD, ["suStep"] = _suStep, ["suLen"] = _suLen,
            ["stockLength"] = _stockLength, ["lapFactor"] = _lapFactor, ["wastePercent"] = _wastePercent, ["lapPhases"] = _lapPhases,
            ["openMin"] = _openMin, ["openD"] = _openD, ["openCount"] = _openCount, ["openSpacing"] = _openSpacing,
            ["openOffset"] = _openOffset, ["openAnchor"] = _openAnchor, ["diagD"] = _diagD, ["diagLen"] = _diagLen,
            ["diagOffset"] = _diagOffset, ["stirD"] = _stirD, ["stirStep"] = _stirStep
        };

        private Dictionary<string, CheckBox> ProfileChecks() => new Dictionary<string, CheckBox>
        {
            ["su"] = _suEnabled, ["splitBars"] = _splitBars, ["deleteOld"] = _deleteOld, ["openEnabled"] = _openEnabled, ["openBottom"] = _openBottom,
            ["openTop"] = _openTop, ["diagBottom"] = _diagBottom, ["diagTop"] = _diagTop, ["stirEnabled"] = _stirEnabled
        };

        private Dictionary<string, string> CaptureProfile()
        {
            var values = new Dictionary<string, string>();
            foreach (KeyValuePair<string, TextBox> pair in ProfileTextBoxes()) values[pair.Key] = pair.Value.Text;
            foreach (KeyValuePair<string, CheckBox> pair in ProfileChecks()) values[pair.Key] = pair.Value.IsChecked == true ? "1" : "0";
            values["layer"] = _layer.SelectedIndex.ToString(CultureInfo.InvariantCulture);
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
                if (values.TryGetValue("layer", out string? layer) && int.TryParse(layer, out int index) && index >= 0 && index < _layer.Items.Count)
                    _layer.SelectedIndex = index;
            }
            finally { _ready = was; }
            Recalculate();
        }

        // ---------- выбор плиты

        private void ApplyFloors(List<Autodesk.Revit.DB.Floor> floors)
        {
            var valid = new List<Autodesk.Revit.DB.Floor>();
            var outers = new List<Polygon2D>();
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
                    outers.Add(geometry.Outer);
                }
                catch (InvalidOperationException ex)
                {
                    skipped++;
                    if (firstError == null) firstError = ex.Message;
                }
            }

            if (first == null)
            {
                Autodesk.Revit.UI.TaskDialog.Show("Усиление плиты", firstError ?? "Не удалось прочитать выбранные плиты.");
                return;
            }

            _floorIds = valid.Select(floor => floor.Id).ToList();
            _allOuters = outers;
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

        // ---------- места усиления и зоны

        private static string LayerName(int layer) => layer == 0 ? "низ" : layer == 1 ? "верх" : "низ и верх";

        private static string RectText(SlabPatchRect rect)
            => $"X={rect.CenterX:0}, Y={rect.CenterY:0}; {rect.MaxX - rect.MinX:0}×{rect.MaxY - rect.MinY:0}"
                + (Math.Abs(rect.AngleRad) < 1e-9 ? "" : $", {rect.AngleRad * 180.0 / Math.PI:0.#}°");

        private void RefreshLists()
        {
            _rectList.Items.Clear();
            foreach (SlabPatchRect rect in _rects) _rectList.Items.Add(RectText(rect));
            _zoneList.Items.Clear();
            foreach (SlabZoneDef zone in _zones)
                _zoneList.Items.Add($"{zone.Name}: {LayerName(zone.Layer)}, ⌀{zone.DiameterMm:0.#}/{zone.SpacingMm:0.#}, мест: {zone.Rects.Count}");
            _beamCount.Text = "Балок выбрано: " + _beams.Count;
            _openingLabel.Text = "Проёмов вручную: " + _manualOpenings.Count;
        }

        private void AddManualRect()
        {
            try
            {
                double x = ReadSigned(_rectX, "Центр X");
                double y = ReadSigned(_rectY, "Центр Y");
                double w = ReadNumber(_rectW, "Размер X");
                double h = ReadNumber(_rectH, "Размер Y");
                _rects.Add(new SlabPatchRect { MinX = x - w / 2.0, MaxX = x + w / 2.0, MinY = y - h / 2.0, MaxY = y + h / 2.0 });
                RefreshLists();
                Recalculate();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Усиление плиты", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void AddWholeSlab()
        {
            _outer.GetBoundingBox(out double minX, out double maxX, out double minY, out double maxY);
            _rects.Add(new SlabPatchRect { MinX = minX, MaxX = maxX, MinY = minY, MaxY = maxY });
            RefreshLists();
            Recalculate();
        }

        private void RemoveRect()
        {
            int index = _rectList.SelectedIndex;
            if (index < 0 || index >= _rects.Count) return;
            _rects.RemoveAt(index);
            RefreshLists();
            Recalculate();
        }

        private void RemoveZone()
        {
            int index = _zoneList.SelectedIndex;
            if (index < 0 || index >= _zones.Count) return;
            _zones.RemoveAt(index);
            RefreshLists();
            Recalculate();
        }

        private SlabZoneDef ZoneFromFields() => new SlabZoneDef
        {
            Name = "Зона " + (_zones.Count + 1),
            Layer = _layer.SelectedIndex,
            DiameterMm = ReadNumber(_zoneD, "Диаметр сетки усиления"),
            SpacingMm = ReadNumber(_zoneStep, "Шаг сетки усиления")
        };

        /// <summary>Фиксирует параметры и места в список зон, чтобы задать следующую зону с другими параметрами.</summary>
        private void CommitZone()
        {
            try
            {
                if (_rects.Count == 0)
                {
                    MessageBox.Show(this, "Сначала укажите места усиления.", "Усиление плиты", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                SlabZoneDef zone = ZoneFromFields();
                zone.Rects = new List<SlabPatchRect>(_rects);
                _zones.Add(zone);
                _rects.Clear();
                RefreshLists();
                Recalculate();
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Усиление плиты", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>Выбор мест на модели: 0 — по колоннам, 1 — по точкам (центры), 2 — по двум углам.</summary>
        private void PickPlaces(int mode)
        {
            double width, height;
            try
            {
                width = ReadNumber(_rectW, "Размер X");
                height = ReadNumber(_rectH, "Размер Y");
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Усиление плиты", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Hide();
            _runner.Run(app =>
            {
                try
                {
                    Autodesk.Revit.UI.UIDocument uiDoc = app.ActiveUIDocument;
                    void AddCentered(double x, double y) => _rects.Add(new SlabPatchRect
                    {
                        MinX = x - width / 2.0, MaxX = x + width / 2.0, MinY = y - height / 2.0, MaxY = y + height / 2.0
                    });

                    if (mode == 0)
                    {
                        List<Autodesk.Revit.DB.FamilyInstance> columns = ColumnPicker.Pick(uiDoc, PickSource.CurrentSelection);
                        if (columns.Count == 0) columns = ColumnPicker.Pick(uiDoc, PickSource.Manual);
                        foreach (Autodesk.Revit.DB.FamilyInstance column in columns)
                            if (column.Location is Autodesk.Revit.DB.LocationPoint location)
                                AddCentered(location.Point.X * MmToFeetInv, location.Point.Y * MmToFeetInv);
                    }
                    else if (mode == 1)
                    {
                        while (true)
                        {
                            Autodesk.Revit.DB.XYZ point = uiDoc.Selection.PickPoint(Autodesk.Revit.UI.Selection.ObjectSnapTypes.None, "Центр усиливающей сетки. Esc — завершить.");
                            AddCentered(point.X * MmToFeetInv, point.Y * MmToFeetInv);
                        }
                    }
                    else
                    {
                        Autodesk.Revit.DB.XYZ a = uiDoc.Selection.PickPoint(Autodesk.Revit.UI.Selection.ObjectSnapTypes.None, "Первый угол прямоугольника усиления.");
                        Autodesk.Revit.DB.XYZ b = uiDoc.Selection.PickPoint(Autodesk.Revit.UI.Selection.ObjectSnapTypes.None, "Противоположный угол прямоугольника усиления.");
                        _rects.Add(new SlabPatchRect
                        {
                            MinX = Math.Min(a.X, b.X) * MmToFeetInv, MaxX = Math.Max(a.X, b.X) * MmToFeetInv,
                            MinY = Math.Min(a.Y, b.Y) * MmToFeetInv, MaxY = Math.Max(a.Y, b.Y) * MmToFeetInv
                        });
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("Усиление плиты", ex.Message);
                }
                finally
                {
                    Show();
                    Activate();
                    RefreshLists();
                    Recalculate();
                }
            });
        }

        private void AddBeamZone(double x1, double y1, double x2, double y2, double half)
        {
            double dx = x2 - x1, dy = y2 - y1;
            if (Math.Sqrt(dx * dx + dy * dy) < 1.0) return;
            double angle = Math.Atan2(dy, dx);
            while (angle > Math.PI / 2.0) angle -= Math.PI;
            while (angle <= -Math.PI / 2.0) angle += Math.PI;
            if (Math.Abs(angle) < 1e-6) angle = 0.0;
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            double ua = x1 * cos + y1 * sin, va = -x1 * sin + y1 * cos, ub = x2 * cos + y2 * sin;
            _rects.Add(new SlabPatchRect { MinX = Math.Min(ua, ub), MaxX = Math.Max(ua, ub), MinY = va - half, MaxY = va + half, AngleRad = angle });
        }

        /// <summary>Полосы усиления над выбранными ригелями: вдоль оси, на ± заданную ширину от оси; вне плиты срезаются.</summary>
        private void PickBeamZones()
        {
            double half;
            try { half = ReadNumber(_beamHalfWidth, "Над ригелем от оси ±"); }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Усиление плиты", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Hide();
            _runner.Run(app =>
            {
                try
                {
                    Autodesk.Revit.UI.UIDocument uiDoc = app.ActiveUIDocument;
                    List<Autodesk.Revit.DB.FamilyInstance> beams = ElementPicker.PickBeams(uiDoc, PickSource.CurrentSelection, true);
                    if (beams.Count == 0) beams = ElementPicker.PickBeams(uiDoc, PickSource.Manual, true);
                    foreach (Autodesk.Revit.DB.FamilyInstance beam in beams)
                    {
                        if (!(beam.Location is Autodesk.Revit.DB.LocationCurve location)) continue;
                        Autodesk.Revit.DB.XYZ a = location.Curve.GetEndPoint(0);
                        Autodesk.Revit.DB.XYZ b = location.Curve.GetEndPoint(1);
                        AddBeamZone(a.X * MmToFeetInv, a.Y * MmToFeetInv, b.X * MmToFeetInv, b.Y * MmToFeetInv, half);
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("Усиление плиты", ex.Message);
                }
                finally
                {
                    Show();
                    Activate();
                    RefreshLists();
                    Recalculate();
                }
            });
        }

        /// <summary>
        /// Центры пролётов автоматически: 0 — по осям (все оси проекта), 1 — по выбранным балкам и колоннам.
        /// Для каждой ячейки между опорами внутри выбранной плиты добавляется место усиления заданного размера (не больше ячейки).
        /// </summary>
        private void AutoSpans(int source)
        {
            double width, height;
            try
            {
                width = ReadNumber(_rectW, "Размер X");
                height = ReadNumber(_rectH, "Размер Y");
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Усиление плиты", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Hide();
            _runner.Run(app =>
            {
                string? problem = null;
                try
                {
                    Autodesk.Revit.UI.UIDocument uiDoc = app.ActiveUIDocument;
                    Autodesk.Revit.DB.Document doc = uiDoc.Document;
                    var lines = new List<SlabBeamLine>();
                    var points = new List<double[]>();

                    if (source == 0)
                    {
                        foreach (Autodesk.Revit.DB.Grid grid in new Autodesk.Revit.DB.FilteredElementCollector(doc)
                            .OfClass(typeof(Autodesk.Revit.DB.Grid)).Cast<Autodesk.Revit.DB.Grid>())
                        {
                            if (!(grid.Curve is Autodesk.Revit.DB.Line line)) continue;
                            Autodesk.Revit.DB.XYZ a = line.GetEndPoint(0), b = line.GetEndPoint(1);
                            lines.Add(new SlabBeamLine { X1 = a.X * MmToFeetInv, Y1 = a.Y * MmToFeetInv, X2 = b.X * MmToFeetInv, Y2 = b.Y * MmToFeetInv });
                        }
                    }
                    else
                    {
                        List<Autodesk.Revit.DB.FamilyInstance> beams = ElementPicker.PickBeams(uiDoc, PickSource.CurrentSelection, true);
                        List<Autodesk.Revit.DB.FamilyInstance> columns = ColumnPicker.Pick(uiDoc, PickSource.CurrentSelection);
                        if (beams.Count == 0 && columns.Count == 0)
                        {
                            try { beams = ElementPicker.PickBeams(uiDoc, PickSource.Manual, true); }
                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
                            try { columns = ColumnPicker.Pick(uiDoc, PickSource.Manual); }
                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
                        }
                        foreach (Autodesk.Revit.DB.FamilyInstance beam in beams)
                        {
                            if (!(beam.Location is Autodesk.Revit.DB.LocationCurve location)) continue;
                            Autodesk.Revit.DB.XYZ a = location.Curve.GetEndPoint(0), b = location.Curve.GetEndPoint(1);
                            lines.Add(new SlabBeamLine { X1 = a.X * MmToFeetInv, Y1 = a.Y * MmToFeetInv, X2 = b.X * MmToFeetInv, Y2 = b.Y * MmToFeetInv });
                        }
                        foreach (Autodesk.Revit.DB.FamilyInstance column in columns)
                            if (column.Location is Autodesk.Revit.DB.LocationPoint at)
                                points.Add(new[] { at.Point.X * MmToFeetInv, at.Point.Y * MmToFeetInv });
                    }

                    int added = 0;
                    foreach (SpanCell cell in SlabSpanFinder.FindCells(lines, points, out problem))
                    {
                        if (!_allOuters.Any(outer => SlabExtraRebar.Inside(outer, cell.CenterX, cell.CenterY))) continue;
                        _rects.Add(SlabPatchRect.Create(cell.CenterX, cell.CenterY, Math.Min(width, cell.SizeU), Math.Min(height, cell.SizeV), cell.AngleRad));
                        added++;
                    }
                    if (problem == null && added == 0)
                        problem = "Пролётов внутри выбранной плиты не найдено. Сначала выберите плиту и проверьте оси, балки и колонны.";
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    problem = ex.Message;
                }
                finally
                {
                    Show();
                    Activate();
                    RefreshLists();
                    Recalculate();
                }
                if (problem != null) Autodesk.Revit.UI.TaskDialog.Show("Усиление плиты", problem);
            });
        }

        /// <summary>Выбор балок (ригелей), вдоль которых ставятся надопорные стержни.</summary>
        private void PickBeams()
        {
            Hide();
            _runner.Run(app =>
            {
                try
                {
                    Autodesk.Revit.UI.UIDocument uiDoc = app.ActiveUIDocument;
                    List<Autodesk.Revit.DB.FamilyInstance> beams = ElementPicker.PickBeams(uiDoc, PickSource.CurrentSelection, true);
                    if (beams.Count == 0) beams = ElementPicker.PickBeams(uiDoc, PickSource.Manual, true);
                    foreach (Autodesk.Revit.DB.FamilyInstance beam in beams)
                    {
                        if (!(beam.Location is Autodesk.Revit.DB.LocationCurve location)) continue;
                        Autodesk.Revit.DB.XYZ a = location.Curve.GetEndPoint(0);
                        Autodesk.Revit.DB.XYZ b = location.Curve.GetEndPoint(1);
                        _beams.Add(new SlabBeamLine { X1 = a.X * MmToFeetInv, Y1 = a.Y * MmToFeetInv, X2 = b.X * MmToFeetInv, Y2 = b.Y * MmToFeetInv });
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("Усиление плиты", ex.Message);
                }
                finally
                {
                    Show();
                    Activate();
                    RefreshLists();
                    Recalculate();
                }
            });
        }

        // ---------- построение усиления

        private List<SlabZoneDef> EffectiveZones()
        {
            var zones = new List<SlabZoneDef>(_zones);
            if (_rects.Count > 0)
            {
                SlabZoneDef draft = ZoneFromFields();
                draft.Rects = new List<SlabPatchRect>(_rects);
                zones.Add(draft);
            }
            return zones;
        }

        /// <summary>
        /// Части усиления: по одной на зону и одна для надопорных стержней, плюс (out) параметры армирования проёмов.
        /// Всё кладётся внутрь основных сеток: нижнее над нижней сеткой, верхнее под верхней; проёмы — поверх зон усиления.
        /// ArgumentException — неверные данные или не хватает толщины плиты.
        /// </summary>
        private List<ExtraPart> BuildParts(double bottomZ, double thickness, out SlabOpeningSpec? openingSpec)
        {
            var parts = new List<ExtraPart>();
            openingSpec = null;
            List<SlabZoneDef> zones = EffectiveZones();
            bool support = _suEnabled.IsChecked == true && _beams.Count > 0;
            bool openings = _openEnabled.IsChecked == true;
            if (zones.Count == 0 && !support && !openings) return parts;

            double coverTop = ReadNumber(_coverTop, "Защитный слой верх", true);
            double coverBottom = ReadNumber(_coverBottom, "Защитный слой низ", true);
            double bottomStack = ReadNumber(_bottomMain, "Основная арматура низ X", true) + ReadNumber(_bottomSecondary, "Основная арматура низ Y", true);
            double topStack = ReadNumber(_topMain, "Основная арматура верх X", true) + ReadNumber(_topSecondary, "Основная арматура верх Y", true);
            double edgeOffset = ReadNumber(_edgeOffset, "Отступ от края", true);
            double openingOffset = ReadNumber(_openingOffset, "Отступ от проёмов", true);
            double cover = Math.Max(coverBottom, coverTop);
            double innerBottom = bottomZ + coverBottom + bottomStack;
            double innerTop = bottomZ + thickness - coverTop - topStack;
            double usedBottom = 0.0, usedTop = 0.0;

            foreach (SlabZoneDef zone in zones)
            {
                double d = zone.DiameterMm;
                var spec = new SlabExtraSpec
                {
                    ZoneName = zone.Name,
                    PatchDiameterMm = d,
                    PatchSpacingMm = zone.SpacingMm,
                    PatchMarginMm = 25.0,
                    PatchBottom = zone.Layer == 0 || zone.Layer == 2,
                    PatchTop = zone.Layer == 1 || zone.Layer == 2,
                    EdgeClearanceMm = Math.Max(edgeOffset, cover + d / 2.0),
                    OpeningClearanceMm = Math.Max(openingOffset, cover + d / 2.0)
                };
                double ownBottom = spec.PatchBottom ? 2.0 * d : 0.0;
                double ownTop = spec.PatchTop ? 2.0 * d : 0.0;
                if (innerTop - innerBottom - ownBottom - ownTop < 0.0)
                    throw new ArgumentException($"«{zone.Name}»: для усиления не хватает толщины плиты. Уменьшите диаметр или выберите один слой.");
                if (spec.PatchBottom)
                {
                    spec.PatchBottomXz = innerBottom + d / 2.0;
                    spec.PatchBottomYz = innerBottom + 1.5 * d;
                }
                if (spec.PatchTop)
                {
                    spec.PatchTopXz = innerTop - d / 2.0;
                    spec.PatchTopYz = innerTop - 1.5 * d;
                }
                usedBottom = Math.Max(usedBottom, ownBottom);
                usedTop = Math.Max(usedTop, ownTop);
                parts.Add(new ExtraPart { Spec = spec, Rects = zone.Rects });
            }

            if (support)
            {
                double d = ReadNumber(_suD, "Диаметр надопорных стержней");
                var spec = new SlabExtraSpec
                {
                    ZoneName = "Надопорные",
                    SupportBars = true,
                    SuDiameterMm = d,
                    SuSpacingMm = ReadNumber(_suStep, "Шаг надопорных стержней"),
                    SuLengthMm = ReadNumber(_suLen, "Длина надопорных стержней"),
                    SuEndOffsetMm = 100.0,
                    SuZmm = innerTop - usedTop - d / 2.0
                };
                if (innerTop - innerBottom - usedBottom - usedTop - d < 0.0)
                    throw new ArgumentException("Для надопорных стержней не хватает толщины плиты. Уменьшите диаметры или отключите их.");
                usedTop += d;
                parts.Add(new ExtraPart { Spec = spec, Beams = new List<SlabBeamLine>(_beams) });
            }

            if (openings)
            {
                double dAdd = ReadNumber(_openD, "Диаметр доп. стержней проёма");
                int count = (int)Math.Round(ReadNumber(_openCount, "Количество доп. стержней"));
                if (count < 1 || count > 10) throw new ArgumentException("Поле «Количество доп. стержней»: введите число от 1 до 10.");
                double spacing = ReadNumber(_openSpacing, "Шаг доп. стержней");
                double offset = ReadNumber(_openOffset, "Расстояние от грани проёма", true);
                double anchorFactor = ReadNumber(_openAnchor, "Заведение за угол, ×⌀", true);
                double dDiag = ReadNumber(_diagD, "Диаметр диагональных стержней");
                double diagLen = ReadNumber(_diagLen, "Длина диагональных стержней");
                double diagOffset = ReadNumber(_diagOffset, "Смещение диагональных от угла", true);
                bool addBottom = _openBottom.IsChecked == true, addTop = _openTop.IsChecked == true;
                bool diagBottom = _diagBottom.IsChecked == true, diagTop = _diagTop.IsChecked == true;

                var os = new SlabOpeningSpec
                {
                    MinSizeMm = ReadNumber(_openMin, "Проёмы от размера", true),
                    AddBottom = addBottom,
                    AddTop = addTop,
                    AddDiameterMm = dAdd,
                    AddCount = count,
                    AddSpacingMm = spacing,
                    AddOffsetMm = offset,
                    AddAnchorMm = anchorFactor * dAdd,
                    DiagBottom = diagBottom,
                    DiagTop = diagTop,
                    DiagDiameterMm = dDiag,
                    DiagLengthMm = diagLen,
                    DiagOffsetMm = diagOffset
                };

                double baseBottom = innerBottom + usedBottom, baseTop = innerTop - usedTop;
                double stackBottom = 0.0, stackTop = 0.0;
                if (addBottom)
                {
                    os.AddBottomXz = baseBottom + dAdd / 2.0;
                    os.AddBottomYz = baseBottom + 1.5 * dAdd;
                    stackBottom += 2.0 * dAdd;
                }
                if (addTop)
                {
                    os.AddTopXz = baseTop - dAdd / 2.0;
                    os.AddTopYz = baseTop - 1.5 * dAdd;
                    stackTop += 2.0 * dAdd;
                }
                if (diagBottom)
                {
                    os.DiagBottomZ = baseBottom + stackBottom + dDiag / 2.0;
                    stackBottom += dDiag;
                }
                if (diagTop)
                {
                    os.DiagTopZ = baseTop - stackTop - dDiag / 2.0;
                    stackTop += dDiag;
                }
                if (baseTop - baseBottom - stackBottom - stackTop < 0.0)
                    throw new ArgumentException("Для армирования проёмов не хватает толщины плиты. Уменьшите диаметры или отключите часть слоёв.");
                if (count > 1 && spacing - dAdd < Math.Max(dAdd, 25.0))
                    _notes.Add($"Зазор между дополнительными стержнями {spacing - dAdd:0.#} мм меньше max(⌀, 25 мм) — проверьте по норме.");

                if (_stirEnabled.IsChecked == true)
                {
                    double dStir = ReadNumber(_stirD, "Диаметр хомутов");
                    os.Stirrups = true;
                    os.StirDiameterMm = dStir;
                    os.StirSpacingMm = ReadNumber(_stirStep, "Шаг хомутов");
                    os.StirCornerOffsetMm = 50.0;
                    double near = Math.Max(offset - dAdd / 2.0 - dStir / 2.0, 20.0);
                    double far = offset + (count - 1) * spacing + dAdd / 2.0 + dStir / 2.0;
                    os.StirStartMm = near;
                    os.StirWidthMm = Math.Max(far - near, dStir);
                    os.StirZBottomMm = bottomZ + coverBottom + dStir / 2.0;
                    os.StirZTopMm = bottomZ + thickness - coverTop - dStir / 2.0;
                    if (os.StirZTopMm - os.StirZBottomMm < dStir)
                        throw new ArgumentException("Для хомутов проёма не хватает толщины плиты.");
                }
                openingSpec = os;
            }
            return parts;
        }

        private sealed class BuildResult
        {
            public List<SlabBarSegment> Bars { get; set; } = new List<SlabBarSegment>();
            public List<SlabUBarPlacement> Stirrups { get; set; } = new List<SlabUBarPlacement>();
            public SlabOpeningSpec? OpeningSpec { get; set; }
            public int OpeningsUsed { get; set; }
            public bool Empty { get; set; }
            public List<string> Notes { get; set; } = new List<string>();
        }

        /// <summary>Проёмы плиты и добавленные вручную (если их центр внутри контура плиты).</summary>
        private IReadOnlyList<Polygon2D> AllOpenings(Polygon2D outer, IReadOnlyList<Polygon2D> slabOpenings)
        {
            var all = new List<Polygon2D>(slabOpenings);
            foreach (Polygon2D manual in _manualOpenings)
            {
                manual.GetBoundingBox(out double minX, out double maxX, out double minY, out double maxY);
                if (SlabExtraRebar.Inside(outer, (minX + maxX) / 2.0, (minY + maxY) / 2.0)) all.Add(manual);
            }
            return all;
        }

        /// <summary>Строит всё усиление для плиты: стержни (с разрезкой по длине прутка) и хомуты проёмов.</summary>
        private BuildResult Build(double bottomZ, double thickness, Polygon2D outer, IReadOnlyList<Polygon2D> slabOpenings,
            double stockMm, double lapFactor)
        {
            _notes.Clear();
            var result = new BuildResult();
            List<ExtraPart> parts = BuildParts(bottomZ, thickness, out SlabOpeningSpec? openingSpec);
            result.Notes = new List<string>(_notes);
            result.Empty = parts.Count == 0 && openingSpec == null;
            if (result.Empty) return result;

            IReadOnlyList<Polygon2D> openings = AllOpenings(outer, slabOpenings);
            var all = new List<SlabBarSegment>();
            foreach (ExtraPart part in parts)
                all.AddRange(SlabExtraRebar.Generate(outer, openings, part.Rects, part.Beams, part.Spec));
            if (openingSpec != null)
            {
                all.AddRange(SlabExtraRebar.ClipToSlab(SlabOpeningRebar.GenerateBars(openings, openingSpec), outer, openings));
                result.OpeningsUsed = SlabOpeningRebar.CountOpenings(openings, openingSpec);
                result.OpeningSpec = openingSpec;
                if (openingSpec.Stirrups) result.Stirrups = SlabOpeningRebar.GenerateStirrups(outer, openings, openingSpec);
            }
            result.Bars = SlabBarSplitter.Split(all, stockMm, lapFactor, LapPhases);
            return result;
        }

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

        private static double SegmentLength(SlabBarSegment s)
            => Math.Sqrt(Math.Pow(s.EndXmm - s.StartXmm, 2.0) + Math.Pow(s.EndYmm - s.StartYmm, 2.0));

        private static double StirrupLength(SlabOpeningSpec spec)
            => 2.0 * (spec.StirWidthMm + (spec.StirZTopMm - spec.StirZBottomMm));

        private void Recalculate()
        {
            if (!_ready) return;
            try
            {
                ReadSplit(out double stockMm, out double lapFactor);
                double thickness = ReadNumber(_thickness, "Толщина плиты");
                double waste = ReadNumber(_wastePercent, "Запас на отходы", true);
                BuildResult built = Build(_bottomZ, thickness, _outer, _openings, stockMm, lapFactor);
                _extraSegments = built.Bars;
                _stirrups = built.Stirrups;
                _openingSpec = built.OpeningSpec;

                _summary.SetResourceReference(TextBlock.ForegroundProperty, "PluginTextBrush");
                if (built.Empty)
                {
                    _summary.Text = "Укажите места усиления (по колоннам, по точкам, по двум углам, по координатам или «Вся плита»), выберите балки для надопорных стержней или включите армирование проёмов.";
                }
                else if (built.Bars.Count == 0 && built.Stirrups.Count == 0)
                {
                    _summary.Text = _openingSpec != null && built.OpeningsUsed == 0
                        ? "Нет проёмов для армирования: в плите нет проёмов нужного размера. Уменьшите «Проёмы от размера» или добавьте проём вручную."
                        : "Усиление не попало в границы плиты: проверьте места усиления.";
                }
                else
                {
                    var byDiameter = new SortedDictionary<double, double>();
                    void AddUse(double diameter, double lengthMm)
                    {
                        double key = Math.Round(diameter, 1);
                        byDiameter.TryGetValue(key, out double sum);
                        byDiameter[key] = sum + lengthMm;
                    }
                    foreach (SlabBarSegment segment in built.Bars) AddUse(segment.DiameterMm, SegmentLength(segment));
                    if (built.OpeningSpec != null && built.Stirrups.Count > 0)
                        AddUse(built.OpeningSpec.StirDiameterMm, built.Stirrups.Count * StirrupLength(built.OpeningSpec));

                    double allKg = 0.0;
                    var usage = new List<string>();
                    foreach (KeyValuePair<double, double> use in byDiameter)
                    {
                        double withWasteMm = use.Value * (1.0 + waste / 100.0);
                        double kg = Math.PI * use.Key * use.Key / 4.0 * withWasteMm * 7.85e-6;
                        allKg += kg;
                        usage.Add($"⌀{use.Key:0.#}: {withWasteMm / 1000.0:0.#} м.п., {kg:0.#} кг");
                    }
                    string text = $"Стержней усиления: {built.Bars.Count}";
                    if (built.OpeningSpec != null) text += $"; проёмов в расчёте: {built.OpeningsUsed}";
                    if (built.Stirrups.Count > 0) text += $"; хомутов: {built.Stirrups.Count}";
                    text += $".\nРасход с запасом {waste:0.#} %: " + string.Join("; ", usage) + $". Всего ≈{allKg:0.#} кг.";
                    foreach (string note in built.Notes) text += "\n" + note;
                    _summary.Text = text;
                }
                _status.Text = "";
            }
            catch (ArgumentException ex)
            {
                _extraSegments = new List<SlabBarSegment>();
                _stirrups = new List<SlabUBarPlacement>();
                _openingSpec = null;
                _summary.Foreground = Brushes.Firebrick;
                _summary.Text = ex.Message;
            }
            Draw();
        }

        // ---------- проёмы вручную

        private static Polygon2D RectPolygon(double minX, double maxX, double minY, double maxY) => new Polygon2D
        {
            Vertices = { new Point2D(minX, minY), new Point2D(maxX, minY), new Point2D(maxX, maxY), new Point2D(minX, maxY) }
        };

        private sealed class FamilyInstanceFilter : Autodesk.Revit.UI.Selection.ISelectionFilter
        {
            public bool AllowElement(Autodesk.Revit.DB.Element elem) => elem is Autodesk.Revit.DB.FamilyInstance;
            public bool AllowReference(Autodesk.Revit.DB.Reference reference, Autodesk.Revit.DB.XYZ position) => false;
        }

        /// <summary>Проём по двум углам: подходит для любых проёмов, в том числе семейств, не вырезающих плиту.</summary>
        private void PickOpeningCorners()
        {
            Hide();
            _runner.Run(app =>
            {
                try
                {
                    Autodesk.Revit.UI.UIDocument uiDoc = app.ActiveUIDocument;
                    while (true)
                    {
                        Autodesk.Revit.DB.XYZ a = uiDoc.Selection.PickPoint(Autodesk.Revit.UI.Selection.ObjectSnapTypes.None, "Первый угол проёма. Esc — завершить.");
                        Autodesk.Revit.DB.XYZ b = uiDoc.Selection.PickPoint(Autodesk.Revit.UI.Selection.ObjectSnapTypes.None, "Противоположный угол проёма.");
                        _manualOpenings.Add(RectPolygon(Math.Min(a.X, b.X) * MmToFeetInv, Math.Max(a.X, b.X) * MmToFeetInv,
                            Math.Min(a.Y, b.Y) * MmToFeetInv, Math.Max(a.Y, b.Y) * MmToFeetInv));
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("Усиление плиты", ex.Message);
                }
                finally
                {
                    Show();
                    Activate();
                    RefreshLists();
                    Recalculate();
                }
            });
        }

        /// <summary>Проёмы из семейств (например, обобщённая модель-отверстие): габарит семейства в плане становится проёмом.</summary>
        private void PickOpeningFamilies()
        {
            Hide();
            _runner.Run(app =>
            {
                try
                {
                    Autodesk.Revit.UI.UIDocument uiDoc = app.ActiveUIDocument;
                    Autodesk.Revit.DB.Document doc = uiDoc.Document;
                    var elements = new List<Autodesk.Revit.DB.Element>();
                    foreach (Autodesk.Revit.DB.ElementId id in uiDoc.Selection.GetElementIds())
                        if (doc.GetElement(id) is Autodesk.Revit.DB.FamilyInstance selected) elements.Add(selected);
                    if (elements.Count == 0)
                        foreach (Autodesk.Revit.DB.Reference reference in uiDoc.Selection.PickObjects(
                            Autodesk.Revit.UI.Selection.ObjectType.Element, new FamilyInstanceFilter(),
                            "Выберите семейства-проёмы. Завершить: «Завершить» или Enter. Отмена: Esc."))
                            elements.Add(doc.GetElement(reference));

                    foreach (Autodesk.Revit.DB.Element element in elements)
                    {
                        Autodesk.Revit.DB.BoundingBoxXYZ? box = element.get_BoundingBox(null);
                        if (box == null) continue;
                        _manualOpenings.Add(RectPolygon(box.Min.X * MmToFeetInv, box.Max.X * MmToFeetInv, box.Min.Y * MmToFeetInv, box.Max.Y * MmToFeetInv));
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("Усиление плиты", ex.Message);
                }
                finally
                {
                    Show();
                    Activate();
                    RefreshLists();
                    Recalculate();
                }
            });
        }

        // ---------- превью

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
            foreach (Polygon2D opening in _openings) AddPolygon(opening, Brushes.White, Brushes.Firebrick, Map);
            foreach (Polygon2D manual in _manualOpenings)
            {
                var shape = new Polygon { Fill = Brushes.White, Stroke = Brushes.Firebrick, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 2 } };
                foreach (Point2D vertex in manual.Vertices) shape.Points.Add(Map(vertex.X, vertex.Y));
                _canvas.Children.Add(shape);
            }

            foreach (SlabPatchRect rect in _zones.SelectMany(zone => zone.Rects).Concat(_rects))
            {
                var outline = new Polygon { Stroke = Brushes.ForestGreen, StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 4, 3 } };
                foreach (Point2D corner in rect.Corners()) outline.Points.Add(Map(corner.X, corner.Y));
                _canvas.Children.Add(outline);
            }
            foreach (SlabBeamLine beam in _beams)
            {
                Point a = Map(beam.X1, beam.Y1), b = Map(beam.X2, beam.Y2);
                _canvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = Brushes.Gray, StrokeThickness = 3, Opacity = 0.5 });
            }
            foreach (SlabBarSegment segment in _extraSegments)
            {
                Point start = Map(segment.StartXmm, segment.StartYmm);
                Point end = Map(segment.EndXmm, segment.EndYmm);
                _canvas.Children.Add(new Line { X1 = start.X, Y1 = start.Y, X2 = end.X, Y2 = end.Y, Stroke = Brushes.DarkGreen, StrokeThickness = 1.3 });
            }
            if (_openingSpec != null)
            {
                foreach (SlabUBarPlacement stirrup in _stirrups)
                {
                    Point start = Map(stirrup.EdgeXmm + stirrup.NormalX * _openingSpec.StirStartMm, stirrup.EdgeYmm + stirrup.NormalY * _openingSpec.StirStartMm);
                    Point end = Map(stirrup.EdgeXmm + stirrup.NormalX * (_openingSpec.StirStartMm + _openingSpec.StirWidthMm),
                        stirrup.EdgeYmm + stirrup.NormalY * (_openingSpec.StirStartMm + _openingSpec.StirWidthMm));
                    _canvas.Children.Add(new Line { X1 = start.X, Y1 = start.Y, X2 = end.X, Y2 = end.Y, Stroke = Brushes.Purple, StrokeThickness = 1.5 });
                }
            }
        }

        private void AddPolygon(Polygon2D polygon, Brush fill, Brush stroke, Func<double, double, Point> map)
        {
            var shape = new Polygon { Fill = fill, Stroke = stroke, StrokeThickness = 1.5 };
            foreach (Point2D vertex in polygon.Vertices) shape.Points.Add(map(vertex.X, vertex.Y));
            _canvas.Children.Add(shape);
        }

        // ---------- создание в модели

        private void CreateReinforcement()
        {
            if (_floorIds.Count == 0)
            {
                MessageBox.Show(this, "Сначала выберите плиту кнопкой «Выбрать ▾» в верхней строке окна.",
                    "Kushon BIM Suite", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            double stockMm = 0.0, lapFactor = 0.0, fieldThickness;
            try
            {
                ReadSplit(out stockMm, out lapFactor);
                fieldThickness = ReadNumber(_thickness, "Толщина плиты");
                if (Build(_bottomZ, fieldThickness, _outer, _openings, stockMm, lapFactor).Empty)
                {
                    MessageBox.Show(this, "Нечего создавать: укажите места усиления, выберите балки или включите армирование проёмов.",
                        "Усиление плиты", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Усиление плиты", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (MessageBox.Show(this,
                "Создать усиливающую арматуру в выбранных плитах (" + _floorIds.Count + " шт.)? Основные сетки не изменяются." + (_deleteOld.IsChecked == true ? " Ранее созданное этим окном усиление будет удалено." : "") + " Это не расчёт несущей способности и не проверка по норме; схему, диаметры и анкеровку должен проверить проектировщик.",
                "Создание усиления плиты", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return;

            bool deleteOld = _deleteOld.IsChecked == true;
            List<Autodesk.Revit.DB.ElementId> floorIds = new List<Autodesk.Revit.DB.ElementId>(_floorIds);
            _runner.Run(app =>
            {
                Autodesk.Revit.DB.Document doc = app.ActiveUIDocument.Document;
                bool many = floorIds.Count > 1;
                int created = 0, createdStirrups = 0, failed = 0, doneFloors = 0, deleted = 0;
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
                        double thickness = many && geometry.ThicknessMm > 0.0 ? geometry.ThicknessMm : fieldThickness;
                        BuildResult built = Build(geometry.BottomZMm, thickness, geometry.Outer, geometry.Openings, stockMm, lapFactor);
                        if (built.Bars.Count == 0 && built.Stirrups.Count == 0)
                        {
                            messages.Add(label + ": усиление не попало в границы плиты или нет подходящих проёмов.");
                            continue;
                        }

                        SlabAuxRebar.Result result = SlabAuxRebar.Create(doc, floor, new List<FrogChairInstanceLocation>(), null,
                            new List<SlabUBarPlacement>(), null, built.Bars, null, built.Stirrups, built.OpeningSpec, deleteOld);
                        created += result.CreatedExtra;
                        deleted += result.Deleted;
                        createdStirrups += result.CreatedStirrups;
                        failed += result.Failed;
                        doneFloors++;
                        foreach (string note in result.Messages)
                            if (messages.Count < 12) messages.Add(many ? label + ": " + note : note);
                    }
                    catch (Exception ex)
                    {
                        if (messages.Count < 12) messages.Add(label + ": " + ex.Message);
                    }
                }

                string report = (many ? $"Плит обработано: {doneFloors} из {floorIds.Count}. " : "")
                    + $"Создано стержней усиления: {created}; хомутов: {createdStirrups}; ошибок: {failed}."
                    + (deleteOld ? $" Удалено прежних: {deleted}." : "")
                    + (messages.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, messages));
                Dispatcher.Invoke(() => _status.Text = report);
                Autodesk.Revit.UI.TaskDialog.Show("Kushon BIM Suite — Усиление плиты", report);
            });
        }

        // ---------- вспомогательное

        private static void AddItem(ComboBox combo, string text, object value)
            => combo.Items.Add(new ComboBoxItem { Content = text, Tag = value });

        private static double ReadNumber(TextBox field, string name, bool allowZero = false)
        {
            if (!double.TryParse(field.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || value < 0.0 || (!allowZero && value == 0.0) || double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException($"Поле «{name}»: введите {(allowZero ? "неотрицательное" : "положительное")} число.");
            return value;
        }

        /// <summary>Число с любым знаком (координаты могут быть отрицательными).</summary>
        private static double ReadSigned(TextBox field, string name)
        {
            if (!double.TryParse(field.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                || double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException($"Поле «{name}»: введите число.");
            return value;
        }

        private static Button SmallButton(string text, Action onClick)
        {
            var button = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
            button.Click += (s, e) => onClick();
            return button;
        }

        private static UIElement Buttons(params Button[] buttons)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (Button button in buttons) panel.Children.Add(button);
            return panel;
        }

        private static UIElement Pair(UIElement first, UIElement second)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            if (first is FrameworkElement firstElement) firstElement.Width = 70;
            if (second is FrameworkElement secondElement)
            {
                secondElement.Width = 80;
                secondElement.Margin = new Thickness(6, 0, 0, 0);
            }
            panel.Children.Add(first);
            panel.Children.Add(second);
            return panel;
        }

        private static void AddWide(Grid grid, UIElement element)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(element, row);
            Grid.SetColumnSpan(element, 2);
            grid.Children.Add(element);
        }

        private static void AddHeader(Grid grid, string title)
            => AddWide(grid, new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) });

        private static void AddRow(Grid grid, string label, UIElement control)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 12, 3) };
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            if (control is FrameworkElement element) element.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }
    }
}

