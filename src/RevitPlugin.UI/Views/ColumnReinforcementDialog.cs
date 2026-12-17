using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using FamilyInstance = Autodesk.Revit.DB.FamilyInstance;
using RevitPlugin.Contracts;
using RevitPlugin.RebarLapSplice.Core;
using RevitPlugin.BeamReinforcement.Core;
using RevitPlugin.UI.Geometry;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    /// <summary>Выбор колонн в Revit: прячет окно, запускает родной выбор, возвращает окно.</summary>
    public sealed class ColumnSelector
    {
        private readonly RevitActionRunner _runner;
        private readonly Window _window;
        private readonly string _title;
        private readonly Action<List<FamilyInstance>> _onSelected;

        public ColumnSelector(RevitActionRunner runner, Window window, string title, Action<List<FamilyInstance>> onSelected)
        {
            _runner = runner;
            _window = window;
            _title = title;
            _onSelected = onSelected;
        }

        public void Select(PickSource source)
        {
            _window.Hide();
            _runner.Run(app =>
            {
                List<FamilyInstance>? columns = null;
                try
                {
                    while (true)
                    {
                        try { columns = ColumnPicker.Pick(app.ActiveUIDocument, source); break; }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                        {
                            if (ElementPicker.ConfirmCancel(_title)) break;
                        }
                    }
                }
                finally
                {
                    _window.Show();
                    _window.Activate();
                }
                if (columns != null) _onSelected(columns);
            });
        }
    }

    /// <summary>Армирование прямоугольных колонн: продольные стержни по периметру и хомуты с зонами сгущения; создание в модели.</summary>
    public class ColumnReinforcementDialog : Window
    {
        private readonly RevitActionRunner _runner;
        private readonly ColumnSelector _selector;
        private readonly SelectionStrip _strip;
        private readonly ProfileBar _profiles;

        private readonly TextBox _cover = new TextBox { Text = "30" };
        private readonly TextBox _barD = new TextBox { Text = "20" };
        private readonly TextBox _countW = new TextBox { Text = "3" };
        private readonly TextBox _countD = new TextBox { Text = "3" };
        private readonly TextBox _bottom = new TextBox { Text = "30" };
        private readonly ComboBox _topMode = new ComboBox();
        private readonly ComboBox _norm2 = new ComboBox();
        private readonly ComboBox _eurocodeGeneration = new ComboBox();
        private readonly ComboBox _aciEdition = new ComboBox();
        private readonly ComboBox _seismicity = new ComboBox();
        private readonly ComboBox _frameSystem = new ComboBox();
        private readonly ComboBox _eurocodeDuctility = new ComboBox();
        private readonly ComboBox _aciCategory = new ComboBox();
        private FrameworkElement _eurocodeGenerationRow = new Grid();
        private FrameworkElement _eurocodeDuctilityRow = new Grid();
        private FrameworkElement _aciCategoryRow = new Grid();
        private FrameworkElement _aciEditionRow = new Grid();
        private readonly ComboBox _concrete = new ComboBox();
        private readonly ComboBox _rebar = new ComboBox();
        private readonly TextBox _lapMm = new TextBox { Text = "" };
        private readonly TextBlock _lapHint = new TextBlock { Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
        private readonly LapSpliceCalculator _lapCalculator = new LapSpliceCalculator();
        private bool _refilling;
        private readonly CheckBox _fromFoundation = new CheckBox { Content = "Начинать с выпусков из фундамента (анкеровка в фундамент и выпуск над ним)", IsChecked = true };
        private readonly ComboBox _foundation = new ComboBox();
        private readonly TextBox _foundThickness = new TextBox { Text = "0" };
        private readonly TextBox _foundCover = new TextBox { Text = "50" };
        private readonly TextBox _legFactor = new TextBox { Text = "10" };
        private readonly TextBox _tieD = new TextBox { Text = "8" };
        private readonly CheckBox _norm = new CheckBox { Content = "Автоматические базовые зоны сгущения (вне узлов ригель–колонна)", IsChecked = true };
        private readonly CheckBox _seismicJoints = new CheckBox { Content = "Уплотнять хомуты в пересечениях ригелей с колоннами", IsChecked = true };
        private readonly TextBox _denseLen = new TextBox { Text = "600" };
        private readonly TextBox _denseStep = new TextBox { Text = "100" };
        private readonly TextBox _midStep = new TextBox { Text = "200" };
        private readonly TextBox _first = new TextBox { Text = "50" };
        private readonly ComboBox _hook = new ComboBox();
        private readonly CheckBox _outward = new CheckBox { Content = "Замки хомутов наружу (если в модели вышли не в ту сторону)" };
        private readonly CheckBox _tiesClear = new CheckBox { Content = "Хомуты по свободной высоте: от пола до низа ригелей", IsChecked = true };
        private readonly CheckBox _tiesInJoint = new CheckBox { Content = "Ставить хомуты внутри узла (по высоте ригелей, в пересечении с балками)", IsChecked = false };
        private readonly CheckBox _replace = new CheckBox { Content = "Заменить арматуру, уже размещённую в выбранных колоннах", IsChecked = true };
        private readonly CheckBox _documentation = new CheckBox { Content = "Создать разрезы, спецификации и листы", IsChecked = true };
        private readonly ComboBox _sheetLayout = new ComboBox();
        private readonly TextBlock _info = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray };
        private readonly TextBlock _summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly Canvas _canvas = new Canvas { Width = 300, Height = 300, Background = Brushes.Black };

        private List<FamilyInstance> _columns = new List<FamilyInstance>();
        private List<(double W, double D, double H)> _sizes = new List<(double, double, double)>();
        private bool _ready;

        public ColumnReinforcementDialog(RevitActionRunner runner)
        {
            _runner = runner;
            Title = "Kushon BIM Suite — Армирование колонн";
            SizeToContent = SizeToContent.WidthAndHeight;
            FontSize = 12;

            _selector = new ColumnSelector(runner, this, "Армирование колонн", OnSelected);
            _strip = new SelectionStrip(src => _selector.Select(src), true, "Колонны не выбраны");
            _profiles = new ProfileBar("ColumnReinforcement", CaptureProfile, ApplyProfile);

            _hook.Items.Add(new ComboBoxItem { Content = "135° (отгиб внутрь)", Tag = HookKind.Hook135 });
            _hook.Items.Add(new ComboBoxItem { Content = "90°", Tag = HookKind.Hook90 });
            _hook.Items.Add(new ComboBoxItem { Content = "180°", Tag = HookKind.Hook180 });
            _hook.SelectedIndex = 0;
            _sheetLayout.Items.Add(new ComboBoxItem { Content = "Отдельный лист для каждой колонны", Tag = ColumnSheetLayout.PerColumn });
            _sheetLayout.Items.Add(new ComboBoxItem { Content = "Группировать по две колонны на лист", Tag = ColumnSheetLayout.Grouped });
            _sheetLayout.SelectedIndex = 0;

            _foundation.Items.Add(new ComboBoxItem { Content = "Столбчатый (отдельный) фундамент", Tag = FoundationKind.Isolated });
            _foundation.Items.Add(new ComboBoxItem { Content = "Ленточный фундамент", Tag = FoundationKind.Strip });
            _foundation.Items.Add(new ComboBoxItem { Content = "Фундаментная плита", Tag = FoundationKind.Slab });
            _foundation.Items.Add(new ComboBoxItem { Content = "Свайный (ростверк)", Tag = FoundationKind.Pile });
            _foundation.SelectedIndex = 0;

            _topMode.Items.Add(new ComboBoxItem { Content = "Авто: если выше есть колонна", Tag = TopExtensionMode.Auto });
            _topMode.Items.Add(new ComboBoxItem { Content = "Всегда (на длину нахлёста)", Tag = TopExtensionMode.Always });
            _topMode.Items.Add(new ComboBoxItem { Content = "Не делать (верхний этаж)", Tag = TopExtensionMode.Never });
            _topMode.SelectedIndex = 0;

            _norm2.Items.Add(new ComboBoxItem { Content = "ШНК 2.03.01-24 (Узбекистан)", Tag = CalculationStandard.Uzbek_SHNK });
            _norm2.Items.Add(new ComboBoxItem { Content = "СП 63 (Россия)", Tag = CalculationStandard.Russian_SP63 });
            _norm2.Items.Add(new ComboBoxItem { Content = "КМК 2.03.01-96 — текст не проверен", Tag = CalculationStandard.Uzbek_KMK });
            _norm2.Items.Add(new ComboBoxItem { Content = "Eurocode 2 — оценка, не нормативный расчёт", Tag = CalculationStandard.Global_Eurocode });
            _norm2.Items.Add(new ComboBoxItem { Content = "ACI — оценка, не нормативный расчёт", Tag = CalculationStandard.Global_ACI });
            _norm2.Items.Add(new ComboBoxItem { Content = "Международный упрощённый (не Eurocode/ACI)", Tag = CalculationStandard.Global_International });
            _norm2.SelectedIndex = 0;
            AddChoice(_eurocodeGeneration, "Первое поколение EN 1992/1998", EurocodeGeneration.FirstGeneration);
            AddChoice(_eurocodeGeneration, "Второе поколение EN 1992/1998", EurocodeGeneration.SecondGeneration);
            _eurocodeGeneration.SelectedIndex = 0;
            AddChoice(_seismicity, "6 баллов", ColumnSeismicityBand.Six);
            AddChoice(_seismicity, "7–9 баллов", ColumnSeismicityBand.SevenToNine);
            AddChoice(_seismicity, "Более 9 баллов", ColumnSeismicityBand.AboveNine);
            _seismicity.SelectedIndex = 1;
            AddChoice(_frameSystem, "Рамная система", ColumnFrameSystem.MomentFrame);
            AddChoice(_frameSystem, "Рамно-связевая / стены", ColumnFrameSystem.FrameWithShearWalls);
            _frameSystem.SelectedIndex = 0;
            AddChoice(_eurocodeDuctility, "DCL — низкая", EurocodeDuctilityClass.DCL);
            AddChoice(_eurocodeDuctility, "DCM — средняя", EurocodeDuctilityClass.DCM);
            AddChoice(_eurocodeDuctility, "DCH — высокая", EurocodeDuctilityClass.DCH);
            _eurocodeDuctility.SelectedIndex = 1;
            AddChoice(_aciCategory, "A", AciSeismicDesignCategory.A);
            AddChoice(_aciCategory, "B", AciSeismicDesignCategory.B);
            AddChoice(_aciCategory, "C", AciSeismicDesignCategory.C);
            AddChoice(_aciCategory, "D", AciSeismicDesignCategory.D);
            AddChoice(_aciCategory, "E", AciSeismicDesignCategory.E);
            AddChoice(_aciCategory, "F", AciSeismicDesignCategory.F);
            _aciCategory.SelectedIndex = 3;
            AddChoice(_aciEdition, "ACI 318-19", AciCodeEdition.ACI318_19);
            AddChoice(_aciEdition, "ACI 318-25", AciCodeEdition.ACI318_25);
            _aciEdition.SelectedIndex = 0;
            RefillClasses();

            var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0), MinWidth = 440 };
            left.Children.Add(Header("Продольная арматура (по периметру)"));
            left.Children.Add(Row("Защитный слой до хомута, мм:", _cover));
            left.Children.Add(Row("Диаметр стержней, мм:", _barD));
            left.Children.Add(Row("Стержней по ширине b (с угловыми):", _countW));
            left.Children.Add(Row("Стержней по глубине h (с угловыми):", _countD));
            left.Children.Add(Row("Отступ от низа колонны, мм:", _bottom));
            left.Children.Add(Row("Выпуск сверху:", _topMode));
            left.Children.Add(Header("Основание колонны и выпуски"));
            left.Children.Add(Pad(_fromFoundation));
            left.Children.Add(Row("Колонна стоит на:", _foundation));
            left.Children.Add(Row("Толщина фундамента, мм (0 — из модели):", _foundThickness));
            left.Children.Add(Row("Защитный слой фундамента снизу, мм:", _foundCover));
            left.Children.Add(Row("Отгиб выпуска внизу, ×d:", _legFactor));
            left.Children.Add(Header("Нахлёст (выпуски, стыки по этажам)"));
            left.Children.Add(Row("Норма:", _norm2));
            _eurocodeGenerationRow = Row("Поколение Eurocode:", _eurocodeGeneration);
            _eurocodeDuctilityRow = Row("Класс пластичности:", _eurocodeDuctility);
            _aciCategoryRow = Row("Сейсмическая категория ACI:", _aciCategory);
            _aciEditionRow = Row("Редакция ACI:", _aciEdition);
            left.Children.Add(_eurocodeGenerationRow);
            left.Children.Add(_eurocodeDuctilityRow);
            left.Children.Add(_aciCategoryRow);
            left.Children.Add(_aciEditionRow);
            left.Children.Add(Row("Сейсмичность площадки:", _seismicity));
            left.Children.Add(Row("Конструктивная система:", _frameSystem));
            left.Children.Add(Row("Класс бетона:", _concrete));
            left.Children.Add(Row("Класс арматуры:", _rebar));
            left.Children.Add(Row("Нахлёст, мм (пусто — авто, где доступно):", _lapMm));
            left.Children.Add(_lapHint);
            left.Children.Add(Header("Хомуты"));
            left.Children.Add(Row("Диаметр, мм:", _tieD));
            left.Children.Add(Pad(_norm));
            left.Children.Add(Pad(_seismicJoints));
            left.Children.Add(Row("Длина зоны сгущения, мм:", _denseLen));
            left.Children.Add(Row("Шаг в зоне сгущения, мм:", _denseStep));
            left.Children.Add(Row("Шаг в средней части, мм:", _midStep));
            left.Children.Add(Row("Первый хомут от торца, мм:", _first));
            left.Children.Add(Row("Тип замка:", _hook));
            left.Children.Add(Pad(_outward));
            left.Children.Add(Pad(_tiesClear));
            left.Children.Add(Pad(_tiesInJoint));
            left.Children.Add(Pad(_replace));
            left.Children.Add(Header("Документация"));
            left.Children.Add(Pad(_documentation));
            left.Children.Add(Row("Компоновка листов:", _sheetLayout));
            left.Children.Add(new TextBlock { Text = "Автоматические зоны и длины для Eurocode, ACI и российских сейсмических условий являются предварительной оценкой, а не проверенным расчётом по нормам. Для Eurocode/ACI нужны дополнительные параметры и Национальное приложение; проверьте результат у конструктора. Пересечения узлов определяются по геометрии прямых ригелей, жёсткость узла модель не проверяет.", Foreground = Brushes.DarkOrange, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 440 });

            var right = new StackPanel { MinWidth = 320 };
            right.Children.Add(_canvas);
            right.Children.Add(new Border { Margin = new Thickness(0, 8, 0, 0), Child = _info });
            right.Children.Add(new Border { Margin = new Thickness(0, 8, 0, 0), Child = _summary, MaxWidth = 420 });

            var documentation = new Button { Content = "Создать документацию", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            documentation.Click += (s, e) => CreateDocumentationInModel();
            var create = new Button { Content = "Создать в модели", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            create.Click += (s, e) => CreateInModel();
            var close = new Button { Content = "Закрыть", Padding = new Thickness(12, 4, 12, 4) };
            close.Click += (s, e) => Close();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(documentation);
            buttons.Children.Add(create);
            buttons.Children.Add(close);
            right.Children.Add(buttons);

            var columns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            columns.Children.Add(left);
            columns.Children.Add(right);

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(_profiles.Element);
            root.Children.Add(new Border { Margin = new Thickness(0, 8, 0, 0), Child = _strip.Element });
            root.Children.Add(columns);

            foreach (TextBox box in new[] { _cover, _barD, _countW, _countD, _bottom, _lapMm, _tieD, _denseLen, _denseStep, _midStep, _first, _foundThickness, _foundCover, _legFactor })
                box.TextChanged += (s, e) => Recalculate();
            _hook.SelectionChanged += (s, e) => Recalculate();
            _topMode.SelectionChanged += (s, e) => Recalculate();
            _norm2.SelectionChanged += (s, e) => { RefillClasses(); UpdateStandardOptions(); Recalculate(); };
            foreach (ComboBox combo in new[] { _eurocodeGeneration, _aciEdition, _seismicity, _frameSystem, _eurocodeDuctility, _aciCategory })
                combo.SelectionChanged += (s, e) => Recalculate();
            _concrete.SelectionChanged += (s, e) => { if (!_refilling) Recalculate(); };
            _rebar.SelectionChanged += (s, e) => { if (!_refilling) Recalculate(); };
            _foundation.SelectionChanged += (s, e) => Recalculate();
            _fromFoundation.Checked += (s, e) => Recalculate();
            _fromFoundation.Unchecked += (s, e) => Recalculate();
            _norm.Checked += (s, e) => Recalculate();
            _norm.Unchecked += (s, e) => Recalculate();
            _seismicJoints.Checked += (s, e) => Recalculate();
            _seismicJoints.Unchecked += (s, e) => Recalculate();
            _tiesClear.Checked += (s, e) => Recalculate();
            _tiesClear.Unchecked += (s, e) => Recalculate();
            _tiesInJoint.Checked += (s, e) => Recalculate();
            _tiesInJoint.Unchecked += (s, e) => Recalculate();
            _documentation.Checked += (s, e) => _sheetLayout.IsEnabled = true;
            _documentation.Unchecked += (s, e) => _sheetLayout.IsEnabled = false;

            DialogChrome.Setup(this, root, "ColumnReinforcement");
            _ready = true;
            UpdateStandardOptions();
            Recalculate();
            _profiles.LoadLast();
        }

        // ---------- выбор колонн

        private void OnSelected(List<FamilyInstance> columns)
        {
            _columns = new List<FamilyInstance>();
            _sizes = new List<(double, double, double)>();
            int skipped = 0;
            foreach (FamilyInstance column in columns)
            {
                var size = ColumnRebarCreator.ReadSize(column);
                if (size == null) { skipped++; continue; }
                _columns.Add(column);
                _sizes.Add((size.Value.Width, size.Value.Depth, size.Value.Height));
            }
            _strip.SetCount(_columns.Count == 0 ? "Колонны не выбраны" : $"Выбрано колонн: {_columns.Count}");
            _info.Text = _columns.Count == 0
                ? "Подходящих колонн нет (нужны прямоугольные вертикальные несущие колонны)."
                : $"Первая колонна: сечение {_sizes[0].W:0}×{_sizes[0].D:0} мм, высота {_sizes[0].H:0} мм." + (skipped > 0 ? $" Пропущено колонн (наклонные или без геометрии): {skipped}." : "");
            Recalculate();
        }

        // ---------- расчёт и предпросмотр

        private ColumnSettings ReadSettings()
        {
            var s = new ColumnSettings
            {
                CoverMm = Num(_cover, "Защитный слой"),
                BarDiameterMm = Num(_barD, "Диаметр стержней"),
                CountAlongWidth = (int)Math.Round(Num(_countW, "Стержней по ширине")),
                CountAlongDepth = (int)Math.Round(Num(_countD, "Стержней по глубине")),
                BottomOffsetMm = Num(_bottom, "Отступ от низа"),
                TopMode = _topMode.SelectedItem is ComboBoxItem tm && tm.Tag is TopExtensionMode tmv ? tmv : TopExtensionMode.Auto,
                TieDiameterMm = Num(_tieD, "Диаметр хомута"),
                UseNorm = _norm.IsChecked == true,
                UseSeismicJointTies = _seismicJoints.IsChecked == true,
                TiesByClearHeight = _tiesClear.IsChecked == true,
                TiesInsideJoint = _tiesInJoint.IsChecked == true,
                Standard = SelectedChoice(_norm2, CalculationStandard.Uzbek_SHNK),
                EurocodeGeneration = SelectedChoice(_eurocodeGeneration, EurocodeGeneration.FirstGeneration),
                SeismicityBand = SelectedChoice(_seismicity, ColumnSeismicityBand.SevenToNine),
                FrameSystem = SelectedChoice(_frameSystem, ColumnFrameSystem.MomentFrame),
                EurocodeDuctility = SelectedChoice(_eurocodeDuctility, EurocodeDuctilityClass.DCM),
                AciCategory = SelectedChoice(_aciCategory, AciSeismicDesignCategory.D),
                AciEdition = SelectedChoice(_aciEdition, AciCodeEdition.ACI318_19),
                FirstTieOffsetMm = Num(_first, "Первый хомут"),
                StartFromFoundation = _fromFoundation.IsChecked == true,
                Foundation = _foundation.SelectedItem is ComboBoxItem fi && fi.Tag is FoundationKind fk ? fk : FoundationKind.Isolated,
                FoundationThicknessMm = Num(_foundThickness, "Толщина фундамента"),
                FoundationBottomCoverMm = Num(_foundCover, "Защитный слой фундамента"),
                StarterLegFactor = Num(_legFactor, "Отгиб выпуска"),
                HookKind = _hook.SelectedItem is ComboBoxItem item && item.Tag is HookKind kind ? kind : HookKind.Hook135
            };
            if (!s.UseNorm)
            {
                s.DenseLengthMm = Num(_denseLen, "Длина зоны сгущения");
                s.DenseStepMm = Num(_denseStep, "Шаг в зоне сгущения");
                s.MidStepMm = Num(_midStep, "Шаг в средней части");
            }
            if (s.BarDiameterMm <= 0.0 || s.TieDiameterMm <= 0.0) throw new ArgumentException("Диаметры должны быть положительными.");

            bool hasManualLap = _lapMm.Text.Trim().Length > 0;
            if (s.Standard == CalculationStandard.Global_ACI && !hasManualLap)
                throw new ArgumentException("Для колонны ACI автоматический нахлёст отключён: без расчётных усилий нельзя определить, применять сжатый или растянутый стык. Введите длину из проверенного расчётного проекта.");
            double auto = s.Standard == CalculationStandard.Global_ACI ? 0.0 : AutoLap(s.BarDiameterMm);
            s.StarterLapMm = hasManualLap ? Num(_lapMm, "Нахлёст") : auto;
            if (s.Standard == CalculationStandard.Global_ACI
                && (s.StarterLapMm <= 0.0 || double.IsNaN(s.StarterLapMm) || double.IsInfinity(s.StarterLapMm)))
                throw new ArgumentException("Для ACI задайте конечную длину нахлёста больше 0 мм.");
            string qualification = s.Standard == CalculationStandard.Global_Eurocode || s.Standard == CalculationStandard.Global_ACI
                || s.Standard == CalculationStandard.Global_International
                ? "ОЦЕНОЧНО, НЕ ДЛЯ РАБОЧЕГО ПРОЕКТА"
                : s.Standard == CalculationStandard.Russian_SP63
                    ? "формула не сверена по тексту СП"
                    : s.Standard == CalculationStandard.Uzbek_KMK
                        ? "КМК отменён; расчёт не проверен"
                        : "по ШНҚ 2.03.01-24";
            if (s.Standard == CalculationStandard.Global_ACI)
                qualification = $"{(s.AciEdition == AciCodeEdition.ACI318_25 ? "ACI 318-25" : "ACI 318-19")}: оценочно, не для рабочего проекта";
            _lapHint.Text = s.Standard == CalculationStandard.Global_ACI
                ? $"ACI {(s.AciEdition == AciCodeEdition.ACI318_25 ? "318-25" : "318-19")}: автонахлёст не рассчитывается без усилий; задано вручную {s.StarterLapMm:0} мм. Проверьте растяжение/сжатие и анкеровку выпусков отдельно."
                : $"Нахлёст для ⌀{s.BarDiameterMm:0.#}: {auto:0} мм ({qualification})"
                    + (hasManualLap ? $"; задано вручную: {s.StarterLapMm:0} мм." : " (используется).");
            _lapHint.Foreground = s.Standard == CalculationStandard.Uzbek_SHNK ? Brushes.Gray : Brushes.DarkOrange;
            return s;
        }

        private void Recalculate()
        {
            if (!_ready) return;
            _denseLen.IsEnabled = _denseStep.IsEnabled = _midStep.IsEnabled = _norm.IsChecked != true;
            _foundation.IsEnabled = _foundThickness.IsEnabled = _foundCover.IsEnabled = _legFactor.IsEnabled = _fromFoundation.IsChecked == true;
            try
            {
                ColumnSettings s = ReadSettings();
                var sizes = _sizes.Count > 0 ? _sizes : new List<(double W, double D, double H)> { (400.0, 400.0, 3000.0) };

                if (s.UseNorm)
                {
                    var n = ColumnPlanner.NormZones(sizes[0].W, sizes[0].D, sizes[0].H, s);
                    SetText(_denseLen, n.DenseLengthMm); SetText(_denseStep, n.DenseStepMm); SetText(_midStep, n.MidStepMm);
                }

                var sb = new StringBuilder();
                double totalMass = 0.0;
                int totalBars = 0, totalTies = 0, totalStarters = 0;
                var warnings = new List<string>();
                foreach (var size in sizes)
                {
                    // толщина фундамента в предпросмотре: заданная вручную, иначе условные 600 мм (в модели берётся реальная)
                    double previewDepth = s.StartFromFoundation ? (s.FoundationThicknessMm > 0.0 ? s.FoundationThicknessMm - s.FoundationBottomCoverMm : 600.0) : 0.0;
                    ColumnSettings preview = s.Copy();
                    preview.TopExtensionMm = s.TopMode == TopExtensionMode.Never ? 0.0 : s.LapMm;
                    preview.BottomLapConnection = previewDepth > 0.0;
                    ColumnPlan plan = ColumnPlanner.Build(size.W, size.D, size.H, preview, 0.0, previewDepth);
                    foreach (ColumnStarter st in plan.Starters) totalMass += (st.ZTopMm - st.ZBottomMm + st.LegMm) * Area(st.DiameterMm) * 7.85e-6;
                    totalStarters += plan.Starters.Count;
                    double barLen = plan.TopMm - plan.BottomMm;
                    double tiePerimeter = 2.0 * ((plan.Ties[0].Right - plan.Ties[0].Left) + (plan.Ties[0].Top - plan.Ties[0].Bottom));
                    totalMass += (plan.Bars.Count * barLen * Area(s.BarDiameterMm) + plan.Ties.Count * tiePerimeter * Area(s.TieDiameterMm)) * 7.85e-6;
                    totalBars += plan.Bars.Count;
                    totalTies += plan.Ties.Count;
                    foreach (string w in plan.Warnings) if (!warnings.Contains(w)) warnings.Add(w);
                }
                sb.AppendLine($"Колонн: {sizes.Count}{(_sizes.Count == 0 ? " (условная 400×400×3000)" : "")}. Стержней {totalBars}, хомутов {totalTies}" + (totalStarters > 0 ? $", выпусков из фундамента {totalStarters}." : "."));
                sb.AppendLine($"Масса арматуры ≈ {totalMass:0} кг (хомуты без запаса на гиб и замки).");
                foreach (string w in warnings) sb.AppendLine("⚠ " + w);
                _summary.Text = sb.ToString().TrimEnd();
                Draw(sizes[0].W, sizes[0].D, s);
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
            {
                _summary.Text = "⛔ " + ex.Message;
                _canvas.Children.Clear();
            }
        }

        /// <summary>Нахлёст сжатой арматуры колонны по выбранной норме и классам (все стержни стыкуются в одном сечении), округлён вверх до 10 мм.</summary>
        private double AutoLap(double diameterMm)
        {
            CalculationStandard standard = _norm2.SelectedItem is ComboBoxItem ni && ni.Tag is CalculationStandard cs ? cs : CalculationStandard.Uzbek_SHNK;
            if (standard == CalculationStandard.Global_ACI)
                throw new InvalidOperationException("Автоматический расчёт нахлёста колонны по ACI требует определения усилий и условий стыка.");
            if (!(_concrete.SelectedItem is ComboBoxItem ci && ci.Tag is ConcreteClass concrete) || !(_rebar.SelectedItem is ComboBoxItem ri && ri.Tag is RebarClass rebar))
                return 40.0 * diameterMm;
            double strength = standard == CalculationStandard.Russian_SP63 ? concrete.RbtMpa
                : standard == CalculationStandard.Global_Eurocode || standard == CalculationStandard.Global_ACI
                    ? concrete.FckMpa : concrete.RbMpa;
            AciCodeEdition aciEdition = SelectedChoice(_aciEdition, AciCodeEdition.ACI318_19);
            SpliceResult result = _lapCalculator.Calculate(standard, diameterMm, strength, rebar.RsMpa,
                100.0, false, true, rebar.Eta1, rebar.IsPlain, aciEdition);
            return Math.Ceiling(result.LapSpliceLengthMm / 10.0) * 10.0;
        }

        private void RefillClasses()
        {
            _refilling = true;
            try
            {
                CalculationStandard standard = _norm2.SelectedItem is ComboBoxItem ni && ni.Tag is CalculationStandard cs ? cs : CalculationStandard.Uzbek_SHNK;
                bool useRbt = standard == CalculationStandard.Russian_SP63;
                bool useFck = standard == CalculationStandard.Global_Eurocode || standard == CalculationStandard.Global_ACI;
                bool useFy = standard == CalculationStandard.Global_ACI;
                int concreteIndex = _concrete.SelectedIndex >= 0 ? _concrete.SelectedIndex : 2;
                _concrete.Items.Clear();
                foreach (ConcreteClass c in NormData.ConcreteClasses(standard))
                    _concrete.Items.Add(new ComboBoxItem { Content = useRbt ? $"{c.Name} (Rbt {c.RbtMpa:0.00})" : useFck ? $"{c.Name} (fck {c.FckMpa:0.0} МПа)" : $"{c.Name} (Rb {c.RbMpa:0.0})", Tag = c });
                _concrete.SelectedIndex = Math.Min(concreteIndex, _concrete.Items.Count - 1);

                _rebar.Items.Clear();
                foreach (RebarClass rc in NormData.RebarClasses(standard))
                    _rebar.Items.Add(new ComboBoxItem { Content = $"{rc.Name} ({(useFy ? "fy" : "Rs")} {rc.RsMpa:0})", Tag = rc });
                _rebar.SelectedIndex = 0;
            }
            finally { _refilling = false; }
        }

        private void UpdateStandardOptions()
        {
            CalculationStandard standard = SelectedChoice(_norm2, CalculationStandard.Uzbek_SHNK);
            _eurocodeGenerationRow.Visibility = standard == CalculationStandard.Global_Eurocode ? Visibility.Visible : Visibility.Collapsed;
            _eurocodeDuctilityRow.Visibility = standard == CalculationStandard.Global_Eurocode ? Visibility.Visible : Visibility.Collapsed;
            _aciCategoryRow.Visibility = standard == CalculationStandard.Global_ACI ? Visibility.Visible : Visibility.Collapsed;
            _aciEditionRow.Visibility = standard == CalculationStandard.Global_ACI ? Visibility.Visible : Visibility.Collapsed;
            _seismicJoints.Content = standard == CalculationStandard.Uzbek_SHNK
                ? "Уплотнять узлы ригель–колонна по ШНҚ 2.01.03-26, п. 298 (шаг ≤100 мм; ⌀ хомута ≥8 мм)"
                : "Уплотнять хомуты в пересечениях ригелей с колоннами (оценочный шаг)";
        }

        private static void AddChoice<T>(ComboBox combo, string content, T value)
        {
            combo.Items.Add(new ComboBoxItem { Content = content, Tag = value });
        }

        private static T SelectedChoice<T>(ComboBox combo, T fallback)
        {
            return combo.SelectedItem is ComboBoxItem item && item.Tag is T value ? value : fallback;
        }

        private static double Area(double d) => Math.PI * d * d / 4.0;

        private void SetText(TextBox box, double value)
        {
            bool was = _ready;
            _ready = false;
            box.Text = value.ToString("0", CultureInfo.InvariantCulture);
            _ready = was;
        }

        private void Draw(double w, double d, ColumnSettings s)
        {
            _canvas.Children.Clear();
            ColumnPlan plan = ColumnPlanner.Build(w, d, 3000.0, s);
            double scale = Math.Min(260.0 / w, 260.0 / d);
            double cx = 150.0, cy = 150.0;
            double X(double mm) => cx + mm * scale;
            double Y(double mm) => cy - mm * scale;

            void Place(UIElement element, double left, double top)
            {
                Canvas.SetLeft(element, left);
                Canvas.SetTop(element, top);
                _canvas.Children.Add(element);
            }

            Place(new Rectangle { Width = w * scale, Height = d * scale, Stroke = Brushes.Gray, StrokeThickness = 1 }, cx - w * scale / 2.0, cy - d * scale / 2.0);
            ColumnTie tie = plan.Ties[0];
            Place(new Rectangle
            {
                Width = (tie.Right - tie.Left) * scale, Height = (tie.Top - tie.Bottom) * scale, Stroke = Brushes.OrangeRed, StrokeThickness = 2,
                RadiusX = 4, RadiusY = 4
            }, X(tie.Left), Y(tie.Top));
            foreach (ColumnBar bar in plan.Bars)
            {
                double r = bar.DiameterMm * scale / 2.0;
                Place(new Ellipse { Width = 2 * r, Height = 2 * r, Fill = Brushes.White }, X(bar.X) - r, Y(bar.Y) - r);
            }
        }

        // ---------- создание в модели

        private void CreateDocumentationInModel()
        {
            if (_columns.Count == 0)
            {
                MessageBox.Show(this, "Сначала выберите колонны: нажмите «Выбрать» вверху окна.", "Документация колонн", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ColumnSheetLayout sheetLayout = _sheetLayout.SelectedItem is ComboBoxItem layoutItem && layoutItem.Tag is ColumnSheetLayout selectedLayout
                ? selectedLayout : ColumnSheetLayout.PerColumn;
            if (MessageBox.Show(this,
                $"Создать разрезы, спецификации и листы для {_columns.Count} выбранных колонн?\n"
                + "Арматура не будет добавляться или заменяться. Для документации могут быть назначены пустые марки колонн и служебные комментарии арматуры.",
                "Документация колонн", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

            List<FamilyInstance> columns = _columns.ToList();
            _runner.Run(app =>
            {
                Autodesk.Revit.DB.Document doc = app.ActiveUIDocument.Document;
                ColumnDocumentationCreator.Result documentation =
                    ColumnDocumentationCreator.Create(doc, columns, sheetLayout);
                var text = new StringBuilder();
                text.AppendLine($"Документация: листов {documentation.Sheets}, разрезов {documentation.Sections}, спецификаций {documentation.Schedules}.");
                foreach (string message in documentation.Messages)
                    text.AppendLine("• " + message);
                string report = text.ToString().TrimEnd();
                Dispatcher.Invoke(() => _info.Text = report);
                Autodesk.Revit.UI.TaskDialog.Show("Документация колонн", report);
            });
        }

        private void CreateInModel()
        {
            if (_columns.Count == 0)
            {
                MessageBox.Show(this, "Сначала выберите колонны: нажмите «Выбрать» вверху окна.", "Армирование колонн", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ColumnSettings settings;
            try { settings = ReadSettings(); }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
            {
                MessageBox.Show(this, ex.Message, "Армирование колонн", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool replace = _replace.IsChecked == true, outward = _outward.IsChecked == true;
            bool createDocumentation = _documentation.IsChecked == true;
            ColumnSheetLayout sheetLayout = _sheetLayout.SelectedItem is ComboBoxItem layoutItem && layoutItem.Tag is ColumnSheetLayout selectedLayout
                ? selectedLayout : ColumnSheetLayout.PerColumn;
            if (MessageBox.Show(this,
                $"Создать арматуру в колоннах: {_columns.Count} шт.?\n"
                + (replace ? "ВНИМАНИЕ: вся арматура, уже размещённая в этих колоннах, будет удалена и создана заново.\n" : "Арматура будет добавлена поверх уже существующей.\n")
                + (createDocumentation ? "Также будут созданы разрезы, спецификации и листы.\n" : "")
                + (createDocumentation
                    ? "Арматура и документация записываются отдельными операциями; отменять их можно по очереди командой Ctrl+Z.\n"
                    : "Отменить можно командой «Отменить» (Ctrl+Z) в Revit.\n"),
                "Армирование колонн", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

            List<FamilyInstance> columns = _columns.ToList();
            _runner.Run(app =>
            {
                Autodesk.Revit.DB.Document doc = app.ActiveUIDocument.Document;
                ColumnRebarCreator.Result result = ColumnRebarCreator.Create(doc, columns, settings, outward, replace);
                ColumnDocumentationCreator.Result? documentation = null;
                if (createDocumentation && result.ReinforcedColumnIds.Count > 0)
                {
                    List<FamilyInstance> documentedColumns = columns
                        .Where(c => result.ReinforcedColumnIds.Contains(c.Id))
                        .ToList();
                    documentation = ColumnDocumentationCreator.Create(doc, documentedColumns, sheetLayout);
                }
                var text = new StringBuilder();
                text.AppendLine($"Создано: колонн {result.Columns} из {columns.Count}, элементов арматуры {result.Rebars} шт. (хомутов {result.TieElements}).");
                List<string> shownMessages = result.Messages.Take(10).ToList();
                foreach (string message in shownMessages) text.AppendLine("• " + message);
                foreach (string message in result.Messages
                    .Where(m => m.IndexOf("хомутов с замками", StringComparison.OrdinalIgnoreCase) >= 0
                        || m.StartsWith("Хомутов пропущено", StringComparison.Ordinal)
                        || m.StartsWith("Найдено участков узлов ригель–колонна", StringComparison.Ordinal)
                        || m.StartsWith("Пересечений осей прямых ригелей", StringComparison.Ordinal)
                        || m.StartsWith("Из них в узлах ригель–колонна", StringComparison.Ordinal))
                    .Distinct(StringComparer.Ordinal)
                    .Where(m => !shownMessages.Contains(m)))
                    text.AppendLine("• " + message);
                if (result.Messages.Count > 10) text.AppendLine($"… и ещё сообщений: {result.Messages.Count - 10}");
                if (createDocumentation)
                {
                    if (documentation == null)
                    {
                        text.AppendLine("Документация не запускалась: ни одна колонна не была успешно армирована.");
                    }
                    else
                    {
                        text.AppendLine($"Документация: листов {documentation.Sheets}, разрезов {documentation.Sections}, спецификаций {documentation.Schedules}.");
                        foreach (string message in documentation.Messages)
                            text.AppendLine("• " + message);
                    }
                }
                string report = text.ToString().TrimEnd();
                Dispatcher.Invoke(() => _info.Text = report);
                Autodesk.Revit.UI.TaskDialog.Show("Армирование колонн", report);
            });
        }

        // ---------- профили

        private Dictionary<string, string> CaptureProfile()
        {
            var v = new Dictionary<string, string>
            {
                ["cover"] = _cover.Text, ["barD"] = _barD.Text, ["countW"] = _countW.Text, ["countD"] = _countD.Text, ["bottom"] = _bottom.Text,
                ["topMode"] = _topMode.SelectedIndex.ToString(CultureInfo.InvariantCulture), ["norm2"] = _norm2.SelectedIndex.ToString(CultureInfo.InvariantCulture), ["concrete"] = _concrete.SelectedIndex.ToString(CultureInfo.InvariantCulture), ["rebar"] = _rebar.SelectedIndex.ToString(CultureInfo.InvariantCulture), ["lapMm"] = _lapMm.Text, ["tieD"] = _tieD.Text, ["denseLen"] = _denseLen.Text, ["denseStep"] = _denseStep.Text, ["midStep"] = _midStep.Text,
                ["first"] = _first.Text, ["fromFoundation"] = _fromFoundation.IsChecked == true ? "1" : "0", ["foundation"] = _foundation.SelectedIndex.ToString(CultureInfo.InvariantCulture), ["foundThickness"] = _foundThickness.Text, ["foundCover"] = _foundCover.Text, ["legFactor"] = _legFactor.Text, ["hook"] = _hook.SelectedIndex.ToString(CultureInfo.InvariantCulture),
                ["norm"] = _norm.IsChecked == true ? "1" : "0", ["seismicJoints"] = _seismicJoints.IsChecked == true ? "1" : "0", ["tiesClear"] = _tiesClear.IsChecked == true ? "1" : "0", ["tiesInJoint"] = _tiesInJoint.IsChecked == true ? "1" : "0", ["outward"] = _outward.IsChecked == true ? "1" : "0", ["replace"] = _replace.IsChecked == true ? "1" : "0",
                ["documentation"] = _documentation.IsChecked == true ? "1" : "0", ["sheetLayout"] = _sheetLayout.SelectedIndex.ToString(CultureInfo.InvariantCulture)
            };
            v["eurocodeGeneration"] = _eurocodeGeneration.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            v["seismicity"] = _seismicity.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            v["frameSystem"] = _frameSystem.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            v["eurocodeDuctility"] = _eurocodeDuctility.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            v["aciCategory"] = _aciCategory.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            v["aciEdition"] = _aciEdition.SelectedIndex.ToString(CultureInfo.InvariantCulture);
            return v;
        }

        private void ApplyProfile(Dictionary<string, string> v)
        {
            bool was = _ready;
            _ready = false;
            try
            {
                void T(TextBox box, string key) { if (v.TryGetValue(key, out string? text)) box.Text = text; }
                T(_cover, "cover"); T(_barD, "barD"); T(_countW, "countW"); T(_countD, "countD"); T(_bottom, "bottom"); T(_lapMm, "lapMm"); T(_tieD, "tieD");
                T(_denseLen, "denseLen"); T(_denseStep, "denseStep"); T(_midStep, "midStep"); T(_first, "first");
                T(_foundThickness, "foundThickness"); T(_foundCover, "foundCover"); T(_legFactor, "legFactor");
                if (v.TryGetValue("norm2", out string? n2) && int.TryParse(n2, out int n2i) && n2i >= 0 && n2i < _norm2.Items.Count) { _norm2.SelectedIndex = n2i; RefillClasses(); }
                if (v.TryGetValue("eurocodeGeneration", out string? ecg) && int.TryParse(ecg, out int ecgi) && ecgi >= 0 && ecgi < _eurocodeGeneration.Items.Count) _eurocodeGeneration.SelectedIndex = ecgi;
                if (v.TryGetValue("seismicity", out string? seismicity) && int.TryParse(seismicity, out int seismicityIndex) && seismicityIndex >= 0 && seismicityIndex < _seismicity.Items.Count) _seismicity.SelectedIndex = seismicityIndex;
                if (v.TryGetValue("frameSystem", out string? frameSystem) && int.TryParse(frameSystem, out int frameSystemIndex) && frameSystemIndex >= 0 && frameSystemIndex < _frameSystem.Items.Count) _frameSystem.SelectedIndex = frameSystemIndex;
                if (v.TryGetValue("eurocodeDuctility", out string? ductility) && int.TryParse(ductility, out int ductilityIndex) && ductilityIndex >= 0 && ductilityIndex < _eurocodeDuctility.Items.Count) _eurocodeDuctility.SelectedIndex = ductilityIndex;
                if (v.TryGetValue("aciCategory", out string? aci) && int.TryParse(aci, out int aciIndex) && aciIndex >= 0 && aciIndex < _aciCategory.Items.Count) _aciCategory.SelectedIndex = aciIndex;
                if (v.TryGetValue("aciEdition", out string? aciEdition) && int.TryParse(aciEdition, out int aciEditionIndex) && aciEditionIndex >= 0 && aciEditionIndex < _aciEdition.Items.Count) _aciEdition.SelectedIndex = aciEditionIndex;
                if (v.TryGetValue("concrete", out string? cc) && int.TryParse(cc, out int cci) && cci >= 0 && cci < _concrete.Items.Count) _concrete.SelectedIndex = cci;
                if (v.TryGetValue("rebar", out string? rr) && int.TryParse(rr, out int rri) && rri >= 0 && rri < _rebar.Items.Count) _rebar.SelectedIndex = rri;
                if (v.TryGetValue("topMode", out string? tmx) && int.TryParse(tmx, out int tmi) && tmi >= 0 && tmi < _topMode.Items.Count) _topMode.SelectedIndex = tmi;
                if (v.TryGetValue("fromFoundation", out string? ff)) _fromFoundation.IsChecked = ff == "1";
                if (v.TryGetValue("foundation", out string? fo) && int.TryParse(fo, out int fi2) && fi2 >= 0 && fi2 < _foundation.Items.Count) _foundation.SelectedIndex = fi2;
                if (v.TryGetValue("hook", out string? h) && int.TryParse(h, out int hi) && hi >= 0 && hi < _hook.Items.Count) _hook.SelectedIndex = hi;
                if (v.TryGetValue("norm", out string? n)) _norm.IsChecked = n == "1";
                if (v.TryGetValue("seismicJoints", out string? sj)) _seismicJoints.IsChecked = sj == "1";
            if (v.TryGetValue("tiesClear", out string? tc)) _tiesClear.IsChecked = tc == "1";
            if (v.TryGetValue("tiesInJoint", out string? tj)) _tiesInJoint.IsChecked = tj == "1";
                if (v.TryGetValue("outward", out string? o)) _outward.IsChecked = o == "1";
                if (v.TryGetValue("replace", out string? r)) _replace.IsChecked = r == "1";
                if (v.TryGetValue("documentation", out string? docs)) _documentation.IsChecked = docs == "1";
                if (v.TryGetValue("sheetLayout", out string? layout) && int.TryParse(layout, out int layoutIndex)
                    && layoutIndex >= 0 && layoutIndex < _sheetLayout.Items.Count)
                    _sheetLayout.SelectedIndex = layoutIndex;
            }
            finally { _ready = was; }
            UpdateStandardOptions();
            _sheetLayout.IsEnabled = _documentation.IsChecked == true;
            Recalculate();
        }

        // ---------- мелочи разметки

        private static double Num(TextBox box, string name)
        {
            string text = box.Text.Trim().Replace(',', '.');
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                throw new FormatException($"Поле «{name}»: введите число.");
            return value;
        }

        private static TextBlock Header(string text)
        {
            var header = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 12, 0, 4)
            };
            header.SetResourceReference(TextBlock.ForegroundProperty, "PluginSectionHeaderBrush");
            return header;
        }

        private static UIElement Pad(UIElement element)
        {
            if (element is FrameworkElement fe) fe.Margin = new Thickness(0, 4, 0, 0);
            return element;
        }

        private static System.Windows.Controls.Grid Row(string label, System.Windows.Controls.Control input)
        {
            var grid = new System.Windows.Controls.Grid { Margin = new Thickness(0, 2, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            System.Windows.Controls.Grid.SetColumn(input, 1);
            grid.Children.Add(text);
            grid.Children.Add(input);
            return grid;
        }
    }
}

