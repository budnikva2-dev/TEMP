

// Опции отчёта: выбор разделов, заголовок, организация.
// ============================================================================
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TechScheme
{
    public class ReportOptions
    {
        public bool Scheme { get; set; } = true;
        public bool Objects { get; set; } = true;
        public bool Terminals { get; set; } = true;
        public bool Connections { get; set; } = true;
        public bool Hydraulics { get; set; } = true;
        public bool Nodes { get; set; } = true;
        public bool Flash { get; set; } = true;
        public bool HeatExchangers { get; set; } = true;
        public bool Controllers { get; set; } = true;
        public bool CheckValves { get; set; } = true;
        public bool HeatBalance { get; set; } = true;
        /// <summary>14/15 (сводка): имя проекта — в титул отчёта и подвал.</summary>
        public string ProjectName { get; set; } = "";
        /// <summary>14/15 (сводка): версия сборки — в титул/подвал отчёта.</summary>
        public string AppVersion { get; set; } = "";
        public bool Charts { get; set; } = true;
    }

    public class ReportOptionsForm : Form
    {
        public ReportOptions Options { get; private set; }

        public ReportOptionsForm(bool chartsAvailable)
        {
            Text = "BUDcad 2.2 — Настройки отчёта";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(380, 480);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9.75f);

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(16, 12, 16, 8)
            };

            // P3 UI-ревизии: заголовок группы — фабрика FormKit
            flow.Controls.Add(FormKit.SectionHeader("Разделы отчёта", 340, true, null, dark: false));

            var chkScheme = NewCheck("1. Схема (PNG)", true);
            var chkObjects = NewCheck("2. Перечень объектов", true);
            var chkTerminals = NewCheck("3. Перечень крайних точек", true);
            var chkConnections = NewCheck("4. Перечень связей (труб)", true);
            var chkHydraulics = NewCheck("5. Гидравлический расчёт", true);
            var chkNodes = NewCheck("6. Давления в узлах", true);
            var chkFlash = NewCheck("7. Однократное испарение", true);
            var chkHx = NewCheck("8. Теплообменники", true);
            var chkControllers = NewCheck("9. Контуры регулирования (ПИД)", true);
            var chkCheckValves = NewCheck("10. Обратные клапаны", true);
            var chkHeatBalance = NewCheck("11. Тепловой баланс (HX + печи)", true);
            var chkCharts = NewCheck("12. Динамика (графики датчиков)", chartsAvailable);
            chkCharts.Enabled = chartsAvailable;
            if (!chartsAvailable)
            {
                chkCharts.Text += " — нет данных";
                chkCharts.ForeColor = Color.Gray;
            }

            flow.Controls.Add(chkScheme);
            flow.Controls.Add(chkObjects);
            flow.Controls.Add(chkTerminals);
            flow.Controls.Add(chkConnections);
            flow.Controls.Add(chkHydraulics);
            flow.Controls.Add(chkNodes);
            flow.Controls.Add(chkFlash);
            flow.Controls.Add(chkHx);
            flow.Controls.Add(chkControllers);
            flow.Controls.Add(chkCheckValves);
            flow.Controls.Add(chkHeatBalance);
            flow.Controls.Add(chkCharts);

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            // P3 UI-ревизии: фабрики FormKit
            var ok = FormKit.PrimaryButton("Сформировать", 0, 0);
            ok.DialogResult = DialogResult.OK;
            ok.FlatAppearance.BorderSize = 0;
            var cancel = FormKit.NeutralButton("Отмена", 0, 0);
            cancel.DialogResult = DialogResult.Cancel;
            var selectAll = FormKit.NeutralButton("Все", 0, 0);
            selectAll.Click += (s, e) =>
            {
                chkScheme.Checked = true; chkObjects.Checked = true; chkTerminals.Checked = true; chkConnections.Checked = true;
                chkHydraulics.Checked = true; chkNodes.Checked = true; chkFlash.Checked = true; chkHx.Checked = true;
                chkControllers.Checked = true; chkCheckValves.Checked = true; chkHeatBalance.Checked = true;
                if (chartsAvailable) chkCharts.Checked = true;
            };
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel); buttons.Controls.Add(selectAll);

            Controls.Add(flow);
            Controls.Add(buttons);
            AcceptButton = ok; CancelButton = cancel;

            ok.Click += (s, e) =>
            {
                Options = new ReportOptions
                {
                    Scheme = chkScheme.Checked,
                    Objects = chkObjects.Checked,
                    Terminals = chkTerminals.Checked,
                    Connections = chkConnections.Checked,
                    Hydraulics = chkHydraulics.Checked,
                    Nodes = chkNodes.Checked,
                    Flash = chkFlash.Checked,
                    HeatExchangers = chkHx.Checked,
                    Controllers = chkControllers.Checked,
                    CheckValves = chkCheckValves.Checked,
                    HeatBalance = chkHeatBalance.Checked,
                    Charts = chkCharts.Checked
                };
            };
        }

        private static CheckBox NewCheck(string text, bool defaultChecked)
        {
            return new CheckBox
            {
                Text = text,
                Checked = defaultChecked,
                AutoSize = true,
                Margin = new Padding(0, 4, 0, 4),
                Font = new Font("Segoe UI", 9.75f)
            };
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



