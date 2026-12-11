using System;
using System.IO;
using System.Reflection;
using System.Drawing;
using System.Windows.Forms;
using A101.RevitNamingAudit;
internal static class UiSmoke
{
    [STAThread]
    private static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            string name = new AssemblyName(e.Name).Name;
            if (name == "RevitAPI" || name == "RevitAPIUI") return Assembly.LoadFrom(Path.Combine("D:\\Programs\\Revit 2024", name + ".dll"));
            return null;
        };
        try { Render(); return 0; } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Render()
    {
        var classifier = WorkClassifier.LoadEmbedded();
        if (classifier.Count != 278 || classifier.RetiredCount != 6) throw new Exception("Production DLL classifier resource was not loaded correctly");
        using (var resource = typeof(WorkClassifier).Assembly.GetManifestResourceStream(WorkClassifier.ResourceName))
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            string hash = BitConverter.ToString(sha.ComputeHash(resource)).Replace("-", "");
            if (hash != "57050C61A93EF24EA6A136BEE2E86FD88607DFB146F41831FBE7AECC1869CC07") throw new Exception("Embedded workbook differs from the supplied classifier");
        }
        Application.EnableVisualStyles();
        using (var empty = new ResultsDialog(new AuditResult()))
        { empty.CreateControl(); using (var bitmap = new Bitmap(empty.Width, empty.Height)) empty.DrawToBitmap(bitmap, empty.ClientRectangle); }
        var result = new AuditResult { Types = 1, Materials = 1, Hosts = 3, Duration = TimeSpan.FromMilliseconds(120), ClassifierStatus = "Классификатор 13.05.2026: 278 актуальных кодов; 6 кодов «НЕ ИСПОЛЬЗОВАТЬ»" };
        var schedule = new ScheduleSnapshot { Id = 1, Name = "ПРИМЕР — Кровля (синтетические данные)" };
        var name = "г02.06.02.178_Щебень_Кровля зданий_Устройство подсыпки";
        schedule.Rows.Add(new[] { "Материал: Ключевая пометка", "Материал: Имя" });
        schedule.Rows.Add(new[] { "г02.06.02.177", name });
        var finding = new Finding(Severity.Error, "MAT_KEYNOTE", "Код в имени не совпадает с ключевой пометкой.");
        schedule.Highlights[name] = new System.Collections.Generic.List<Finding> { finding };
        result.Schedules.Add(schedule);
        result.Issues.Add(new IssueRow { Schedule = schedule.Name, Level = "Ошибка", Object = "Материал", Name = name, Id = 123, Rule = finding.Code, Message = finding.Message, ScheduleId = 1, HostIds = new System.Collections.Generic.List<long> { 101, 102 } });
        result.Issues.Add(new IssueRow { Schedule = schedule.Name, Level = "Проверить", Object = "Тип", Name = "Синтетический тип", Id = 456, Rule = "TYPE_VARIABLE", Message = "Переменная толщина", ScheduleId = 1, HostIds = new System.Collections.Generic.List<long> { 201 } });
        result.Issues.Add(new IssueRow { Schedule = schedule.Name, Level = "Проверить", Object = "Полнота проверки", Name = "", Id = 1, Rule = "MATERIAL_ABBREVIATIONS_REQUIRED", Message = "Для проверки сокращений материалов нужен отдельный справочник.", ScheduleId = 1 });
        using (var form = new ResultsDialog(result))
        {
            form.ShowInTaskbar = false; form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000, -20000); form.Show(); Application.DoEvents();
            var requests = new System.Collections.Generic.List<NavigationRequest>();
            int cancellations = 0;
            form.NavigateRequested += request => requests.Add(request);
            form.AutoSelectionDisabled += () => cancellations++;
            var issueGrid = (DataGridView)typeof(ResultsDialog).GetField("issues", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
            var act = typeof(ResultsDialog).GetMethod("Act", BindingFlags.NonPublic | BindingFlags.Instance);
            issueGrid.CurrentCell = issueGrid.Rows[0].Cells[0];
            if (requests.Count != 0 || form.AutoSelectEnabled) throw new Exception("Default toggle unexpectedly selected elements");
            act.Invoke(form, new object[] { true });
            if (!form.Visible || form.IsDisposed || requests.Count != 1 || requests[0].Action != NavigationAction.SelectHosts || requests[0].HostIds[0] != 101) throw new Exception("Manual select closed report or sent wrong instances");
            act.Invoke(form, new object[] { false });
            if (!form.Visible || requests.Count != 2 || requests[1].Action != NavigationAction.OpenSchedule || requests[1].ScheduleId != 1) throw new Exception("Open schedule closed report or sent wrong schedule");
            form.AutoSelectEnabled = true;
            if (requests.Count != 3 || !requests[2].Automatic) throw new Exception("Toggle on did not select current row");
            issueGrid.CurrentCell = issueGrid.Rows[1].Cells[0];
            if (requests.Count != 4 || requests[3].HostIds[0] != 201) throw new Exception("Row change selected a stale row");
            issueGrid.CurrentCell = issueGrid.Rows[2].Cells[0];
            if (requests.Count != 4 || cancellations == 0) throw new Exception("General finding selected unrelated elements");
            form.AutoSelectEnabled = false;
            issueGrid.CurrentCell = issueGrid.Rows[0].Cells[0];
            if (requests.Count != 4) throw new Exception("Toggle off still selected elements");
            using (var bitmap = new Bitmap(form.Width, form.Height))
            { form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height)); bitmap.Save("tmp/pdfs/ui-results.png"); }
            var combo = (ComboBox)typeof(ResultsDialog).GetField("schedules", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
            var tabs = Find<TabControl>(form); combo.SelectedIndex = 1; tabs.SelectedIndex = 1; Application.DoEvents();
            using (var bitmap = new Bitmap(form.Width, form.Height))
            { form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height)); bitmap.Save("tmp/pdfs/ui-preview.png"); }
            var check = (CheckBox)typeof(ResultsDialog).GetField("errorsOnly", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
            check.Checked = true; Application.DoEvents(); var grid = (DataGridView)typeof(ResultsDialog).GetField("issues", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form); if (grid.Rows.Count != 1) throw new Exception("Errors filter did not reduce findings"); var preview = (DataGridView)typeof(ResultsDialog).GetField("preview", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form); if (!preview.Rows[1].Cells[1].ToolTipText.Contains("MAT_KEYNOTE")) throw new Exception("Preview finding was not attached to the material cell");
        }
        Console.WriteLine("PASS production DLL: embedded classifier counts and original XLSX SHA256");
        Console.WriteLine("PASS UI: empty result, classifier status, issue grid, schedule preview, errors filter; synthetic model data only");
        Console.WriteLine("PASS modeless UI: manual actions keep report open; toggle on/off; current row instance IDs; general finding cancels automatic action");
    }
    private static T Find<T>(Control parent) where T : Control
    {
        foreach (Control child in parent.Controls) { if (child is T) return (T)child; var found = Find<T>(child); if (found != null) return found; }
        return null;
    }
}


