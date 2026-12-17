using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RevitPlugin.UI.Infrastructure;

namespace RevitPlugin.UI.Views
{
    /// <summary>
    /// Общие свойства окон плагина: изменяемый размер (содержимое масштабируется вместе с окном),
    /// запоминание размера и положения между запусками.
    /// </summary>
    public static class DialogChrome
    {
        private static Exception? _lastReported;
        private static readonly HashSet<Window> SkipConfirm = new HashSet<Window>();

        /// <summary>Закрыть окно без вопроса (например, после успешного создания арматуры).</summary>
        public static void CloseWithoutConfirm(Window window)
        {
            SkipConfirm.Add(window);
            window.Close();
        }

        private static bool ConfirmClose(Window window)
        {
            return MessageBox.Show(window, "Закрыть окно? Несохранённые настройки будут потеряны.", "Kushon BIM Suite",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        private static string SettingsPath => System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TY_Extensions", "window-sizes.txt");

        public static void Setup(Window window, UIElement root, string key)
        {
            Rect work = SystemParameters.WorkArea;
            window.ResizeMode = ResizeMode.CanResize;
            window.MaxWidth = work.Width;
            window.MaxHeight = work.Height;
            window.MinWidth = 420;
            window.MinHeight = 320;
            window.Content = new Viewbox { Child = root, Stretch = Stretch.Uniform };
            ThemeManager.Register(window);

            // Страховка: необработанная ошибка в обработчике окна не должна ронять Revit — показываем сообщение.
            DispatcherUnhandledExceptionEventHandler guard = (s, e) =>
            {
                e.Handled = true;
                if (ReferenceEquals(e.Exception, _lastReported)) return;
                _lastReported = e.Exception;
                MessageBox.Show(window, "Ошибка в окне плагина: " + e.Exception.Message, "Kushon BIM Suite", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.OK);
            };
            window.Dispatcher.UnhandledException += guard;
            window.Closed += (s, e) => window.Dispatcher.UnhandledException -= guard;

            Restore(window, key, work);
            window.Closing += (s, e) =>
            {
                // Esc, крестик и «Закрыть» сначала спрашивают, закрывать ли окно
                if (!SkipConfirm.Contains(window) && !ConfirmClose(window))
                {
                    e.Cancel = true;
                    return;
                }
                Save(window, key);
            };
        }

        private static void Restore(Window window, string key, Rect work)
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                foreach (string line in File.ReadAllLines(SettingsPath))
                {
                    string[] p = line.Split('|');
                    if (p.Length != 5 || p[0] != key) continue;

                    double left = double.Parse(p[1], CultureInfo.InvariantCulture);
                    double top = double.Parse(p[2], CultureInfo.InvariantCulture);
                    double width = double.Parse(p[3], CultureInfo.InvariantCulture);
                    double height = double.Parse(p[4], CultureInfo.InvariantCulture);

                    width = Math.Max(window.MinWidth, Math.Min(width, work.Width));
                    height = Math.Max(window.MinHeight, Math.Min(height, work.Height));
                    left = Math.Max(work.Left, Math.Min(left, work.Left + work.Width - width));
                    top = Math.Max(work.Top, Math.Min(top, work.Top + work.Height - height));

                    window.SizeToContent = SizeToContent.Manual;
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = left;
                    window.Top = top;
                    window.Width = width;
                    window.Height = height;
                    return;
                }
            }
            catch (Exception)
            {
                // повреждённый файл настроек не должен мешать открытию окна
            }
        }

        private static void Save(Window window, string key)
        {
            try
            {
                if (window.WindowState != WindowState.Normal || window.ActualWidth < 100 || window.ActualHeight < 100) return;

                var lines = new List<string>();
                if (File.Exists(SettingsPath))
                    foreach (string line in File.ReadAllLines(SettingsPath))
                        if (!line.StartsWith(key + "|", StringComparison.Ordinal)) lines.Add(line);

                lines.Add(string.Join("|", key,
                    window.Left.ToString(CultureInfo.InvariantCulture), window.Top.ToString(CultureInfo.InvariantCulture),
                    window.ActualWidth.ToString(CultureInfo.InvariantCulture), window.ActualHeight.ToString(CultureInfo.InvariantCulture)));

                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsPath)!);
                File.WriteAllLines(SettingsPath, lines);
            }
            catch (Exception)
            {
                // не удалось сохранить размер — не страшно
            }
        }
    }
}
