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
using RevitPlugin.Contracts;
using RevitPlugin.RebarLapSplice.Core;
using RevitPlugin.UI.Geometry;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    /// <summary>
    /// Армирование балки: продольные стержни (авто / вручную / авто с правкой, ярусы), хомуты (зоны, несколько петель),
    /// соединение стержней по длине (нахлёст по норме, механическое, встык). Схема и профиль масштабируются колесом мыши.
    /// Расчёт, создание арматуры в модели и выпуск документации выбранных балок.
    /// </summary>
    public class BeamReinforcementDialog : Window
    {
        private enum Tool { Select, Add, Delete }

        private const double SectionCanvasWidth = 340;
        private const double SectionCanvasHeight = 340;
        private const double ElevationCanvasWidth = 540;
        private const double ElevationCanvasHeight = 100;
        private const double MinZoom = 0.5;
        private const double MaxZoom = 60.0;

        // все петли одного цвета, как на эталонной схеме
        private static readonly Brush[] LoopColors = { Brushes.OrangeRed };

        // --- сечение
        private readonly TextBox _width = new TextBox();
        private readonly TextBox _height = new TextBox();
        private readonly TextBox _length = new TextBox();
        private readonly TextBox _coverTop = new TextBox { Text = "25" };
        private readonly TextBox _coverBottom = new TextBox { Text = "25" };
        private readonly TextBox _coverSide = new TextBox { Text = "25" };
        private readonly TextBox _coverEnd = new TextBox { Text = "25" };
        private readonly ComboBox _coverTo = new ComboBox();

        // --- продольная арматура
        private readonly ComboBox _longMode = new ComboBox();
        private readonly TextBox _topD = new TextBox { Text = "20" };
        private readonly TextBox _bottomD = new TextBox { Text = "20" };
        private readonly TextBox _sideD = new TextBox { Text = "12" };
        private readonly TextBox _countAcross = new TextBox { Text = "3" };
        private readonly TextBox _countHeight = new TextBox { Text = "3" };
        private readonly TextBox _tierBottom = new TextBox { Text = "0" };
        private readonly TextBox _tierTop = new TextBox { Text = "0" };
        private readonly TextBox _tierGap = new TextBox { Text = "" };

        // --- хомуты
        private readonly ComboBox _stirMode = new ComboBox();
        private readonly TextBox _stirD = new TextBox { Text = "8" };
        private readonly TextBox _mainStep = new TextBox { Text = "200" };
        private readonly TextBox _denseStep = new TextBox { Text = "100" };
        private readonly TextBox _denseLength = new TextBox { Text = "1000" };
        private readonly TextBox _endOffset = new TextBox { Text = "50" };
        private readonly TextBox _zones = new TextBox { AcceptsReturn = true, Height = 60, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly ComboBox _stirScheme = new ComboBox();
        private readonly TextBox _stirK = new TextBox { Text = "3" };
        private readonly TextBox _loops = new TextBox { AcceptsReturn = true, Height = 50, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly ComboBox _hooks = new ComboBox();
        private readonly ComboBox _hookMode = new ComboBox();
        private readonly ComboBox _hookKind = new ComboBox();
        private readonly ComboBox _hookPreview = new ComboBox();
        private readonly TextBox _hookLeg = new TextBox { Text = "" };
        private readonly TextBox _hookManual = new TextBox { AcceptsReturn = true, Height = 50, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly ComboBox _group = new ComboBox();
        private readonly TextBlock _groupInfo = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray };
        private List<HookSpec> _hookSpecs = new List<HookSpec>();

        // --- норма и соединение
        private readonly ComboBox _norm = new ComboBox();
        private readonly ComboBox _aciEdition = new ComboBox();
        private readonly TextBox _aciCb = new TextBox { Text = "" };
        private readonly TextBox _aciKtr = new TextBox { Text = "0" };
        private readonly TextBox _aciAsRatio = new TextBox { Text = "1" };
        private readonly ComboBox _aciCoating = new ComboBox();
        private readonly CheckBox _aciTopBar = new CheckBox { Content = ">305 мм свежего бетона залито ниже стержня (ψt = 1,3)" };
        private readonly CheckBox _aciLightweight = new CheckBox { Content = "Лёгкий бетон (λ = 0,75)" };
        private readonly ComboBox _concreteClass = new ComboBox();
        private readonly ComboBox _rebarClass = new ComboBox();
        private readonly ComboBox _spliceKind = new ComboBox();
        private readonly TextBox _stock = new TextBox { Text = "11700" };
        private readonly CheckBox _lapAuto = new CheckBox { Content = "Длина нахлёста по норме", IsChecked = true };
        private readonly TextBox _lapManual = new TextBox { Text = "800" };
        private readonly TextBox _percent = new TextBox { Text = "50" };
        private readonly ComboBox _lapTension = new ComboBox();
        private readonly CheckBox _autoStagger = new CheckBox { Content = "Разбежка стыков авто (1,3 длины нахлёста, 3 группы)", IsChecked = true };
        private readonly TextBox _stagger = new TextBox { Text = "0" };
        private readonly TextBox _coupler = new TextBox { Text = "70" };
        private readonly TextBox _gap = new TextBox { Text = "20" };

        private readonly ComboBox _output = new ComboBox();
        private readonly ComboBox _quantity = new ComboBox();

        // --- отгиб (обход пересекающегося стержня)
        private readonly TextBox _columnAnchor = new TextBox { Text = "" };
        private readonly TextBox _jogCross = new TextBox { Text = "" };
        private readonly TextBox _jogSlope = new TextBox { Text = "6" };
        private readonly TextBox _jogGap = new TextBox { Text = "" };

        // --- последний расчёт для экспорта спецификации
        private List<QuantityLine> _exportLines = new List<QuantityLine>();
        private List<string> _exportNotes = new List<string>();
        private string _exportTitle = "";

        // --- инструменты ручной правки
        private readonly ComboBox _tool = new ComboBox();
        private readonly CheckBox _multi = new CheckBox { Content = "Несколько" };
        private readonly CheckBox _snapCorners = new CheckBox { Content = "Углы", IsChecked = true };
        private readonly CheckBox _snapFaces = new CheckBox { Content = "Грани", IsChecked = true };
        private readonly CheckBox _snapGrid = new CheckBox { Content = "Сетка 5 мм", IsChecked = true };
        private readonly CheckBox _snapBars = new CheckBox { Content = "К стержням", IsChecked = true };
        private readonly CheckBox _snapTiers = new CheckBox { Content = "Ярусы", IsChecked = true };
        private readonly TextBox _editX = new TextBox { Width = 55 };
        private readonly TextBox _editY = new TextBox { Width = 55 };
        private readonly TextBox _editD = new TextBox { Width = 40 };

        private readonly Canvas _sectionCanvas = new Canvas { Width = SectionCanvasWidth, Height = SectionCanvasHeight, Background = Brushes.Black, ClipToBounds = true };
        private readonly Canvas _elevationCanvas = new Canvas { Width = ElevationCanvasWidth, Height = ElevationCanvasHeight, Background = Brushes.White, ClipToBounds = true };
        private readonly TextBlock _summary = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        private readonly TextBlock _normNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11 };
        private readonly TextBlock _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.Gray };
        private readonly TextBlock _info = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11 };

        private readonly List<Button> _selectionButtons = new List<Button>();
        private List<SectionBar> _bars = new List<SectionBar>();
        private readonly List<SectionBar> _selected = new List<SectionBar>();
        private List<BeamGroup> _groups = new List<BeamGroup>();
        private List<Autodesk.Revit.DB.FamilyInstance> _selectedBeams = new List<Autodesk.Revit.DB.FamilyInstance>();
        private readonly BeamGroup _defaultGroup = new BeamGroup { TypeName = "Условная балка", WidthMm = 300, HeightMm = 500 };
        private readonly SelectionStrip _selectionStrip;
        private readonly BeamSelector _selector;
        private readonly RevitActionRunner _runner;
        private readonly CheckBox _hooksOutward = new CheckBox { Content = "Замки хомутов наружу (если в модели вышли не в ту сторону)", Margin = new Thickness(0, 4, 0, 0) };
        private Func<double, double, double, IReadOnlyList<SupportZone>, double, BeamRebarPlan>? _planFactory;
        private readonly CheckBox _normZones = new CheckBox { Content = "Зоны и шаги по норме (сейсмика: зона 1,5h, шаг ≤ min(h/4, 6d, 150), в середине ≤ min(h/2, 300))", IsChecked = true };
        private readonly CheckBox _stirInColumns = new CheckBox { Content = "Хомуты и внутри колонны (узла)" };
        private readonly CheckBox _skipJunctions = new CheckBox { Content = "Не ставить хомуты там, где балка пересекает другую насквозь (остаются хомуты более высокой балки)", IsChecked = true, Margin = new Thickness(0, 4, 0, 0) };
        private readonly CheckBox _replaceExisting = new CheckBox { Content = "Заменить арматуру, уже размещённую в выбранных балках (иначе новая ляжет поверх старой)", IsChecked = true, Margin = new Thickness(0, 4, 0, 0) };
        private List<double> _planDiameters = new List<double>();
        private readonly LapSpliceCalculator _lapCalculator = new LapSpliceCalculator();
        private bool _customized;
        private ProfileBar? _profiles;
        // размер сечения, под который сейчас разложены стержни (нужен, чтобы пересчитывать ручные позиции при смене b и h)
        private double _layoutWidth;
        private double _layoutHeight;
        private bool _refilling;
        private bool _ready;
        private int _leftRow;
        private int _midRow;

        // сечение на холсте
        private double _baseScale = 1.0;
        private double _scale = 1.0;
        private double _originX;
        private double _originY;
        private double _zoom = 1.0;
        private double _panX;
        private double _panY;
        private bool _panning;
        private Point _panLast;
        private BeamSection? _section;
        private List<StirrupLoop> _loopsCache = new List<StirrupLoop>();

        // профиль на холсте
        private double _elevZoom = 1.0;
        private double _elevPan;
        private bool _elevPanning;
        private Point _elevLast;
        private double _lastLength;
        private List<double> _lastPositions = new List<double>();
        private List<StirrupZone> _lastZones = new List<StirrupZone>();

        public BeamReinforcementDialog(RevitActionRunner runner)
        {
            Title = "Kushon BIM Suite — Армирование балок";
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            _defaultGroup.LengthsMm.Add(6000.0);
            _length.Text = "6000";
            _width.Text = "300";
            _height.Text = "500";
            bool sizeRead = true;

            _runner = runner;
            _selector = new BeamSelector(runner, this, "Армирование балок", ApplyBeams);
            _selectionStrip = new SelectionStrip(source => _selector.Select(source));

            AddItem(_coverTo, "Хомута (стержни касаются хомута)", true);
            AddItem(_coverTo, "Рабочей арматуры", false);
            _coverTo.SelectedIndex = 0;

            AddItem(_longMode, "Авто", RebarMode.Auto);
            AddItem(_longMode, "Вручную", RebarMode.Manual);
            AddItem(_longMode, "Авто + правка", RebarMode.AutoThenEdit);
            _longMode.SelectedIndex = 0;

            AddItem(_stirMode, "Авто (зоны сгущения)", RebarMode.Auto);
            AddItem(_stirMode, "Вручную (свои зоны)", RebarMode.Manual);
            _stirMode.SelectedIndex = 0;

            AddItem(_stirScheme, "Один хомут по периметру", StirrupSchemeKind.SingleOuter);
            AddItem(_stirScheme, "Авто: каждый хомут охватывает K стержней", StirrupSchemeKind.Windows);
            AddItem(_stirScheme, "Вручную (свои петли)", StirrupSchemeKind.Manual);
            _stirScheme.SelectedIndex = 1;

            AddItem(_hooks, "Чередовать (верх лево / верх право)", HookPattern.Alternate);
            AddItem(_hooks, "По кругу (4 угла)", HookPattern.Rotate);
            AddItem(_hooks, "Все в одном углу", HookPattern.SameCorner);
            _hooks.SelectedIndex = 0;

            AddItem(_hookMode, "Авто (чередование)", true);
            AddItem(_hookMode, "Вручную (по петлям)", false);
            _hookMode.SelectedIndex = 0;

            AddItem(_hookKind, "135° (отгиб внутрь)", HookKind.Hook135);
            AddItem(_hookKind, "90°", HookKind.Hook90);
            AddItem(_hookKind, "180° (полукруглый)", HookKind.Hook180);
            _hookKind.SelectedIndex = 0;

            for (int n = 1; n <= 4; n++) AddItem(_hookPreview, "хомут №" + n, n - 1);
            _hookPreview.SelectedIndex = 0;

            AddItem(_norm, "ШНК 2.03.01-24 (Узбекистан)", CalculationStandard.Uzbek_SHNK);
            AddItem(_norm, "СП 63 (Россия)", CalculationStandard.Russian_SP63);
            AddItem(_norm, "КМК 2.03.01-96 — текст не проверен", CalculationStandard.Uzbek_KMK);
            AddItem(_norm, "Eurocode 2 — оценка", CalculationStandard.Global_Eurocode);
            AddItem(_norm, "ACI 318", CalculationStandard.Global_ACI);
            _norm.SelectedIndex = 0;
            AddItem(_aciEdition, "ACI 318-19", AciCodeEdition.ACI318_19);
            AddItem(_aciEdition, "ACI 318-25", AciCodeEdition.ACI318_25);
            _aciEdition.SelectedIndex = 0;
            AddItem(_aciCoating, "Без покрытия", AciEpoxyCondition.Uncoated);
            AddItem(_aciCoating, "Эпоксидное: достаточные слой и расстояния", AciEpoxyCondition.CoatedAdequateCoverAndSpacing);
            AddItem(_aciCoating, "Эпоксидное: недостаточные слой или расстояния", AciEpoxyCondition.CoatedLimitedCoverOrSpacing);
            _aciCoating.SelectedIndex = 0;

            AddItem(_spliceKind, "Не разделять", SpliceKind.None);
            AddItem(_spliceKind, "Нахлёст", SpliceKind.Lap);
            AddItem(_spliceKind, "Механическое соединение (муфта)", SpliceKind.Mechanical);
            AddItem(_spliceKind, "Встык (с зазором)", SpliceKind.Butt);
            _spliceKind.SelectedIndex = 0;

            AddItem(_output, "Арматура Revit (Rebar)", RebarOutputKind.NativeRebar);
            AddItem(_output, "Семейство", RebarOutputKind.Family);
            AddItem(_output, "Только расчёт", RebarOutputKind.CalculationOnly);
            _output.SelectedIndex = 2;

            AddItem(_quantity, "Штучно", QuantityDisplay.Pieces);
            AddItem(_quantity, "Погонные метры", QuantityDisplay.RunningMeters);
            AddItem(_quantity, "Штучно и погонные метры", QuantityDisplay.Both);
            _quantity.SelectedIndex = 2;

            AddItem(_lapTension, "Растянутая", true);
            AddItem(_lapTension, "Сжатая", false);
            _lapTension.SelectedIndex = 0;

            AddItem(_tool, "Выбрать", Tool.Select);
            AddItem(_tool, "Добавить", Tool.Add);
            AddItem(_tool, "Удалить", Tool.Delete);
            _tool.SelectedIndex = 0;

            RefillClasses();

            // ---- колонка A: сечение и продольная арматура
            var colA = NewForm();
            AddHeader(colA, "Сечение", ref _leftRow);
            AddRow(colA, "Ширина b, мм:", _width, ref _leftRow);
            AddRow(colA, "Высота h, мм:", _height, ref _leftRow);
            AddRow(colA, "Длина, мм:", _length, ref _leftRow);
            AddRow(colA, "Защитный слой до:", _coverTo, ref _leftRow);
            AddRow(colA, "Защитный слой сверху:", _coverTop, ref _leftRow);
            AddRow(colA, "Защитный слой снизу:", _coverBottom, ref _leftRow);
            AddRow(colA, "Защитный слой по бокам:", _coverSide, ref _leftRow);
            AddRow(colA, "Защитный слой с торцов:", _coverEnd, ref _leftRow);

            AddHeader(colA, "Продольная арматура", ref _leftRow);
            AddRow(colA, "Режим:", _longMode, ref _leftRow);
            AddRow(colA, "Диаметр верх, мм:", _topD, ref _leftRow);
            AddRow(colA, "Диаметр низ, мм:", _bottomD, ref _leftRow);
            AddRow(colA, "Диаметр бок, мм:", _sideD, ref _leftRow);
            AddRow(colA, "Стержней по ширине (1-й ярус):", _countAcross, ref _leftRow);
            AddRow(colA, "Стержней по высоте:", _countHeight, ref _leftRow);
            AddRow(colA, "2-й ярус снизу, шт.:", _tierBottom, ref _leftRow);
            AddRow(colA, "2-й ярус сверху, шт.:", _tierTop, ref _leftRow);
            AddRow(colA, "Зазор между ярусами, мм:", _tierGap, ref _leftRow);

            // ---- колонка B: хомуты, норма и соединение, результат
            var colB = NewForm();
            AddHeader(colB, "Хомуты по длине", ref _midRow);
            AddRow(colB, "Режим:", _stirMode, ref _midRow);
            AddRow(colB, "Диаметр, мм:", _stirD, ref _midRow);
            AddRow(colB, "Основной шаг, мм:", _mainStep, ref _midRow);
            AddRow(colB, "Шаг сгущения, мм:", _denseStep, ref _midRow);
            AddRow(colB, "Длина сгущения, мм:", _denseLength, ref _midRow);
            AddRow(colB, "Отступ от торца и от колонны, мм:", _endOffset, ref _midRow);
            AddRow(colB, "", _normZones, ref _midRow);
            AddRow(colB, "", _stirInColumns, ref _midRow);
            AddRow(colB, "Свои зоны (От;До;Шаг):", _zones, ref _midRow);

            AddHeader(colB, "Хомуты в сечении", ref _midRow);
            AddRow(colB, "Схема:", _stirScheme, ref _midRow);
            AddRow(colB, "Стержней в хомуте (K):", _stirK, ref _midRow);
            AddRow(colB, "Свои петли (колонки;dx;dy):", _loops, ref _midRow);
            AddRow(colB, "Замки хомутов:", _hookMode, ref _midRow);
            AddRow(colB, "Чередование замков:", _hooks, ref _midRow);
            AddRow(colB, "Тип замка:", _hookKind, ref _midRow);
            AddRow(colB, "Показать на схеме замок:", _hookPreview, ref _midRow);
            AddRow(colB, "Длина полки, мм (пусто — авто):", _hookLeg, ref _midRow);
            AddRow(colB, "Замки вручную (петля;углы;тип;полка):", _hookManual, ref _midRow);

            AddHeader(colB, "Норма и соединение стержней", ref _midRow);
            AddRow(colB, "Норма:", _norm, ref _midRow);
            AddRow(colB, "Редакция ACI:", _aciEdition, ref _midRow);
            AddRow(colB, "ACI cb = min(до поверхности, половины шага), мм:", _aciCb, ref _midRow);
            AddRow(colB, "ACI Ktr, мм (0 — консервативно):", _aciKtr, ref _midRow);
            AddRow(colB, "As,provided / As,required:", _aciAsRatio, ref _midRow);
            AddRow(colB, "Покрытие арматуры:", _aciCoating, ref _midRow);
            AddRow(colB, "", _aciTopBar, ref _midRow);
            AddRow(colB, "", _aciLightweight, ref _midRow);
            AddRow(colB, "Класс бетона:", _concreteClass, ref _midRow);
            AddRow(colB, "Класс арматуры:", _rebarClass, ref _midRow);
            AddRow(colB, "Соединение:", _spliceKind, ref _midRow);
            AddRow(colB, "Длина стержня, мм:", _stock, ref _midRow);
            AddRow(colB, "", _lapAuto, ref _midRow);
            AddRow(colB, "Длина нахлёста вручную, мм:", _lapManual, ref _midRow);
            AddRow(colB, "Стыкуемая арматура:", _lapTension, ref _midRow);
            AddRow(colB, "Доля стыкуемых стержней в сечении / зоне, %:", _percent, ref _midRow);
            AddRow(colB, "", _autoStagger, ref _midRow);
            AddRow(colB, "Разбежка вручную, мм:", _stagger, ref _midRow);
            AddRow(colB, "Длина муфты, мм:", _coupler, ref _midRow);
            AddRow(colB, "Зазор встык, мм:", _gap, ref _midRow);

            AddHeader(colB, "Заделка в колонны", ref _midRow);
            AddRow(colB, "Заводить стержни в колонну, мм (пусто — до дальней грани, 0 — нет):", _columnAnchor, ref _midRow);

            AddHeader(colB, "Отгиб стержня (обход)", ref _midRow);
            AddRow(colB, "⌀ обходимого стержня, мм (пусто — нет):", _jogCross, ref _midRow);
            AddRow(colB, "Уклон отгиба 1 : N (N ≥ 1):", _jogSlope, ref _midRow);
            AddRow(colB, "Зазор, мм (пусто — авто):", _jogGap, ref _midRow);

            AddHeader(colB, "Результат", ref _midRow);
            AddRow(colB, "Создавать:", _output, ref _midRow);
            AddRow(colB, "Учёт материала:", _quantity, ref _midRow);

            // ---- колонка C: графика
            var colC = new Grid { Margin = new Thickness(8, 16, 16, 16) };
            int r = 0;
            void Add(UIElement element)
            {
                colC.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(element, r++);
                colC.Children.Add(element);
            }

            Add(_sectionCanvas);

            var zoomIn = new Button { Content = "+", Width = 26 };
            var zoomOut = new Button { Content = "−", Width = 26 };
            var fit = new Button { Content = "Вписать", Padding = new Thickness(6, 0, 6, 0) };
            zoomIn.Click += (s, e) => ZoomSection(new Point(SectionCanvasWidth / 2.0, SectionCanvasHeight / 2.0), 1.4);
            zoomOut.Click += (s, e) => ZoomSection(new Point(SectionCanvasWidth / 2.0, SectionCanvasHeight / 2.0), 1.0 / 1.4);
            fit.Click += (s, e) => { _zoom = 1.0; _panX = 0.0; _panY = 0.0; _elevZoom = 1.0; _elevPan = 0.0; RedrawSection(); DrawElevation(); };
            Add(Strip(new TextBlock { Text = "Масштаб:", VerticalAlignment = VerticalAlignment.Center }, zoomOut, zoomIn, fit,
                new TextBlock { Text = "колесо мыши — приблизить, правая кнопка — сдвиг (схема и профиль)", FontSize = 11, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center }));

            _hint.Margin = new Thickness(0, 4, 0, 0);
            Add(_hint);

            Add(Strip(new TextBlock { Text = "Инструмент:", VerticalAlignment = VerticalAlignment.Center }, _tool, _multi));
            Add(Strip(new TextBlock { Text = "Привязка:", VerticalAlignment = VerticalAlignment.Center }, _snapCorners, _snapFaces, _snapGrid, _snapBars, _snapTiers));
            Add(Strip(
                SelectionButton("Выровнять по Y", () => AlignSelected(AlignMode.SameY)),
                SelectionButton("Выровнять по X", () => AlignSelected(AlignMode.SameX)),
                SelectionButton("Равномерно →", () => AlignSelected(AlignMode.DistributeHorizontally)),
                SelectionButton("Равномерно ↓", () => AlignSelected(AlignMode.DistributeVertically)),
                SelectionButton("Удалить выбранные", DeleteSelected)));
            Add(Strip(
                new TextBlock { Text = "X:", VerticalAlignment = VerticalAlignment.Center }, _editX,
                new TextBlock { Text = "Y:", VerticalAlignment = VerticalAlignment.Center }, _editY,
                new TextBlock { Text = "⌀:", VerticalAlignment = VerticalAlignment.Center }, _editD,
                SelectionButton("Применить", ApplyEditedValues)));

            _info.Margin = new Thickness(0, 2, 0, 0);
            Add(_info);

            _elevationCanvas.Margin = new Thickness(0, 8, 0, 0);
            Add(_elevationCanvas);

            _summary.Margin = new Thickness(0, 8, 0, 0);
            Add(_summary);
            _normNote.Margin = new Thickness(0, 4, 0, 0);
            Add(_normNote);

            var export = new Button { Content = "Экспорт спецификации (CSV)", Padding = new Thickness(10, 3, 10, 3) };
            export.Click += (s, e) => ExportQuantities();
            Add(Strip(export));
            Add(Strip(_hooksOutward));
            Add(Strip(_replaceExisting));
            Add(Strip(_skipJunctions));

            var buttons = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var reset = new Button { Content = "Сбросить к авто", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            reset.Click += (s, e) => Recalculate(true);
            Grid.SetColumn(reset, 1);
            buttons.Children.Add(reset);

            var create = new Button { Content = "Создать в модели", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            create.Click += (s, e) => CreateInModel();
            Grid.SetColumn(create, 2);
            buttons.Children.Add(create);

            var documentation = new Button { Content = "Документация", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            documentation.Click += (s, e) => CreateBeamDocumentation();
            Grid.SetColumn(documentation, 3);
            buttons.Children.Add(documentation);

            var close = new Button { Content = "Закрыть", Width = 90, IsCancel = true, IsDefault = true };
            close.Click += (s, e) => Close();
            Grid.SetColumn(close, 4);
            buttons.Children.Add(close);
            Add(buttons);

            var columns = new Grid();
            for (int i = 0; i < 3; i++) columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(colA, 0);
            Grid.SetColumn(colB, 1);
            Grid.SetColumn(colC, 2);
            columns.Children.Add(colA);
            columns.Children.Add(colB);
            columns.Children.Add(colC);

            // верхняя строка: группа балок, настройки действуют на всю группу
            var groupStrip = Strip(_selectionStrip.Element, new TextBlock { Text = "Группа балок:", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }, _group, _groupInfo);
            groupStrip.Margin = new Thickness(16, 8, 16, 0);

            // профили настроек (например «Балки 300×500», «Колонны»)
            _profiles = new ProfileBar("BeamReinforcement", CaptureProfile, ApplyProfile);
            _profiles.Element.Margin = new Thickness(16, 12, 16, 0);

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_profiles.Element, 0);
            Grid.SetRow(groupStrip, 1);
            Grid.SetRow(columns, 2);
            root.Children.Add(_profiles.Element);
            root.Children.Add(groupStrip);
            root.Children.Add(columns);

            DialogChrome.Setup(this, root, "BeamReinforcement");

            foreach (var box in new[] { _width, _height, _length, _coverTop, _coverBottom, _coverSide, _coverEnd, _topD, _bottomD, _sideD, _countAcross, _countHeight, _tierBottom, _tierTop, _tierGap,
                _stirD, _mainStep, _denseStep, _denseLength, _endOffset, _zones, _stirK, _loops, _stock, _lapManual, _percent, _stagger, _coupler, _gap, _hookLeg, _hookManual, _columnAnchor, _jogCross, _jogSlope, _jogGap,
                _aciCb, _aciKtr, _aciAsRatio })
                box.TextChanged += (s, e) => Recalculate(false);
            foreach (var check in new[] { _lapAuto, _autoStagger, _normZones, _stirInColumns })
            {
                check.Checked += (s, e) => Recalculate(false);
                check.Unchecked += (s, e) => Recalculate(false);
            }
            _coverTo.SelectionChanged += (s, e) => Recalculate(false);
            _longMode.SelectionChanged += (s, e) => Recalculate(false);
            _stirMode.SelectionChanged += (s, e) => OnStirrupModeChanged();
            _stirScheme.SelectionChanged += (s, e) => OnSchemeChanged();
            _hooks.SelectionChanged += (s, e) => Recalculate(false);
            _hookMode.SelectionChanged += (s, e) => OnHookModeChanged();
            _hookKind.SelectionChanged += (s, e) => Recalculate(false);
            _hookPreview.SelectionChanged += (s, e) => RedrawSection();
            _group.SelectionChanged += (s, e) => OnGroupChanged();
            _norm.SelectionChanged += (s, e) => { RefillClasses(); UpdateAciInputs(); Recalculate(false); };
            _aciEdition.SelectionChanged += (s, e) => Recalculate(false);
            _aciCoating.SelectionChanged += (s, e) => Recalculate(false);
            _concreteClass.SelectionChanged += (s, e) => { if (!_refilling) Recalculate(false); };
            _rebarClass.SelectionChanged += (s, e) => { if (!_refilling) Recalculate(false); };
            _spliceKind.SelectionChanged += (s, e) => Recalculate(false);
            _output.SelectionChanged += (s, e) => Recalculate(false);
            _quantity.SelectionChanged += (s, e) => Recalculate(false);
            _lapTension.SelectionChanged += (s, e) => { UpdateAciInputs(); Recalculate(false); };
            _aciTopBar.Checked += (s, e) => Recalculate(false);
            _aciTopBar.Unchecked += (s, e) => Recalculate(false);
            _aciLightweight.Checked += (s, e) => Recalculate(false);
            _aciLightweight.Unchecked += (s, e) => Recalculate(false);

            _sectionCanvas.MouseLeftButtonDown += (s, e) => OnSectionClick(e.GetPosition(_sectionCanvas));
            _sectionCanvas.MouseWheel += (s, e) => ZoomSection(e.GetPosition(_sectionCanvas), e.Delta > 0 ? 1.25 : 0.8);
            _sectionCanvas.MouseRightButtonDown += (s, e) => { _panning = true; _panLast = e.GetPosition(_sectionCanvas); _sectionCanvas.CaptureMouse(); };
            _sectionCanvas.MouseRightButtonUp += (s, e) => { _panning = false; _sectionCanvas.ReleaseMouseCapture(); };
            _sectionCanvas.MouseMove += (s, e) =>
            {
                if (!_panning) return;
                Point p = e.GetPosition(_sectionCanvas);
                _panX += p.X - _panLast.X;
                _panY += p.Y - _panLast.Y;
                _panLast = p;
                RedrawSection();
            };

            UpdateAciInputs();

            _elevationCanvas.MouseWheel += (s, e) => ZoomElevation(e.GetPosition(_elevationCanvas), e.Delta > 0 ? 1.4 : 1.0 / 1.4);
            _elevationCanvas.MouseRightButtonDown += (s, e) => { _elevPanning = true; _elevLast = e.GetPosition(_elevationCanvas); _elevationCanvas.CaptureMouse(); };
            _elevationCanvas.MouseRightButtonUp += (s, e) => { _elevPanning = false; _elevationCanvas.ReleaseMouseCapture(); };
            _elevationCanvas.MouseMove += (s, e) =>
            {
                if (!_elevPanning) return;
                Point p = e.GetPosition(_elevationCanvas);
                _elevPan += p.X - _elevLast.X;
                _elevLast = p;
                DrawElevation();
            };

            _ready = true;
            Recalculate(true);
            if (!sizeRead) _hint.Text = "Размеры сечения в модели не найдены — введите b и h вручную.";
            _hint.Text = "Нажмите «Выбрать» и укажите балки. Пока показан расчёт для условной балки 300×500 мм, 6 м.";
            _profiles.LoadLast();
        }

        // ---------- построение формы

        private static Grid NewForm()
        {
            var grid = new Grid { Margin = new Thickness(16, 16, 8, 16) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return grid;
        }

        private static void AddItem(ComboBox combo, string text, object value)
        {
            combo.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        }

        private static T SelectedValue<T>(ComboBox combo)
        {
            if (combo.SelectedItem is ComboBoxItem item && item.Tag is T value) return value;
            throw new InvalidOperationException("Не выбрано значение в списке.");
        }

        private static Grid Strip(params UIElement[] items)
        {
            var strip = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            for (int i = 0; i < items.Length; i++)
            {
                strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                if (items[i] is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(items[i], i);
                strip.Children.Add(items[i]);
            }
            return strip;
        }

        private Button SelectionButton(string text, Action action)
        {
            var button = new Button { Content = text, Padding = new Thickness(6, 2, 6, 2), IsEnabled = false };
            button.Click += (s, e) => action();
            _selectionButtons.Add(button);
            return button;
        }

        private static void AddHeader(Grid grid, string text, ref int row)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) };
            Grid.SetRow(header, row);
            Grid.SetColumn(header, 0);
            Grid.SetColumnSpan(header, 2);
            grid.Children.Add(header);
            row++;
        }

        private static void AddRow(Grid grid, string label, UIElement control, ref int row)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 12, 2) };
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            if (control is FrameworkElement element) element.Margin = new Thickness(0, 2, 0, 2);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            row++;
        }

        /// <summary>Классы бетона и арматуры зависят от нормы.</summary>
        private void RefillClasses()
        {
            // очистка списков сама вызывает SelectionChanged: на это время пересчёт отключён
            _refilling = true;
            try
            {
                var standard = SelectedValue<CalculationStandard>(_norm);
                bool useRbt = standard == CalculationStandard.Russian_SP63;
                bool useFck = standard == CalculationStandard.Global_ACI || standard == CalculationStandard.Global_Eurocode;
                bool useFy = standard == CalculationStandard.Global_ACI;

                int concreteIndex = _concreteClass.SelectedIndex >= 0 ? _concreteClass.SelectedIndex : 2;
                _concreteClass.Items.Clear();
                foreach (ConcreteClass c in NormData.ConcreteClasses(standard))
                    AddItem(_concreteClass, useRbt ? $"{c.Name} (Rbt {c.RbtMpa:0.00})" : useFck ? $"{c.Name} (fck {c.FckMpa:0.0} МПа)" : $"{c.Name} (Rb {c.RbMpa:0.0})", c);
                _concreteClass.SelectedIndex = Math.Min(concreteIndex, _concreteClass.Items.Count - 1);

                _rebarClass.Items.Clear();
                foreach (RebarClass rc in NormData.RebarClasses(standard))
                    AddItem(_rebarClass, $"{rc.Name} ({(useFy ? "fy" : "Rs")} {rc.RsMpa:0})", rc);
                _rebarClass.SelectedIndex = 0;
            }

            finally
            {
                _refilling = false;
            }
        }

        private void UpdateAciInputs()
        {
            bool isAci = SelectedValue<CalculationStandard>(_norm) == CalculationStandard.Global_ACI;
            bool showTensionParameters = isAci && SelectedValue<bool>(_lapTension);
            foreach (FrameworkElement element in new FrameworkElement[] { _aciCb, _aciKtr, _aciAsRatio, _aciCoating, _aciTopBar, _aciLightweight })
                element.IsEnabled = showTensionParameters;
            _aciEdition.IsEnabled = isAci;
        }

        // ---------- чтение полей

        private static double Number(TextBox box, string name)
        {
            if (!double.TryParse(box.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value < 0.0)
                throw new FormatException($"Поле «{name}»: введите неотрицательное число.");
            return value;
        }

        private static int Integer(TextBox box, string name)
        {
            double value = Number(box, name);
            if (Math.Abs(value - Math.Round(value)) > 1e-9)
                throw new FormatException($"Поле «{name}»: введите целое число.");
            return (int)Math.Round(value);
        }

        private static double? OptionalNumber(TextBox box, string name)
        {
            return box.Text.Trim().Length == 0 ? (double?)null : Number(box, name);
        }

        private static List<StirrupZone> ParseZones(string text)
        {
            var zones = new List<StirrupZone>();
            int lineNo = 0;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                lineNo++;

                string[] parts = line.Split(';');
                if (parts.Length != 3
                    || !double.TryParse(parts[0].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double from)
                    || !double.TryParse(parts[1].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double to)
                    || !double.TryParse(parts[2].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double step))
                    throw new FormatException($"Свои зоны, строка {lineNo}: нужно «От;До;Шаг» в мм, например 50;1050;100.");

                zones.Add(new StirrupZone { StartMm = from, EndMm = to, StepMm = step });
            }
            return zones;
        }

        private SnapMode CurrentSnap()
        {
            SnapMode mode = SnapMode.None;
            if (_snapCorners.IsChecked == true) mode |= SnapMode.Corners;
            if (_snapFaces.IsChecked == true) mode |= SnapMode.Faces;
            if (_snapGrid.IsChecked == true) mode |= SnapMode.Grid;
            if (_snapBars.IsChecked == true) mode |= SnapMode.Bars;
            if (_snapTiers.IsChecked == true) mode |= SnapMode.Tiers;
            return mode;
        }

        // ---------- логика режимов

        private void OnStirrupModeChanged()
        {
            if (_ready && SelectedValue<RebarMode>(_stirMode) == RebarMode.Manual && _zones.Text.Trim().Length == 0)
            {
                // Подставляем текущие авто-зоны как основу для ручной правки
                try
                {
                    var zones = AutoZones(Number(_length, "Длина"), RepresentativeSupports());
                    _zones.Text = string.Join("\n", zones.Select(z => $"{z.StartMm:0};{z.EndMm:0};{z.StepMm:0}"));
                }
                catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
                {
                    // оставляем поле пустым, ошибка будет показана при расчёте
                }
            }
            Recalculate(false);
        }

        private void OnSchemeChanged()
        {
            if (_ready && SelectedValue<StirrupSchemeKind>(_stirScheme) == StirrupSchemeKind.Manual && _loops.Text.Trim().Length == 0 && _section != null)
            {
                // Подставляем текущие петли авто-схемы как основу для ручной правки
                try
                {
                    var auto = StirrupSchemeBuilder.Build(_section, _bars, StirrupSchemeKind.Windows, Integer(_stirK, "K"), null);
                    _loops.Text = string.Join("\n", auto.Select(l => $"{l.FirstColumn + 1}-{l.LastColumn + 1};0;0"));
                }
                catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
                {
                    // ошибка будет показана при расчёте
                }
            }
            Recalculate(false);
        }

        // ---------- профили настроек

        private IEnumerable<(string Key, TextBox Box)> ProfileTextBoxes() => new[]
        {
            ("coverTop", _coverTop), ("coverBottom", _coverBottom), ("coverSide", _coverSide), ("coverEnd", _coverEnd),
            ("topD", _topD), ("bottomD", _bottomD), ("sideD", _sideD), ("countAcross", _countAcross), ("countHeight", _countHeight),
            ("tierBottom", _tierBottom), ("tierTop", _tierTop), ("tierGap", _tierGap),
            ("stirD", _stirD), ("mainStep", _mainStep), ("denseStep", _denseStep), ("denseLength", _denseLength), ("endOffset", _endOffset),
            ("zones", _zones), ("stirK", _stirK), ("loops", _loops),
            ("stock", _stock), ("lapManual", _lapManual), ("percent", _percent), ("stagger", _stagger), ("coupler", _coupler), ("gap", _gap),
            ("aciCb", _aciCb), ("aciKtr", _aciKtr), ("aciAsRatio", _aciAsRatio),
            ("hookLeg", _hookLeg), ("hookManual", _hookManual), ("columnAnchor", _columnAnchor), ("jogCross", _jogCross), ("jogSlope", _jogSlope), ("jogGap", _jogGap)
        };

        private IEnumerable<(string Key, ComboBox Box)> ProfileCombos() => new[]
        {
            ("coverTo", _coverTo), ("longMode", _longMode), ("stirMode", _stirMode), ("stirScheme", _stirScheme), ("hooks", _hooks),
            ("hookMode", _hookMode), ("hookKind", _hookKind), ("concreteClass", _concreteClass), ("rebarClass", _rebarClass),
            ("spliceKind", _spliceKind), ("output", _output), ("quantity", _quantity), ("lapTension", _lapTension),
            ("aciEdition", _aciEdition), ("aciCoating", _aciCoating)
        };

        private IEnumerable<(string Key, CheckBox Box)> ProfileChecks() => new[]
        {
            ("lapAuto", _lapAuto), ("autoStagger", _autoStagger), ("normZones", _normZones), ("stirInColumns", _stirInColumns), ("hooksOutward", _hooksOutward), ("replaceExisting", _replaceExisting), ("skipJunctions", _skipJunctions),
            ("aciTopBar", _aciTopBar), ("aciLightweight", _aciLightweight)
        };

        /// <summary>Все настройки окна, кроме размеров и длины балки (они берутся из модели). Выбор в списках хранится номером пункта.</summary>
        private Dictionary<string, string> CaptureProfile()
        {
            var values = new Dictionary<string, string>();
            foreach (var (key, box) in ProfileTextBoxes()) values[key] = box.Text;
            values["norm"] = _norm.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            foreach (var (key, box) in ProfileCombos()) values[key] = box.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            foreach (var (key, box) in ProfileChecks()) values[key] = box.IsChecked == true ? "1" : "0";

            // ручная раскладка стержней сохраняется вместе с размером сечения, для которого она сделана
            if (SelectedValue<RebarMode>(_longMode) != RebarMode.Auto && _bars.Count > 0)
            {
                values["bars"] = string.Join(";", _bars.Select(b => string.Format(CultureInfo.InvariantCulture, "{0}:{1}:{2}", b.X, b.Y, b.DiameterMm)));
                values["barsSize"] = string.Format(CultureInfo.InvariantCulture, "{0}:{1}", _layoutWidth, _layoutHeight);
            }
            return values;
        }

        private void ApplyProfile(Dictionary<string, string> values)
        {
            bool wasReady = _ready;
            _ready = false;   // пока значения подставляются, пересчёт отключён
            try
            {
                foreach (var (key, box) in ProfileTextBoxes())
                    if (values.TryGetValue(key, out string? text)) box.Text = text;

                if (values.TryGetValue("norm", out string? normText) && int.TryParse(normText, out int normIndex) && normIndex >= 0 && normIndex < _norm.Items.Count)
                    _norm.SelectedIndex = normIndex;
                RefillClasses();   // списки классов зависят от нормы, поэтому сначала норма, потом классы

                foreach (var (key, box) in ProfileCombos())
                    if (values.TryGetValue(key, out string? indexText) && int.TryParse(indexText, out int index) && index >= 0 && index < box.Items.Count)
                        box.SelectedIndex = index;

                foreach (var (key, box) in ProfileChecks())
                    if (values.TryGetValue(key, out string? flag)) box.IsChecked = flag == "1";

                _customized = false;
                if (SelectedValue<RebarMode>(_longMode) != RebarMode.Auto && values.TryGetValue("bars", out string? barsText))
                {
                    var parsed = new List<SectionBar>();
                    foreach (string item in barsText.Split(';'))
                    {
                        string[] part = item.Split(':');
                        if (part.Length == 3
                            && double.TryParse(part[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                            && double.TryParse(part[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                            && double.TryParse(part[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0.0)
                            parsed.Add(new SectionBar { X = x, Y = y, DiameterMm = d });
                    }
                    if (parsed.Count > 0)
                    {
                        _bars = parsed;
                        _customized = true;
                        _selected.Clear();
                        string[] size = values.TryGetValue("barsSize", out string? sizeText) ? sizeText.Split(':') : new string[0];
                        if (size.Length == 2
                            && double.TryParse(size[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double w)
                            && double.TryParse(size[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double h))
                        {
                            _layoutWidth = w;
                            _layoutHeight = h;
                        }
                    }
                }
            }
            finally
            {
                _ready = wasReady;
            }
            Recalculate(false);
        }

        private void RebuildBars(BeamSection section, bool reset)
        {
            var mode = SelectedValue<RebarMode>(_longMode);
            bool sizeChanged = _layoutWidth > 0.0 && _layoutHeight > 0.0
                && (Math.Abs(_layoutWidth - section.WidthMm) > 0.01 || Math.Abs(_layoutHeight - section.HeightMm) > 0.01);

            // правки в «Авто + правка» привязаны к старому размеру сечения: при смене b и h раскладка строится заново
            bool needAuto = mode == RebarMode.Auto || reset || (mode == RebarMode.AutoThenEdit && (!_customized || sizeChanged));
            if (!needAuto)
            {
                // «Вручную»: позиции стержней пропорционально переносятся на новый размер сечения
                if (sizeChanged && section.WidthMm >= 50.0 && section.HeightMm >= 50.0)
                {
                    double kx = section.WidthMm / _layoutWidth, ky = section.HeightMm / _layoutHeight;
                    foreach (SectionBar bar in _bars)
                    {
                        bar.X *= kx;
                        bar.Y *= ky;
                    }
                    _layoutWidth = section.WidthMm;
                    _layoutHeight = section.HeightMm;
                }
                return;
            }

            _bars = SectionLayoutCalculator.BuildAutoLayout(section,
                (int)Number(_countAcross, "Стержней по ширине"), (int)Number(_countHeight, "Стержней по высоте"),
                Number(_topD, "Диаметр верх"), Number(_bottomD, "Диаметр низ"), Number(_sideD, "Диаметр бок"),
                (int)Number(_tierBottom, "2-й ярус снизу"), (int)Number(_tierTop, "2-й ярус сверху"),
                OptionalNumber(_tierGap, "Зазор между ярусами"));
            _customized = false;
            _selected.Clear();
            _layoutWidth = section.WidthMm;
            _layoutHeight = section.HeightMm;
        }

        private bool EditingAllowed()
        {
            if (SelectedValue<RebarMode>(_longMode) != RebarMode.Auto) return true;
            _info.Foreground = Brushes.Firebrick;
            _info.Text = "Режим «Авто» пересчитывает стержни сам. Для правки выберите «Вручную» или «Авто + правка».";
            return false;
        }

        private static bool IsInputError(Exception ex) => ex is FormatException || ex is ArgumentException || ex is InvalidOperationException;

        /// <summary>Отгиб самого толстого продольного стержня для обхода стержня заданного диаметра; null — отгиб не задан.</summary>
        private string? JogSummary()
        {
            double? crossed = OptionalNumber(_jogCross, "Диаметр обходимого стержня");
            if (crossed == null || crossed.Value <= 0.0 || _bars.Count == 0) return null;

            double jogBar = _bars.Max(b => b.DiameterMm);
            JogResult jog = JogCalculator.Calculate(crossed.Value, jogBar, OptionalNumber(_jogGap, "Зазор отгиба"), Number(_jogSlope, "Уклон отгиба"));
            return $"Отгиб ⌀{jogBar:0.#} вокруг ⌀{crossed.Value:0.#}: смещение {jog.OffsetMm:0} мм, участок {jog.RunMm:0} мм, наклон {jog.InclinedLengthMm:0} мм ({jog.AngleDegrees:0.#}°), прибавка к длине {jog.ExtraLengthPerBendMm:0} мм на отгиб (на стержень с двумя отгибами {2.0 * jog.ExtraLengthPerBendMm:0} мм).";
        }

        /// <summary>Создаёт арматуру в балках текущей группы: расчёт берётся из последнего пересчёта, длина — по каждой балке в модели.</summary>
        private void CreateInModel()
        {
            BeamGroup group = CurrentGroup;
            Func<double, double, double, IReadOnlyList<SupportZone>, double, BeamRebarPlan>? planFor = _planFactory;
            if (planFor == null)
            {
                MessageBox.Show(this, "Создание недоступно: в расчёте есть ошибки. Исправьте поля, отмеченные в блоке «Результат».", "Армирование балок", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (group.Beams.Count == 0)
            {
                MessageBox.Show(this, "Сначала выберите балки в модели: нажмите «Выбрать» вверху окна и укажите балки.\nСейчас показан расчёт условной балки, арматуру в неё создать нельзя.", "Армирование балок", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            MessageBoxResult answer = MessageBox.Show(this,
                $"Создать арматуру в балках: {group.Beams.Count} шт. ({group.TypeName})?\n"
                + (_replaceExisting.IsChecked == true
                    ? "ВНИМАНИЕ: вся арматура, уже размещённая в этих балках, будет удалена и создана заново.\n"
                    : "Арматура будет добавлена поверх уже существующей.\n")
                + "Отменить можно командой «Отменить» (Ctrl+Z) в Revit.",
                "Армирование балок", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK) return;

            List<Autodesk.Revit.DB.FamilyInstance> beams = group.Beams.ToList();
            bool outward = _hooksOutward.IsChecked == true;
            bool replace = _replaceExisting.IsChecked == true;
            bool skipJunctions = _skipJunctions.IsChecked == true;
            double anchorCap;
            try
            {
                anchorCap = OptionalNumber(_columnAnchor, "Заделка в колонны") ?? double.PositiveInfinity;
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                MessageBox.Show(this, ex.Message, "Армирование балок", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            List<double> diameters = _planDiameters.ToList();
            double stirrupDiameter = diameters.Count > 0 ? diameters[diameters.Count - 1] : 0.0;
            _hint.Text = "Создание арматуры…";
            _runner.Run(app =>
            {
                Autodesk.Revit.DB.Document doc = app.ActiveUIDocument.Document;
                BeamRebarCreator.Result result = BeamRebarCreator.Create(doc, beams, planFor, outward, diameters, replace, skipJunctions, anchorCap, stirrupDiameter);

                var text = new StringBuilder();
                text.AppendLine($"Создано: балок {result.Beams} из {beams.Count}, стержней и хомутов {result.Rebars} шт.");
                foreach (string message in result.Messages.Take(8)) text.AppendLine("• " + message);
                if (result.Messages.Count > 8) text.AppendLine($"… и ещё сообщений: {result.Messages.Count - 8}");
                string report = text.ToString().TrimEnd();
                Dispatcher.Invoke(() => _hint.Text = report);
                Autodesk.Revit.UI.TaskDialog.Show("Армирование балок", report);
            });
        }

        private void ExportQuantities()
        {
            if (_exportLines.Count == 0)
            {
                MessageBox.Show(this, "Экспорт недоступен: в расчёте есть ошибки.", "Спецификация", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV для Excel (*.csv)|*.csv", FileName = "Спецификация арматуры.csv" };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                System.IO.File.WriteAllText(dialog.FileName, QuantityExport.ToCsv(_exportTitle, _exportLines, _exportNotes), new UTF8Encoding(true));
                _hint.Text = "Спецификация сохранена: " + dialog.FileName;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                _hint.Text = "Не удалось сохранить файл: " + ex.Message;
            }
        }

        /// <summary>Зоны хомутов у опор: сгущение с обеих сторон колонн (и у торцов), внутри колонны хомутов нет (если не отмечено иное).</summary>
        private List<StirrupZone> AutoZones(double length, IReadOnlyList<SupportZone>? supports)
            => StirrupLayoutCalculator.BuildSupportZones(length, Number(_endOffset, "Отступ от торца"), Number(_mainStep, "Основной шаг"),
                Number(_denseStep, "Шаг сгущения"), Number(_denseLength, "Длина сгущения"), supports, _stirInColumns.IsChecked == true);

        /// <summary>Опоры первой балки текущей группы (null — условная балка: только торцы).</summary>
        private IReadOnlyList<SupportZone>? RepresentativeSupports()
        {
            BeamGroup group = CurrentGroup;
            return group.Supports.Count > 0 ? group.Supports[0] : null;
        }

        private static string SupportsKey(IReadOnlyList<SupportZone>? supports)
            => supports == null ? "" : string.Join(";", supports.Select(s => $"{s.FromMm:0}-{s.ToMm:0}"));

        /// <summary>Шаги и длина зоны по норме подставляются в поля (они при этом недоступны для правки).</summary>
        private void ApplyNormZones(BeamSection section)
        {
            var outer = _bars.Where(b => b.Y < section.HeightMm * 0.35 || b.Y > section.HeightMm * 0.65).ToList();
            double d = (outer.Count > 0 ? outer : _bars.ToList()).Select(b => b.DiameterMm).DefaultIfEmpty(20.0).Min();
            var norm = StirrupNorms.Seismic(section.HeightMm, d);

            bool wasReady = _ready;
            _ready = false;
            try
            {
                _denseLength.Text = norm.DenseLengthMm.ToString("0", CultureInfo.InvariantCulture);
                _denseStep.Text = norm.DenseStepMm.ToString("0", CultureInfo.InvariantCulture);
                _mainStep.Text = norm.MainStepMm.ToString("0", CultureInfo.InvariantCulture);
            }
            finally
            {
                _ready = wasReady;
            }
        }

        private BeamGroup CurrentGroup => _group.SelectedItem != null ? SelectedValue<BeamGroup>(_group) : _defaultGroup;

        /// <summary>Вызывается после выбора балок: строит группы и показывает первую.</summary>
        private void ApplyBeams(List<Autodesk.Revit.DB.FamilyInstance> beams)
        {
            _selectedBeams = beams;
            List<BeamGroup> groups = BeamGroup.BuildFromBeams(beams);
            _selectionStrip.SetCount($"Выбрано балок: {beams.Count}, групп: {groups.Count}");
            if (groups.Count == 0)
            {
                _hint.Text = "У выбранных балок не найдена ось (длина). Криволинейные и вертикальные элементы не поддерживаются.";
                return;
            }

            _groups = groups;
            _group.Items.Clear();
            foreach (BeamGroup g in groups) AddItem(_group, g.Title, g);
            _group.SelectedIndex = 0;
        }

        private void CreateBeamDocumentation()
        {
            if (_selectedBeams.Count == 0)
            {
                MessageBox.Show(this, "Сначала выберите балки, содержащие арматуру.", "Документация балок", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            MessageBoxResult answer = MessageBox.Show(this,
                $"Создать 3D-виды, спецификации и листы для {_selectedBeams.Count} выбранных балок?\n"
                + "Для спецификаций к комментариям стержней добавится служебная отметка; существующий текст сохраняется.",
                "Документация балок", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK) return;

            List<Autodesk.Revit.DB.Element> hosts = _selectedBeams.Cast<Autodesk.Revit.DB.Element>().ToList();
            _runner.Run(app =>
            {
                try
                {
                    ReinforcementDocumentationCreator.Result result = ReinforcementDocumentationCreator.Create(
                        app.ActiveUIDocument.Document, hosts, new ReinforcementDocumentationCreator.Options());
                    Autodesk.Revit.UI.TaskDialog.Show("Документация балок", string.Join(Environment.NewLine, result.Messages));
                }
                catch (Exception ex)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("Документация балок", "Не удалось создать документацию: " + ex.Message);
                }
            });
        }

        private void OnGroupChanged()
        {
            if (!_ready || _group.SelectedItem == null) return;

            BeamGroup g = CurrentGroup;
            _width.Text = g.WidthMm > 0.0 ? g.WidthMm.ToString("0", CultureInfo.CurrentCulture) : _width.Text;
            _height.Text = g.HeightMm > 0.0 ? g.HeightMm.ToString("0", CultureInfo.CurrentCulture) : _height.Text;
            _length.Text = g.RepresentativeLengthMm.ToString("0", CultureInfo.CurrentCulture);
            _zoom = 1.0; _panX = 0.0; _panY = 0.0; _elevZoom = 1.0; _elevPan = 0.0;
            _hint.Text = g.WidthMm > 0.0 && g.HeightMm > 0.0 ? "" : "Размеры сечения этой группы в модели не найдены — введите b и h вручную.";
            Recalculate(true);
        }

        private void OnHookModeChanged()
        {
            if (_ready && !SelectedValue<bool>(_hookMode) && _hookManual.Text.Trim().Length == 0 && _hookSpecs.Count > 0)
            {
                // Подставляем текущие замки как основу для ручной правки
                string[] kindNames = { "135", "90", "180" };
                _hookManual.Text = string.Join("\n", _hookSpecs.Select((h, i) =>
                    $"{i + 1};{string.Join(",", h.Corners.Select(c => c + 1))};{kindNames[(int)h.Kind]};{h.LegMm:0}"));
            }
            Recalculate(false);
        }

        private void ApplyEnabledStates()
        {
            bool autoStirrups = SelectedValue<RebarMode>(_stirMode) == RebarMode.Auto;
            var scheme = SelectedValue<StirrupSchemeKind>(_stirScheme);
            var spliceKind = SelectedValue<SpliceKind>(_spliceKind);
            bool hookAuto = SelectedValue<bool>(_hookMode);

            _zones.IsEnabled = !autoStirrups;
            _normZones.IsEnabled = autoStirrups;
            _stirInColumns.IsEnabled = autoStirrups;
            _mainStep.IsEnabled = autoStirrups && _normZones.IsChecked != true;
            _denseStep.IsEnabled = autoStirrups && _normZones.IsChecked != true;
            _denseLength.IsEnabled = autoStirrups && _normZones.IsChecked != true;
            _endOffset.IsEnabled = autoStirrups;
            _stirK.IsEnabled = scheme == StirrupSchemeKind.Windows;
            _loops.IsEnabled = scheme == StirrupSchemeKind.Manual;
            _hooks.IsEnabled = hookAuto;
            _hookKind.IsEnabled = hookAuto;
            _hookLeg.IsEnabled = hookAuto;
            _hookManual.IsEnabled = !hookAuto;
            _lapAuto.IsEnabled = spliceKind == SpliceKind.Lap;
            _lapManual.IsEnabled = spliceKind == SpliceKind.Lap && _lapAuto.IsChecked != true;
            _percent.IsEnabled = spliceKind == SpliceKind.Lap && _lapAuto.IsChecked == true;
            _lapTension.IsEnabled = spliceKind == SpliceKind.Lap && _lapAuto.IsChecked == true;
            _autoStagger.IsEnabled = spliceKind != SpliceKind.None;
            _stagger.IsEnabled = spliceKind != SpliceKind.None && _autoStagger.IsChecked != true;
            _stock.IsEnabled = spliceKind != SpliceKind.None;
            _coupler.IsEnabled = spliceKind == SpliceKind.Mechanical;
            _gap.IsEnabled = spliceKind == SpliceKind.Butt;

            bool autoBars = SelectedValue<RebarMode>(_longMode) == RebarMode.Auto;
            bool layoutFieldsEnabled = autoBars || !_customized;
            foreach (TextBox box in new[] { _countAcross, _countHeight, _tierBottom, _tierTop, _tierGap }) box.IsEnabled = layoutFieldsEnabled;
        }

        /// <summary>
        /// Расчёт идёт этапами, и схема сечения перерисовывается при любых ошибках в следующих этапах:
        /// ошибка в хомутах, замках или стыках не мешает видеть добавленные и выбранные стержни.
        /// </summary>
        private void Recalculate(bool reset)
        {
            if (!_ready) return;
            try
            {
                RecalculateCore(reset);
            }
            catch (Exception ex)
            {
                // любая непредвиденная ошибка показывается в окне и не должна доходить до Revit
                _summary.Foreground = Brushes.Firebrick;
                _summary.Text = "Ошибка расчёта: " + ex.Message;
            }
        }

        private void RecalculateCore(bool reset)
        {
            if (!_ready) return;

            var problems = new List<string>();
            BeamSection section;
            double length, endCover, stirrupD;

            // ---- этап 1: сечение и продольные стержни
            try
            {
                ApplyEnabledStates();
                stirrupD = Number(_stirD, "Диаметр хомута");
                section = new BeamSection
                {
                    WidthMm = Number(_width, "Ширина b"),
                    HeightMm = Number(_height, "Высота h"),
                    CoverTopMm = Number(_coverTop, "Защитный слой сверху"),
                    CoverBottomMm = Number(_coverBottom, "Защитный слой снизу"),
                    CoverSideMm = Number(_coverSide, "Защитный слой по бокам"),
                    StirrupDiameterMm = stirrupD,
                    CoverMeasuredToStirrup = SelectedValue<bool>(_coverTo)
                };
                length = Number(_length, "Длина");
                endCover = Number(_coverEnd, "Защитный слой с торцов");
                RebuildBars(section, reset);
                _section = section;
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                _summary.Foreground = Brushes.Firebrick;
                _summary.Text = ex.Message;
                RedrawSection();
                return;
            }

            var norm = SelectedValue<CalculationStandard>(_norm);
            var display = SelectedValue<QuantityDisplay>(_quantity);
            bool autoStirrups = SelectedValue<RebarMode>(_stirMode) == RebarMode.Auto;
            bool autoBars = SelectedValue<RebarMode>(_longMode) == RebarMode.Auto;
            var scheme = SelectedValue<StirrupSchemeKind>(_stirScheme);
            var spliceKind = SelectedValue<SpliceKind>(_spliceKind);

            SectionEvaluation evaluation = SectionLayoutCalculator.Evaluate(section, _bars);

            // ---- этап 2: хомуты в сечении и замки
            var loops = new List<StirrupLoop>();
            try
            {
                IReadOnlyList<ManualLoopSpec>? manual = scheme == StirrupSchemeKind.Manual ? StirrupSchemeBuilder.ParseManual(_loops.Text) : null;
                loops = StirrupSchemeBuilder.Build(section, _bars, scheme, Integer(_stirK, "K"), manual);
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                problems.Add("Хомуты в сечении: " + ex.Message);
                try { loops = StirrupSchemeBuilder.Build(section, _bars, StirrupSchemeKind.SingleOuter, 3, null); }
                catch (Exception ex2) when (IsInputError(ex2)) { loops = new List<StirrupLoop>(); }
            }
            _loopsCache = loops;

            try
            {
                if (SelectedValue<bool>(_hookMode))
                    _hookSpecs = StirrupHooks.BuildAuto(loops.Count, SelectedValue<HookPattern>(_hooks), SelectedValue<HookKind>(_hookKind), OptionalNumber(_hookLeg, "Длина полки"), stirrupD);
                else
                    _hookSpecs = StirrupHooks.ParseManual(_hookManual.Text, loops.Count, stirrupD);
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                problems.Add(ex.Message);
                _hookSpecs = StirrupHooks.BuildAuto(loops.Count, HookPattern.SameCorner, HookKind.Hook135, null, stirrupD);
            }

            DrawSection(section);
            UpdateSelectionUi(section);

            // ---- этап 3: хомуты по длине
            var zones = new List<StirrupZone>();
            StirrupLayoutResult stirrups = new StirrupLayoutResult();
            try
            {
                if (autoStirrups && _normZones.IsChecked == true) ApplyNormZones(section);
                zones = autoStirrups
                    ? AutoZones(length, RepresentativeSupports())
                    : ParseZones(_zones.Text);
                stirrups = StirrupLayoutCalculator.Place(length, zones);
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                problems.Add("Хомуты по длине: " + ex.Message);
            }
            _lastLength = length;
            _lastPositions = stirrups.PositionsMm;
            _lastZones = zones;
            DrawElevation();

            // ---- этап 4: соединение, количество материала по группе
            var sb = new StringBuilder();
            _exportLines = new List<QuantityLine>();
            _exportNotes = new List<string>();
            _planFactory = null;
            _planDiameters = new List<double>();
            var lapResults = new Dictionary<double, SpliceResult>();
            try
            {
                var concrete = SelectedValue<ConcreteClass>(_concreteClass);
                var rebar = SelectedValue<RebarClass>(_rebarClass);
                double concreteStrength = norm == CalculationStandard.Russian_SP63 ? concrete.RbtMpa
                    : norm == CalculationStandard.Global_ACI || norm == CalculationStandard.Global_Eurocode ? concrete.FckMpa : concrete.RbMpa;
                double percent = Number(_percent, "Доля стыков");
                double manualLap = Number(_lapManual, "Длина нахлёста");
                bool isTension = SelectedValue<bool>(_lapTension);

                var spliceOptions = new SpliceOptions
                {
                    Kind = spliceKind,
                    StockLengthMm = Number(_stock, "Длина стержня"),
                    LapLengthMm = manualLap,
                    AutoStagger = _autoStagger.IsChecked == true,
                    StaggerMm = Number(_stagger, "Разбежка"),
                    CouplerLengthMm = Number(_coupler, "Длина муфты"),
                    GapMm = Number(_gap, "Зазор встык"),
                    LapLengthResolver = _lapAuto.IsChecked == true
                        ? (Func<double, double>)(d =>
                        {
                            AciSpliceParameters? aciParameters = norm == CalculationStandard.Global_ACI && isTension
                                ? new AciSpliceParameters
                                {
                                    CoverDimensionMm = Number(_aciCb, "ACI cb"),
                                    ConfinementIndexMm = Number(_aciKtr, "ACI Ktr"),
                                    AsProvidedToRequiredRatio = Number(_aciAsRatio, "As,provided / As,required"),
                                    EpoxyCondition = SelectedValue<AciEpoxyCondition>(_aciCoating),
                                    IsTopBar = _aciTopBar.IsChecked == true,
                                    IsLightweightConcrete = _aciLightweight.IsChecked == true
                                }
                                : null;
                            SpliceResult result = _lapCalculator.Calculate(norm, d, concreteStrength, rebar.RsMpa, percent, isTension, true, rebar.Eta1, rebar.IsPlain,
                                SelectedValue<AciCodeEdition>(_aciEdition), aciParameters);
                            lapResults[d] = result;
                            return result.LapSpliceLengthMm;
                        })
                        : null
                };

                List<QuantityLine> LinesFor(double len, IReadOnlyList<SupportZone>? supports = null)
                {
                    List<StirrupZone> z = autoStirrups
                        ? AutoZones(len, supports)
                        : ParseZones(_zones.Text);
                    StirrupLayoutResult st = StirrupLayoutCalculator.Place(len, z);

                    List<QuantityLine> result = QuantityCalculator.LongitudinalSpliced(_bars, len, endCover, spliceOptions);
                    for (int i = 0; i < loops.Count; i++)
                    {
                        double hook = i < _hookSpecs.Count ? _hookSpecs[i].AllowanceMm : 0.0;
                        result.Add(new QuantityLine
                        {
                            Name = loops.Count > 1 ? $"Хомут, петля {i + 1}" : "Хомуты",
                            DiameterMm = stirrupD,
                            Count = st.PositionsMm.Count,
                            LengthEachMm = loops[i].PerimeterMm + hook
                        });
                    }
                    return result;
                }

                // План создания арматуры в модели: значения читаются сейчас, а длина подставляется для каждой балки отдельно
                List<SectionBar> planBars = _bars.Select(b => new SectionBar { X = b.X, Y = b.Y, DiameterMm = b.DiameterMm }).ToList();
                List<HookSpec> planHooks = _hookSpecs.ToList();
                _planDiameters = planBars.Select(b => b.DiameterMm).Append(stirrupD).ToList();
                double planEndOffset = autoStirrups ? Number(_endOffset, "Отступ от торца") : 0.0;
                double planMainStep = autoStirrups ? Number(_mainStep, "Основной шаг") : 0.0;
                double planDenseStep = autoStirrups ? Number(_denseStep, "Шаг сгущения") : 0.0;
                double planDenseLength = autoStirrups ? Number(_denseLength, "Длина сгущения") : 0.0;
                string planZonesText = _zones.Text;
                List<StirrupLoop> planLoops = loops.ToList();
                bool planInColumns = _stirInColumns.IsChecked == true;
                _planFactory = (len, extStart, extEnd, supports, bend) =>
                {
                    List<StirrupZone> z = autoStirrups
                        ? StirrupLayoutCalculator.BuildSupportZones(len, planEndOffset, planMainStep, planDenseStep, planDenseLength, supports, planInColumns)
                        : ParseZones(planZonesText);
                    StirrupLayoutResult st = StirrupLayoutCalculator.Place(len, z);
                    return BeamRebarPlanner.Build(section, planBars, planLoops, planHooks, st.PositionsMm, len, endCover, spliceOptions, extStart, extEnd, bend, supports);
                };

                List<QuantityLine> perBeam = LinesFor(length, RepresentativeSupports());
                _exportLines = perBeam;
                _exportTitle = $"Армирование балки {section.WidthMm:0}×{section.HeightMm:0} мм, длина {length:0} мм";
                _exportNotes = new List<string>();

                sb.AppendLine($"Продольных: {evaluation.BarCount} шт., As = {evaluation.BarsAreaMm2:0} мм², армирование {evaluation.ReinforcementPercent:0.00} %");
                sb.AppendLine($"На одну балку (длина {length:0} мм):");
                foreach (QuantityLine line in perBeam) sb.AppendLine("   " + line.Format(display));
                sb.AppendLine($"Хомутов по длине: {stirrups.PositionsMm.Count} позиций × {loops.Count} в сечении");
                foreach (StirrupZone z in zones.Take(6))
                {
                    int inZone = stirrups.PositionsMm.Count(p => p >= z.StartMm - 0.5 && p <= z.EndMm + 0.5);
                    sb.AppendLine($"   зона {z.StartMm:0}–{z.EndMm:0} мм: шаг {z.StepMm:0}, хомутов {inZone}");
                }
                for (int i = 0; i < _hookSpecs.Count; i++)
                    sb.AppendLine($"Замок хомута (петля {i + 1}): {_hookSpecs[i].Describe()}");

                if (spliceKind == SpliceKind.Lap)
                {
                    if (_lapAuto.IsChecked == true)
                        foreach (var pair in lapResults.OrderByDescending(p => p.Key))
                            sb.AppendLine($"Нахлёст ⌀{pair.Key:0.#}: {pair.Value.LapSpliceLengthMm:0} мм ({pair.Value.LapSpliceLengthMm / pair.Key:0}⌀)");
                    else
                        sb.AppendLine($"Нахлёст (вручную): {manualLap:0} мм");
                }

                string? jogLine = JogSummary();
                if (jogLine != null)
                {
                    sb.AppendLine(jogLine);
                    _exportNotes.Add(jogLine);
                }

                BeamGroup group = CurrentGroup;
                _groupInfo.Text = $"балок: {group.Count}, суммарная длина {group.TotalLengthMm / 1000.0:0.#} м";
                double perBeamMass = perBeam.Sum(l => l.MassKg);

                if (group.Count > 1)
                {
                    var all = new List<QuantityLine>();
                    var beamKeys = group.LengthsMm.Select((l, i) => (Length: Math.Round(l / 10.0) * 10.0, Supports: i < group.Supports.Count ? group.Supports[i] : null, Key: SupportsKey(i < group.Supports.Count ? group.Supports[i] : null)));
                    foreach (var byLength in beamKeys.GroupBy(b => (b.Length, b.Key)))
                    {
                        try
                        {
                            foreach (QuantityLine line in LinesFor(byLength.Key.Length, byLength.First().Supports))
                            {
                                line.Count *= byLength.Count();
                                all.Add(line);
                            }
                        }
                        catch (Exception ex) when (IsInputError(ex))
                        {
                            problems.Add($"Балки длиной {byLength.Key.Length:0} мм ({byLength.Count()} шт.): {ex.Message}");
                        }
                    }

                    List<QuantityLine> totals = JointCalculator.Aggregate(all);
                    _exportLines = totals;
                    _exportTitle = $"Армирование группы: {group.Count} балок {section.WidthMm:0}×{section.HeightMm:0} мм";
                    sb.AppendLine($"Всего по группе ({group.Count} балок):");
                    foreach (QuantityLine line in totals) sb.AppendLine("   " + line.Format(display));
                    sb.AppendLine($"Масса группы ≈ {totals.Sum(l => l.MassKg):0.#} кг (на одну балку ≈ {perBeamMass:0.#} кг). Хомуты — с прямыми участками замков, без припуска на изгиб; анкеровка и выпуски не учтены.");
                }
                else
                {
                    sb.AppendLine($"Всего ≈ {perBeamMass:0.#} кг (хомуты — с прямыми участками замков, без припуска на изгиб; анкеровка и выпуски не учтены)");
                }
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                problems.Add("Количество материала: " + ex.Message);
            }

            foreach (string w in evaluation.Warnings) sb.AppendLine("⚠ " + w);
            foreach (string w in stirrups.Warnings) sb.AppendLine("⚠ " + w);
            if (norm == CalculationStandard.Uzbek_SHNK)
                foreach (string w in ShnkChecks.CheckBeamCover(section, _bars)) sb.AppendLine("⚠ " + w);
            foreach (SpliceResult result in lapResults.Values)
                foreach (string w in result.Warnings.Distinct()) sb.AppendLine($"⚠ ⌀{result.BarDiameterMm:0.#}: {w}");

            var text = new StringBuilder();
            foreach (string problem in problems) text.AppendLine("⛔ " + problem);
            text.Append(sb);

            if (problems.Count > 0) _summary.Foreground = Brushes.Firebrick;
            else _summary.SetResourceReference(TextBlock.ForegroundProperty, "PluginTextBrush");
            _summary.Text = text.ToString().TrimEnd();

            SpliceResult? any = lapResults.Values.FirstOrDefault();
            _normNote.Text = any != null ? any.Note : (norm == CalculationStandard.Uzbek_KMK ? "КМК 2.03.01-96: текст нормы не предоставлен." : "");
            _normNote.Foreground = (any == null || any.IsVerified) ? Brushes.Gray : Brushes.DarkOrange;

            if (_hint.Text.Length == 0 || _hint.Text.StartsWith("Режим") || _hint.Text.StartsWith("«Выбрать»"))
                _hint.Text = autoBars
                    ? "Режим «Авто»: стержни пересчитываются при любом изменении."
                    : "«Выбрать»: клик по стержню. «Добавить»: клик по пустому месту (с привязкой). «Удалить»: клик по стержню.";
        }

        /// <summary>
        /// Замок хомута по эталону: у угла, где хомут замыкается, два коротких штриха (концы хомута, отогнутые внутрь) —
        /// один от верхней/нижней стороны у края углового стержня, второй от боковой стороны рядом со стержнем.
        /// 135°: оба штриха по диагонали внутрь; 90°: перпендикулярно сторонам; 180°: вдоль сторон.
        /// Длина штриха равна диаметру углового стержня на схеме (масштабируется вместе с ней), линия 2 px.
        /// Показывается замок хомута, выбранного в списке «Показать на схеме замок».
        /// </summary>
        private void DrawHooks(double stirrupDiameter)
        {
            int preview = _hookPreview.SelectedItem != null ? SelectedValue<int>(_hookPreview) : 0;
            double diag = Math.Sqrt(2.0);

            for (int i = 0; i < _loopsCache.Count && i < _hookSpecs.Count; i++)
            {
                StirrupLoop loop = _loopsCache[i];
                HookSpec spec = _hookSpecs[i];

                double left = _originX + loop.Left * _scale, right = _originX + loop.Right * _scale;
                double top = _originY - loop.Top * _scale, bottom = _originY - loop.Bottom * _scale;
                var corners = new[] { new Point(left, top), new Point(right, top), new Point(right, bottom), new Point(left, bottom) };
                var cornersMm = new[] { (X: loop.Left, Y: loop.Top), (X: loop.Right, Y: loop.Top), (X: loop.Right, Y: loop.Bottom), (X: loop.Left, Y: loop.Bottom) };
                double cx = (left + right) / 2.0, cy = (top + bottom) / 2.0;

                int index = spec.CornerFor(preview);
                Point c = corners[index];
                double ix = c.X < cx ? 1.0 : -1.0;      // внутрь по X (экранные координаты)
                double iy = c.Y < cy ? 1.0 : -1.0;      // внутрь по Y (вниз — плюс)

                // угловой стержень — ближайший к углу хомута; его диаметр задаёт размеры замка
                var cornerMm = cornersMm[index];
                SectionBar? cornerBar = _bars.OrderBy(b => (b.X - cornerMm.X) * (b.X - cornerMm.X) + (b.Y - cornerMm.Y) * (b.Y - cornerMm.Y)).FirstOrDefault();
                double barPx = Math.Max(6.0, (cornerBar != null ? cornerBar.DiameterMm : 0.0) * _scale);
                double offset = barPx + stirrupDiameter * _scale / 2.0;     // от угла до дальнего края углового стержня
                double length = barPx;

                Point a0 = new Point(c.X + ix * offset, c.Y);   // на горизонтальной стороне
                Point b0 = new Point(c.X, c.Y + iy * offset);   // на вертикальной стороне

                Vector2 aDir, bDir;
                if (spec.Kind == HookKind.Hook135)
                {
                    aDir = new Vector2(ix / diag, iy / diag);
                    bDir = new Vector2(ix / diag, iy / diag);
                }
                else if (spec.Kind == HookKind.Hook90)
                {
                    aDir = new Vector2(0.0, iy);
                    bDir = new Vector2(ix, 0.0);
                }
                else
                {
                    a0 = new Point(a0.X, a0.Y + iy * 2.0);
                    b0 = new Point(b0.X + ix * 2.0, b0.Y);
                    aDir = new Vector2(ix, 0.0);
                    bDir = new Vector2(0.0, iy);
                }

                AddTick(a0, aDir, length);
                AddTick(b0, bDir, length);
            }
        }

        private readonly struct Vector2
        {
            public readonly double X;
            public readonly double Y;
            public Vector2(double x, double y) { X = x; Y = y; }
        }

        private void AddTick(Point start, Vector2 direction, double length)
        {
            _sectionCanvas.Children.Add(new Line
            {
                X1 = start.X,
                Y1 = start.Y,
                X2 = start.X + direction.X * length,
                Y2 = start.Y + direction.Y * length,
                Stroke = Brushes.OrangeRed,
                StrokeThickness = 2.0
            });
        }

        // ---------- масштаб схемы и профиля

        private void RedrawSection()
        {
            if (_section == null) return;
            DrawSection(_section);
        }

        private void ZoomSection(Point at, double factor)
        {
            if (_section == null) return;

            double newZoom = Math.Max(MinZoom, Math.Min(MaxZoom, _zoom * factor));
            double xMm = (at.X - _originX) / _scale;
            double yMm = (_originY - at.Y) / _scale;

            // точка под курсором остаётся на месте
            double newScale = _baseScale * newZoom;
            double originX0 = (SectionCanvasWidth - _section.WidthMm * newScale) / 2.0;
            double originY0 = (SectionCanvasHeight + _section.HeightMm * newScale) / 2.0;
            _panX = at.X - originX0 - xMm * newScale;
            _panY = at.Y - originY0 + yMm * newScale;
            _zoom = newZoom;

            RedrawSection();
        }

        private void ZoomElevation(Point at, double factor)
        {
            if (_lastLength <= 0.0) return;

            const double pad = 8.0;
            double baseScale = (ElevationCanvasWidth - 2 * pad) / _lastLength;
            double oldScale = baseScale * _elevZoom;
            double positionMm = (at.X - pad - _elevPan) / oldScale;

            _elevZoom = Math.Max(1.0, Math.Min(400.0, _elevZoom * factor));
            double newScale = baseScale * _elevZoom;
            _elevPan = at.X - pad - positionMm * newScale;
            if (_elevZoom <= 1.0) _elevPan = 0.0;

            DrawElevation();
        }

        // ---------- выбор и правка стержней

        private SectionBar? FindBar(double xMm, double yMm)
        {
            SectionBar? hit = null;
            double hitDistance = double.MaxValue;
            foreach (SectionBar bar in _bars)
            {
                double d = Math.Sqrt((bar.X - xMm) * (bar.X - xMm) + (bar.Y - yMm) * (bar.Y - yMm));
                if (d <= Math.Max(bar.DiameterMm / 2.0, 8.0 / _scale) && d < hitDistance) { hit = bar; hitDistance = d; }
            }
            return hit;
        }

        private void OnSectionClick(Point click)
        {
            if (_section == null || !EditingAllowed()) return;

            double xMm = (click.X - _originX) / _scale;
            double yMm = (_originY - click.Y) / _scale;
            if (xMm < 0.0 || xMm > _section.WidthMm || yMm < 0.0 || yMm > _section.HeightMm) return;

            SectionBar? hit = FindBar(xMm, yMm);

            try
            {
                switch (SelectedValue<Tool>(_tool))
                {
                    case Tool.Select:
                        if (hit == null)
                        {
                            if (_multi.IsChecked != true) _selected.Clear();
                        }
                        else if (_multi.IsChecked == true)
                        {
                            if (!_selected.Remove(hit)) _selected.Add(hit);
                        }
                        else
                        {
                            _selected.Clear();
                            _selected.Add(hit);
                        }
                        break;

                    case Tool.Delete:
                        if (hit == null) return;
                        _bars.Remove(hit);
                        _selected.Remove(hit);
                        _customized = true;
                        break;

                    case Tool.Add:
                        if (hit != null) return;
                        double diameter = yMm >= _section.HeightMm / 2.0 ? Number(_topD, "Диаметр верх") : Number(_bottomD, "Диаметр низ");
                        var snapped = BarEditing.Snap(_section, xMm, yMm, diameter, CurrentSnap(), _bars, 5.0, 25.0 / Math.Max(1.0, _zoom));
                        var added = new SectionBar { X = snapped.X, Y = snapped.Y, DiameterMm = diameter };
                        _bars.Add(added);
                        _selected.Clear();
                        _selected.Add(added);
                        _customized = true;
                        break;
                }
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException)
            {
                _info.Foreground = Brushes.Firebrick;
                _info.Text = ex.Message;
                return;
            }

            RedrawSection();
            Recalculate(false);
        }

        private void AlignSelected(AlignMode mode)
        {
            if (_section == null || !EditingAllowed()) return;
            try
            {
                BarEditing.Align(_section, _selected, mode);
                _customized = true;
            }
            catch (ArgumentException ex)
            {
                _info.Foreground = Brushes.Firebrick;
                _info.Text = ex.Message;
                return;
            }
            Recalculate(false);
        }

        private void DeleteSelected()
        {
            if (!EditingAllowed()) return;
            foreach (SectionBar bar in _selected.ToList()) _bars.Remove(bar);
            _selected.Clear();
            _customized = true;
            Recalculate(false);
        }

        /// <summary>Применяет введённые X, Y, ⌀ к одному выбранному стержню, а при нескольких — только диаметр.</summary>
        private void ApplyEditedValues()
        {
            if (_selected.Count == 0 || !EditingAllowed()) return;
            try
            {
                double diameter = Number(_editD, "⌀");
                if (diameter <= 0.0) throw new FormatException("Диаметр должен быть больше 0.");

                if (_selected.Count == 1)
                {
                    _selected[0].X = Number(_editX, "X");
                    _selected[0].Y = Number(_editY, "Y");
                }
                foreach (SectionBar bar in _selected) bar.DiameterMm = diameter;
                _customized = true;
            }
            catch (FormatException ex)
            {
                _info.Foreground = Brushes.Firebrick;
                _info.Text = ex.Message;
                return;
            }
            Recalculate(false);
        }

        private void UpdateSelectionUi(BeamSection section)
        {
            bool any = _selected.Count > 0;
            foreach (Button b in _selectionButtons) b.IsEnabled = any;
            _info.SetResourceReference(TextBlock.ForegroundProperty, "PluginTextBrush");

            if (_selected.Count == 0)
            {
                _info.Text = "Стержни не выбраны.";
                return;
            }

            if (_selected.Count > 1)
            {
                _info.Text = $"Выбрано стержней: {_selected.Count}. Выравнивание — по первому выбранному. В поле ⌀ можно задать диаметр сразу всем.";
                _editD.Text = _selected[0].DiameterMm.ToString("0.#", CultureInfo.CurrentCulture);
                return;
            }

            int index = _bars.IndexOf(_selected[0]);
            BarInfo bi = BarEditing.Describe(section, _bars, index);
            _editX.Text = bi.X.ToString("0.#", CultureInfo.CurrentCulture);
            _editY.Text = bi.Y.ToString("0.#", CultureInfo.CurrentCulture);
            _editD.Text = bi.DiameterMm.ToString("0.#", CultureInfo.CurrentCulture);

            string nearest = bi.NearestClearMm.HasValue ? $", ближайший №{bi.NearestNumber}: зазор {bi.NearestClearMm.Value:0} мм" : "";
            _info.Text = $"№{bi.Number}: ⌀{bi.DiameterMm:0.#}, A = {bi.AreaMm2:0} мм². До граней (до поверхности): слева {bi.ToLeftMm:0}, справа {bi.ToRightMm:0}, сверху {bi.ToTopMm:0}, снизу {bi.ToBottomMm:0} мм{nearest}.";
        }

        // ---------- рисование

        private void AddLabel(Canvas canvas, string text, double left, double top, Brush color)
        {
            var label = new TextBlock { Text = text, FontSize = 10, Foreground = color };
            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, top);
            canvas.Children.Add(label);
        }

        /// <summary>Схема сечения в стиле эталона: тёмный фон, контур бетона, белые стержни, тонкие оранжевые хомуты со скруглёнными углами.</summary>
        private void DrawSection(BeamSection s)
        {
            _sectionCanvas.Children.Clear();
            const double pad = 34.0;
            _baseScale = Math.Min((SectionCanvasWidth - 2 * pad) / s.WidthMm, (SectionCanvasHeight - 2 * pad) / s.HeightMm);
            _scale = _baseScale * _zoom;
            double drawW = s.WidthMm * _scale, drawH = s.HeightMm * _scale;
            _originX = (SectionCanvasWidth - drawW) / 2.0 + _panX;
            _originY = (SectionCanvasHeight + drawH) / 2.0 + _panY;   // y холста нижней грани

            var outline = new Rectangle { Width = drawW, Height = drawH, Stroke = Brushes.LightGray, StrokeThickness = 1.2 };
            Canvas.SetLeft(outline, _originX);
            Canvas.SetTop(outline, _originY - drawH);
            _sectionCanvas.Children.Add(outline);

            // размеры сечения красным, как на эталоне
            AddLabel(_sectionCanvas, $"{s.WidthMm:0}", _originX + drawW / 2.0 - 10, _originY - drawH - 20, Brushes.Red);
            AddLabel(_sectionCanvas, $"{s.HeightMm:0}", _originX - 32, _originY - drawH / 2.0 - 7, Brushes.Red);

            // хомуты схематично: линия 2 px при любом масштабе, радиус гиба условно 2,5⌀
            double d = s.StirrupDiameterMm;
            foreach (StirrupLoop loop in _loopsCache)
            {
                double lw = loop.WidthMm * _scale, lh = loop.HeightMm * _scale;
                if (lw <= 2 || lh <= 2) continue;

                double radius = Math.Min(2.5 * d * _scale, Math.Min(lw, lh) / 2.0);
                var stirrup = new Rectangle { Width = lw, Height = lh, Stroke = Brushes.OrangeRed, StrokeThickness = 2.0, RadiusX = radius, RadiusY = radius };
                Canvas.SetLeft(stirrup, _originX + loop.Left * _scale);
                Canvas.SetTop(stirrup, _originY - loop.Top * _scale);
                _sectionCanvas.Children.Add(stirrup);
            }

            DrawHooks(d);

            foreach (SectionBar bar in _bars)
            {
                bool selected = _selected.Contains(bar);
                double dia = Math.Max(6.0, bar.DiameterMm * _scale);
                var dot = new Ellipse
                {
                    Width = dia,
                    Height = dia,
                    Fill = selected ? Brushes.DarkOrange : Brushes.White,
                    Stroke = selected ? Brushes.White : Brushes.Black,
                    StrokeThickness = selected ? 1.5 : 0.6
                };
                Canvas.SetLeft(dot, _originX + bar.X * _scale - dia / 2.0);
                Canvas.SetTop(dot, _originY - bar.Y * _scale - dia / 2.0);
                _sectionCanvas.Children.Add(dot);
            }

            foreach (SectionBar bar in _selected)
                AddLabel(_sectionCanvas, "№" + (_bars.IndexOf(bar) + 1), _originX + bar.X * _scale + 8, _originY - bar.Y * _scale - 16, Brushes.DarkOrange);

            if (_selected.Count == 1)
            {
                SectionBar bar = _selected[0];
                double cx = _originX + bar.X * _scale, cy = _originY - bar.Y * _scale, r = bar.DiameterMm / 2.0;
                double left = _originX, right = _originX + drawW, top = _originY - drawH, bottom = _originY;

                _sectionCanvas.Children.Add(new Line { X1 = left, Y1 = cy, X2 = cx - r * _scale, Y2 = cy, Stroke = Brushes.DarkOrange, StrokeThickness = 1.0 });
                _sectionCanvas.Children.Add(new Line { X1 = cx + r * _scale, Y1 = cy, X2 = right, Y2 = cy, Stroke = Brushes.DarkOrange, StrokeThickness = 1.0 });
                _sectionCanvas.Children.Add(new Line { X1 = cx, Y1 = top, X2 = cx, Y2 = cy - r * _scale, Stroke = Brushes.DarkOrange, StrokeThickness = 1.0 });
                _sectionCanvas.Children.Add(new Line { X1 = cx, Y1 = cy + r * _scale, X2 = cx, Y2 = bottom, Stroke = Brushes.DarkOrange, StrokeThickness = 1.0 });

                AddLabel(_sectionCanvas, $"{bar.X - r:0}", (left + cx - r * _scale) / 2.0 - 8, cy - 14, Brushes.DarkOrange);
                AddLabel(_sectionCanvas, $"{s.WidthMm - bar.X - r:0}", (right + cx + r * _scale) / 2.0 - 8, cy - 14, Brushes.DarkOrange);
                AddLabel(_sectionCanvas, $"{s.HeightMm - bar.Y - r:0}", cx + 3, (top + cy - r * _scale) / 2.0 - 6, Brushes.DarkOrange);
                AddLabel(_sectionCanvas, $"{bar.Y - r:0}", cx + 3, (bottom + cy + r * _scale) / 2.0 - 6, Brushes.DarkOrange);
            }
        }

        /// <summary>
        /// Профиль балки: хомуты, зоны (красная полоса — самый частый шаг, синяя — остальные) и подписи шага.
        /// Колесо мыши приближает, правая кнопка сдвигает — при увеличении видно каждый хомут.
        /// </summary>
        private void DrawElevation()
        {
            _elevationCanvas.Children.Clear();
            if (_lastLength <= 0.0) return;

            const double pad = 8.0;
            double baseScale = (ElevationCanvasWidth - 2 * pad) / _lastLength;
            double scale = baseScale * _elevZoom;
            double X(double mm) => Math.Floor(pad + _elevPan + mm * scale) + 0.5;   // целые пиксели: ровные промежутки
            double top = 8.0, bottom = ElevationCanvasHeight - 26.0;

            var body = new Rectangle { Width = Math.Max(1.0, _lastLength * scale), Height = bottom - top, Fill = Brushes.LightGray, Stroke = Brushes.DimGray, StrokeThickness = 1.0 };
            Canvas.SetLeft(body, pad + _elevPan);
            Canvas.SetTop(body, top);
            _elevationCanvas.Children.Add(body);

            foreach (double p in _lastPositions)
            {
                double x = X(p);
                if (x < -2 || x > ElevationCanvasWidth + 2) continue;
                _elevationCanvas.Children.Add(new Line { X1 = x, Y1 = top + 3, X2 = x, Y2 = bottom - 3, Stroke = Brushes.Firebrick, StrokeThickness = 1.0 });
            }

            _elevationCanvas.Children.Add(new Line { X1 = pad + _elevPan, Y1 = top + 7, X2 = pad + _elevPan + _lastLength * scale, Y2 = top + 7, Stroke = Brushes.SteelBlue, StrokeThickness = 2.0 });
            _elevationCanvas.Children.Add(new Line { X1 = pad + _elevPan, Y1 = bottom - 7, X2 = pad + _elevPan + _lastLength * scale, Y2 = bottom - 7, Stroke = Brushes.SteelBlue, StrokeThickness = 2.0 });

            // полосы зон под профилем
            double minStep = _lastZones.Count == 0 ? 0.0 : _lastZones.Min(z => z.StepMm);
            foreach (StirrupZone z in _lastZones)
            {
                double x1 = pad + _elevPan + z.StartMm * scale, x2 = pad + _elevPan + z.EndMm * scale;
                double width = Math.Max(1.0, x2 - x1);
                var band = new Rectangle { Width = width, Height = 6, Fill = z.StepMm <= minStep + 0.5 ? Brushes.Firebrick : Brushes.SteelBlue };
                Canvas.SetLeft(band, x1);
                Canvas.SetTop(band, bottom + 3);
                _elevationCanvas.Children.Add(band);

                if (width > 80.0)
                    AddLabel(_elevationCanvas, $"шаг {z.StepMm:0}", Math.Max(2.0, x1 + 3), bottom + 10, Brushes.Black);
            }
        }
    }
}
