using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace A101.RevitNamingAudit
{
    public sealed class WorkEntry
    {
        public string Code, Chapter, Work, Unit, Source;
    }

    public sealed class WorkClassifier
    {
        public const string FileName = "Классификатор видов работ от 13.05.2026.xlsx";
        public const string ResourceName = "RevitNamingAudit.Classifier.xlsx";
        private readonly Dictionary<string, List<WorkEntry>> entries = new Dictionary<string, List<WorkEntry>>(StringComparer.Ordinal);
        private readonly HashSet<string> retired = new HashSet<string>(StringComparer.Ordinal);
        public int Count { get { return entries.Count; } }
        public int DuplicateRows { get; private set; }
        public int RetiredCount { get { return retired.Count; } }
        public int AmbiguousCodes { get { return entries.Count(x => x.Value.Count > 1); } }
        private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        public static WorkClassifier LoadEmbedded()
        {
            using (Stream stream = typeof(WorkClassifier).Assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null) throw new InvalidDataException("В DLL отсутствует встроенный классификатор.");
                return Load(stream);
            }
        }

        public static WorkClassifier Load(Stream stream)
        {
            var result = new WorkClassifier();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, true))
            {
                XDocument workbook = Xml(archive, "xl/workbook.xml");
                var relations = Xml(archive, "xl/_rels/workbook.xml.rels").Root.Elements()
                    .ToDictionary(x => (string)x.Attribute("Id"), x => x);
                var stringsEntry = archive.GetEntry("xl/sharedStrings.xml");
                var shared = stringsEntry == null ? new string[0] : Xml(archive, stringsEntry.FullName).Root.Elements(Main + "si").Select(RichText).ToArray();
                bool foundActive = false;
                foreach (XElement sheet in workbook.Descendants(Main + "sheet"))
                {
                    string name = (string)sheet.Attribute("name");
                    bool obsolete = name == "НЕ ИСПОЛЬЗОВАТЬ";
                    if (name != "TDSheet" && !obsolete) continue;
                    if (!obsolete && ((string)sheet.Attribute("state") ?? "visible") != "visible")
                        throw new InvalidDataException("Актуальный лист TDSheet скрыт; классификатор не загружен.");
                    XElement relation;
                    if (!relations.TryGetValue((string)sheet.Attribute(Office + "id"), out relation) || (string)relation.Attribute("TargetMode") == "External")
                        throw new InvalidDataException("Некорректная ссылка на лист " + name);
                    var baseUri = new Uri("http://xlsx.local/xl/workbook.xml");
                    var target = new Uri(baseUri, (string)relation.Attribute("Target"));
                    if (target.Host != baseUri.Host || !target.AbsolutePath.StartsWith("/xl/worksheets/", StringComparison.Ordinal))
                        throw new InvalidDataException("Некорректный путь листа.");
                    var rows = Xml(archive, Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')))
                        .Descendants(Main + "sheetData").Elements(Main + "row")
                        .Select(row => ReadRow(row, shared, name)).ToList();
                    if (obsolete)
                    {
                        foreach (var row in rows.Where(x => x.Work != "Наименование" && !string.IsNullOrWhiteSpace(x.Unit))) result.retired.Add(row.Code);
                        continue;
                    }
                    foundActive = true;
                    var headers = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var row in rows.Where(x => !string.IsNullOrWhiteSpace(x.Code) && string.IsNullOrWhiteSpace(x.Unit)))
                        headers.Add(row.Code, Clean(row.Work));
                    foreach (var row in rows.Where(x => x.Work != "Наименование" && !string.IsNullOrWhiteSpace(x.Unit)))
                    {
                        if (!Regex.IsMatch(row.Code, @"^г\d{2}(?:\.\d{2,3}){2,4}$") || string.IsNullOrWhiteSpace(row.Work))
                            throw new InvalidDataException("Повреждённая строка классификатора: " + row.Source);
                        row.Chapter = headers.Where(x => row.Code.StartsWith(x.Key + ".", StringComparison.Ordinal))
                            .OrderByDescending(x => x.Key.Length).Select(x => x.Value).FirstOrDefault();
                        if (string.IsNullOrWhiteSpace(row.Chapter)) throw new InvalidDataException("Не найдена глава: " + row.Source);
                        List<WorkEntry> matches;
                        if (!result.entries.TryGetValue(row.Code, out matches)) result.entries.Add(row.Code, matches = new List<WorkEntry>());
                        if (matches.Any(x => Clean(x.Chapter) == Clean(row.Chapter) && Clean(x.Work) == Clean(row.Work) && UnitKey(x.Unit) == UnitKey(row.Unit))) result.DuplicateRows++;
                        else matches.Add(row);
                    }
                }
                if (!foundActive || result.Count == 0) throw new InvalidDataException("Нет актуальных работ на листе TDSheet.");
            }
            return result;
        }

        private static WorkEntry ReadRow(XElement row, string[] shared, string sheet)
        {
            var cells = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var cell in row.Elements(Main + "c"))
            {
                string address = (string)cell.Attribute("r") ?? "";
                string column = Regex.Match(address, "^[A-Z]+").Value;
                if (column != "A" && column != "B" && column != "C") continue;
                if (cell.Element(Main + "f") != null) throw new InvalidDataException("Формула вместо значения: " + sheet + "!" + address);
                string value = (string)cell.Element(Main + "v") ?? "";
                if ((string)cell.Attribute("t") == "s")
                {
                    int index;
                    if (!int.TryParse(value, out index) || index < 0 || index >= shared.Length) throw new InvalidDataException("Некорректная строка XLSX: " + address);
                    value = shared[index];
                }
                else if ((string)cell.Attribute("t") == "inlineStr") value = RichText(cell.Element(Main + "is"));
                cells[column] = value;
            }
            return new WorkEntry { Code = Cell(cells, "A").Trim(), Work = Cell(cells, "B"), Unit = Cell(cells, "C"), Source = sheet + "!A" + (string)row.Attribute("r") };
        }
        private static string Cell(Dictionary<string, string> cells, string column) { string value; return cells.TryGetValue(column, out value) ? value : ""; }
        private static string RichText(XElement element) { return element == null ? "" : string.Concat(element.Descendants(Main + "t").Select(x => x.Value)); }
        private static XDocument Xml(ZipArchive archive, string path)
        {
            var entry = archive.GetEntry(path);
            if (entry == null || entry.Length > 16000000) throw new InvalidDataException("Нет или слишком велик XML классификатора: " + path);
            using (var stream = entry.Open())
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16000000 }))
                return XDocument.Load(reader);
        }
        public static string Clean(string text) { return Regex.Replace(text ?? "", @"\s+", " ").Trim(); }
        private static string UnitKey(string text)
        { return Clean(text).ToLowerInvariant().Replace("²", "2").Replace("³", "3").Replace("^", "").Replace(" ", "").TrimEnd('.'); }

        public List<Finding> Check(MaterialData material)
        {
            var findings = new List<Finding>();
            string[] parts = (material.Name ?? "").Split('_');
            var codes = new List<string>();
            if (!string.IsNullOrWhiteSpace(material.Keynote)) codes.Add(material.Keynote);
            if (parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[0]) && !codes.Contains(parts[0])) codes.Add(parts[0]);
            foreach (string code in codes)
            {
                List<WorkEntry> matches;
                if (!entries.TryGetValue(code, out matches))
                {
                    if (retired.Contains(code)) findings.Add(Error("CLASSIFIER_FORBIDDEN_CODE", "Код «" + code + "» находится на листе «НЕ ИСПОЛЬЗОВАТЬ»."));
                    else
                    {
                        var suggestions = entries.Keys.Where(x => x == code.Trim() || x == code.Trim() + ".000" || (code.StartsWith("r", StringComparison.Ordinal) && x == "г" + code.Substring(1))).ToList();
                        findings.Add(Error("CLASSIFIER_CODE_NOT_FOUND", "Код «" + code + "» отсутствует среди актуальных работ." + (suggestions.Count == 1 ? " Возможный код: «" + suggestions[0] + "». Замена требует проверки." : "")));
                    }
                    continue;
                }
                if (matches.Count > 1)
                { findings.Add(new Finding(Severity.Warning, "CLASSIFIER_AMBIGUOUS", "В классификаторе код «" + code + "» имеет разные определения; однозначная сверка невозможна.")); continue; }
                WorkEntry entry = matches[0];
                // Each source value is checked independently: agreement between two wrong model values is not a pass.
                if (parts.Length == 4 && parts[0] == code)
                {
                    Compare(findings, "CLASSIFIER_NAME_CHAPTER", "Глава в имени материала", parts[2], entry.Chapter, entry);
                    Compare(findings, "CLASSIFIER_NAME_WORK", "Работа в имени материала", parts[3], entry.Work, entry);
                }
                if (material.Keynote == code)
                {
                    CheckParameter(material, findings, Rules.RequiredParameters[3], "CLASSIFIER_PARAMETER_CHAPTER", entry.Chapter, entry, false);
                    CheckParameter(material, findings, Rules.RequiredParameters[2], "CLASSIFIER_PARAMETER_WORK", entry.Work, entry, false);
                    CheckParameter(material, findings, Rules.RequiredParameters[0], "CLASSIFIER_UNIT", entry.Unit, entry, true);
                }
            }
            return findings;
        }
        private static void CheckParameter(MaterialData material, List<Finding> findings, string parameter, string rule, string expected, WorkEntry entry, bool unit)
        {
            string actual;
            if (!material.Parameters.TryGetValue(parameter, out actual) || string.IsNullOrWhiteSpace(actual)) return;
            if (unit && UnitKey(actual) == UnitKey(expected)) return;
            Compare(findings, rule, parameter, actual, expected, entry);
        }
        private static void Compare(List<Finding> findings, string rule, string label, string actual, string expected, WorkEntry entry)
        {
            if (Clean(actual) != Clean(expected)) findings.Add(Error(rule, label + ": ожидается «" + Clean(expected) + "» по коду «" + entry.Code + "» (" + entry.Source + "). Сейчас: «" + actual + "»."));
        }
        private static Finding Error(string code, string message) { return new Finding(Severity.Error, code, message); }
    }
}
