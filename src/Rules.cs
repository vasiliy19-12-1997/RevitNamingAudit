using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace A101.RevitNamingAudit
{
    public enum Severity { Warning, Error }
    public sealed class Finding
    {
        public Severity Severity { get; set; }
        public string Code { get; set; }
        public string Message { get; set; }
        public Finding(Severity severity, string code, string message)
        { Severity = severity; Code = code; Message = message; }
    }
    public sealed class MaterialData
    {
        public string Name, Keynote, Description;
        public readonly Dictionary<string, string> Parameters = new Dictionary<string, string>();
    }
    public sealed class TypeData
    {
        public string Name, Category;
        public double? Width;
        public bool HasVariableLayer, VerticallyCompound, Unsupported;
        public readonly List<double> LayerWidths = new List<double>();
    }
    public static class Rules
    {
        public static readonly string[] RequiredParameters = {
            "ФОП_МТР_Единица измерения", "ФОП_МТР_Тип подсчета",
            "ФОП_МТР_Наименование работы", "ФОП_МТР_Наименование главы" };
        private const string Number = @"\d+(?:[.,]\d+)?";
        private const string Token = @"[А-ЯЁA-Z][А-ЯЁA-Z0-9]*";
        private static double Value(string text) { return double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture); }
        private static Finding E(string code, string message) { return new Finding(Severity.Error, code, message); }
        private static Finding W(string code, string message) { return new Finding(Severity.Warning, code, message); }
        public static List<Finding> Material(MaterialData data, WorkClassifier classifier = null)
        {
            var result = new List<Finding>();
            string name = data.Name ?? "";
            Hygiene(name, result);
            string[] parts = name.Split('_');
            if (parts.Length != 4 || parts.Any(string.IsNullOrWhiteSpace))
                result.Add(E("MAT_FORMAT", "Имя: Код_Материал_Наименование главы_Наименование работы; нужны четыре непустые части."));
            if (string.IsNullOrWhiteSpace(data.Keynote)) result.Add(E("MAT_KEYNOTE_EMPTY", "Не заполнена ключевая пометка материала."));
            if (parts.Length == 4)
            {
                if (!Regex.IsMatch(parts[0], @"^[гr]\d{2}(?:\.\d{2,3}){2,4}$"))
                    result.Add(W("MAT_CODE_FORMAT", "Необычный формат кода; сверьте с классификатором. Пример: г02.06.02.178."));
                if (!string.Equals(parts[0], data.Keynote, StringComparison.Ordinal))
                    result.Add(E("MAT_KEYNOTE", "Код в имени не совпадает с ключевой пометкой: «" + data.Keynote + "»."));
                if (!string.Equals(parts[1], data.Description, StringComparison.Ordinal))
                    result.Add(E("MAT_DESCRIPTION", "Описание должно совпадать с частью [Материал]: «" + parts[1] + "»."));
                CheckParameter(data, RequiredParameters[2], parts[3], result);
                CheckParameter(data, RequiredParameters[3], parts[2], result);
                if (Regex.IsMatch(parts[1], @"(?i)бетон") && Regex.IsMatch(parts[1], @"(?i)(?<![\p{L}\d])[BВ]\s*\d+(?:[.,]\d+)?(?![\p{L}\d])"))
                    result.Add(E("MAT_CONCRETE_CLASS", "Класс бетона не указывается в имени материала."));
            }
            foreach (string parameter in RequiredParameters)
                if (!data.Parameters.ContainsKey(parameter)) result.Add(E("MAT_PARAMETER_MISSING", "Нет параметра «" + parameter + "»."));
                else if (string.IsNullOrWhiteSpace(data.Parameters[parameter])) result.Add(E("MAT_PARAMETER_EMPTY", "Пустой параметр «" + parameter + "»."));
            if (classifier != null) result.AddRange(classifier.Check(data));
            return result;
        }
        private static void CheckParameter(MaterialData d, string parameter, string expected, List<Finding> result)
        {
            string actual;
            if (d.Parameters.TryGetValue(parameter, out actual) && !string.IsNullOrWhiteSpace(actual) && actual != expected)
                result.Add(E("MAT_PARAMETER_VALUE", "«" + parameter + "» не совпадает с именем: ожидается «" + expected + "»."));
        }
        private static void Hygiene(string name, List<Finding> result)
        {
            if (string.IsNullOrWhiteSpace(name)) result.Add(E("NAME_EMPTY", "Пустое имя."));
            if (name != name.Trim() || name.Contains("  ") || name.Any(char.IsControl))
                result.Add(W("NAME_SPACES", "Лишние пробелы или управляющие символы в имени."));
            if (Regex.IsMatch(name, @"(?i)(?:копия\s*\d*|copy\s*\d*)$"))
                result.Add(W("NAME_COPY", "Имя заканчивается на «копия»; проверьте назначение типоразмера."));
        }
        public static List<Finding> Type(TypeData data)
        {
            var result = new List<Finding>();
            string name = data.Name ?? "";
            Hygiene(name, result);
            if (data.Unsupported) { result.Add(W("TYPE_UNSUPPORTED", "Нет обычной послойной структуры (например, витраж). Требуется ручная проверка.")); return result; }
            bool roofJunction = name.StartsWith("Кровля_", StringComparison.Ordinal);
            bool wallStyle = Regex.IsMatch(name, @"^\((?:В|К|Н|О|ФВ|ФМ|ФО|Ф)\) ");
            bool facade = Regex.IsMatch(name, @"^\((?:ФВ|ФМ|ФО|Ф)\) ");
            bool floorStyle = Regex.IsMatch(name, @"^\((?:АР|КР)\) ");
            string pattern;
            if (roofJunction && data.Category == "Walls")
                pattern = @"^Кровля_(?:Наплав|Фикс|Общ)_(?<total>" + Number + @")(?:-(?<max>" + Number + @"))?(?=\s|$)";
            else if (data.Category == "Roofs" && !facade)
                pattern = @"^(?:Наплав|Фикс|Общ)_[^_\s]+_(?<total>" + Number + @")(?:-(?<max>" + Number + @"))?(?=\s|$)";
            else if (data.Category == "Walls" || facade)
                pattern = @"^\((?:В|К|Н|О|ФВ|ФМ|ФО|Ф)\)\s+(?:(?:КЛ|ЖБ)\s+)?(?:[^\s()]+\s+)?(?<main>" + Token + @")-(?<mainWidth>" + Number + @")(?:\s+(?<total>" + Number + @")(?:-(?<max>" + Number + @"))?)?(?=\s|$|-[А-ЯЁ])";
            else
                pattern = @"^\((?:АР|КР)\)\s+(?:(?:МОП|ТЕХ|КВ)-[^\s()]+\s+)?(?<main>" + Token + @")(?:-(?<mainWidth>" + Number + @"))?(?:\s+(?<total>" + Number + @")(?:-(?<max>" + Number + @"))?)?(?=\s|$)";
            Match parsed = Regex.Match(name, pattern);
            if (!parsed.Success)
            {
                result.Add(E("TYPE_FORMAT", "Неверный шаблон имени для категории. Стены: (Н) СН-1.1 ГБ-200; крыши: Наплав_К-1_188-458 (...); перекрытия: (АР) МОП-1 БП-30 150 (...)."));
                return result;
            }
            if (data.Category == "Floors" && !floorStyle && !facade)
                result.Add(E("TYPE_FUNCTION", "Для перекрытия ожидается (АР) или (КР); для фасада разрешён шаблон стен."));
            if (name.StartsWith("(Ф) ", StringComparison.Ordinal)) result.Add(W("TYPE_CONCEPT", "Индекс (Ф) допустим до стадии концепции фасадов; для ПД/РД проверьте замену."));
            if (facade && data.Category != "Walls") result.Add(W("TYPE_FACADE", "Распознан горизонтальный фасад: применён шаблон стен. Подтвердите назначение."));
            if (roofJunction) result.Add(W("TYPE_JUNCTION", "Распознано примыкание кровли в категории Стены. Подтвердите назначение."));
            if (data.VerticallyCompound) result.Add(W("TYPE_VERTICAL", "Вертикально неоднородная стена: проверка толщины по общей структуре не выполняется."));
            int count = data.LayerWidths.Count;
            string suffix = name.Substring(parsed.Length);
            Match composition = Regex.Match(suffix, @"\((?<layers>[^()]+)\)");
            if (count > 1 && !composition.Success) result.Add(E("TYPE_COMPOSITION", "Для многослойной конструкции не указана расшифровка состава в скобках."));
            if ((count > 1 || data.Category == "Roofs") && !parsed.Groups["total"].Success)
                result.Add(E("TYPE_TOTAL_MISSING", "Не указана толщина всей конструкции."));
            if (suffix.Count(c => c == '(') != suffix.Count(c => c == ')')) result.Add(E("TYPE_BRACKETS", "Несогласованные скобки в расшифровке состава."));
            bool range = parsed.Groups["max"].Success;
            double? min = parsed.Groups["total"].Success ? (double?)Value(parsed.Groups["total"].Value) : null;
            if (range && Value(parsed.Groups["max"].Value) < min) result.Add(E("TYPE_RANGE", "Верхняя граница толщины меньше нижней."));
            if (min.HasValue && min <= 0) result.Add(E("TYPE_ZERO", "Общая толщина должна быть положительной."));
            if (data.Width.HasValue && !data.VerticallyCompound && !data.HasVariableLayer && !range)
            {
                double? expected = min ?? (count <= 1 && parsed.Groups["mainWidth"].Success ? (double?)Value(parsed.Groups["mainWidth"].Value) : null);
                if (expected.HasValue && Math.Abs(expected.Value - data.Width.Value) > 1.0)
                    result.Add(E("TYPE_THICKNESS", "Толщина в имени " + expected.Value.ToString(CultureInfo.InvariantCulture) + " мм; в Revit " + data.Width.Value.ToString("0.##", CultureInfo.InvariantCulture) + " мм (допуск 1 мм)."));
            }
            if (data.HasVariableLayer || range) result.Add(W("TYPE_VARIABLE", "Переменная толщина: минимум и максимум необходимо сверить с геометрией уклонов вручную."));
            if (composition.Success)
            {
                var tokens = composition.Groups["layers"].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var widths = new List<double>();
                bool complete = true;
                foreach (string token in tokens)
                {
                    var layer = Regex.Match(token, "^" + Token + "-(?<width>" + Number + ")$");
                    if (layer.Success) widths.Add(Value(layer.Groups["width"].Value)); else complete = false;
                }
                if (complete && min.HasValue && !range && Math.Abs(widths.Sum() - min.Value) > 1.0)
                    result.Add(E("TYPE_LAYER_SUM", "Сумма толщин в расшифровке состава не совпадает с общей толщиной в имени."));
                if (!complete) result.Add(W("TYPE_LAYER_MANUAL", "Состав содержит диапазоны или слои без толщины; требуется ручная сверка этих слоёв."));
                if (complete && !data.HasVariableLayer && !data.VerticallyCompound && count > 0)
                {
                    var named = widths.Where(x => x > 0.01).OrderBy(x => x).ToArray();
                    var actual = data.LayerWidths.Where(x => x > 0.01).OrderBy(x => x).ToArray();
                    if (named.Length != actual.Length || named.Where((x, i) => i < actual.Length && Math.Abs(x - actual[i]) > 1).Any())
                        result.Add(W("TYPE_LAYER_WIDTHS", "Набор толщин слоёв в имени отличается от Revit. Сверьте состав; порядок и сокращения материалов требуют справочника."));
                }
            }
            if (parsed.Groups["mainWidth"].Success && count > 1 && !data.HasVariableLayer && !data.VerticallyCompound && !data.LayerWidths.Any(x => Math.Abs(x - Value(parsed.Groups["mainWidth"].Value)) <= 1))
                result.Add(W("TYPE_MAIN_LAYER", "Толщина основного материала из имени не найдена среди слоёв Revit."));
            if (data.Category == "Floors" && floorStyle && !parsed.Groups["mainWidth"].Success && count <= 1)
                result.Add(W("TYPE_MAIN_WIDTH", "Не указана толщина основного материала; проверьте, допускает ли материал такое обозначение."));
            return result;
        }
    }
}
