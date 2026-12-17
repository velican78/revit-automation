using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using RevitPlugin.App.Diagnostics;
using RevitPlugin.UI.Commands;
using Serilog;

namespace RevitPlugin.App
{
    public class App : IExternalApplication
    {
        private const string TabName = "Kushon BIM Suite";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                RevitLogger.Initialize();

                // Вкладка может уже существовать (например, при загрузке нескольких аддинов)
                try { application.CreateRibbonTab(TabName); } catch (Exception) { }

                RibbonPanel calculations = application.CreateRibbonPanel(TabName, "Расчёты");
                RibbonPanel reinforcement = application.CreateRibbonPanel(TabName, "Армирование");
                RibbonPanel documentation = application.CreateRibbonPanel(TabName, "Документация");
                RibbonPanel settings = application.CreateRibbonPanel(TabName, "Настройки");

                // Команды лежат в сборке RevitPlugin.UI, а не в RevitPlugin.App
                calculations.AddItem(CreateButton("btnLapSplice", "Нахлёст\nарматуры", typeof(RebarLapSpliceCommand), "lapsplice",
                    "Анкеровка и нахлёст арматуры по ШНК, СП 63 и другим нормам."));
                reinforcement.AddItem(CreateButton("btnFrogChairs", "Армирование\nплиты", typeof(FrogChairsCommand), "frogs",
                    "Армирование верхней и нижней сеток плиты; расчёт опорных «лягушек»."));
                reinforcement.AddItem(CreateButton("btnSlabExtra", "Усиление\nплиты", typeof(SlabExtraReinforcementCommand), "frogs",
                    "Усиливающие сетки в заданных местах и надопорные стержни вдоль балок для уже армированной плиты."));
                reinforcement.AddItem(CreateButton("btnBeamReinforcement", "Армирование\nбалки", typeof(BeamReinforcementCommand), "beams",
                    "Продольная арматура, хомуты, ярусы и соединение стержней балки."));
                reinforcement.AddItem(CreateButton("btnColumnReinforcement", "Армирование\nколонны", typeof(ColumnReinforcementCommand), "columns",
                    "Продольная арматура по периметру и хомуты с зонами сгущения прямоугольных колонн; создание в модели."));
                reinforcement.AddItem(CreateButton("btnBeamJoints", "Узлы\nбалок", typeof(BeamJointsCommand), "joints",
                    "Усиление Г-, Т-образных узлов и пересечений балок."));
                documentation.AddItem(CreateButton("btnReinforcementDocumentation", "Документация\nармирования", typeof(ReinforcementDocumentationCommand), "columns",
                    "Виды, спецификации, листы и CSV для уже армированных балок, колонн и плит."));
                settings.AddItem(CreateButton("btnPluginSettings", "Общие\nнастройки", typeof(PluginSettingsCommand), "settings",
                    "Название, цветовая тема и акцентный цвет Kushon BIM Suite."));

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Ошибка инициализации плагина");
                TaskDialog.Show("Ошибка инициализации", ex.ToString());
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            RevitLogger.Shutdown();
            return Result.Succeeded;
        }

        private static PushButtonData CreateButton(string name, string text, Type commandType, string icon, string toolTip)
        {
            var data = new PushButtonData(name, text, commandType.Assembly.Location, commandType.FullName!)
            {
                ToolTip = toolTip,
                LargeImage = LoadIcon(icon + "32.png"),
                Image = LoadIcon(icon + "16.png")
            };
            return data;
        }

        private static BitmapImage? LoadIcon(string fileName)
        {
            try
            {
                using (Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TYIcons." + fileName))
                {
                    if (stream == null) return null;

                    var image = new BitmapImage();
                    image.BeginInit();
                    image.StreamSource = stream;
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Не удалось загрузить значок {Icon}", fileName);
                return null;
            }
        }
    }
}
