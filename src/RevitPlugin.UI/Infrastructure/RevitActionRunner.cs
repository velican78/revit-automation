using System;
using Autodesk.Revit.UI;

namespace RevitPlugin.UI.Infrastructure
{
    /// <summary>
    /// Выполняет действие в контексте Revit API из немодального окна (через ExternalEvent).
    /// Создавать нужно внутри Execute команды. Выбор элементов, запущенный отсюда, Revit показывает
    /// с родной панелью «Завершить / Отмена / Несколько» на ленте.
    /// </summary>
    public sealed class RevitActionRunner : IExternalEventHandler
    {
        private readonly ExternalEvent _event;
        private Action<UIApplication>? _action;

        private RevitActionRunner()
        {
            _event = ExternalEvent.Create(this);
        }

        public static RevitActionRunner Create() => new RevitActionRunner();

        public void Run(Action<UIApplication> action)
        {
            _action = action;
            _event.Raise();
        }

        public void Execute(UIApplication app)
        {
            Action<UIApplication>? action = _action;
            _action = null;
            try
            {
                action?.Invoke(app);
            }
            catch (Exception ex)
            {
                // ошибка внутри ExternalEvent не должна ронять Revit
                TaskDialog.Show("Kushon BIM Suite", "Ошибка: " + ex.Message);
            }
        }

        public string GetName() => "Kushon BIM Suite";
    }
}
