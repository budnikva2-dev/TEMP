

// v2.3-w40 (P1 UI-ревизии, PSR XLIX): FormKit — единый стандарт построения окон.
// Токены стиля + фабрики контролов. Цель: уйти от «лабораторного» вида к коммерческому
// (референс: SOLIDWORKS PropertyManager — секции-группы; AutoCAD Properties — сетка
// «свойство — значение»). Правило: НОВАЯ строка любого окна — только через фабрики FormKit.
// Геометрия сетки (метка 130 px, поле x=140, строка 32 px) сохранена как есть — пилот
// не меняет привычную плотность; визуальный шаг — токенами в следующих спринтах.
// ============================================================================
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TechScheme
{
    /// <summary>Единые токены сетки окон-редакторов и фабрики контролов (PSR XLIX.3).</summary>
    public static class FormKit
    {
        // === токены сетки ===
        public const int LabelWidth = 130;   // ширина колонки меток
        public const int LabelHeight = 24;
        public const int FieldX = 140;       // x контролов (метка + зазор 10)
        public const int RowHeight = 32;     // шаг строк
        public const int ControlHeight = 26;

        // === цветовые токены (панель тёмная; светлая тема — в P2) ===
        public static readonly Color LabelColor = Color.LightGray;                // подписи полей
        public static readonly Color FieldTextColor = Color.FromArgb(230, 235, 240);
        public static readonly Color MutedColor = Color.FromArgb(110, 120, 135);  // подсказки
        public static readonly Color PrimaryColor = Color.FromArgb(0, 150, 136);  // главное действие
        public static readonly Color NeutralColor = Color.FromArgb(70, 75, 90);   // второстепенные действия
        public static readonly Color DangerColor = Color.FromArgb(180, 60, 60);   // разрушающие действия (удаление)
        public static readonly Color SectionTitleColor = Color.FromArgb(150, 160, 175);
        public static readonly Color SectionArrowColor = Color.FromArgb(120, 180, 200);
        public static readonly Color SectionLineColor = Color.FromArgb(70, 76, 88);
        // === светлые окна (диалоги на светлом фоне) ===
        public static readonly Color LabelColorLight = Color.FromArgb(60, 65, 72);
        public static readonly Color MutedColorLight = Color.FromArgb(110, 120, 135);
        public static readonly Color SectionTitleColorLight = Color.FromArgb(60, 70, 85);
        public static readonly Color SectionLineColorLight = Color.FromArgb(220, 225, 232);

        /// <summary>Строка-метка «имя свойства:» — геометрия сетки по токенам.</summary>
        public static Label Label(string text, int y) => new Label
        {
            Text = text,
            Location = new Point(0, y + 2),
            AutoSize = false,
            Width = LabelWidth,
            Height = LabelHeight,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = LabelColor
        };

        /// <summary>Строка-метка с явной координатой (компоновка нестандартного шага).</summary>
        public static Label Label(string text, int x, int y, bool dark = true) => new Label
        {
            Text = text,
            Location = new Point(x, y + 3),
            AutoSize = false,
            Width = LabelWidth,
            Height = LabelHeight,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = dark ? LabelColor : LabelColorLight
        };

        /// <summary>Строка-метка с явной шириной (нестандартная сетка окна).</summary>
        public static Label Label(string text, int x, int y, int width, bool dark = true) => new Label
        {
            Text = text,
            Location = new Point(x, y + 3),
            AutoSize = false,
            Width = width,
            Height = LabelHeight,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = dark ? LabelColor : LabelColorLight
        };

        /// <summary>Строка-метка, выровненная к полю по правому краю.</summary>
        public static Label LabelRight(string text, int y) => new Label
        {
            Text = text,
            Location = new Point(0, y + 2),
            AutoSize = false,
            Width = LabelWidth,
            Height = LabelHeight,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = FieldTextColor
        };

        /// <summary>Приглушённая подсказка под полем (перенос текста, без MessageBox).</summary>
        public static Label Hint(string text, int y, int width, int height = 40) => new Label
        {
            Text = text,
            Location = new Point(0, y),
            AutoSize = false,
            Width = width,
            Height = height,
            ForeColor = MutedColor
        };

        /// <summary>Приглушённая подсказка с явной координатой.</summary>
        public static Label Hint(string text, int x, int y, int width, int height, bool dark = true) => new Label
        {
            Text = text,
            Location = new Point(x, y),
            AutoSize = false,
            Width = width,
            Height = height,
            ForeColor = dark ? MutedColor : MutedColorLight
        };

        /// <summary>Заголовок свёртываемой секции-группы (клик — toggle через onToggle).
        /// onToggle = null — несворабельная секция (без стрелки), напр. «Общие».</summary>
        public static Panel SectionHeader(string title, int width, bool open, Action onToggle, bool dark = true)
        {
            var p = new Panel
            {
                Width = Math.Max(120, width),
                Height = 30,
                Margin = new Padding(0, 2, 0, 6)
            };
            var t = new Label
            {
                Text = title,
                AutoSize = false,
                Width = Math.Max(100, p.Width - (onToggle != null ? 34 : 20)),
                Height = 22,
                ForeColor = dark ? SectionTitleColor : SectionTitleColorLight,
                Font = new Font("Segoe UI Semibold", 9.75f),
                Location = new Point(onToggle != null ? 18 : 0, 5),
                TextAlign = ContentAlignment.MiddleLeft
            };
            p.Controls.Add(t);
            if (onToggle != null)
            {
                var arrow = new Label
                {
                    Text = open ? "▾" : "▸",
                    AutoSize = false,
                    Size = new Size(16, 22),
                    ForeColor = SectionArrowColor,
                    Font = new Font("Segoe UI", 9.75f),
                    Location = new Point(0, 5),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                p.Controls.Add(arrow);
                p.Click += (s, e) => onToggle();
                arrow.Click += (s, e) => onToggle();
                t.Click += (s, e) => onToggle();
                arrow.Cursor = Cursors.Hand;
                t.Cursor = Cursors.Hand;
                p.Cursor = Cursors.Hand;
            }
            var line = new Label
            {
                BackColor = dark ? SectionLineColor : SectionLineColorLight,
                Location = new Point(0, 27),
                Size = new Size(Math.Max(120, width), 1),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            p.Controls.Add(line);
            return p;
        }

        /// <summary>Главное действие окна (акцентный цвет; одна на окно).</summary>
        public static Button PrimaryButton(string text, int x, int y) => MakeButton(text, x, y, PrimaryColor);

        /// <summary>Второстепенное действие (нейтральный цвет).</summary>
        public static Button NeutralButton(string text, int x, int y) => MakeButton(text, x, y, NeutralColor);

        /// <summary>Разрушающее действие (удаление и т.п.) — красный токен.</summary>
        public static Button DangerButton(string text, int x, int y) => MakeButton(text, x, y, DangerColor);

        private static Button MakeButton(string text, int x, int y, Color back)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                AutoSize = true,
                MinimumSize = new Size(0, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = back,
                ForeColor = Color.White
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }
    }
}



