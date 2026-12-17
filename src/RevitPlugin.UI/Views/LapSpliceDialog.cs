using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RevitPlugin.Contracts;
using RevitPlugin.RebarLapSplice.Core;

namespace RevitPlugin.UI.Views
{
    /// <summary>Окно расчёта анкеровки и нахлёста арматуры любого диаметра по выбранной норме.</summary>
    public class LapSpliceDialog : Window
    {
        private readonly ComboBox _standard = new ComboBox();
        private readonly ComboBox _eurocodeGeneration = new ComboBox();
        private readonly ComboBox _aciEdition = new ComboBox();
        private Grid _eurocodeGenerationRow = new Grid();
        private Grid _aciEditionRow = new Grid();
        private Grid _percentRow = new Grid();
        private readonly TextBox _aciCb = new TextBox { Text = "" };
        private readonly TextBox _aciKtr = new TextBox { Text = "0" };
        private readonly TextBox _aciAsRatio = new TextBox { Text = "1" };
        private readonly ComboBox _aciCoating = new ComboBox();
        private readonly CheckBox _aciTopBar = new CheckBox { Content = ">305 мм свежего бетона залито ниже стержня (ψt = 1,3)" };
        private readonly CheckBox _aciLightweight = new CheckBox { Content = "Лёгкий бетон (λ = 0,75)" };
        private readonly List<Grid> _aciRows = new List<Grid>();
        private readonly ComboBox _diameter = new ComboBox();
        private readonly ComboBox _concrete = new ComboBox();
        private readonly ComboBox _rebar = new ComboBox();
        private readonly TextBox _percent = new TextBox { Text = "50" };
        private readonly CheckBox _tension = new CheckBox { Content = "Растянутая арматура (растянутый бетон)", IsChecked = true };
        private readonly CheckBox _goodBond = new CheckBox { Content = "Хорошие условия сцепления (международный)", IsChecked = true };
        private readonly TextBlock _result = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        private readonly TextBlock _note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 10, 0, 0) };

        private readonly LapSpliceCalculator _calculator = new LapSpliceCalculator();
        private int _row;
        private bool _ready;

        public LapSpliceDialog()
        {
            Title = "Kushon BIM Suite — Анкеровка и нахлёст арматуры";
            Width = 520;
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            AddItem(_standard, "ШНК 2.03.01-24 (Узбекистан)", CalculationStandard.Uzbek_SHNK);
            AddItem(_standard, "СП 63 (Россия)", CalculationStandard.Russian_SP63);
            AddItem(_standard, "КМК 2.03.01-96 (Узбекистан) — текст не проверен", CalculationStandard.Uzbek_KMK);
            AddItem(_standard, "Eurocode 2 — оценка, не нормативный расчёт", CalculationStandard.Global_Eurocode);
            AddItem(_standard, "ACI — оценка, не нормативный расчёт", CalculationStandard.Global_ACI);
            AddItem(_standard, "Международный упрощённый (не Eurocode/ACI)", CalculationStandard.Global_International);
            _standard.SelectedIndex = 0;
            AddItem(_eurocodeGeneration, "Первое поколение EN 1992/1998", EurocodeGeneration.FirstGeneration);
            AddItem(_eurocodeGeneration, "Второе поколение EN 1992/1998", EurocodeGeneration.SecondGeneration);
            _eurocodeGeneration.SelectedIndex = 0;
            AddItem(_aciEdition, "ACI 318-19", AciCodeEdition.ACI318_19);
            AddItem(_aciEdition, "ACI 318-25", AciCodeEdition.ACI318_25);
            _aciEdition.SelectedIndex = 0;
            AddItem(_aciCoating, "Без покрытия", AciEpoxyCondition.Uncoated);
            AddItem(_aciCoating, "Эпоксидное: достаточные слой и расстояния", AciEpoxyCondition.CoatedAdequateCoverAndSpacing);
            AddItem(_aciCoating, "Эпоксидное: недостаточные слой или расстояния", AciEpoxyCondition.CoatedLimitedCoverOrSpacing);
            _aciCoating.SelectedIndex = 0;

            foreach (double d in new[] { 8.0, 10.0, 12.0, 14.0, 16.0, 18.0, 20.0, 22.0, 25.0, 28.0, 32.0, 36.0, 40.0 })
                AddItem(_diameter, "⌀" + d.ToString("0", CultureInfo.InvariantCulture), d);
            _diameter.SelectedIndex = 3;

            var grid = new Grid { Margin = new Thickness(16) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            AddRow(grid, "Норма:", _standard);
            _eurocodeGenerationRow = AddRow(grid, "Поколение Eurocode:", _eurocodeGeneration);
            _aciEditionRow = AddRow(grid, "Редакция ACI:", _aciEdition);
            AddRow(grid, "Диаметр арматуры:", _diameter);
            AddRow(grid, "Класс бетона:", _concrete);
            AddRow(grid, "Класс арматуры:", _rebar);
            _percentRow = AddRow(grid, "Доля стыков в сечении, %:", _percent);
            AddRow(grid, "", _tension);
            AddRow(grid, "", _goodBond);
            _aciRows.Add(AddRow(grid, "ACI cb = min(до поверхности, половины шага), мм:", _aciCb));
            _aciRows.Add(AddRow(grid, "ACI Ktr, мм (0 — консервативно):", _aciKtr));
            _aciRows.Add(AddRow(grid, "As,provided / As,required:", _aciAsRatio));
            _aciRows.Add(AddRow(grid, "Покрытие арматуры:", _aciCoating));
            _aciRows.Add(AddRow(grid, "", _aciTopBar));
            _aciRows.Add(AddRow(grid, "", _aciLightweight));

            var title = new TextBlock { Text = "Результат", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };
            AddSpanning(grid, title);
            AddSpanning(grid, _result);
            AddSpanning(grid, _note);

            var close = new Button { Content = "Закрыть", Width = 90, IsCancel = true, IsDefault = true, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            close.Click += (s, e) => Close();
            AddSpanning(grid, close);

            DialogChrome.Setup(this, grid, "LapSplice");

            RefillClasses();
            _standard.SelectionChanged += (s, e) => { RefillClasses(); UpdateStandardOptions(); Recalculate(); };
            _eurocodeGeneration.SelectionChanged += (s, e) => Recalculate();
            _aciEdition.SelectionChanged += (s, e) => Recalculate();
            _diameter.SelectionChanged += (s, e) => Recalculate();
            _concrete.SelectionChanged += (s, e) => Recalculate();
            _rebar.SelectionChanged += (s, e) => Recalculate();
            _percent.TextChanged += (s, e) => Recalculate();
            _tension.Checked += (s, e) => { UpdateStandardOptions(); Recalculate(); };
            _tension.Unchecked += (s, e) => { UpdateStandardOptions(); Recalculate(); };
            _goodBond.Checked += (s, e) => Recalculate();
            _goodBond.Unchecked += (s, e) => Recalculate();
            _aciCb.TextChanged += (s, e) => Recalculate();
            _aciKtr.TextChanged += (s, e) => Recalculate();
            _aciAsRatio.TextChanged += (s, e) => Recalculate();
            _aciCoating.SelectionChanged += (s, e) => Recalculate();
            _aciTopBar.Checked += (s, e) => Recalculate();
            _aciTopBar.Unchecked += (s, e) => Recalculate();
            _aciLightweight.Checked += (s, e) => Recalculate();
            _aciLightweight.Unchecked += (s, e) => Recalculate();

            _ready = true;
            UpdateStandardOptions();
            Recalculate();
        }

        private static void AddItem(ComboBox combo, string text, object value)
        {
            combo.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        }

        private static T SelectedValue<T>(ComboBox combo) => (T)((ComboBoxItem)combo.SelectedItem).Tag;

        /// <summary>Классы бетона и арматуры зависят от нормы (у СП 63 и ШНК разные сопротивления и классы арматуры).</summary>
        private void RefillClasses()
        {
            var standard = SelectedValue<CalculationStandard>(_standard);
            bool useRbt = standard == CalculationStandard.Russian_SP63;
            bool useFck = standard == CalculationStandard.Global_Eurocode || standard == CalculationStandard.Global_ACI;
            bool useFy = standard == CalculationStandard.Global_ACI;

            int concreteIndex = _concrete.SelectedIndex >= 0 ? _concrete.SelectedIndex : 2;
            _concrete.Items.Clear();
            foreach (ConcreteClass c in NormData.ConcreteClasses(standard))
                AddItem(_concrete, useRbt ? $"{c.Name} (Rbt {c.RbtMpa:0.00})" : useFck ? $"{c.Name} (fck {c.FckMpa:0.0} МПа)" : $"{c.Name} (Rb {c.RbMpa:0.0})", c);
            _concrete.SelectedIndex = Math.Min(concreteIndex, _concrete.Items.Count - 1);

            _rebar.Items.Clear();
            foreach (RebarClass r in NormData.RebarClasses(standard))
                AddItem(_rebar, $"{r.Name} ({(useFy ? "fy" : "Rs")} {r.RsMpa:0})", r);
            _rebar.SelectedIndex = 0;
        }

        private Grid AddRow(Grid grid, string label, UIElement control)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var rowGrid = new Grid();
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
            rowGrid.Children.Add(text);

            if (control is FrameworkElement element) element.Margin = new Thickness(0, 4, 0, 4);
            Grid.SetColumn(control, 1);
            rowGrid.Children.Add(control);
            Grid.SetRow(rowGrid, row);
            grid.Children.Add(rowGrid);
            _row = grid.RowDefinitions.Count;
            return rowGrid;
        }

        private void AddSpanning(Grid grid, UIElement control)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(control, _row);
            Grid.SetColumn(control, 0);
            Grid.SetColumnSpan(control, 2);
            grid.Children.Add(control);
            _row++;
        }

        private void Recalculate()
        {
            if (!_ready || _concrete.SelectedItem == null || _rebar.SelectedItem == null) return;

            var standard = SelectedValue<CalculationStandard>(_standard);
            bool isGlobal = standard == CalculationStandard.Global_International;
            _goodBond.IsEnabled = isGlobal;
            _eurocodeGeneration.IsEnabled = standard == CalculationStandard.Global_Eurocode;

            if (!double.TryParse(_percent.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double percent) || percent < 0.0 || percent > 100.0)
            {
                ShowError("Доля стыков: введите число от 0 до 100.");
                return;
            }

            try
            {
                var concrete = SelectedValue<ConcreteClass>(_concrete);
                var rebar = SelectedValue<RebarClass>(_rebar);
                double strength = standard == CalculationStandard.Russian_SP63 ? concrete.RbtMpa
                    : standard == CalculationStandard.Global_Eurocode || standard == CalculationStandard.Global_ACI
                        ? concrete.FckMpa : concrete.RbMpa;

                SpliceResult r = _calculator.Calculate(standard, SelectedValue<double>(_diameter), strength, rebar.RsMpa, percent,
                    _tension.IsChecked == true, _goodBond.IsChecked == true, rebar.Eta1, rebar.IsPlain,
                    SelectedValue<AciCodeEdition>(_aciEdition), standard == CalculationStandard.Global_ACI && _tension.IsChecked == true ? ReadAciParameters() : null);

                var sb = new StringBuilder();
                sb.AppendLine($"Длина анкеровки: {r.BasicAnchorageLengthMm:0} мм ({r.BasicAnchorageLengthMm / r.BarDiameterMm:0.0}⌀)");
                sb.AppendLine($"Длина нахлёста: {r.LapSpliceLengthMm:0} мм ({r.LapSpliceLengthMm / r.BarDiameterMm:0.0}⌀)");
                foreach (string warning in r.Warnings) sb.AppendLine("⚠ " + warning);

                _result.SetResourceReference(TextBlock.ForegroundProperty, "PluginTextBrush");
                _result.Text = sb.ToString().TrimEnd();
                _note.Text = r.Note;
                if (standard == CalculationStandard.Global_Eurocode)
                    _note.Text += $" Выбрано поколение: {((ComboBoxItem)_eurocodeGeneration.SelectedItem).Content}; поколение не меняет формулу предварительной оценки.";
                _note.Foreground = r.IsVerified ? Brushes.Gray : Brushes.DarkOrange;
            }
            catch (ArgumentException ex)
            {
                ShowError(ex.Message);
            }
        }

        private void UpdateStandardOptions()
        {
            bool showEurocode = _standard.SelectedItem is ComboBoxItem item && item.Tag is CalculationStandard standard
                && standard == CalculationStandard.Global_Eurocode;
            bool showAci = _standard.SelectedItem is ComboBoxItem standardItem
                && standardItem.Tag is CalculationStandard selectedStandard
                && selectedStandard == CalculationStandard.Global_ACI;
            _eurocodeGenerationRow.Visibility = showEurocode ? Visibility.Visible : Visibility.Collapsed;
            _aciEditionRow.Visibility = showAci ? Visibility.Visible : Visibility.Collapsed;
            if (_percentRow.Children.Count > 0 && _percentRow.Children[0] is TextBlock percentLabel)
                percentLabel.Text = showAci ? "Доля стыкуемых стержней в зоне нахлёста, %:" : "Доля стыков в сечении, %:";
            foreach (Grid row in _aciRows)
                row.Visibility = showAci ? Visibility.Visible : Visibility.Collapsed;
            bool showTensionParameters = showAci && _tension.IsChecked == true;
            foreach (Grid row in _aciRows) row.IsEnabled = showTensionParameters;
        }

        private AciSpliceParameters ReadAciParameters()
        {
            return new AciSpliceParameters
            {
                CoverDimensionMm = ParseAciNumber(_aciCb, "cb"),
                ConfinementIndexMm = ParseAciNumber(_aciKtr, "Ktr"),
                AsProvidedToRequiredRatio = ParseAciNumber(_aciAsRatio, "As,provided / As,required"),
                EpoxyCondition = SelectedValue<AciEpoxyCondition>(_aciCoating),
                IsTopBar = _aciTopBar.IsChecked == true,
                IsLightweightConcrete = _aciLightweight.IsChecked == true
            };
        }

        private static double ParseAciNumber(TextBox field, string name)
        {
            if (!double.TryParse(field.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                throw new ArgumentException($"{name}: введите число.");
            return value;
        }

        private void ShowError(string message)
        {
            _result.Foreground = Brushes.Firebrick;
            _result.Text = message;
            _note.Text = "";
        }
    }
}
