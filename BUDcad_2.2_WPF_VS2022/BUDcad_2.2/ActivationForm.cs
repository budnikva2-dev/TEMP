

// Новое: логин+пароль (облачная проверка Supabase), мастер-код в поле логина,
// ежедневный код — в поле логина (без пароля), защита от перевода времени
// (OfflineGuard: журнал входов bc2core.idx рядом с exe / LocalApplicationData).
// Замена ActivаtionForm v1-линии зафиксирована по команде владельца («зафиксируй изменения»).
// Ключ Supabase (publishable) — установлен владельцем в этой фиксации.
// Supabase REST: apps -> users (logins_left--), login_history.
// Пометка AI-ассистента (не трогать без команды владельца):
//  (а) пароль передаётся в GET-запросе (виден в логах сервера) — кандидат на RPC/POST;
//  (б) publishable-ключ в исходнике — RLS-политика таблицы users обязана запрещать
//      SELECT чужих строк и UPDATE logins_left всем, кроме сервисного ключа;
//  (в) OfflineGuard — XOR+Base64 (маскировка, не криптография) — осознанно.
// =====================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace TechScheme
{
    public class ActivationForm : Form
    {
        private Button _btnOk;
        private TextBox _txtLogin;
        private TextBox _txtPassword;
        private Button _btnEye;
        private bool _isPasswordVisible = false;

        // w75: одноразовый вход (запрос в Yaseek → код); секрет запроса и machine_id — локально.
        private Button _btnOneTime;
        private Label _lblOneTimeStatus;
        private Label _lblCode;
        private TextBox _txtCode;
        private System.Windows.Forms.Timer _pollTimer;
        private bool _oneTimePolling;
        private string _oneTimeRequestId;
        private string _oneTimeSecret;
        private string _lastLoginError;
        private static string _machineIdFallback;

        private const string Salt = "BUDcad_Secret_Salt_2026";
        private const string MasterCode = "1661";

        // --- НАСТРОЙКИ SUPABASE ДЛЯ BUDcad ---
        private const string SupabaseUrl = "https://pdlmdezhujnuvjvjtxuw.supabase.co/rest/v1/";
        private const string SupabaseKey = "sb_publishable_w8KcrbubAxFcol3BiMIDnA_QL0vUNLy";
        private const string AppCode = "001";

        private static readonly Color BgColor = Color.FromArgb(245, 247, 250);
        private static readonly Color TextColorDark = Color.FromArgb(30, 35, 45);
        private static readonly Color TextColorGray = Color.FromArgb(120, 130, 145);
        private static readonly Color AccentColor = Color.FromArgb(0, 150, 136);

        // --- Доставка 26.12: КАРДИНАЛЬНЫЙ редизайн приветственной формы (замечание
        // владельца «приветственная форма тоже без дизайна — устаревшая очень»):
        // сплит-карточка: слева ТЁМНАЯ бренд-панель (логотип-глиф, имя продукта,
        // список возможностей), справа — светлая форма входа. Логика активации
        // (мастер-код / дневной код / Supabase / OfflineGuard) — 1:1, не менялась.
        private static readonly Color BrandBg = Color.FromArgb(22, 28, 38);
        private static readonly Color BrandBg2 = Color.FromArgb(34, 44, 58);

        public ActivationForm()
        {
            Text = "BUDcad 2.2 (" + MainForm.AppVersion + ") — Активация"; // w21r
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(860, 620); // w75: +60 px под кнопку одноразового входа и поле кода
            FormBorderStyle = FormBorderStyle.None;
            BackColor = BgColor;
            Font = new Font("Segoe UI", 10f);
            DoubleBuffered = true;

            this.Paint += ActivationForm_Paint;

            // ================= ЛЕВАЯ БРЕНД-ПАНЕЛЬ =================================
            var brand = new Panel { Bounds = new Rectangle(0, 0, 386, 620), BackColor = BrandBg };
            // градиент тёмной панели + скругление левых углов карты
            brand.Paint += (s, e) =>
            {
                using (var lg = new LinearGradientBrush(new Rectangle(0, 0, brand.Width, brand.Height), BrandBg, BrandBg2, LinearGradientMode.Vertical))
                    e.Graphics.FillRectangle(lg, brand.ClientRectangle);
            };
            brand.MouseDown += (s, e) => DragWindow(); // тянуть окно за любую точку бренд-панели
            brand.Controls.Add(MakeBrandLabel("BUDcad 2.2", new Font("Segoe UI", 24f, FontStyle.Bold), Color.White, 34, 44, 300));
            brand.Controls.Add(MakeBrandLabel("(" + MainForm.AppVersion + ")", new Font("Consolas", 10f), Color.FromArgb(120, 135, 155), 36, 100, 300));
            brand.Controls.Add(MakeBrandLabel("ИНЖЕНЕРНЫЙ СИМУЛЯТОР\nТЕХНОЛОГИЧЕСКИХ СХЕМ", new Font("Segoe UI Semibold", 9.75f), Color.FromArgb(0, 190, 170), 36, 130, 310));
            int fy = 190;
            foreach (var feature in new[]
            {
                "Построение 3D-технологических схем",
                "Гидравлика: Дарси–Вейсбах, GGA",
                "Фазовое равновесие (PR EOS), флэш",
                "Динамическая симуляция процессов",
                "ПИД-регулирование и Digital Twin",
            })
            {
                var row = new Label
                {
                    Text = feature,
                    AutoSize = false,
                    Bounds = new Rectangle(52, fy, 310, 26),
                    ForeColor = Color.FromArgb(205, 215, 228),
                    Font = new Font("Segoe UI", 10f),
                };
                brand.Controls.Add(row);
                // маркер-галочка строки
                var mark = new Label { Bounds = new Rectangle(36, fy + 5, 12, 12), BackColor = Color.Transparent };
                mark.Paint += (s, e) =>
                {
                    using (var pen = new Pen(Color.FromArgb(0, 190, 170), 1.8f))
                        e.Graphics.DrawLines(pen, new[] { new PointF(1, 6), new PointF(4.5f, 9.5f), new PointF(10, 2) });
                };
                brand.Controls.Add(mark);
                fy += 34;
            }
            brand.Controls.Add(MakeBrandLabel(MainForm.AppVersionStamp, new Font("Consolas", 8.5f), Color.FromArgb(95, 108, 126), 36, 620 - 46, 330));
            Controls.Add(brand);

            // ================= ПРАВАЯ ФОРМА ВХОДА =================================
            int fx = 386 + 64;

            var lblLogin = new Label
            {
                Text = "ЛОГИН",
                Font = new Font("Segoe UI Semibold", 9f),
                ForeColor = TextColorGray,
                AutoSize = false,
                Bounds = new Rectangle(fx, 96, 340, 18),
            };
            Controls.Add(lblLogin);

            _txtLogin = new TextBox
            {
                Location = new Point(fx, 118),
                Width = 340,
                Height = 40,
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                ForeColor = TextColorDark,
                TextAlign = HorizontalAlignment.Center,
                BorderStyle = BorderStyle.FixedSingle
            };
            _txtLogin.Enter += (s, e) => HintFocus(_txtLogin, true);
            _txtLogin.Leave += (s, e) => HintFocus(_txtLogin, false);

            var lblPassword = new Label
            {
                Text = "ПАРОЛЬ",
                Font = new Font("Segoe UI Semibold", 9f),
                ForeColor = TextColorGray,
                AutoSize = false,
                Bounds = new Rectangle(fx, 180, 340, 18),
            };
            Controls.Add(lblPassword);

            _txtPassword = new TextBox
            {
                Location = new Point(fx, 202),
                Width = 300,
                Height = 40,
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                ForeColor = TextColorDark,
                PasswordChar = '●',
                TextAlign = HorizontalAlignment.Center,
                BorderStyle = BorderStyle.FixedSingle
            };
            _txtPassword.Enter += (s, e) => HintFocus(_txtPassword, true);
            _txtPassword.Leave += (s, e) => HintFocus(_txtPassword, false);

            _btnEye = new Button
            {
                Location = new Point(fx + 304, 202),
                Width = 36,
                Height = 36,
                FlatStyle = FlatStyle.Flat,
                BackColor = BgColor,
                Font = new Font("Segoe UI Emoji", 11f),
                Text = "👁",
                Cursor = Cursors.Hand,
                TabStop = false
            };
            _btnEye.FlatAppearance.BorderColor = Color.FromArgb(200, 205, 210);
            _btnEye.Click += (s, e) =>
            {
                _isPasswordVisible = !_isPasswordVisible;
                _txtPassword.PasswordChar = _isPasswordVisible ? '\0' : '●';
                _btnEye.BackColor = _isPasswordVisible ? Color.FromArgb(224, 240, 238) : BgColor;
            };

            _btnOk = new Button
            {
                Text = "Войти",
                Location = new Point(fx, 278),
                Width = 340,
                Height = 46,
                FlatStyle = FlatStyle.Flat,
                BackColor = AccentColor,
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 12f),
                Cursor = Cursors.Hand
            };
            _btnOk.FlatAppearance.BorderSize = 0;
            _btnOk.Click += (s, e) => CheckCode();

            _btnOk.MouseEnter += (s, e) => _btnOk.BackColor = Color.FromArgb(0, 170, 155);
            _btnOk.MouseLeave += (s, e) => _btnOk.BackColor = AccentColor;

            // w75: одноразовый вход по коду из Yaseek (для тех, у кого нет пароля).
            _btnOneTime = new Button
            {
                Text = "Нет пароля — запросить одноразовый вход",
                Location = new Point(fx, 332),
                Width = 340,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(236, 241, 245),
                ForeColor = TextColorDark,
                Font = new Font("Segoe UI", 9.75f),
                Cursor = Cursors.Hand
            };
            _btnOneTime.FlatAppearance.BorderColor = Color.FromArgb(200, 205, 210);
            _btnOneTime.Click += (s, e) => StartOneTimeLogin();

            _lblOneTimeStatus = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 9f),
                ForeColor = AccentColor,
                AutoSize = false,
                Bounds = new Rectangle(fx, 368, 340, 20),
                Visible = false,
            };

            _lblCode = new Label
            {
                Text = "КОД ОДНОРАЗОВОГО ВХОДА",
                Font = new Font("Segoe UI Semibold", 9f),
                ForeColor = TextColorGray,
                AutoSize = false,
                Bounds = new Rectangle(fx, 392, 340, 16),
                Visible = false,
            };

            _txtCode = new TextBox
            {
                Location = new Point(fx, 410),
                Width = 340,
                Height = 34,
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                ForeColor = TextColorDark,
                TextAlign = HorizontalAlignment.Center,
                BorderStyle = BorderStyle.FixedSingle,
                Visible = false
            };
            _txtCode.Enter += (s, e) => HintFocus(_txtCode, true);
            _txtCode.Leave += (s, e) => HintFocus(_txtCode, false);

            var lblHint = new Label
            {
                Text = "В поле логина принимаются: мастер-код или ежедневный код (без пароля).",
                Font = new Font("Segoe UI", 9f),
                ForeColor = TextColorGray,
                AutoSize = false,
                Bounds = new Rectangle(fx, 452, 340, 34),
            };
            Controls.Add(lblHint);

            var lblFooter = new Label
            {
                Text = "Ежедневный код уточните у разработчика: BudnikVA2@yandex.ru\nс пометкой «BUDcad 2.2» в теме письма.",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Italic),
                ForeColor = TextColorGray,
                AutoSize = false,
                Bounds = new Rectangle(fx, 520, 350, 48),
            };
            Controls.Add(lblFooter);

            var btnClose = new Button
            {
                Text = "✕",
                Location = new Point(860 - 44, 10),
                Width = 34,
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                ForeColor = TextColorGray,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                TabStop = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.MouseEnter += (s, e) => btnClose.ForeColor = Color.FromArgb(220, 80, 70);
            btnClose.MouseLeave += (s, e) => btnClose.ForeColor = TextColorGray;
            btnClose.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            Controls.Add(_txtLogin);
            Controls.Add(_txtPassword);
            Controls.Add(_btnEye);
            Controls.Add(_btnOk);
            Controls.Add(_btnOneTime);
            Controls.Add(_lblOneTimeStatus);
            Controls.Add(_lblCode);
            Controls.Add(_txtCode);
            Controls.Add(btnClose);

            AcceptButton = _btnOk;
        }

        private static Label MakeBrandLabel(string text, Font font, Color color, int x, int y, int width)
        {
            int lines = 1 + text.Count(ch => ch == '\n'); // многострочные слоганы — высота по числу строк
            return new Label
            {
                Text = text,
                Font = font,
                ForeColor = color,
                AutoSize = false,
                Bounds = new Rectangle(x, y, width, (font.Height + 2) * lines + 4),
                BackColor = Color.Transparent,
            };
        }

        /// <summary>Подсветка полей ввода при фокусе (плоский «поплавок»-стиль).</summary>
        private void HintFocus(TextBox tb, bool focused)
        {
            try { tb.BackColor = focused ? Color.FromArgb(235, 248, 246) : Color.White; } catch { /* окно закрывается */ }
        }

        /// <summary>Тянуть безрамочное окно за любую точку (release capture + WM_NCLBUTTONDOWN).</summary>
        private void DragWindow()
        {
            ReleaseCapture();
            SendMessage(Handle, 0xA1, 0x2, 0);
        }

        private const string CodeAlphabet = "0123456789DFGJLNQRSUVWZ";

        /// <summary>w76: ядро дневного кода по строке даты «yyyyMMdd» (алгоритм/соль/алфавит/длина
        /// НЕ менялись с 75-И: MD5(дата + соль), 8 символов по модулю алфавита).</summary>
        internal static string DailyCodeForDate(string dateStr)
        {
            using (var md5 = MD5.Create())
            {
                byte[] inputBytes = Encoding.ASCII.GetBytes(dateStr + Salt);
                byte[] hashBytes = md5.ComputeHash(inputBytes);

                var sb = new System.Text.StringBuilder(8);
                for (int i = 0; i < 8; i++)
                    sb.Append(CodeAlphabet[hashBytes[i] % CodeAlphabet.Length]);
                return sb.ToString();
            }
        }

        private string GenerateDailyCode(int dayOffset = 0)
        {
            string dateStr = DateTime.Now.AddDays(dayOffset).ToString("yyyyMMdd");
            return DailyCodeForDate(dateStr);
        }

        /// <summary>w76 (санкция 2): тот же дневной код, но по дате UTC+5 — так его считает Yaseek
        /// (UtcNow + 300 минут). Принимаем ОБА варианта: локальную дату и дату UTC+5.</summary>
        private string GenerateDailyCodeUtc5(int dayOffset = 0)
        {
            string dateStr = DateTime.UtcNow.AddHours(5).AddDays(dayOffset).ToString("yyyyMMdd");
            return DailyCodeForDate(dateStr);
        }

        private void ActivationForm_Paint(object sender, PaintEventArgs e)
        {
            using (var path = new GraphicsPath())
            {
                int radius = 12;
                path.AddArc(0, 0, radius, radius, 180, 90);
                path.AddArc(Width - radius, 0, radius, radius, 270, 90);
                path.AddArc(Width - radius, Height - radius, radius, radius, 0, 90);
                path.AddArc(0, Height - radius, radius, radius, 90, 90);
                path.CloseAllFigures();

                var oldRegion91 = this.Region;
                this.Region = new Region(path);
                oldRegion91?.Dispose();

                using (var pen = new Pen(Color.FromArgb(200, 205, 210), 1f))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.DrawPath(pen, path);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, 0x2, 0);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern int SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        // --- ГЛАВНЫЙ МЕТОД ПРОВЕРКИ ---
        private async void CheckCode()
        {
            string login = _txtLogin.Text.Trim();
            string password = _txtPassword.Text.Trim();

            // w75: введён одноразовый код — уходит в redeem_code, а не в обычную ветку входа
            if (_txtCode != null && !string.IsNullOrEmpty(_txtCode.Text.Trim()))
            {
                await RedeemOneTimeCodeAsync(_txtCode.Text.Trim());
                return;
            }

            // 1. МАСТЕР-КОД
            // 1. МАСТЕР-КОД — w22: принимается в любом из двух полей (замечание владельца 21:31):
            // раньше — только в поле логина при пустом пароле, иначе уходило в облачную проверку
            if ((login == MasterCode && string.IsNullOrEmpty(password))
                || (password == MasterCode && string.IsNullOrEmpty(login)))
            {
                OfflineGuard.SaveLoginDate(); // <--- ЗАПИСЬ В ЖУРНАЛ
                _ = WriteCodeLoginHistoryAsync("вход мастер-кодом"); // w49: фиксация и кодового входа
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            // 2. ЗАЩИТА ОТ СМЕНЫ ВРЕМЕНИ
            if (OfflineGuard.IsTimeRolledBack())
            {
                MessageBox.Show(this, "Доступ заблокирован.\nВы уже входили в будущем, либо системное время было изменено назад.\nПожалуйста, восстановите правильное время.",
                    "Защита от изменения времени", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 3. ЕЖЕДНЕВНЫЙ КОД — w76 (санкция 2): принимается код по ЛОКАЛЬНОЙ дате ИЛИ по дате UTC+5
            // (второй вариант считает Yaseek: UtcNow + 300 минут). Алгоритм/соль/алфавит/длина не менялись.
            if (string.IsNullOrEmpty(password) && (login == GenerateDailyCode() || login == GenerateDailyCodeUtc5()))
            {
                OfflineGuard.SaveLoginDate(); // <--- ЗАПИСЬ В ЖУРНАЛ
                _ = WriteCodeLoginHistoryAsync("вход по дневному коду"); // w49: фиксация и кодового входа
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            // 4. ЛОГИН И ПАРОЛЬ ЧЕРЕЗ ОБЛАКО (Supabase)
            if (!string.IsNullOrEmpty(login) && !string.IsNullOrEmpty(password))
            {
                _btnOk.Enabled = false;
                _btnOk.Text = "Проверка...";

                bool isValid = await CheckSupabaseLoginAsync(login, password);

                _btnOk.Enabled = true;
                _btnOk.Text = "Войти";

                if (isValid)
                {
                    OfflineGuard.SaveLoginDate(); // <--- ЗАПИСЬ В ЖУРНАЛ
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }
                else
                {
                    // w75: причина отказа приходит из verify_login (нет входов / неверный пароль / нет связи)
                    MessageBox.Show(this, _lastLoginError ?? "Неверный логин/пароль, нет интернета или закончились входы.",
                        "Ошибка активации", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            MessageBox.Show(this, "Неверные данные для входа.", "Ошибка активации", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        // w49: фиксация входа по дневному/мастер-коду в Supabase —
        // запись без пользователя (user_id null) со статусом типа входа. Fire-and-forget:
        // окно закрывается, не дожидаясь сети; сбои видны в log.txt по строке
        // «АКТИВАЦИЯ: log_code_login → HTTP …».
        // w75: пишется через серверную функцию log_code_login, а не прямым POST в таблицу.
        private async Task WriteCodeLoginHistoryAsync(string statusMsg)
        {
            try
            {
                using var client = new HttpClient();
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.Add("apikey", SupabaseKey);
                client.DefaultRequestHeaders.Add("Authorization", $"Bearer {SupabaseKey}");
                var req = new HttpRequestMessage(HttpMethod.Post, $"{SupabaseUrl}rpc/log_code_login");
                req.Content = new StringContent(
                    RpcJson("p_app_code", AppCode, "p_kind", statusMsg), Encoding.UTF8, "application/json");
                var res = await client.SendAsync(req);
                if (!res.IsSuccessStatusCode)
                    SessionLog.Write($"АКТИВАЦИЯ: log_code_login → HTTP {(int)res.StatusCode} «{statusMsg}»");
            }
            catch (Exception exW49)
            {
                SessionLog.Write("АКТИВАЦИЯ: log_code_login не отправлен: " + exW49.Message);
            }
        }

        // --- МЕТОД ЗАПРОСА К SUPABASE ---
        private async Task<bool> CheckSupabaseLoginAsync(string username, string password)
        {
            _lastLoginError = null;
            using var client = new HttpClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.Add("apikey", SupabaseKey);
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {SupabaseKey}");

            try
            {
                // w75: пароль уходит в ТЕЛЕ запроса (раньше — в GET-строке),
                // приложение и пользователь ищутся ВНУТРИ verify_login, списание входа — атомарное.
                string body = RpcJson(
                    "p_app_code", AppCode, "p_username", username, "p_password", password);
                var res = await client.PostAsync($"{SupabaseUrl}rpc/verify_login",
                    new StringContent(body, Encoding.UTF8, "application/json"));
                string json = await res.Content.ReadAsStringAsync();
                if (!res.IsSuccessStatusCode)
                {
                    _lastLoginError = RpcErrorText(json, res.StatusCode);
                    return false;
                }

                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                {
                    _lastLoginError = "Сервер вернул неожиданный ответ.";
                    return false;
                }

                var row = doc.RootElement[0];
                bool ok = row.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                string reason = row.TryGetProperty("reason", out var rsEl) && rsEl.ValueKind == JsonValueKind.String
                    ? rsEl.GetString() : null;

                if (!ok)
                {
                    _lastLoginError = reason == "no_logins"
                        ? "Закончились входы. Нажмите «Нет пароля — запросить одноразовый вход»."
                        : reason == "app_not_found"
                            ? "Приложение не найдено на сервере."
                            : "Неверный логин или пароль.";
                    return false;
                }

                int userId = row.TryGetProperty("user_id", out var uidEl) && uidEl.ValueKind == JsonValueKind.Number
                    ? uidEl.GetInt32() : 0;
                if (userId > 0) ActivityTracker.SetUser(userId); // w19: трекер активности привязан к пользователю

                return true;
            }
            catch (Exception exRpc)
            {
                SessionLog.Write("АКТИВАЦИЯ: verify_login не выполнен — " + exRpc.Message);
                _lastLoginError = "Нет связи с сервером. Проверьте интернет и повторите.";
                return false;
            }
        }

        /// <summary>w75: JSON-тело RPC-запроса из пар «ключ, значение».</summary>
        private static string RpcJson(params string[] keyValues)
        {
            var map = new Dictionary<string, string>();
            for (int i = 0; i + 1 < keyValues.Length; i += 2)
                map[keyValues[i]] = keyValues[i + 1] ?? string.Empty;
            return JsonSerializer.Serialize(map);
        }

        /// <summary>w75: понятный текст ошибки PostgREST/RPC вместо кода ошибки.</summary>
        private static string RpcErrorText(string json, System.Net.HttpStatusCode status)
        {
            string raw = json ?? string.Empty;
            if (raw.Contains("rate_limit_exceeded"))
                return "Слишком много запросов с этого компьютера (не более 3 в час). Попробуйте позже.";
            if (raw.Contains("app_not_found"))
                return "Приложение не найдено на сервере.";
            if ((int)status == 429)
                return "Слишком много запросов. Попробуйте позже.";
            return "Сервер недоступен. Проверьте интернет и повторите.";
        }

        /// <summary>w75: локальный каталог состояния активации (тот же, что у fallback-лицензии).</summary>
        private static string LocalStateDir()
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BUDcad_2.1");
            if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>w75: устойчивый GUID машины (создаётся один раз, хранится локально) — под лимит запросов.</summary>
        private static string GetOrCreateMachineId()
        {
            try
            {
                string path = System.IO.Path.Combine(LocalStateDir(), "bc2machine.id");
                if (System.IO.File.Exists(path))
                {
                    string existing = System.IO.File.ReadAllText(path).Trim();
                    if (!string.IsNullOrEmpty(existing)) return existing;
                }
                string id = Guid.NewGuid().ToString("D");
                System.IO.File.WriteAllText(path, id);
                return id;
            }
            catch (Exception exMid)
            {
                SessionLog.Write("АКТИВАЦИЯ: machine_id не сохранён — " + exMid.Message);
                // без файла — стабильный на процесс идентификатор, чтобы лимит запросов работал
                if (string.IsNullOrEmpty(_machineIdFallback)) _machineIdFallback = Guid.NewGuid().ToString("D");
                return _machineIdFallback;
            }
        }

        /// <summary>w75: сохранение секрета запроса одноразового входа локально (не в БД, не в коде).</summary>
        private static void SaveRequestState(string requestId, string secret)
        {
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(LocalStateDir(), "bc2request.idx"), requestId + "|" + secret);
            }
            catch (Exception exSr)
            {
                SessionLog.Write("АКТИВАЦИЯ: секрет запроса не сохранён — " + exSr.Message);
            }
        }

        /// <summary>w75: очистка локального секрета запроса после успеха/отказа.</summary>
        private static void ClearRequestState()
        {
            try
            {
                string path = System.IO.Path.Combine(LocalStateDir(), "bc2request.idx");
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }
            catch (Exception exCr)
            {
                SessionLog.Write("АКТИВАЦИЯ: секрет запроса не удалён — " + exCr.Message);
            }
        }

        /// <summary>w75: кнопка «Нет пароля — запросить одноразовый вход» → rpc/request_login.</summary>
        private async void StartOneTimeLogin()
        {
            string login = _txtLogin.Text.Trim();
            if (string.IsNullOrEmpty(login))
            {
                MessageBox.Show(this, "Введите логин, для которого запрашивается одноразовый вход.",
                    "Одноразовый вход", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (_oneTimePolling) return; // опрос уже идёт — второй запрос не нужен

            _btnOneTime.Enabled = false;
            _lblOneTimeStatus.Visible = true;
            _lblOneTimeStatus.Text = "Запрос одноразового входа...";

            try
            {
                using var client = new HttpClient();
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.Add("apikey", SupabaseKey);
                client.DefaultRequestHeaders.Add("Authorization", $"Bearer {SupabaseKey}");
                string body = RpcJson(
                    "p_app_code", AppCode, "p_username", login, "p_machine_id", GetOrCreateMachineId());
                var res = await client.PostAsync($"{SupabaseUrl}rpc/request_login",
                    new StringContent(body, Encoding.UTF8, "application/json"));
                string json = await res.Content.ReadAsStringAsync();
                if (!res.IsSuccessStatusCode)
                {
                    _lblOneTimeStatus.Text = RpcErrorText(json, res.StatusCode);
                    _btnOneTime.Enabled = true;
                    return;
                }

                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                {
                    _lblOneTimeStatus.Text = "Сервер вернул неожиданный ответ.";
                    _btnOneTime.Enabled = true;
                    return;
                }

                _oneTimeRequestId = doc.RootElement[0].GetProperty("request_id").GetString();
                _oneTimeSecret = doc.RootElement[0].GetProperty("request_secret").GetString();
                SaveRequestState(_oneTimeRequestId, _oneTimeSecret);
                _lblOneTimeStatus.Text = "Ожидает подтверждения в Yaseek...";
                StartOneTimePolling();
            }
            catch (Exception exOt)
            {
                SessionLog.Write("АКТИВАЦИЯ: request_login не выполнен — " + exOt.Message);
                _lblOneTimeStatus.Text = "Нет связи с сервером. Проверьте интернет и повторите.";
                _btnOneTime.Enabled = true;
            }
        }

        /// <summary>w75: опрос статуса запроса раз в 5 секунд (poll_request).</summary>
        private void StartOneTimePolling()
        {
            StopOneTimePolling();
            _oneTimePolling = true;
            _pollTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _pollTimer.Tick += async (s, e) => { await PollOneTimeOnceAsync(); };
            _pollTimer.Start();
        }

        /// <summary>w75: остановка и освобождение таймера опроса.</summary>
        private void StopOneTimePolling()
        {
            _oneTimePolling = false;
            if (_pollTimer != null)
            {
                _pollTimer.Stop();
                _pollTimer.Dispose();
                _pollTimer = null;
            }
        }

        /// <summary>w75: один тик опроса. Сеть моргнула — просто ждём следующий тик.</summary>
        private async Task PollOneTimeOnceAsync()
        {
            if (!_oneTimePolling || string.IsNullOrEmpty(_oneTimeRequestId)) return;
            try
            {
                using var client = new HttpClient();
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.Add("apikey", SupabaseKey);
                client.DefaultRequestHeaders.Add("Authorization", $"Bearer {SupabaseKey}");
                string body = RpcJson(
                    "p_request_id", _oneTimeRequestId, "p_secret", _oneTimeSecret);
                var res = await client.PostAsync($"{SupabaseUrl}rpc/poll_request",
                    new StringContent(body, Encoding.UTF8, "application/json"));
                if (!res.IsSuccessStatusCode) return;

                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) return;

                string status = doc.RootElement[0].TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String
                    ? st.GetString() : null;
                switch (status)
                {
                    case "approved":
                        StopOneTimePolling();
                        _lblOneTimeStatus.Text = "Вход подтверждён. Введите код из Yaseek.";
                        _lblCode.Visible = true;
                        _txtCode.Visible = true;
                        _txtCode.Focus();
                        break;
                    case "rejected":
                        StopOneTimePolling();
                        ClearRequestState();
                        _lblOneTimeStatus.Text = "Запрос отклонён.";
                        _btnOneTime.Enabled = true;
                        break;
                    case "expired":
                        StopOneTimePolling();
                        ClearRequestState();
                        _lblOneTimeStatus.Text = "Срок запроса истёк — запросите вход заново.";
                        _btnOneTime.Enabled = true;
                        break;
                    case "used":
                        StopOneTimePolling();
                        ClearRequestState();
                        _lblOneTimeStatus.Text = "Код уже использован — запросите вход заново.";
                        _btnOneTime.Enabled = true;
                        break;
                }
            }
            catch (Exception exPl)
            {
                SessionLog.Write("АКТИВАЦИЯ: poll_request не выполнен — " + exPl.Message);
            }
        }

        /// <summary>w75: ввод одноразового кода → rpc/redeem_code; успех → обычный путь входа.</summary>
        private async Task RedeemOneTimeCodeAsync(string code)
        {
            if (string.IsNullOrEmpty(_oneTimeRequestId) || string.IsNullOrEmpty(_oneTimeSecret))
            {
                MessageBox.Show(this, "Запрос одноразового входа не создан — нажмите «Нет пароля — запросить одноразовый вход».",
                    "Одноразовый вход", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _btnOk.Enabled = false;
            _btnOk.Text = "Проверка...";
            bool ok = false;
            int userId = 0;
            try
            {
                using var client = new HttpClient();
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.Add("apikey", SupabaseKey);
                client.DefaultRequestHeaders.Add("Authorization", $"Bearer {SupabaseKey}");
                string body = RpcJson(
                    "p_request_id", _oneTimeRequestId, "p_secret", _oneTimeSecret, "p_code", code);
                var res = await client.PostAsync($"{SupabaseUrl}rpc/redeem_code",
                    new StringContent(body, Encoding.UTF8, "application/json"));
                if (res.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                    if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                    {
                        var row = doc.RootElement[0];
                        ok = row.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                        if (row.TryGetProperty("user_id", out var uidEl) && uidEl.ValueKind == JsonValueKind.Number)
                            userId = uidEl.GetInt32();
                    }
                }
            }
            catch (Exception exRd)
            {
                SessionLog.Write("АКТИВАЦИЯ: redeem_code не выполнен — " + exRd.Message);
            }

            _btnOk.Enabled = true;
            _btnOk.Text = "Войти";

            if (ok)
            {
                StopOneTimePolling();
                ClearRequestState();
                if (userId > 0) ActivityTracker.SetUser(userId); // w75: трекер привязан к пользователю
                OfflineGuard.SaveLoginDate(); // тот же обычный путь входа, что и при пароле
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            MessageBox.Show(this, "Код не подошёл, истёк срок или закончились входы. Запросите вход заново.",
                "Ошибка активации", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        /// <summary>w75: закрытие формы — снять таймер опроса, чтобы не тянуть сеть после закрытия.</summary>
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            StopOneTimePolling();
            base.OnFormClosed(e);
        }
    }

    // --- КЛАСС ЗАЩИТЫ И ЖУРНАЛИРОВАНИЯ ВХОДОВ (ФАЙЛ В APPDATA) ---
    public static class OfflineGuard
    {
        // Имя «служебного кэша» — выглядит как внутренний файл движка
        private const string FileName = "bc2core.idx";
        private const string SecretKey = "BUDcad_Super_Secret_2026";

        private static string GetFilePath()
        {
            // 1) Пробуем папку рядом с исполняемым файлом
            try
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;

                // Проверяем, что реально имеем право писать
                string probe = System.IO.Path.Combine(exeDir, "bc2_write_test.tmp");
                System.IO.File.WriteAllText(probe, "1");
                System.IO.File.Delete(probe);

                return System.IO.Path.Combine(exeDir, FileName);
            }
            catch (Exception exDir5832) { SessionLog.Write("АКТИВАЦИЯ: запись рядом с exe недоступна (" + exDir5832.Message + ") — используется %LOCALAPPDATA%"); } // v58.3.2 (С2): пустой catch логируется, фолбэк сохранён

            // 2) Фолбэк — пользовательская папка (всегда доступна)
            return System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BUDcad_2.1", FileName);
        }

        public static bool IsTimeRolledBack()
        {
            try
            {
                string filePath = GetFilePath();
                if (!System.IO.File.Exists(filePath)) return false;

                string decryptedLog = Unprotect(System.IO.File.ReadAllText(filePath));
                if (string.IsNullOrEmpty(decryptedLog)) return false;

                var dates = decryptedLog.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                DateTime maxDate = DateTime.MinValue;

                foreach (var d in dates)
                {
                    if (DateTime.TryParseExact(d, "yyyyMMdd", null,
                        System.Globalization.DateTimeStyles.None, out DateTime parsed))
                    {
                        if (parsed > maxDate) maxDate = parsed;
                    }
                }

                return DateTime.Now.Date < maxDate.Date;
            }
            catch { return false; }
        }

        public static void SaveLoginDate()
        {
            try
            {
                string filePath = GetFilePath();
                string dir = System.IO.Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);

                string decryptedLog = "";
                if (System.IO.File.Exists(filePath))
                    decryptedLog = Unprotect(System.IO.File.ReadAllText(filePath));

                string todayStr = DateTime.Now.ToString("yyyyMMdd");
                string newLog = decryptedLog + todayStr + ",";

                var list = newLog.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                if (list.Count > 50) list = list.Skip(list.Count - 50).ToList();

                string finalLog = string.Join(",", list) + ",";
                System.IO.File.WriteAllText(filePath, Protect(finalLog));
            }
            catch (Exception exLog5832) { SessionLog.Write("АКТИВАЦИЯ: журнал активации не обновлён (" + exLog5832.Message + ")"); } // v58.3.2 (С2): пустой catch логируется — диагностика «почему откат времени не зафиксирован»
        }

        private static string Protect(string text)
        {
            byte[] textBytes = Encoding.UTF8.GetBytes(text);
            byte[] keyBytes = Encoding.UTF8.GetBytes(SecretKey);
            for (int i = 0; i < textBytes.Length; i++)
                textBytes[i] = (byte)(textBytes[i] ^ keyBytes[i % keyBytes.Length]);
            return Convert.ToBase64String(textBytes);
        }

        private static string Unprotect(string protectedText)
        {
            byte[] textBytes = Convert.FromBase64String(protectedText);
            byte[] keyBytes = Encoding.UTF8.GetBytes(SecretKey);
            for (int i = 0; i < textBytes.Length; i++)
                textBytes[i] = (byte)(textBytes[i] ^ keyBytes[i % keyBytes.Length]);
            return Encoding.UTF8.GetString(textBytes);
        }
    }

}
