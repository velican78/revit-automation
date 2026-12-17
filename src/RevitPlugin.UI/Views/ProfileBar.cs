using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using RevitPlugin.Contracts;

namespace RevitPlugin.UI.Views
{
    /// <summary>
    /// Строка «Профиль: [имя ▾] Загрузить / Сохранить / Удалить». Профиль — все настройки окна под именем
    /// (например «Балки 300×500», «Колонны»). Последний использованный профиль загружается при открытии окна.
    /// Общая для окон плагина: окно даёт только «снять настройки» и «применить настройки».
    /// </summary>
    public sealed class ProfileBar
    {
        private readonly ProfileStore _store;
        private readonly ComboBox _combo = new ComboBox { IsEditable = true, MinWidth = 200, Margin = new Thickness(0, 0, 8, 0) };
        private readonly Func<Dictionary<string, string>> _capture;
        private readonly Action<Dictionary<string, string>> _apply;

        public StackPanel Element { get; }

        public ProfileBar(string dialogKey, Func<Dictionary<string, string>> capture, Action<Dictionary<string, string>> apply)
        {
            _store = new ProfileStore(ProfileStore.DefaultPath(dialogKey));
            _capture = capture;
            _apply = apply;

            var load = new Button { Content = "Загрузить", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) };
            var save = new Button { Content = "Сохранить", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Сохранить текущие настройки под именем из поля (новое имя — новый профиль)" };
            var delete = new Button { Content = "Удалить", Padding = new Thickness(10, 3, 10, 3) };
            load.Click += (s, e) => Load();
            save.Click += (s, e) => Save();
            delete.Click += (s, e) => Delete();

            Element = new StackPanel { Orientation = Orientation.Horizontal };
            Element.Children.Add(new TextBlock { Text = "Профиль:", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            Element.Children.Add(_combo);
            Element.Children.Add(load);
            Element.Children.Add(save);
            Element.Children.Add(delete);

            Refresh(_store.LastName);
        }

        /// <summary>Применяет последний использованный профиль (вызывать после создания окна).</summary>
        public void LoadLast()
        {
            string? last = _store.LastName;
            if (last != null && _store.TryGet(last, out Dictionary<string, string> values))
            {
                _apply(values);
                Refresh(last);
            }
        }

        private void Refresh(string? select)
        {
            _combo.Items.Clear();
            foreach (string name in _store.Names) _combo.Items.Add(name);
            _combo.Text = select ?? "";
        }

        private MessageBoxResult Show(string text, MessageBoxButton buttons, MessageBoxImage image)
        {
            Window? owner = Window.GetWindow(Element);
            return owner != null
                ? MessageBox.Show(owner, text, "Профили", buttons, image)
                : MessageBox.Show(text, "Профили", buttons, image);
        }

        private void Load()
        {
            string name = ProfileStore.NormalizeName(_combo.Text);
            if (!_store.TryGet(name, out Dictionary<string, string> values))
            {
                Show(name.Length == 0 ? "Выберите профиль в списке." : $"Профиль «{name}» не найден.", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _apply(values);
            try { _store.MarkLast(name); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* последний профиль не запомнился — не критично */ }
            Refresh(name);
        }

        private void Save()
        {
            string name = ProfileStore.NormalizeName(_combo.Text);
            if (name.Length == 0)
            {
                Show("Введите имя профиля в поле (например «Балки 300×500» или «Колонны») и нажмите «Сохранить».", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_store.TryGet(name, out _)
                && Show($"Профиль «{name}» уже есть. Заменить текущими настройками?", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;

            try
            {
                _store.Save(name, _capture());
                Refresh(name);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Show("Не удалось сохранить профиль: " + ex.Message, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Delete()
        {
            string name = ProfileStore.NormalizeName(_combo.Text);
            if (!_store.TryGet(name, out _))
            {
                Show("Выберите профиль в списке.", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (Show($"Удалить профиль «{name}»?", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

            try
            {
                _store.Delete(name);
                Refresh(null);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Show("Не удалось удалить профиль: " + ex.Message, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
