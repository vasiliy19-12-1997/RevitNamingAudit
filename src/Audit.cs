using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;

namespace A101.RevitNamingAudit
{
    public sealed class IssueRow
    {
        public string Schedule { get; set; }
        public string Level { get; set; }
        public string Object { get; set; }
        public string Name { get; set; }
        public long Id { get; set; }
        public string Rule { get; set; }
        public string Message { get; set; }
        public long ScheduleId;
        public List<long> HostIds = new List<long>();
    }
    public sealed class ScheduleSnapshot
    {
        public long Id;
        public string Name;
        public List<string[]> Rows = new List<string[]>();
        public Dictionary<string, List<Finding>> Highlights = new Dictionary<string, List<Finding>>(StringComparer.Ordinal);
    }
    public sealed class AuditResult
    {
        public readonly List<IssueRow> Issues = new List<IssueRow>();
        public readonly List<ScheduleSnapshot> Schedules = new List<ScheduleSnapshot>();
        public int Types, Materials, Hosts;
        public TimeSpan Duration;
        public string ClassifierStatus = "Классификатор не загружен";
    }
    public static class Audit
    {
        private static readonly HashSet<long> Categories = new HashSet<long> { (long)BuiltInCategory.OST_Walls, (long)BuiltInCategory.OST_Roofs, (long)BuiltInCategory.OST_Floors };
        public static bool Supported(Element e) { return e.Category != null && Categories.Contains(e.Category.Id.Value); }
        public static AuditResult Run(Document doc, IList<ViewSchedule> schedules)
        {
            var watch = Stopwatch.StartNew();
            var result = new AuditResult();
            WorkClassifier classifier = null;
            string classifierError = null;
            try
            {
                classifier = WorkClassifier.LoadEmbedded();
                result.ClassifierStatus = "Классификатор 13.05.2026: " + classifier.Count + " актуальных кодов; " + classifier.RetiredCount + " кодов «НЕ ИСПОЛЬЗОВАТЬ»";
            }
            catch (Exception ex)
            {
                classifierError = ex.GetType().Name + ": " + ex.Message;
                result.ClassifierStatus = "Ошибка загрузки классификатора — сверка по справочнику не выполнена";
            }
            var allTypes = new HashSet<long>(); var allMaterials = new HashSet<long>(); var allHosts = new HashSet<long>();
            var typeCache = new Dictionary<long, List<Finding>>(); var materialCache = new Dictionary<long, List<Finding>>();
            foreach (ViewSchedule schedule in schedules)
            {
                var snapshot = new ScheduleSnapshot { Id = schedule.Id.Value, Name = schedule.Name };
                result.Schedules.Add(snapshot);
                try
                {
                    ReadTable(schedule, snapshot, result);
                    if (classifier == null)
                        Add(result, snapshot, "Классификатор", "", schedule.Id.Value, new Finding(Severity.Error, "CLASSIFIER_UNAVAILABLE", classifierError));
                    else if (classifier.DuplicateRows > 0)
                        Add(result, snapshot, "Классификатор", "", schedule.Id.Value, new Finding(Severity.Warning, "CLASSIFIER_DUPLICATE_ROWS", "Одинаковых повторных строк в справочнике: " + classifier.DuplicateRows + ". При сверке они учитываются один раз."));
                    if (schedule.Definition.IncludeLinkedFiles)
                        Add(result, snapshot, "Область проверки", "", schedule.Id.Value, new Finding(Severity.Warning, "SCOPE_LINKS", "Спецификация включает связи. Объекты связанных документов не проверяются; вывод не означает полную проверку спецификации."));
                    var hosts = new FilteredElementCollector(doc, schedule.Id).WhereElementIsNotElementType().Where(Supported).ToList();
                    if (hosts.Count == 0) Add(result, snapshot, "Область проверки", "", schedule.Id.Value, new Finding(Severity.Warning, "SCOPE_EMPTY", "Нет доступных элементов стен, крыш или перекрытий. Проверьте категорию, фильтры, связи и тип спецификации."));
                    foreach (Element host in hosts) allHosts.Add(host.Id.Value);
                    foreach (var group in hosts.GroupBy(e => e.GetTypeId().Value))
                    {
                        Element type = doc.GetElement(new ElementId(group.Key));
                        if (type == null) continue;
                        allTypes.Add(type.Id.Value);
                        List<Finding> findings;
                        if (!typeCache.TryGetValue(type.Id.Value, out findings))
                        { findings = Rules.Type(ReadType(type)); typeCache.Add(type.Id.Value, findings); }
                        Register(snapshot, type.Name, findings);
                        Register(snapshot, (type as ElementType)?.FamilyName + ": " + type.Name, findings);
                        foreach (Finding f in findings) Add(result, snapshot, "Тип / " + type.Category.Name, type.Name, type.Id.Value, f, group.Select(e => e.Id).ToList());
                    }
                    var materials = new Dictionary<long, HashSet<ElementId>>();
                    var unassignedTypes = new HashSet<long>();
                    foreach (Element host in hosts)
                    {
                        var materialIds = new HashSet<ElementId>(host.GetMaterialIds(false));
                        materialIds.UnionWith(host.GetMaterialIds(true));
                        var compound = (doc.GetElement(host.GetTypeId()) as HostObjAttributes)?.GetCompoundStructure();
                        if (compound != null) foreach (var layer in compound.GetLayers())
                        {
                            if (layer.MaterialId != ElementId.InvalidElementId) materialIds.Add(layer.MaterialId);
                            else if (layer.Width > 0 && unassignedTypes.Add(host.GetTypeId().Value)) Add(result, snapshot, "Слой конструкции", doc.GetElement(host.GetTypeId()).Name, host.GetTypeId().Value,
                                new Finding(Severity.Warning, "MATERIAL_BY_CATEGORY", "Материал слоя задан по категории; его имя и параметры не проверены."), hosts.Where(e => e.GetTypeId() == host.GetTypeId()).Select(e => e.Id).ToList());
                        }
                        foreach (ElementId id in materialIds)
                        {
                            if (!(doc.GetElement(id) is Material)) continue;
                            HashSet<ElementId> ids;
                            if (!materials.TryGetValue(id.Value, out ids)) { ids = new HashSet<ElementId>(); materials.Add(id.Value, ids); }
                            ids.Add(host.Id);
                        }
                    }
                    if (schedule.Definition.IsMaterialTakeoff && materials.Count > 0)
                        Add(result, snapshot, "Область проверки", "", schedule.Id.Value, new Finding(Severity.Warning, "SCOPE_MATERIALS", "Проверены все материалы попавших в спецификацию конструкций, включая окраску. Фильтры по материалам могут скрывать часть из них; принадлежность конкретной строке не предполагается."));
                    foreach (var entry in materials)
                    {
                        var material = (Material)doc.GetElement(new ElementId(entry.Key));
                        allMaterials.Add(entry.Key);
                        List<Finding> findings;
                        if (!materialCache.TryGetValue(entry.Key, out findings))
                        { findings = Rules.Material(ReadMaterial(material), classifier); materialCache.Add(entry.Key, findings); }
                        Register(snapshot, material.Name, findings);
                        foreach (Finding f in findings) Add(result, snapshot, "Материал", material.Name, material.Id.Value, f, entry.Value.ToList());
                    }
                    Add(result, snapshot, "Полнота проверки", "", schedule.Id.Value, new Finding(Severity.Warning, "MATERIAL_ABBREVIATIONS_REQUIRED", "Справочник сокращений материалов не приложен: значение сокращений в типах, назначение слоёв и специальные свойства требуют проверки проекта. Классификатор работ не задаёт сокращения материалов."));
                    Add(result, snapshot, "Бетон", "", schedule.Id.Value, new Finding(Severity.Warning, "CONCRETE_PROJECT_DATE", "Правило двух материалов бетона зависит от начала стадии П после 07.03.2025. Дата и применимость правила не определяются автоматически."));
                }
                catch (Exception ex)
                { Add(result, snapshot, "Проверка прервана", "", schedule.Id.Value, new Finding(Severity.Error, "AUDIT_FAILED", ex.GetType().Name + ": " + ex.Message + " Проверка этой спецификации неполная.")); }
            }
            result.Types = allTypes.Count; result.Materials = allMaterials.Count; result.Hosts = allHosts.Count;
            watch.Stop(); result.Duration = watch.Elapsed;
            return result;
        }
        private static void Register(ScheduleSnapshot snapshot, string name, List<Finding> findings)
        {
            List<Finding> existing;
            if (!snapshot.Highlights.TryGetValue(name, out existing)) snapshot.Highlights[name] = new List<Finding>(findings);
            else existing.AddRange(findings);
        }
        private static void Add(AuditResult r, ScheduleSnapshot s, string kind, string name, long id, Finding f, List<ElementId> hosts = null)
        {
            r.Issues.Add(new IssueRow { Schedule = s.Name, ScheduleId = s.Id, Level = f.Severity == Severity.Error ? "Ошибка" : "Проверить", Object = kind, Name = name, Id = id, Rule = f.Code, Message = f.Message, HostIds = hosts == null ? new List<long>() : hosts.Select(x => x.Value).ToList() });
        }
        private static void ReadTable(ViewSchedule schedule, ScheduleSnapshot s, AuditResult result)
        {
            var body = schedule.GetTableData().GetSectionData(SectionType.Body);
            const int maxCells = 200000;
            long cells = (long)body.NumberOfRows * body.NumberOfColumns;
            if (cells > maxCells) Add(result, s, "Просмотр таблицы", "", schedule.Id.Value, new Finding(Severity.Warning, "PREVIEW_LIMIT", "Предпросмотр ограничен 200000 ячеек. Проверка типов и материалов выполняется по всем доступным конструкциям."));
            int rows = body.NumberOfColumns == 0 ? 0 : Math.Min(body.NumberOfRows, maxCells / body.NumberOfColumns);
            for (int i = 0; i < rows; i++)
            {
                var row = new string[body.NumberOfColumns];
                for (int c = 0; c < row.Length; c++) row[c] = schedule.GetCellText(SectionType.Body, body.FirstRowNumber + i, body.FirstColumnNumber + c);
                s.Rows.Add(row);
            }
        }
        private static string Text(Element element, BuiltInParameter id)
        { Parameter p = element.get_Parameter(id); return p == null ? "" : p.AsString() ?? p.AsValueString() ?? ""; }
        private static MaterialData ReadMaterial(Material material)
        {
            var d = new MaterialData { Name = material.Name, Keynote = Text(material, BuiltInParameter.KEYNOTE_PARAM), Description = Text(material, BuiltInParameter.ALL_MODEL_DESCRIPTION) };
            foreach (string name in Rules.RequiredParameters)
            {
                var parameters = material.GetParameters(name);
                if (parameters.Count == 1) d.Parameters[name] = parameters[0].AsString() ?? parameters[0].AsValueString() ?? "";
                else if (parameters.Count > 1) d.Parameters[name] = "[Несколько параметров с одинаковым именем]";
            }
            return d;
        }
        private static TypeData ReadType(Element type)
        {
            var d = new TypeData { Name = type.Name, Category = type.Category.Id.Value == (long)BuiltInCategory.OST_Walls ? "Walls" : type.Category.Id.Value == (long)BuiltInCategory.OST_Roofs ? "Roofs" : "Floors" };
            var structure = (type as HostObjAttributes)?.GetCompoundStructure();
            if (structure == null) { d.Unsupported = true; return d; }
            d.Width = UnitUtils.ConvertFromInternalUnits(structure.GetWidth(), UnitTypeId.Millimeters);
            d.HasVariableLayer = structure.VariableLayerIndex >= 0;
            d.VerticallyCompound = !structure.IsVerticallyHomogeneous();
            foreach (var layer in structure.GetLayers()) d.LayerWidths.Add(UnitUtils.ConvertFromInternalUnits(layer.Width, UnitTypeId.Millimeters));
            return d;
        }
    }
}

