using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ViewSchedule = Autodesk.Revit.DB.ViewSchedule;

namespace A101.RevitNamingAudit
{
    public sealed class SelectionToggle : CheckBox
    {
        public SelectionToggle()
        {
            AutoSize = false; Size = new Size(390, 32); Appearance = Appearance.Button;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AccessibleName = "Выделять при выборе строки"; AccessibleRole = AccessibleRole.CheckButton;
        }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var track = new System.Drawing.Drawing2D.GraphicsPath())
            using (var brush = new SolidBrush(Checked ? Color.SeaGreen : Color.Gray))
            {
                track.AddArc(4, 5, 22, 22, 90, 180); track.AddArc(28, 5, 22, 22, 270, 180); track.CloseFigure();
                e.Graphics.FillPath(brush, track);
            }
            e.Graphics.FillEllipse(Brushes.White, Checked ? 29 : 6, 7, 18, 18);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(60, 0, Width - 60, Height), ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
        }
    }
    public sealed class SchedulePicker : Form
    {
        private readonly CheckedListBox list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, DisplayMember = "Name" };
        public List<ViewSchedule> SelectedSchedules { get { return list.CheckedItems.Cast<ViewSchedule>().ToList(); } }
        public SchedulePicker(IList<ViewSchedule> schedules, long activeId)
        {
            Text = "Проверка имён — выбор спецификаций"; Width = 850; Height = 580; StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 10);
            var info = new Label { Text = "Выберите спецификации стен, крыш и перекрытий. Проверка охватывает конструкции текущего документа, попавшие в эти спецификации.", Dock = DockStyle.Top, Height = 65, Padding = new Padding(12) };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48 };
            var all = new Button { Text = "Выбрать все", AutoSize = true };
            var none = new Button { Text = "Снять выбор", AutoSize = true };
            var run = new Button { Text = "Проверить", AutoSize = true };
            all.Click += (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
            none.Click += (s, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };
            run.Click += (s, e) => { if (list.CheckedItems.Count > 0) { DialogResult = DialogResult.OK; Close(); } else MessageBox.Show(this, "Выберите хотя бы одну спецификацию."); };
            buttons.Controls.AddRange(new Control[] { all, none, run });
            Controls.Add(list); Controls.Add(info); Controls.Add(buttons);
            foreach (ViewSchedule schedule in schedules) list.Items.Add(schedule, schedule.Id.Value == activeId);
        }
    }
    public sealed class ResultsDialog : Form
    {
        private readonly AuditResult result;
        private readonly DataGridView issues = Grid();
        private readonly DataGridView preview = Grid();
        private readonly ComboBox schedules = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 560 };
        private readonly TextBox search = new TextBox { Width = 250 };
        private readonly CheckBox errorsOnly = new CheckBox { Text = "Только ошибки", AutoSize = true };
        private List<IssueRow> visible = new List<IssueRow>();
        private readonly SelectionToggle autoSelect = new SelectionToggle { Text = "Выделять при выборе строки: ВЫКЛ" };
        private readonly Label navigationStatus = new Label { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(10, 3, 10, 3), Text = "Выделение по строке выключено. Для выбора используйте кнопку или включите переключатель." };
        private bool rebinding;
        public event Action<NavigationRequest> NavigateRequested;
        public event Action AutoSelectionDisabled;
        public bool AutoSelectEnabled { get { return autoSelect.Checked; } set { autoSelect.Checked = value; } }
        public ResultsDialog(AuditResult result)
        {
            this.result = result;
            Text = "Revit Naming Audit 1.2 — проверка спецификаций";
            Width = 1380; Height = 820; MinimumSize = new Size(950, 600); StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9);
            var top = new Label { Dock = DockStyle.Top, Height = 88, Padding = new Padding(10), Text = string.Format("Спецификаций: {0}; конструкций: {1}; типов: {2}; материалов: {3}; ошибок: {4}; время: {5:0.00} с.\n{6}\nКрасный — ошибка, жёлтый — требуется проверка. Подсветка показана в этом окне. Исходные имена и оформление Revit не изменяются.", result.Schedules.Count, result.Hosts, result.Types, result.Materials, result.Issues.Count(x => x.Level == "Ошибка"), result.Duration.TotalSeconds, result.ClassifierStatus) };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40 };
            schedules.Items.Add("Все спецификации");
            foreach (var schedule in result.Schedules) schedules.Items.Add(schedule.Name);
            schedules.SelectedIndex = 0;
            bar.Controls.AddRange(new Control[] { schedules, new Label { Text = "Поиск:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, search, errorsOnly });
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var findings = new TabPage("Ошибки и замечания"); findings.Controls.Add(issues);
            var table = new TabPage("Таблица спецификации с подсветкой"); table.Controls.Add(preview);
            tabs.TabPages.Add(findings); tabs.TabPages.Add(table);
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50 };
            Button open = Button("Открыть спецификацию", () => Act(false));
            Button select = Button("Выделить конструкции", () => Act(true));
            Button export = Button("Экспорт CSV", Export);
            bottom.Controls.AddRange(new Control[] { open, select, export, Button("Закрыть", () => Close()) });
            var selectionBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38 };
            selectionBar.Controls.Add(autoSelect);
            Controls.Add(tabs); Controls.Add(selectionBar); Controls.Add(bar); Controls.Add(top); Controls.Add(navigationStatus); Controls.Add(bottom);
            schedules.SelectedIndexChanged += (s, e) => RefreshData(); search.TextChanged += (s, e) => RefreshIssues(); errorsOnly.CheckedChanged += (s, e) => RefreshIssues();
            issues.CellFormatting += (s, e) => { if (e.RowIndex >= 0 && e.RowIndex < visible.Count) issues.Rows[e.RowIndex].DefaultCellStyle.BackColor = visible[e.RowIndex].Level == "Ошибка" ? Color.MistyRose : Color.LightYellow; };
            preview.CellFormatting += FormatPreviewCell;
            issues.CurrentCellChanged += (s, e) => { if (!rebinding && autoSelect.Checked) SelectCurrentRow(true); };
            autoSelect.CheckedChanged += (s, e) =>
            {
                autoSelect.Text = "Выделять при выборе строки: " + (autoSelect.Checked ? "ВКЛ" : "ВЫКЛ");
                if (autoSelect.Checked) SelectCurrentRow(true);
                else { AutoSelectionDisabled?.Invoke(); SetNavigationStatus("Выделение по строке выключено."); }
            };
            issues.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            issues.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
            RefreshData();
        }
        private static DataGridView Grid()
        {
            return new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, BackgroundColor = Color.White, AutoGenerateColumns = true, RowHeadersWidth = 62 };
        }
        private static Button Button(string title, Action action)
        { var b = new Button { Text = title, AutoSize = true, Height = 32 }; b.Click += (s, e) => action(); return b; }
        private void RefreshIssues()
        {
            rebinding = true;
            AutoSelectionDisabled?.Invoke();
            try
            {
                string query = search.Text;
                long id = schedules.SelectedIndex <= 0 ? 0 : result.Schedules[schedules.SelectedIndex - 1].Id;
                visible = result.Issues.Where(x => (id == 0 || x.ScheduleId == id) && (!errorsOnly.Checked || x.Level == "Ошибка") && (string.IsNullOrEmpty(query) || (x.Name + " " + x.Message + " " + x.Rule + " " + x.Schedule).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                issues.DataSource = visible;
                string[] headings = { "Спецификация", "Результат", "Объект", "Имя", "ID", "Правило", "Пояснение" };
                for (int i = 0; i < headings.Length; i++) issues.Columns[i].HeaderText = headings[i];
                issues.Columns["Message"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                issues.Columns["Name"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None; issues.Columns["Name"].Width = 350;
                issues.ClearSelection(); issues.CurrentCell = null;
            }
            finally { rebinding = false; }
        }
        private void FormatPreviewCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || schedules.SelectedIndex <= 0) return;
            var snapshot = result.Schedules[schedules.SelectedIndex - 1];
            List<Finding> found;
            if (!snapshot.Highlights.TryGetValue(Convert.ToString(e.Value), out found) || found.Count == 0) return;
            e.CellStyle.BackColor = found.Any(x => x.Severity == Severity.Error) ? Color.MistyRose : Color.LightYellow;
            e.CellStyle.SelectionBackColor = found.Any(x => x.Severity == Severity.Error) ? Color.LightCoral : Color.Khaki;
            e.CellStyle.SelectionForeColor = Color.Black;
            preview.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText = string.Join(Environment.NewLine, found.Select(x => x.Code + ": " + x.Message).Distinct());
        }
        private void RefreshData()
        {
            RefreshIssues(); preview.DataSource = null; preview.Columns.Clear();
            if (schedules.SelectedIndex <= 0) { preview.Columns.Add("info", "Выберите одну спецификацию в списке сверху для просмотра таблицы"); preview.Columns[0].Width = 800; return; }
            ScheduleSnapshot schedule = result.Schedules[schedules.SelectedIndex - 1];
            var data = new DataTable();
            int count = schedule.Rows.Count == 0 ? 0 : schedule.Rows[0].Length;
            for (int c = 0; c < count; c++) data.Columns.Add("Столбец " + (c + 1));
            foreach (string[] row in schedule.Rows) data.Rows.Add(row.Cast<object>().ToArray());
            preview.DataSource = data;
        }
        private void Act(bool select)
        {
            if (select) { SelectCurrentRow(false); return; }
            var row = issues.CurrentRow == null ? null : issues.CurrentRow.DataBoundItem as IssueRow;
            long id = row != null ? row.ScheduleId : schedules.SelectedIndex > 0 ? result.Schedules[schedules.SelectedIndex - 1].Id : 0;
            if (id == 0) { SetNavigationStatus("Выберите спецификацию или строку замечания."); return; }
            NavigateRequested?.Invoke(new NavigationRequest(NavigationAction.OpenSchedule, id));
        }
        private void SelectCurrentRow(bool automatic)
        {
            var row = issues.CurrentRow == null ? null : issues.CurrentRow.DataBoundItem as IssueRow;
            if (row == null || row.HostIds.Count == 0)
            {
                AutoSelectionDisabled?.Invoke();
                SetNavigationStatus(row == null ? "Выберите строку замечания к типу или материалу." : "Это общее замечание; связанных конструкций для выделения нет.");
                return;
            }
            NavigateRequested?.Invoke(new NavigationRequest(NavigationAction.SelectHosts, row.ScheduleId, row.HostIds.ToArray(), automatic));
        }
        public void SetNavigationStatus(string text)
        {
            if (!IsDisposed && !Disposing) navigationStatus.Text = text;
        }
        private static string Csv(string s)
        {
            s = s ?? "";
            if (s.TrimStart().StartsWith("=") || s.TrimStart().StartsWith("+") || s.TrimStart().StartsWith("-") || s.TrimStart().StartsWith("@")) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        private void Export()
        {
            using (var save = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "RevitNamingAudit_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv" })
            {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (var writer = new StreamWriter(save.FileName, false, new UTF8Encoding(true)))
                    {
                        writer.WriteLine("Спецификация;Результат;Объект;Имя;ID;Правило;Пояснение");
                        foreach (var x in visible) writer.WriteLine(string.Join(";", new[] { x.Schedule, x.Level, x.Object, x.Name, x.Id.ToString(), x.Rule, x.Message }.Select(Csv)));
                    }
                    MessageBox.Show(this, "Сохранены текущие отфильтрованные замечания: " + visible.Count);
                }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить отчёт: " + ex.Message); }
            }
        }
    }
}




