using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace A101.RevitNamingAudit
{
    public sealed class NavigationHandler : IExternalEventHandler, IDisposable
    {
        private readonly Document document;
        private readonly PendingNavigation pending = new PendingNavigation();
        private readonly ExternalEvent externalEvent;
        private readonly Action<string> status;
        private long modelViewId;
        private bool disposed;
        public NavigationHandler(UIDocument ui, Action<string> status)
        {
            document = ui.Document; this.status = status;
            if (IsModelView(ui.ActiveView)) modelViewId = ui.ActiveView.Id.Value;
            externalEvent = ExternalEvent.Create(this);
        }
        public void Submit(NavigationRequest request)
        {
            if (disposed) return;
            pending.Put(request);
            try
            {
                ExternalEventRequest response = externalEvent.Raise();
                if (response == ExternalEventRequest.Accepted || response == ExternalEventRequest.Pending)
                    status("Ожидание Revit…");
                else { pending.Clear(); status("Revit не принял запрос (" + response + "). Повторите действие."); }
            }
            catch (Exception ex) { pending.Clear(); status("Не удалось передать запрос в Revit: " + ex.Message); }
        }
        public void CancelAutomatic() { pending.CancelAutomatic(); }
        public string GetName() { return "Revit Naming Audit navigation"; }
        public void Execute(UIApplication app)
        {
            if (disposed) return;
            NavigationRequest request = pending.Take();
            if (request == null) return;
            try
            {
                UIDocument ui = app.ActiveUIDocument;
                if (!document.IsValidObject || ui == null || !ui.Document.Equals(document))
                { status("Откройте исходный проект отчёта. Выбор в другом документе не выполняется."); return; }
                if (IsModelView(ui.ActiveView)) modelViewId = ui.ActiveView.Id.Value;
                if (request.Action == NavigationAction.OpenSchedule)
                {
                    var schedule = document.GetElement(new ElementId(request.ScheduleId)) as ViewSchedule;
                    if (schedule == null || schedule.IsTemplate) { status("Спецификация больше недоступна. Запустите проверку заново."); return; }
                    ui.ActiveView = schedule;
                    status("Открыта спецификация: " + schedule.Name);
                    return;
                }
                var ids = request.HostIds.Select(x => new ElementId(x)).Where(x => document.GetElement(x) != null).ToList();
                if (ids.Count == 0) { status("Конструкции больше недоступны. Запустите проверку заново."); return; }
                if (!IsModelView(ui.ActiveView))
                {
                    View target = modelViewId > 0 ? document.GetElement(new ElementId(modelViewId)) as View : null;
                    if (!IsModelView(target)) target = ui.GetOpenUIViews().Select(x => document.GetElement(x.ViewId) as View).FirstOrDefault(IsModelView);
                    if (!IsModelView(target)) target = new FilteredElementCollector(document).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(x => IsModelView(x) && !x.IsPerspective);
                    if (!IsModelView(target)) target = new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().FirstOrDefault(IsModelView);
                    if (IsModelView(target)) { ui.ActiveView = target; modelViewId = target.Id.Value; }
                }
                ui.Selection.SetElementIds(ids);
                if (!IsModelView(ui.ActiveView))
                { status("Выбрано конструкций: " + ids.Count + ". Модельный вид не найден; откройте план или 3D для просмотра выделения."); return; }
                try
                {
                    ui.ShowElements(ids);
                    ui.Selection.SetElementIds(ids);
                    ui.RefreshActiveView();
                    status("Выделено конструкций: " + ids.Count + ". Вид: " + ui.ActiveView.Name + (ids.Count < request.HostIds.Length ? ". Часть объектов удалена после проверки." : ""));
                }
                catch (Exception ex) { status("Выбрано конструкций: " + ids.Count + ", но показать их на виде не удалось: " + ex.Message); }
            }
            catch (Exception ex) { status("Действие не выполнено: " + ex.Message); }
        }
        private static bool IsModelView(View view)
        {
            if (view == null || !view.IsValidObject || view.IsTemplate) return false;
            switch (view.ViewType)
            {
                case ViewType.ThreeD: case ViewType.FloorPlan: case ViewType.CeilingPlan:
                case ViewType.EngineeringPlan: case ViewType.Section: case ViewType.Elevation: case ViewType.AreaPlan: return true;
                default: return false;
            }
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; pending.Clear(); externalEvent.Dispose();
        }
    }
}
