using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RevitPlugin.Contracts
{
    /// <summary>
    /// Именованные профили настроек окна (например «Балки 300×500», «Колонны»): набор пар «ключ = значение».
    /// Хранится в одном текстовом файле на окно; повреждённые строки пропускаются, файл не обязателен.
    /// Формат: «#last=имя» (последний использованный), затем блоки «[имя]» со строками «ключ=значение».
    /// </summary>
    public sealed class ProfileStore
    {
        private readonly string _path;
        private readonly SortedDictionary<string, Dictionary<string, string>> _profiles = new SortedDictionary<string, Dictionary<string, string>>(StringComparer.CurrentCultureIgnoreCase);

        public ProfileStore(string path)
        {
            _path = path;
            Load();
        }

        public static string DefaultPath(string dialogKey)
            => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TY_Extensions", "Profiles", dialogKey + ".profiles");

        public string? LastName { get; private set; }

        public IReadOnlyList<string> Names => _profiles.Keys.ToList();

        public static string NormalizeName(string name)
            => string.Join(" ", (name ?? "").Replace('\r', ' ').Replace('\n', ' ').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

        public bool TryGet(string name, out Dictionary<string, string> values)
        {
            if (_profiles.TryGetValue(NormalizeName(name), out Dictionary<string, string>? found))
            {
                values = new Dictionary<string, string>(found);
                return true;
            }
            values = new Dictionary<string, string>();
            return false;
        }

        /// <summary>Сохраняет профиль и запоминает его как последний. Бросает ArgumentException при пустом имени, IOException при ошибке записи.</summary>
        public void Save(string name, IDictionary<string, string> values)
        {
            string key = NormalizeName(name);
            if (key.Length == 0) throw new ArgumentException("Введите имя профиля.");
            _profiles[key] = new Dictionary<string, string>(values);
            LastName = key;
            Write();
        }

        public bool Delete(string name)
        {
            string key = NormalizeName(name);
            bool removed = _profiles.Remove(key);
            if (removed)
            {
                if (string.Equals(LastName, key, StringComparison.CurrentCultureIgnoreCase)) LastName = null;
                Write();
            }
            return removed;
        }

        /// <summary>Запоминает профиль как последний (загружается автоматически при открытии окна).</summary>
        public void MarkLast(string name)
        {
            string key = NormalizeName(name);
            if (!_profiles.ContainsKey(key)) return;
            LastName = key;
            Write();
        }

        private void Load()
        {
            _profiles.Clear();
            LastName = null;
            if (!File.Exists(_path)) return;

            string[] lines;
            try { lines = File.ReadAllLines(_path, Encoding.UTF8); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            Dictionary<string, string>? current = null;
            foreach (string raw in lines)
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                if (line.StartsWith("#last=", StringComparison.Ordinal)) { LastName = Unescape(line.Substring(6)); continue; }
                if (line[0] == '[' && line[line.Length - 1] == ']')
                {
                    string name = NormalizeName(Unescape(line.Substring(1, line.Length - 2)));
                    current = name.Length > 0 ? new Dictionary<string, string>() : null;
                    if (current != null) _profiles[name] = current;
                    continue;
                }
                int eq = line.IndexOf('=');
                if (current != null && eq > 0) current[Unescape(line.Substring(0, eq))] = Unescape(line.Substring(eq + 1));
            }
            if (LastName != null && !_profiles.ContainsKey(LastName)) LastName = null;
        }

        private void Write()
        {
            var sb = new StringBuilder();
            if (LastName != null) sb.AppendLine("#last=" + Escape(LastName));
            foreach (var profile in _profiles)
            {
                sb.AppendLine("[" + Escape(profile.Key) + "]");
                foreach (var pair in profile.Value) sb.AppendLine(Escape(pair.Key) + "=" + Escape(pair.Value));
                sb.AppendLine();
            }

            string? directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
            File.Copy(temp, _path, true);
            File.Delete(temp);
        }

        private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n");

        private static string Unescape(string value)
        {
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\' && i + 1 < value.Length)
                {
                    char next = value[++i];
                    sb.Append(next == 'n' ? '\n' : next == 'r' ? '\r' : next);
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
