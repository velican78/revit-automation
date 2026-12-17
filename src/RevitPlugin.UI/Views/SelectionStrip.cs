using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RevitPlugin.UI.Geometry;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    /// <summary>
    /// Верхняя строка окон: «Выбрать ▾» (на модели / уже выбранные / на виде / в проекте), «Выбрать повторно» и счётчик.
    /// Общая для всех команд плагина, чтобы выбор везде выглядел и работал одинаково.
    /// </summary>
    public sealed class SelectionStrip
    {
        private readonly TextBlock _count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        private PickSource _last = PickSource.Manual;

        public Grid Element { get; }

        public SelectionStrip(Action<PickSource> pick, bool allowViewAndProject = true, string emptyText = "Балки не выбраны")
        {
            _count.Text = emptyText;
            var choose = new Button { Content = "Выбрать ▾", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            var menu = new ContextMenu();
            AddItem(menu, "Выбрать на модели", PickSource.Manual, pick);
            AddItem(menu, "Взять уже выбранные", PickSource.CurrentSelection, pick);
            if (allowViewAndProject)
            {
                AddItem(menu, "Выбрать все на текущем виде", PickSource.ActiveView, pick);
                AddItem(menu, "Выбрать все в проекте", PickSource.WholeProject, pick);
            }
            choose.Click += (s, e) => { menu.PlacementTarget = choose; menu.IsOpen = true; };

            var again = new Button { Content = "Выбрать повторно", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 12, 0) };
            again.Click += (s, e) => { pick(_last); };

            Element = new Grid();
            for (int i = 0; i < 3; i++) Element.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(choose, 0);
            Grid.SetColumn(again, 1);
            Grid.SetColumn(_count, 2);
            Element.Children.Add(choose);
            Element.Children.Add(again);
            Element.Children.Add(_count);
        }

        private void AddItem(ContextMenu menu, string header, PickSource source, Action<PickSource> pick)
        {
            var item = new MenuItem { Header = header };
            item.Click += (s, e) => { _last = source; pick(source); };
            menu.Items.Add(item);
        }

        public void SetCount(string text) => _count.Text = text;
    }

    /// <summary>
    /// Прячет окно, выбирает элементы в контексте Revit (родной выбор Revit с панелью «Завершить / Отмена / Несколько»),
    /// затем возвращает окно. Esc или «Отмена» сначала спрашивают подтверждение.
    /// </summary>
    public sealed class BeamSelector
    {
        private readonly RevitActionRunner _runner;
        private readonly Window _window;
        private readonly string _title;
        private readonly Action<List<Autodesk.Revit.DB.FamilyInstance>> _onSelected;

        public BeamSelector(RevitActionRunner runner, Window window, string title, Action<List<Autodesk.Revit.DB.FamilyInstance>> onSelected)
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
                List<Autodesk.Revit.DB.FamilyInstance>? beams = null;
                try
                {
                    beams = Pick(app, source);
                }
                finally
                {
                    _window.Show();
                    _window.Activate();
                }
                if (beams != null) _onSelected(beams);
            });
        }

        private List<Autodesk.Revit.DB.FamilyInstance>? Pick(Autodesk.Revit.UI.UIApplication app, PickSource source)
        {
            Autodesk.Revit.UI.UIDocument uiDoc = app.ActiveUIDocument;
            while (true)
            {
                try
                {
                    return ElementPicker.PickBeams(uiDoc, source, true);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    if (ElementPicker.ConfirmCancel(_title)) return null;
                }
            }
        }
    }

    /// <summary>
    /// То же для плит перекрытия: прячет окно, запускает родной выбор Revit («Завершить / Отмена»),
    /// возвращает окно. Работает так же, как выбор колонн и балок.
    /// </summary>
    public sealed class FloorSelector
    {
        private readonly RevitActionRunner _runner;
        private readonly Window _window;
        private readonly string _title;
        private readonly Action<List<Autodesk.Revit.DB.Floor>> _onSelected;

        public FloorSelector(RevitActionRunner runner, Window window, string title, Action<List<Autodesk.Revit.DB.Floor>> onSelected)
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
                List<Autodesk.Revit.DB.Floor>? floors = null;
                try
                {
                    while (true)
                    {
                        try { floors = ElementPicker.PickFloors(app.ActiveUIDocument, source); break; }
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

                if (floors == null) return;
                if (floors.Count == 0)
                {
                    Autodesk.Revit.UI.TaskDialog.Show(_title, "Плиты перекрытия не найдены. Выделите плиту или выберите другой способ.");
                    return;
                }
                _onSelected(floors);
            });
        }
    }
}
