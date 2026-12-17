using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitPlugin.UI.Infrastructure;
using RevitPlugin.UI.Views;

namespace RevitPlugin.UI.Commands
{
    [Transaction(TransactionMode.Manual)]
    public class SlabExtraReinforcementCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                DialogLauncher.ShowSingle(commandData.Application.GetMainWindowHandle(), () => new SlabExtraReinforcementDialog(RevitActionRunner.Create()));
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

