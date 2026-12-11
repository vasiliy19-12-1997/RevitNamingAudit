using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using A101.RevitNamingAudit;

internal static class Program
{
    private static int passed;
    private static void Test(string name, bool ok)
    { if (!ok) throw new Exception("FAILED: " + name); passed++; Console.WriteLine("PASS " + name); }
    private static TypeData Type(string name, string category, params double[] widths)
    { var d = new TypeData { Name = name, Category = category, Width = widths.Sum() }; d.LayerWidths.AddRange(widths); return d; }
    private static bool Has(List<Finding> findings, string code) { return findings.Any(x => x.Code == code); }
    private static bool Valid(TypeData d) { return !Rules.Type(d).Any(x => x.Severity == Severity.Error); }
    private static MaterialData Material()
    {
        var d = new MaterialData { Name = "г02.06.02.178_Промытый щебень_Кровля зданий_Устройство подсыпки", Keynote = "г02.06.02.178", Description = "Промытый щебень" };
        d.Parameters[Rules.RequiredParameters[0]] = "м3"; d.Parameters[Rules.RequiredParameters[1]] = "Объем";
        d.Parameters[Rules.RequiredParameters[2]] = "Устройство подсыпки"; d.Parameters[Rules.RequiredParameters[3]] = "Кровля зданий";
        return d;
    }
    private static MaterialData ClassifiedMaterial(string code = "г02.06.02.172.000", string chapter = "Кровля зданий", string work = "Укладка геотекстиля", string unit = "м²")
    {
        var d = new MaterialData { Name = code + "_Геотекстиль_" + chapter + "_" + work, Keynote = code, Description = "Геотекстиль" };
        d.Parameters[Rules.RequiredParameters[0]] = unit;
        d.Parameters[Rules.RequiredParameters[1]] = "Площадь";
        d.Parameters[Rules.RequiredParameters[2]] = work;
        d.Parameters[Rules.RequiredParameters[3]] = chapter;
        return d;
    }
    private static bool InvalidWorkbook(string worksheet)
    {
        try
        {
            using (var stream = new MemoryStream())
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    string[] paths = { "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/worksheets/sheet1.xml" };
                    string[] contents = {
                        "<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='TDSheet' r:id='rId1'/></sheets></workbook>",
                        "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Target='worksheets/sheet1.xml'/></Relationships>", worksheet };
                    for (int i = 0; i < paths.Length; i++) using (var writer = new StreamWriter(zip.CreateEntry(paths[i]).Open(), Encoding.UTF8)) writer.Write(contents[i]);
                }
                stream.Position = 0; WorkClassifier.Load(stream);
            }
            return false;
        }
        catch (InvalidDataException) { return true; }
        catch (System.Xml.XmlException) { return true; }
    }
    private static int Main()
    {
        try
        {
            Test("wall masonry with mark", Valid(Type("(Н) СН-1.1 ГБ-200", "Walls", 200)));
            Test("wall structural", Valid(Type("(К) ЖБ-160", "Walls", 160)));
            Test("wall beam suffix", Valid(Type("(К) ЖБ-120-Балка", "Walls", 120)));
            Test("wall location and purpose", Valid(Type("(В) СВ-3.2 К-120 ЛЛУ Пожарная рассечка", "Walls", 120)));
            Test("facade", Valid(Type("(ФМ) КГ-10 108 (ГИ-8 У-80 АЦЛ-10 КГ-10) RAL 9003 Цоколь", "Walls", 8,80,10,10)));
            Test("floor facade exception", Valid(Type("(ФВ) КГ-10 50 (В-40 КГ-10) RAL 9003", "Floors", 40,10)));
            Test("roof facade exception", Valid(Type("(ФВ) КГ-10 50 (В-40 КГ-10) RAL 9003", "Roofs", 40,10)));
            Test("junction exception", Valid(Type("Кровля_Общ_110 (ПИ У-110)", "Walls", 110)));
            var roof = Type("Наплав_К-1_188-458 (ПИ У-90 КРМЗ-30-300 У-60 ГИ-4 ГИ-4) Зима", "Roofs", 90,30,60,4,4);
            roof.HasVariableLayer = true;
            Test("variable roof PDF example", Valid(roof));
            Test("roof fixed composition", Valid(Type("Общ_К-1_100 (У-90 ГИ-10)", "Roofs", 90,10)));
            Test("floor architectural", Valid(Type("(АР) МОП-1 БП-30 150 (ГИ-5 У-70 ЦПС-40 КЛ-5 БП-30)", "Floors", 5,70,40,5,30)));
            Test("floor membrane without width", Valid(Type("(АР) ТЕХ-8 ОБП 40 (ЦПС-40 ОБП)", "Floors", 40,0)));
            Test("floor structural", Valid(Type("(КР) ЖБ-160", "Floors", 160)));
            Test("wrong function", Has(Rules.Type(Type("(АР) ЖБ-160", "Walls",160)), "TYPE_FORMAT"));
            Test("bad roof separators", Has(Rules.Type(Type("Наплав К-1 100", "Roofs",100)), "TYPE_FORMAT"));
            Test("missing composition", Has(Rules.Type(Type("(Н) ГБ-200 220", "Walls",200,20)), "TYPE_COMPOSITION"));
            Test("wrong actual thickness", Has(Rules.Type(Type("(К) ЖБ-160", "Walls",200)), "TYPE_THICKNESS"));
            Test("wrong layer sum", Has(Rules.Type(Type("(Н) ГБ-200 230 (ГБ-200 Ш-20)", "Walls",200,30)), "TYPE_LAYER_SUM"));
            Test("wrong layer widths", Has(Rules.Type(Type("(Н) ГБ-200 220 (ГБ-200 Ш-20)", "Walls",190,30)), "TYPE_LAYER_WIDTHS"));
            Test("reversed range", Has(Rules.Type(Type("Общ_К-1_200-100 (У-100)", "Roofs",100)), "TYPE_RANGE"));
            Test("decimal comma", Valid(Type("(К) ЖБ-160,5", "Walls",160.5)));
            Test("material valid", Rules.Material(Material()).Count == 0);
            var material = Material(); material.Keynote = "г02.06.02.177";
            Test("keynote mismatch", Has(Rules.Material(material), "MAT_KEYNOTE"));
            material = Material(); material.Description = "Щебень";
            Test("description mismatch", Has(Rules.Material(material), "MAT_DESCRIPTION"));
            material = Material(); material.Name = "Щебень";
            Test("material malformed", Has(Rules.Material(material), "MAT_FORMAT"));
            material = Material(); material.Parameters.Remove(Rules.RequiredParameters[0]);
            Test("missing parameter", Has(Rules.Material(material), "MAT_PARAMETER_MISSING"));
            material = Material(); material.Parameters[Rules.RequiredParameters[0]] = "";
            Test("empty parameter", Has(Rules.Material(material), "MAT_PARAMETER_EMPTY"));
            material = Material(); material.Parameters[Rules.RequiredParameters[2]] = "Иная работа";
            Test("wrong work", Has(Rules.Material(material), "MAT_PARAMETER_VALUE"));
            material = Material(); material.Name = "г02.03.01.01_Бетон B25_Ниже 0_Бетонирование";
            Test("concrete class", Has(Rules.Material(material), "MAT_CONCRETE_CLASS"));
            material.Name = "г02.03.01.01_Бетон с Пенетроном_Ниже 0_Бетонирование";
            Test("concrete admixture allowed", !Has(Rules.Material(material), "MAT_CONCRETE_CLASS"));
            var unsupported = Type("Витраж", "Walls"); unsupported.Unsupported = true;
            Test("unsupported not false error", !Rules.Type(unsupported).Any(x => x.Severity == Severity.Error) && Has(Rules.Type(unsupported), "TYPE_UNSUPPORTED"));
            var vertical = Type("(Н) ГБ-200", "Walls",250); vertical.VerticallyCompound = true;
            Test("vertical width skipped", !Has(Rules.Type(vertical), "TYPE_THICKNESS"));
            Test("null name handled", Has(Rules.Type(Type(null, "Walls",100)), "NAME_EMPTY"));
            var classifier = WorkClassifier.LoadEmbedded();
            Test("classifier actual unique work count", classifier.Count == 278);
            Test("classifier identical duplicate counted once", classifier.DuplicateRows == 1);
            Test("classifier obsolete codes separated", classifier.RetiredCount == 6);
            Test("classifier no ambiguous current codes", classifier.AmbiguousCodes == 0);
            Test("classifier exact roof work valid", Rules.Material(ClassifiedMaterial(), classifier).Count == 0);
            Test("classifier accepts square metre plain digit", !Has(Rules.Material(ClassifiedMaterial(unit: "м2"), classifier), "CLASSIFIER_UNIT"));
            Test("classifier accepts square metre caret", !Has(Rules.Material(ClassifiedMaterial(unit: "м^2"), classifier), "CLASSIFIER_UNIT"));
            Test("classifier wrong dimension rejected", Has(Rules.Material(ClassifiedMaterial(unit: "м3"), classifier), "CLASSIFIER_UNIT"));
            Test("classifier unit scale preserved", Has(Rules.Material(ClassifiedMaterial(unit: "100 м2"), classifier), "CLASSIFIER_UNIT"));
            Test("classifier wrong name chapter", Has(Rules.Material(ClassifiedMaterial(chapter: "Кровля стилобата"), classifier), "CLASSIFIER_NAME_CHAPTER"));
            Test("classifier wrong name work", Has(Rules.Material(ClassifiedMaterial(work: "Иная работа"), classifier), "CLASSIFIER_NAME_WORK"));
            var classified = ClassifiedMaterial(); classified.Parameters[Rules.RequiredParameters[2]] = "Иная работа";
            Test("classifier wrong parameter work", Has(Rules.Material(classified, classifier), "CLASSIFIER_PARAMETER_WORK"));
            classified = ClassifiedMaterial(); classified.Parameters[Rules.RequiredParameters[3]] = "Кровля стилобата";
            Test("classifier wrong parameter chapter", Has(Rules.Material(classified, classifier), "CLASSIFIER_PARAMETER_CHAPTER"));
            Test("classifier internally consistent wrong values rejected", Has(Rules.Material(ClassifiedMaterial(work: "Иная работа"), classifier), "CLASSIFIER_PARAMETER_WORK"));
            Test("classifier unknown code", Has(Rules.Material(ClassifiedMaterial(code: "г99.99.99.999.000"), classifier), "CLASSIFIER_CODE_NOT_FOUND"));
            Test("classifier missing suffix not silently accepted", Has(Rules.Material(ClassifiedMaterial(code: "г02.06.02.172"), classifier), "CLASSIFIER_CODE_NOT_FOUND"));
            Test("classifier suffix suggestion", Rules.Material(ClassifiedMaterial(code: "г02.06.02.172"), classifier).Any(x => x.Code == "CLASSIFIER_CODE_NOT_FOUND" && x.Message.Contains("г02.06.02.172.000")));
            Test("classifier latin prefix rejected", Has(Rules.Material(ClassifiedMaterial(code: "r02.06.02.172.000"), classifier), "CLASSIFIER_CODE_NOT_FOUND"));
            Test("classifier obsolete code rejected", Has(Rules.Material(ClassifiedMaterial(code: "г02.05.01.10"), classifier), "CLASSIFIER_FORBIDDEN_CODE"));
            Test("classifier chapter code not a work", Has(Rules.Material(ClassifiedMaterial(code: "г02.06.02"), classifier), "CLASSIFIER_CODE_NOT_FOUND"));
            classified = ClassifiedMaterial(); classified.Keynote = "г99.99.99.999.000";
            Test("classifier keynote checked independently", Has(Rules.Material(classified, classifier), "CLASSIFIER_CODE_NOT_FOUND"));
            classified = ClassifiedMaterial(); classified.Name = "г99.99.99.999.000_Геотекстиль_Кровля зданий_Укладка геотекстиля";
            Test("classifier name code checked independently", Has(Rules.Material(classified, classifier), "CLASSIFIER_CODE_NOT_FOUND"));
            Test("classifier header row ignored", Has(Rules.Material(ClassifiedMaterial(code: "г02.07.272.000", chapter: "Устройство фасадов", work: "Наименование"), classifier), "CLASSIFIER_NAME_WORK"));
            Test("classifier foundation chapter", Rules.Material(ClassifiedMaterial(code: "г02.02.01.000", chapter: "Устройство фундамента", work: "Устройство бетонной подготовки", unit: "м3"), classifier).Count == 0);
            Test("classifier trailing workbook spaces normalized", Rules.Material(ClassifiedMaterial(code: "г02.06.02.194.000", work: "Устройство пароизоляционной пленки включая завод на парапет на 300 мм"), classifier).Count == 0);
            Test("classifier NBSP and extra text spaces", !Has(Rules.Material(ClassifiedMaterial(work: "Укладка\u00a0  геотекстиля"), classifier), "CLASSIFIER_NAME_WORK"));
            Test("classifier corrupted workbook fails", InvalidWorkbook("<broken>"));
            Test("classifier empty work sheet fails", InvalidWorkbook("<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData/></worksheet>"));
            Test("classifier formula not accepted as cached truth", InvalidWorkbook("<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'><c r='A1'><f>1+1</f><v>2</v></c></row></sheetData></worksheet>"));
            var pending = new PendingNavigation();
            var first = new NavigationRequest(NavigationAction.SelectHosts, 1, new long[] { 1, 2, 2, -1, 0 }, true);
            Test("navigation sanitizes instance ids", first.HostIds.SequenceEqual(new long[] { 1, 2 }));
            pending.Put(first);
            var latest = new NavigationRequest(NavigationAction.SelectHosts, 1, new long[] { 9 }, true);
            pending.Put(latest);
            Test("navigation latest row replaces stale request", ReferenceEquals(pending.Take(), latest));
            Test("navigation executes queued action once", pending.Take() == null);
            pending.Put(first); pending.CancelAutomatic();
            Test("navigation toggle off cancels queued automatic selection", pending.Take() == null);
            var manual = new NavigationRequest(NavigationAction.OpenSchedule, 5);
            pending.Put(manual); pending.CancelAutomatic();
            Test("navigation toggle off preserves manual action", ReferenceEquals(pending.Take(), manual));
            pending.Put(manual); pending.Clear();
            Test("navigation close clears queued action", pending.Take() == null);
            var sourceIds = new long[] { 1, 2 };
            var copied = new NavigationRequest(NavigationAction.SelectHosts, 1, sourceIds); sourceIds[0] = 99;
            Test("navigation request owns a copy of ids", copied.HostIds[0] == 1);
            Console.WriteLine("TOTAL " + passed + " passed"); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
