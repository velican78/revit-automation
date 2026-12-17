using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;

namespace RevitPlugin.UI.Infrastructure
{
    /// <summary>
    /// Запуск немодальных окон плагина в одном экземпляре: повторное нажатие кнопки на ленте возвращает уже открытое окно
    /// (разворачивает свёрнутое и выводит вперёд), а не создаёт копию.
    /// </summary>
    public static class DialogLauncher
    {
        private static readonly Dictionary<Type, Window> OpenWindows = new Dictionary<Type, Window>();

        public static void ShowSingle<T>(IntPtr owner, Func<T> create) where T : Window
        {
            if (OpenWindows.TryGetValue(typeof(T), out Window? existing) && existing.IsLoaded)
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                if (!existing.IsVisible) existing.Show();
                existing.Activate();
                return;
            }

            T dialog = create();
            new WindowInteropHelper(dialog).Owner = owner;
            dialog.Closed += (s, e) => OpenWindows.Remove(typeof(T));
            OpenWindows[typeof(T)] = dialog;
            dialog.Show();
        }
    }
}
