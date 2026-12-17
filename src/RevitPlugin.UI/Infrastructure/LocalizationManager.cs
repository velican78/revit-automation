using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RevitPlugin.UI.Infrastructure
{
    public enum PluginLanguage
    {
        Russian,
        UzbekCyrillic,
        UzbekLatin,
        Turkish,
        Kazakh,
        English,
        Tajik,
        Kyrgyz,
        Azerbaijani,
        Armenian
    }

    public static class LocalizationManager
    {
        private static readonly Dictionary<string, string[]> Text = BuildText();
        private static readonly Dictionary<string, string> OriginalText = BuildOriginalText();
        private static readonly ConditionalWeakTable<DependencyObject, HashSet<DependencyProperty>> Watched =
            new ConditionalWeakTable<DependencyObject, HashSet<DependencyProperty>>();

        public static string LanguageName(PluginLanguage language)
        {
            switch (language)
            {
                case PluginLanguage.UzbekCyrillic: return "Ўзбекча (кирилл)";
                case PluginLanguage.UzbekLatin: return "O'zbekcha (lotin)";
                case PluginLanguage.Turkish: return "Türkçe";
                case PluginLanguage.Kazakh: return "Қазақша";
                case PluginLanguage.English: return "English";
                case PluginLanguage.Tajik: return "Тоҷикӣ";
                case PluginLanguage.Kyrgyz: return "Кыргызча";
                case PluginLanguage.Azerbaijani: return "Azərbaycanca";
                case PluginLanguage.Armenian: return "Հայերեն";
                default: return "Русский";
            }
        }

        public static string Translate(string value)
        {
            if (ThemeManager.Settings.Language == PluginLanguage.Russian)
                return OriginalText.TryGetValue(value, out string? originalRussian) ? originalRussian : value;
            if (!Text.TryGetValue(value, out string[]? translations))
            {
                if (!OriginalText.TryGetValue(value, out string? original) || !Text.TryGetValue(original, out translations))
                    return value;
            }
            return translations[(int)ThemeManager.Settings.Language - 1];
        }

        internal static void Apply(Window window)
        {
            window.Title = Translate(window.Title);
            Visit(window);
        }

        private static void Visit(DependencyObject node)
        {
            if (node is TextBlock textBlock)
            {
                textBlock.Text = Translate(textBlock.Text);
                Watch(textBlock, TextBlock.TextProperty, value => textBlock.Text = Translate(value));
            }
            if (node is ContentControl contentControl && contentControl.Content is string content)
            {
                contentControl.Content = Translate(content);
                Watch(contentControl, ContentControl.ContentProperty, value =>
                {
                    if (value is string text) contentControl.Content = Translate(text);
                });
            }
            if (node is HeaderedItemsControl headered && headered.Header is string header)
            {
                headered.Header = Translate(header);
                Watch(headered, HeaderedItemsControl.HeaderProperty, value =>
                {
                    if (value is string text) headered.Header = Translate(text);
                });
            }
            if (node is FrameworkElement element)
            {
                if (element.ToolTip is string tip) element.ToolTip = Translate(tip);
                element.Loaded -= OnLoaded;
                element.Loaded += OnLoaded;
            }

            foreach (object child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject dependency) Visit(dependency);
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is DependencyObject node) Visit(node);
        }

        private static void Watch(DependencyObject element, DependencyProperty property, Action<string> apply)
        {
            DependencyPropertyDescriptor? descriptor = DependencyPropertyDescriptor.FromProperty(property, element.GetType());
            if (descriptor == null) return;
            HashSet<DependencyProperty> properties = Watched.GetValue(element, _ => new HashSet<DependencyProperty>());
            if (!properties.Add(property)) return;
            EventHandler handler = (sender, args) =>
            {
                object? value = element.GetValue(property);
                if (value is string text)
                {
                    string translated = Translate(text);
                    if (!string.Equals(text, translated, StringComparison.Ordinal)) apply(translated);
                }
            };
            descriptor.AddValueChanged(element, handler);
        }

        private static Dictionary<string, string[]> BuildText()
        {
            var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
            Add(result, "Kushon BIM Suite — Настройки",
                "Kushon BIM Suite — Созламалар", "Kushon BIM Suite — Sozlamalar", "Kushon BIM Suite — Ayarlar",
                "Kushon BIM Suite — Баптаулар", "Kushon BIM Suite — Settings", "Kushon BIM Suite — Танзимот",
                "Kushon BIM Suite — Жөндөөлөр", "Kushon BIM Suite — Parametrlər", "Kushon BIM Suite — Կարգավորումներ");
            Add(result, "Kushon BIM Suite — Оформление",
                "Kushon BIM Suite — Кўриниши", "Kushon BIM Suite — Ko'rinish", "Kushon BIM Suite — Görünüm",
                "Kushon BIM Suite — Безендіру", "Kushon BIM Suite — Appearance", "Kushon BIM Suite — Намуди зоҳирӣ",
                "Kushon BIM Suite — Көрүнүш", "Kushon BIM Suite — Görünüş", "Kushon BIM Suite — Արտաքին տեսք");
            Add(result, "НАСТРОЙТЕ СВОЙ ИНТЕРФЕЙС",
                "ИНТЕРФЕЙСИНГИЗНИ СОЗЛАНГ", "INTERFEYSINGIZNI SOZLANG", "ARAYÜZÜNÜZÜ ÖZELLEŞTİRİN",
                "ИНТЕРФЕЙСІҢІЗДІ БАПТАҢЫЗ", "CUSTOMIZE YOUR INTERFACE", "ИНТЕРФЕЙСИ ХУДРО ТАНЗИМ КУНЕД",
                "ИНТЕРФЕЙСИҢИЗДИ ЖӨНДӨҢҮЗ", "İ interfeysinizi fərdiləşdirin", "ԿԱՐԳԱՎՈՐԵՔ ՁԵՐ ՄԻՋԵՐԵՍԸ");
            Add(result, "Оформление Kushon BIM Suite",
                "Kushon BIM Suite кўриниши", "Kushon BIM Suite ko'rinishi", "Kushon BIM Suite görünümü",
                "Kushon BIM Suite безендіруі", "Kushon BIM Suite appearance", "Намуди Kushon BIM Suite",
                "Kushon BIM Suite көрүнүшү", "Kushon BIM Suite görünüşü", "Kushon BIM Suite-ի ձևավորում");
            Add(result, "ТЕМА И СТИЛЬ",
                "МАВЗУ ВА УСЛУБ", "MAVZU VA USLUB", "TEMA VE STİL", "ТАҚЫРЫП ПЕН СТИЛЬ",
                "THEME AND STYLE", "МАВЗӮЪ ВА УСЛУБ", "ТЕМА ЖАНА СТИЛЬ", "MÖVZU VƏ ÜSLUB", "ԹԵՄԱ ԵՎ ՈՃ");
            Add(result, "АКЦЕНТ И ЦВЕТОВАЯ ПАЛИТРА",
                "АКЦЕНТ РАНГИ ВА РАНГЛАР ПАЛИТРАСИ", "ASOSIY RANG VA PALET", "VURGU RENGİ VE PALET",
                "ЕКПІН ТҮСІ ЖӘНЕ ПАЛИТРА", "ACCENT AND COLOR PALETTE", "РАНГИ ТАЪКИДӢ ВА ПАЛИТРА",
                "АКЦЕНТ ТҮСҮ ЖАНА ПАЛИТРА", "VURĞU RƏNGİ VƏ PALET", "ՇԵՇՏԱԴՐՄԱՆ ԳՈՒՅՆ ԵՎ ՆԵՐԿԱՊՆԱԿ");
            Add(result, "Цветовая тема", "Мавзу ранги", "Mavzu rangi", "Renk teması", "Түс тақырыбы",
                "Color theme", "Ранги мавзӯъ", "Тема түсү", "Rəng mövzusu", "Գունային թեմա");
            Add(result, "Стиль интерфейса", "Интерфейс услуби", "Interfeys uslubi", "Arayüz stili",
                "Интерфейс стилі", "Interface style", "Услуби интерфейс", "Интерфейс стили",
                "İnterfeys üslubu", "Միջերեսի ոճ");
            Add(result, "Акцентный цвет", "Акцент ранги", "Asosiy rang", "Vurgu rengi", "Екпін түсі",
                "Accent color", "Ранги таъкидӣ", "Акцент түсү", "Vurğu rəngi", "Շեշտադրման գույն");
            Add(result, "Спектр и HEX…", "Спектр ва HEX…", "Spektr va HEX…", "Spektrum ve HEX…",
                "Спектр және HEX…", "Spectrum and HEX…", "Спектр ва HEX…", "Спектр жана HEX…",
                "Spektr və HEX…", "Սպեկտր և HEX…");
            Add(result, "Готово", "Тайёр", "Tayyor", "Tamam", "Дайын", "Done", "Тайёр", "Даяр", "Hazır", "Պատրաստ է");
            Add(result, "Выбор применяется сразу ко всем открытым окнам и сохраняется для следующих запусков.",
                "Танлов барча очиқ ойнага дарҳол қўлланади ва кейинги ишга туширишлар учун сақланади.",
                "Tanlov darhol barcha ochiq oynalarga qo'llanadi va keyingi ishga tushirishlar uchun saqlanadi.",
                "Seçim tüm açık pencerelere hemen uygulanır ve sonraki başlatmalar için kaydedilir.",
                "Таңдау барлық ашық терезелерге бірден қолданылады және келесі іске қосулар үшін сақталады.",
                "The selection applies to all open windows immediately and is saved for future launches.",
                "Интихоб фавран ба ҳамаи тирезаҳои кушода татбиқ мешавад ва барои оғозҳои оянда нигоҳ дошта мешавад.",
                "Тандоо бардык ачык терезелерге дароо колдонулат жана кийинки иштетүүлөр үчүн сакталат.",
                "Seçim dərhal bütün açıq pəncərələrə tətbiq olunur və növbəti başladılmalar üçün saxlanılır.",
                "Ընտրությունը անմիջապես կիրառվում է բոլոր բաց պատուհանների վրա և պահպանվում հետագա գործարկումների համար.");
            Add(result, "Светлая", "Ёруғ", "Yorug'", "Açık", "Ашық", "Light", "Равшан", "Жарык", "Açıq", "Բաց");
            Add(result, "Тёмная", "Қоронғи", "To'q", "Koyu", "Қараңғы", "Dark", "Торик", "Караңгы", "Tünd", "Մուգ");
            Add(result, "Авто — как в Windows", "Автоматик — Windows каби", "Avto — Windows kabi", "Otomatik — Windows gibi",
                "Авто — Windows жүйесіндегідей", "Automatic — follow Windows", "Худкор — монанди Windows",
                "Авто — Windows сыяктуу", "Avtomatik — Windows kimi", "Ավտոմատ — ինչպես Windows-ում");
            Add(result, "Технический — карточки и ясная иерархия",
                "Техник — карточкалар ва аниқ иерархия", "Texnik — kartalar va aniq tuzilma",
                "Teknik — kartlar ve net hiyerarşi", "Техникалық — карточкалар және анық құрылым",
                "Technical — cards and clear hierarchy", "Техникӣ — кортҳо ва сохтори равшан",
                "Техникалык — карточкалар жана так түзүлүш", "Texniki — kartlar və aydın iyerarxiya",
                "Տեխնիկական՝ քարտեր և հստակ կառուցվածք");
            Add(result, "Индустриальный — графит и чёткие границы",
                "Саноат услуби — графит ва аниқ чегаралар", "Sanoat — grafit va aniq chegaralar",
                "Endüstriyel — grafit ve belirgin sınırlar", "Өндірістік — графит және айқын жиектер",
                "Industrial — graphite and strong borders", "Саноатӣ — графит ва ҳудудҳои равшан",
                "Өндүрүштүк — графит жана так чектер", "Sənaye — qrafit və aydın sərhədlər",
                "Արդյունաբերական՝ գրաֆիտ և ընդգծված սահմաններ");
            Add(result, "Минималистичный — чистые поверхности",
                "Минималистик — тоза юзалар", "Minimalistik — toza yuzalar",
                "Minimalist — sade yüzeyler", "Минималистік — таза беттер",
                "Minimal — clean surfaces", "Минималистӣ — сатҳҳои тоза",
                "Минималисттик — таза беттер", "Minimalist — təmiz səthlər",
                "Մինիմալիստական՝ մաքուր մակերեսներ");
            Add(result, "Пользовательский цвет…", "Бошқа ранг…", "Maxsus rang…", "Özel renk…",
                "Таңдамалы түс…", "Custom color…", "Ранги фармоишӣ…", "Ыңгайлаштырылган түс…",
                "Fərdi rəng…", "Հատուկ գույն…");
            Add(result, "Выбор акцентного цвета", "Акцент рангини танлаш", "Asosiy rangni tanlash",
                "Vurgu rengini seçin", "Екпін түсін таңдау", "Choose accent color", "Интихоби ранги таъкидӣ",
                "Акцент түсүн тандоо", "Vurğu rəngini seçin", "Ընտրել շեշտադրման գույնը");
            Add(result, "Цветовой спектр", "Ранглар спектри", "Rang spektri", "Renk spektrumu",
                "Түс спектрі", "Color spectrum", "Спектри ранг", "Түс спектри", "Rəng spektri", "Գունային սպեկտր");
            Add(result, "Готовые цвета", "Тайёр ранглар", "Tayyor ranglar", "Hazır renkler",
                "Дайын түстер", "Preset colors", "Рангҳои омода", "Даяр түстөр", "Hazır rənglər", "Պատրաստի գույներ");
            Add(result, "Применить", "Қўллаш", "Qo'llash", "Uygula", "Қолдану", "Apply",
                "Татбиқ кардан", "Колдонуу", "Tətbiq et", "Կիրառել");
            Add(result, "Отмена", "Бекор қилиш", "Bekor qilish", "İptal", "Болдырмау", "Cancel",
                "Бекор кардан", "Жокко чыгаруу", "Ləğv et", "Չեղարկել");
            Add(result, "Введите цвет в формате #RRGGBB.",
                "Рангни #RRGGBB форматида киритинг.", "#RRGGBB formatida rang kiriting.",
                "#RRGGBB biçiminde bir renk girin.", "#RRGGBB пішіміндегі түсті енгізіңіз.",
                "Enter a color in #RRGGBB format.", "Рангро бо формати #RRGGBB ворид кунед.",
                "#RRGGBB форматындагы түстү киргизиңиз.", "#RRGGBB formatında rəng daxil edin.",
                "#RRGGBB форматында түс енгізіңіз.");
            Add(result, "Весь плагин: лента, окна, ошибки, отчёты и ведомости",
                "Бутун плагин: лента, ойна ва диалоглар, хатолар, ҳисоботлар ва ведомостлар",
                "Butun plagin: lenta, oynalar, xatolar, hisobotlar va vedomostlar",
                "Tüm eklenti: şerit, pencereler, hatalar, raporlar ve çizelgeler",
                "Бүкіл плагин: таспа, терезелер, қателер, есептер және ведомостар",
                "Entire plugin: ribbon, dialogs, errors, reports, and schedules",
                "Тамоми плагин: лента, тирезаҳо, хатоҳо, ҳисоботҳо ва ведомостҳо",
                "Бүт плагин: тасма, терезелер, каталар, отчеттор жана ведомосттор",
                "Bütün plagin: lent, pəncərələr, xətalar, hesabatlar və cədvəllər",
                "Ամբողջ հավելվածը՝ ժապավեն, պատուհաններ, սխալներ, հաշվետվություններ և ցուցակներ");

            return result;
        }

        private static Dictionary<string, string> BuildOriginalText()
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string[]> entry in Text)
                foreach (string translation in entry.Value)
                    if (!result.ContainsKey(translation)) result.Add(translation, entry.Key);
            return result;
        }

        private static void Add(Dictionary<string, string[]> dictionary, string source, params string[] translations)
        {
            if (translations.Length != 9) throw new ArgumentException("Каждой строке локализации нужны переводы на все языки.");
            dictionary.Add(source, translations);
        }
    }
}
