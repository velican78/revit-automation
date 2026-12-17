using RevitPlugin.UI.Infrastructure;
using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitPlugin.UI.Views;

namespace RevitPlugin.UI.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class PluginSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                var dialog = new PluginSettingsDialog();
                new WindowInteropHelper(dialog).Owner = commandData.Application.GetMainWindowHandle();
                dialog.ShowDialog();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}

