using System;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using View = Autodesk.Revit.DB.View;

[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.0.0")]

namespace A101.RevitNamingAudit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class CheckSchedules : IExternalCommand
    {
        private static ResultsDialog activeReport;
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument ui = data.Application.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument)
            { TaskDialog.Show("Naming Audit", "Откройте проект Revit с нужными спецификациями."); return Result.Cancelled; }
            try
            {
                Document doc = ui.Document;
                var schedules = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                    .Where(s => !s.IsTemplate && !s.IsTitleblockRevisionSchedule && !s.Definition.IsKeySchedule)
                    .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (schedules.Count == 0) { TaskDialog.Show("Naming Audit", "Нет доступных спецификаций."); return Result.Cancelled; }
                var owner = new RevitWindow(data.Application.MainWindowHandle);
                AuditResult audit;
                using (var picker = new SchedulePicker(schedules, doc.ActiveView.Id.Value))
                {
                    if (picker.ShowDialog(owner) != DialogResult.OK) return Result.Cancelled;
                    audit = Audit.Run(doc, picker.SelectedSchedules);
                }
                if (activeReport != null && !activeReport.IsDisposed) activeReport.Close();
                var form = new ResultsDialog(audit);
                NavigationHandler navigation = null;
                try
                {
                    navigation = new NavigationHandler(ui, form.SetNavigationStatus);
                    form.NavigateRequested += navigation.Submit;
                    form.AutoSelectionDisabled += navigation.CancelAutomatic;
                    form.FormClosed += (sender, args) =>
                    {
                        navigation.Dispose();
                        if (ReferenceEquals(activeReport, form)) activeReport = null;
                    };
                    activeReport = form;
                    form.Show(owner);
                }
                catch { navigation?.Dispose(); form.Dispose(); activeReport = null; throw; }
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.ToString(); return Result.Failed; }
        }
        private sealed class RevitWindow : IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public RevitWindow(IntPtr handle) { Handle = handle; }
        }
    }
}

