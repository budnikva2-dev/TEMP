

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Сп1 (TASK_6, §3.4): golden-эталоны сетчатой диаграммы — 3 сцены × 3 уровня.
    //   уровень 1 — канонический дамп модели (HenGoldenDump.Layout), точное сравнение;
    //   уровень 2 — сериализация VectorScene (HenGoldenDump.Scene), точное сравнение;
    //   уровень 3 — PNG через SkiaRenderer (фикс. канва 1180×720, светлый фон, зум 1):
    //               попиксельно (доля пикселей с |Δканал| > 10/255 не выше 0,3%) с
    //               SSIM-фоллбеком ≥ 0,99 (шрифтовые вариации платформ); строгий режим
    //               HEN_GOLDEN_STRICT=1 — SHA-256 PNG (эталонная машина владельца).
    // Конвейер — НАСТОЯЩИЙ PinchEngine: Target → Design → MergePass, никаких заглушек.
    // Перед уровнями сверяется структура сети с журналом scenes_verified.txt (TASK_5,
    // приложение А) — двойная проверка порта и контракта накопленной оси (Р-17).
    // HEN_GOLDEN_REGEN=1 — перегенерация эталонов с падением и сообщением
    // «эталоны перегенерированы — зафиксируйте diff»: молча переэталонировать нельзя.
    public class HenGoldenTests
    {
        private const double Dt = 20.0;                    // ΔTmin всех трёх сцен
        private const int RefW = 1180, RefH = 720;         // эталонная канва (HenViewOptions.Default)
        private const double PixelBadLimit = 0.003;        // 0,3% пикселей с |Δканал| > 10
        private const double SsimMin = 0.99;               // SSIM-фоллбек (идея CC, TASK_6 §1)

        // ══════════════════ Сцены (вход — из журнала scenes_verified.txt) ══════════════════

        private static List<PinchStream> DemoStreams()      // HEN_DEMO — набор «Демо-пример» (LoadDemo)
        {
            return new List<PinchStream>
            {
                new PinchStream { Name = "Г1 (реактор вых.)", IsHot = true,  Ts = 150, Tt = 60,  CpKW = 2 },
                new PinchStream { Name = "Г2 (дистиллят)",   IsHot = true,  Ts = 100, Tt = 40,  CpKW = 1 },
                new PinchStream { Name = "Х1 (сырьё)",       IsHot = false, Ts = 40,  Tt = 120, CpKW = 3 },
            };
        }

        private static List<PinchStream> TwoExStreams()      // HEN_TWOEX — ровно 2 аппарата
        {
            return new List<PinchStream>
            {
                new PinchStream { Name = "Г1", IsHot = true,  Ts = 160, Tt = 50,  CpKW = 2 },
                new PinchStream { Name = "Г2", IsHot = true,  Ts = 110, Tt = 40,  CpKW = 1.5 },
                new PinchStream { Name = "Х1", IsHot = false, Ts = 35,  Tt = 140, CpKW = 2 },
            };
        }

        private static List<PinchStream> CrossStreams()      // HEN_CROSS — три сквозных потока через пинч
        {
            return new List<PinchStream>
            {
                new PinchStream { Name = "Г1 (сквозной)", IsHot = true,  Ts = 180, Tt = 50,  CpKW = 0.8 },
                new PinchStream { Name = "Г2 (сквозной)", IsHot = true,  Ts = 140, Tt = 40,  CpKW = 1.0 },
                new PinchStream { Name = "Х1 (сквозная)", IsHot = false, Ts = 30,  Tt = 150, CpKW = 1.0 },
                new PinchStream { Name = "Х2",            IsHot = false, Ts = 55,  Tt = 110, CpKW = 1.2 },
            };
        }

        /// <summary>Полный конвейер сцены: реальный PinchEngine → модель → эталонная трансформа → сцена.</summary>
        private static (PinchResult r, PinchDesign d, HenLayoutModel m, VectorScene scene) BuildScene(List<PinchStream> streams)
        {
            var r = PinchEngine.Target(streams, Dt);
            var d = PinchEngine.Design(r, streams);
            d = PinchEngine.MergePass(d);
            var m = HenLayoutBuilder.Build(d, r);
            var t = HenTransforms.Reference(m);                        // 1180×720, зум 1
            var scene = HenGridRenderer.BuildScene(m, t, HenViewOptions.Default, false);   // светлый фон, как отчёт
            return (r, d, m, scene);
        }

        // ══════════════════ Сверка структуры с журналом scenes_verified.txt ══════════════════

        [Fact]
        public void HEN_DEMO_StructureMatchesJournal()
        {
            var (r, d, m, scene) = BuildScene(DemoStreams());
            Assert.True(m.Valid, m.Error);
            Assert.True(m.HasPinch, "демо-сцена: пинч должен существовать");
            AssertNear(20.0, r.QHmin, 1e-9, "QHmin");
            AssertNear(20.0, r.QCmin, 1e-9, "QCmin");
            AssertNear(100.0, m.PinchHot, 1e-6, "пинч гор.");
            AssertNear(80.0, m.PinchCold, 1e-6, "пинч хол.");
            Assert.Equal(3, d.Exchangers.Count);
            Assert.Equal(6, m.Lanes.Count);
            Assert.Equal(3, m.Apparatuses.Count);
            Assert.Equal(HenAxisMode.AccumulatedByMatches, m.AxisMode);
            AssertNear(2.5, m.PinchY, 1e-6, "PinchY (после 2 полос «над», зазор 0,5)");
            // Накопленная ось (Р-17): над [0;100]; под [0;80] и [80;120]
            var a1 = m.Apparatuses[0];
            Assert.True(a1.AbovePinch, "первый аппарат — над пинчем");
            AssertNear(0.0, a1.X0, 1e-9, "X0 апп.1"); AssertNear(100.0, a1.X1, 1e-9, "X1 апп.1");
            AssertNear(0.0, m.Apparatuses[1].X0, 1e-9, "X0 апп.2"); AssertNear(80.0, m.Apparatuses[1].X1, 1e-9, "X1 апп.2");
            AssertNear(80.0, m.Apparatuses[2].X0, 1e-9, "X0 апп.3"); AssertNear(120.0, m.Apparatuses[2].X1, 1e-9, "X1 апп.3");
            // Утилиты: гор. 20 над пинчем (на Х1-над), хол. 20 под пинчем (на Г2-под)
            Assert.Equal(2, m.Utilities.Count);
            AssertNear(20.0, m.Utilities.First(u => u.IsHot).DutyKW, 1e-9, "гор. утилита");
            AssertNear(20.0, m.Utilities.First(u => !u.IsHot).DutyKW, 1e-9, "хол. утилита");
            Assert.Equal(2, m.Utilities.First(u => u.IsHot).LaneBranchId);     // Х1 над пинчем
            Assert.Equal(4, m.Utilities.First(u => !u.IsHot).LaneBranchId);    // Г2 под пинчем
            // Нагрузки ветвей (CP из аппаратов): Х1-над 120/100/20; Г2-под 60/40/20
            var x1a = m.Lanes.First(l => l.BranchId == 2);
            AssertNear(120.0, x1a.DutyKW, 1e-6, "Х1-над: нагрузка");
            AssertNear(100.0, x1a.MatchedKW, 1e-6, "Х1-над: покрыто");
            AssertNear(20.0, x1a.ResidualKW, 1e-6, "Х1-над: остаток");
            var g2b = m.Lanes.First(l => l.BranchId == 4);
            AssertNear(60.0, g2b.DutyKW, 1e-6, "Г2-под: нагрузка");
            AssertNear(40.0, g2b.MatchedKW, 1e-6, "Г2-под: покрыто");
            AssertNear(20.0, g2b.ResidualKW, 1e-6, "Г2-под: остаток");
            // Достройки утилит продлевают оси: над 100→120, под 120→140
            AssertNear(140.0, m.TotalDutyKW, 1e-6, "TotalDutyKW");
        }

        [Fact]
        public void HEN_TWOEX_StructureMatchesJournal()
        {
            var (r, d, m, scene) = BuildScene(TwoExStreams());
            Assert.True(m.Valid, m.Error);
            Assert.True(m.HasPinch, "сцена 2: пинч должен существовать (не пороговая)");
            AssertNear(0.0, r.QHmin, 1e-9, "QHmin");
            AssertNear(115.0, r.QCmin, 1e-9, "QCmin");
            AssertNear(110.0, m.PinchHot, 1e-6, "пинч гор.");
            AssertNear(90.0, m.PinchCold, 1e-6, "пинч хол.");
            Assert.Equal(2, d.Exchangers.Count);          // ровно два аппарата
            Assert.Equal(5, m.Lanes.Count);
            Assert.Equal(2, m.Apparatuses.Count);
            Assert.Equal(1, m.Utilities.Count);            // только холодная утилита
            var uc = m.Utilities[0];
            Assert.False(uc.IsHot, "утилита холодная");
            AssertNear(115.0, uc.DutyKW, 1e-6, "хол. утилита");
            Assert.Equal(3, uc.LaneBranchId);              // достройка на Г1-под (ветвь 3)
            // Одна пара Г1–Х1 связана дважды: над [0;100], под [0;110]
            Assert.True(m.Apparatuses[0].AbovePinch);
            AssertNear(0.0, m.Apparatuses[0].X0, 1e-9, "X0 апп.1"); AssertNear(100.0, m.Apparatuses[0].X1, 1e-9, "X1 апп.1");
            Assert.False(m.Apparatuses[1].AbovePinch);
            AssertNear(0.0, m.Apparatuses[1].X0, 1e-9, "X0 апп.2"); AssertNear(110.0, m.Apparatuses[1].X1, 1e-9, "X1 апп.2");
            // Г2-под без аппаратов → порядковая плитка; добивка утилиты 115 на Г1-под: ось до 225
            Assert.Contains(m.Warnings, w => w.Contains("Г2"));
            AssertNear(225.0, m.TotalDutyKW, 1e-6, "TotalDutyKW (110 + добивка 115)");
        }

        [Fact]
        public void HEN_CROSS_StructureMatchesJournal()
        {
            var (r, d, m, scene) = BuildScene(CrossStreams());
            Assert.True(m.Valid, m.Error);
            Assert.True(m.HasPinch, "сцена 3: пинч должен существовать");
            AssertNear(12.0, r.QHmin, 1e-9, "QHmin");
            AssertNear(30.0, r.QCmin, 1e-9, "QCmin");
            AssertNear(75.0, m.PinchHot, 1e-6, "пинч гор.");
            AssertNear(55.0, m.PinchCold, 1e-6, "пинч хол.");
            Assert.Equal(4, d.Exchangers.Count);
            Assert.Equal(7, m.Lanes.Count);
            Assert.Equal(4, m.Apparatuses.Count);
            // Накопленная ось над пинчем: [0;65] + [65;95] + [95;149]; под — [0;25]
            AssertNear(0.0, m.Apparatuses[0].X0, 1e-9, "X0 апп.1"); AssertNear(65.0, m.Apparatuses[0].X1, 1e-9, "X1 апп.1");
            AssertNear(65.0, m.Apparatuses[1].X0, 1e-9, "X0 апп.2"); AssertNear(95.0, m.Apparatuses[1].X1, 1e-9, "X1 апп.2");
            AssertNear(95.0, m.Apparatuses[2].X0, 1e-9, "X0 апп.3"); AssertNear(149.0, m.Apparatuses[2].X1, 1e-9, "X1 апп.3");
            Assert.False(m.Apparatuses[3].AbovePinch);
            AssertNear(0.0, m.Apparatuses[3].X0, 1e-9, "X0 апп.4"); AssertNear(25.0, m.Apparatuses[3].X1, 1e-9, "X1 апп.4");
            // Утилиты: гор. 12 над (на Х2), хол. 30 под (на Г2-под)
            Assert.Equal(2, m.Utilities.Count);
            AssertNear(12.0, m.Utilities.First(u => u.IsHot).DutyKW, 1e-6, "гор. утилита");
            AssertNear(30.0, m.Utilities.First(u => !u.IsHot).DutyKW, 1e-6, "хол. утилита");
            Assert.Equal(4, m.Utilities.First(u => u.IsHot).LaneBranchId);    // Х2 над пинчем
            Assert.Equal(6, m.Utilities.First(u => !u.IsHot).LaneBranchId);   // Г2 под пинчем
            // Три сквозных потока: Г1, Г2, Х1 — по полосе в обеих областях
            int crossing = 0;
            foreach (var name in new[] { "Г1 (сквозной)", "Г2 (сквозной)", "Х1 (сквозная)", "Х2" })
            {
                bool ab = m.Lanes.Any(l => NameOf(l.Label) == NameOf(name) && l.Above);
                bool be = m.Lanes.Any(l => NameOf(l.Label) == NameOf(name) && !l.Above);
                if (ab && be) crossing++;
            }
            Assert.Equal(3, crossing);                    // Г1, Г2, Х1 — сквозные; Х2 — только над
            // Г1-под без аппаратов → порядковая плитка [25;26]
            Assert.Contains(m.Warnings, w => w.Contains("Г1 (сквозной)"));
            AssertNear(161.0, m.TotalDutyKW, 1e-6, "TotalDutyKW (149 + гор. утилита 12)");
        }

        private static string NameOf(string label)
        {
            int i = label == null ? -1 : label.IndexOf(" (ветвь", StringComparison.Ordinal);
            return i < 0 ? (label ?? "") : label.Substring(0, i);
        }

        // ══════════════════ Уровень 1: дамп модели ══════════════════

        [Fact]
        public void HEN_DEMO_Level1_LayoutDump() { CheckTextEthalon("HEN_DEMO", 1, DemoStreams()); }
        [Fact]
        public void HEN_TWOEX_Level1_LayoutDump() { CheckTextEthalon("HEN_TWOEX", 1, TwoExStreams()); }
        [Fact]
        public void HEN_CROSS_Level1_LayoutDump() { CheckTextEthalon("HEN_CROSS", 1, CrossStreams()); }

        // ══════════════════ Уровень 2: сериализация VectorScene ══════════════════

        [Fact]
        public void HEN_DEMO_Level2_SceneDump() { CheckTextEthalon("HEN_DEMO", 2, DemoStreams()); }
        [Fact]
        public void HEN_TWOEX_Level2_SceneDump() { CheckTextEthalon("HEN_TWOEX", 2, TwoExStreams()); }
        [Fact]
        public void HEN_CROSS_Level2_SceneDump() { CheckTextEthalon("HEN_CROSS", 2, CrossStreams()); }

        private static void CheckTextEthalon(string sceneName, int level, List<PinchStream> streams)
        {
            var (_, _, m, scene) = BuildScene(streams);
            string actual = level == 1 ? HenGoldenDump.Layout(m) : HenGoldenDump.Scene(scene);
            string path = Path.Combine(EtalonsDir, sceneName + (level == 1 ? ".layout.txt" : ".scene.txt"));
            if (Regen)
            {
                Directory.CreateDirectory(EtalonsDir);
                File.WriteAllText(path, actual, new UTF8Encoding(false));
                WriteManifest(sceneName, Path.GetFileName(path), Sha256Utf8(actual));
                Assert.True(false, "эталоны перегенерированы — зафиксируйте diff (скопируйте Etalons/Hen из "
                    + EtalonsDir + " в исходный каталог тестов) и прогоните пакет ×2 без HEN_GOLDEN_REGEN: " + path);
            }
            Assert.True(File.Exists(path), "эталон отсутствует: " + path
                + " — снимите эталоны на эталонной машине владельца (HEN_GOLDEN_REGEN=1)");
            string expected = File.ReadAllText(path);
            Assert.Equal(expected, actual);
            CheckManifest(sceneName, Path.GetFileName(path), Sha256Utf8(actual));
        }

        // ══════════════════ Уровень 3: PNG (попиксельно + SSIM-фоллбек; строгий — SHA-256) ══════════════════

        [Fact]
        public void HEN_DEMO_Level3_Png() { CheckPngEthalon("HEN_DEMO", DemoStreams()); }
        [Fact]
        public void HEN_TWOEX_Level3_Png() { CheckPngEthalon("HEN_TWOEX", TwoExStreams()); }
        [Fact]
        public void HEN_CROSS_Level3_Png() { CheckPngEthalon("HEN_CROSS", CrossStreams()); }

        private static void CheckPngEthalon(string sceneName, List<PinchStream> streams)
        {
            var (_, _, m, scene) = BuildScene(streams);
            Assert.True(scene.Width == RefW && scene.Height == RefH,
                "эталонная канва: " + scene.Width + "x" + scene.Height + " ≠ " + RefW + "x" + RefH);
            string pngPath = Path.Combine(EtalonsDir, sceneName + ".png");
            string tmp = Path.Combine(Path.GetTempPath(), "hen_golden_" + sceneName + "_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                string err = SkiaRenderer.TryRenderToPng(scene, 1, tmp, true);
                Assert.Null(err);                                     // Skia доступна (NativeAssets.Linux/Win32)
                Assert.True(File.Exists(tmp) && new FileInfo(tmp).Length > 0, "PNG текущего рендера не создан");
                if (Regen)
                {
                    Directory.CreateDirectory(EtalonsDir);
                    File.Copy(tmp, pngPath, true);
                    WriteManifest(sceneName, Path.GetFileName(pngPath), Sha256(File.ReadAllBytes(pngPath)));
                    Assert.True(false, "эталоны перегенерированы — зафиксируйте diff: " + pngPath);
                }
                Assert.True(File.Exists(pngPath), "эталон отсутствует: " + pngPath
                    + " — снимите эталоны на эталонной машине владельца (HEN_GOLDEN_REGEN=1)");
                if (Strict)
                {
                    // Строгий режим — только эталонная машина владельца (тот же растеризатор Skia)
                    Assert.Equal(Sha256(File.ReadAllBytes(pngPath)), Sha256(File.ReadAllBytes(tmp)));
                    return;
                }
                double badFrac, ssim;
                ComparePng(tmp, pngPath, out badFrac, out ssim);
                if (badFrac > PixelBadLimit)
                    Assert.True(ssim >= SsimMin, "попиксельно " + badFrac.ToString("P3", CultureInfo.InvariantCulture)
                        + " > 0,3% и SSIM " + ssim.ToString("0.####", CultureInfo.InvariantCulture)
                        + " < 0,99 — расхождение больше шрифтовых вариаций платформ");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        /// <summary>Попиксельное сравнение (|Δканал| > 10) + SSIM по блокам 8×8 (детерминированно).</summary>
        private static void ComparePng(string a, string b, out double badFrac, out double ssim)
        {
            using (var ba = SKBitmap.Decode(a))
            using (var bb = SKBitmap.Decode(b))
            {
                Assert.True(ba != null && bb != null, "PNG не декодируется (Skia)");
                Assert.True(ba.Width == bb.Width && ba.Height == bb.Height,
                    "размеры PNG не совпали: " + ba.Width + "x" + ba.Height + " vs " + bb.Width + "x" + bb.Height);
                long bad = 0;
                long total = (long)ba.Width * ba.Height;
                int w = ba.Width, h = ba.Height;
                var la = new double[w * h];
                var lb = new double[w * h];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        var ca = ba.GetPixel(x, y);
                        var cb = bb.GetPixel(x, y);
                        if (Math.Abs(ca.Red - cb.Red) > 10 || Math.Abs(ca.Green - cb.Green) > 10 || Math.Abs(ca.Blue - cb.Blue) > 10)
                            bad++;
                        la[y * w + x] = (ca.Red * 0.299 + ca.Green * 0.587 + ca.Blue * 0.114);
                        lb[y * w + x] = (cb.Red * 0.299 + cb.Green * 0.587 + cb.Blue * 0.114);
                    }
                }
                badFrac = total == 0 ? 0.0 : (double)bad / total;
                ssim = Ssim8(la, lb, w, h);
            }
        }

        private static double Ssim8(double[] a, double[] b, int w, int h)
        {
            const double C1 = 6.5025, C2 = 58.5225;     // (0.01·255)², (0.03·255)²
            double sum = 0; int blocks = 0;
            for (int by = 0; by + 8 <= h; by += 8)
                for (int bx = 0; bx + 8 <= w; bx += 8)
                {
                    double ma = 0, mb = 0;
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++)
                        {
                            ma += a[(by + y) * w + bx + x];
                            mb += b[(by + y) * w + bx + x];
                        }
                    ma /= 64.0; mb /= 64.0;
                    double va = 0, vb = 0, cov = 0;
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++)
                        {
                            double da = a[(by + y) * w + bx + x] - ma;
                            double db = b[(by + y) * w + bx + x] - mb;
                            va += da * da; vb += db * db; cov += da * db;
                        }
                    va /= 63.0; vb /= 63.0; cov /= 63.0;
                    sum += ((2 * ma * mb + C1) * (2 * cov + C2)) / ((ma * ma + mb * mb + C1) * (va + vb + C2));
                    blocks++;
                }
            return blocks == 0 ? 1.0 : sum / blocks;
        }

        // ══════════════════ Манифест и общие помощники ══════════════════

        private static string EtalonsDir => Path.Combine(AppContext.BaseDirectory, "Etalons", "Hen");
        private static bool Regen => Environment.GetEnvironmentVariable("HEN_GOLDEN_REGEN") == "1";
        private static bool Strict => Environment.GetEnvironmentVariable("HEN_GOLDEN_STRICT") == "1";

        /// <summary>manifest.txt: сцена | файл | SHA-256 | канва | версия сборки (Б3).</summary>
        private static string ManifestPath => Path.Combine(EtalonsDir, "manifest.txt");

        private static void WriteManifest(string sceneName, string fileName, string sha)
        {
            Directory.CreateDirectory(EtalonsDir);
            var lines = new List<string>();
            if (File.Exists(ManifestPath))
                lines.AddRange(File.ReadAllLines(ManifestPath).Where(l => l.Length > 0));
            lines = lines.Where(l => !l.StartsWith(sceneName + "|" + fileName + "|", StringComparison.Ordinal)).ToList();
            lines.Add(sceneName + "|" + fileName + "|" + sha + "|" + RefW + "x" + RefH + "|"
                + (typeof(PinchEngine).Assembly.GetName().Version?.ToString() ?? "?"));
            File.WriteAllLines(ManifestPath, lines.OrderBy(l => l, StringComparer.Ordinal), new UTF8Encoding(false));
        }

        private static void CheckManifest(string sceneName, string fileName, string sha)
        {
            if (!File.Exists(ManifestPath)) return;      // старые эталоны без манифеста — уровень 1/2 не блокируем
            var hit = File.ReadAllLines(ManifestPath)
                .FirstOrDefault(l => l.StartsWith(sceneName + "|" + fileName + "|", StringComparison.Ordinal));
            Assert.True(hit != null, "манифест не содержит " + sceneName + "/" + fileName);
            Assert.Equal(sha, hit.Split('|')[2]);
        }

        private static string Sha256(byte[] data)
        {
            return Convert.ToHexString(SHA256.HashData(data));
        }

        private static string Sha256Utf8(string text)
        {
            return Sha256(new UTF8Encoding(false).GetBytes(text));
        }

        private static void AssertNear(double expected, double actual, double tol, string what)
        {
            Assert.True(Math.Abs(expected - actual) <= tol,
                what + ": " + actual.ToString("R", CultureInfo.InvariantCulture) + " ≠ "
                + expected.ToString("R", CultureInfo.InvariantCulture) + " (допуск " + tol + ")");
        }
    }
}



