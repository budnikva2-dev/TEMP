
// ==============================================================================
// ПРАВКА 90 (П8б/в, решение владельца): эжектор — пускатель, знак всаса, дефолт K=0.2,
// предельное противодавление.
// Знак (П8б): тест-проба измеряет Q на присоединённой трубе всаса и на внутреннем
// ребре всаса РАЗДЕЛЬНО (ребро строится suc→out, Q≥0 = ИЗ линии в эжектор). Если проба
// покажет отрицательный Q на трубе при фактическом токе — это ориентация трубы,
// правка в отображении, решение за владельцем.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class EjectorP8Tests
    {
        private static int IdxOf(string name)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        private static Nozzle Nz(string name, double hFrac, double d = 0.1)
            => new Nozzle(name, NozzleRole.Generic, 0, 0, 0) { PositionMode = NozzlePositionMode.UserOnVessel, AngleDeg = 0, HeightFrac = hFrac, Diameter = d };

        private static HydraulicSettings SimSettings()
            => new HydraulicSettings { MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001, SimMode = true, DynamicCapacity = true, PipeInventory = false, AddNoise = false };

        // Сцена эталона п.42: активный 5 бар, всас и сток 1.0 бар; кранов нет.
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject ej, SceneConnection cSuc) Scene(double qNom = 50.0, double dpSuction = 0.3, double? kEj = 1.0, double bpLimitBar = 0.0)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iW = IdxOf("Вода");
            var source = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Мотив(Вода)", X = 0, Y = 0, Pressure = 5.0, Temperature = 25.0 };
            source.Composition[iW] = 1.0; source.EnsureDefaultNozzles();
            var sucT = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Всас", X = 200, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sucT.Composition[iW] = 1.0; sucT.EnsureDefaultNozzles();
            var sink = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "Сток", X = 900, Y = 0, Pressure = 1.0, Temperature = 25.0 };
            sink.Composition[iW] = 1.0; sink.EnsureDefaultNozzles();
            var ej = new SceneObject { Kind = ObjectKind.Ejector, Name = "Эж-П8", X = 450, Y = 0, PumpMaxFlow = qNom, EjectorSuctionDpBar = dpSuction, EjectorJetNozzleD = 0.05, EjectorMaxBackpressureBar = bpLimitBar };
            if (kEj.HasValue) ej.EjectorEntrainmentRatio = kEj.Value; // null = новый дефолт SceneObject (0.2)
            ej.Nozzles.Add(Nz("act", 0.5, 0.1));
            ej.Nozzles.Add(Nz("suc", 0.5, 0.1));
            ej.Nozzles.Add(Nz("out", 0.5, 0.1));
            var cAct = new SceneConnection { Name = "Мотивная", FromId = source.Id, ToId = ej.Id, FromPort = "main", ToPort = "act", Diameter = 0.05, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cSuc = new SceneConnection { Name = "Всасная", FromId = sucT.Id, ToId = ej.Id, FromPort = "main", ToPort = "suc", Diameter = 0.1, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            var cOut = new SceneConnection { Name = "Выход", FromId = ej.Id, ToId = sink.Id, FromPort = "out", ToPort = "main", Diameter = 0.3, Length = 5.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() };
            return (new List<SceneObject> { source, sucT, sink, ej }, new List<SceneConnection> { cAct, cSuc, cOut }, ej, cSuc);
        }

        private static HydraulicResult TickN(List<SceneObject> objs, List<SceneConnection> conns, SimulationState state, int n)
        {
            HydraulicResult r = null;
            for (int t = 1; t <= n; t++)
            {
                r = HydraulicEngine.SimulateTick(objs, conns, SimSettings(), state, 1.0);
                Assert.True(r.Errors.Count == 0, "ошибки: " + string.Join("; ", r.Errors.Take(3)));
            }
            return r;
        }

        private static double QPipe(HydraulicResult r, SceneConnection c) => r.Edges.Where(e => e.ConnId == c.Id).Select(e => e.Q).FirstOrDefault();
        private static double QSucEdge(HydraulicResult r, SceneObject ej) => r.Edges.Where(e => e.ConnId < 0 && e.OwnerObjId == ej.Id && (e.ConnName ?? "").EndsWith("(всас)")).Select(e => e.Q).FirstOrDefault();

        // ─── П8б: знак всаса — раздельная проба трубы и внутреннего ребра ───
        [Fact]
        public void P8b_SignProbe_SuctionPipeAndEdgeBothPositive()
        {
            var (objs, conns, ej, cSuc) = Scene(50.0, 0.3, 1.0);
            var state = new SimulationState();
            var r = TickN(objs, conns, state, 4);
            double qPipe = QPipe(r, cSuc);   // труба направлена sucT → ej: ток К в эжектор = Q > 0
            double qEdge = QSucEdge(r, ej);  // ребро построено suc → out: подсос = Q > 0
            Assert.True(r.Converged, "сцена эжектора не сошлась");
            Assert.True(qPipe > 0, $"знак на ВСАСНОЙ ТРУБЕ (From=КРТ-всас → To=эжектор) неположительный при фактическом подсосе: Q={qPipe * 3600:0.####} м³/ч — дефект ориентации трубы (правка в отображении, не в решателе — доложить владельцу)");
            Assert.True(qEdge > 0, $"знак на РЕБРЕ ВСАСА (suc→out) неположительный: Q={qEdge * 3600:0.####} м³/ч — ребро даёт обратный смысл (правка в решателе — доложить владельцу)");
        }

        // ─── П8б: пускатель ВЫКЛ — эжектор не сосёт ───
        [Fact]
        public void P8b_StarterOff_NoSuction()
        {
            var (objsOn, connsOn, ejOn, cSucOn) = Scene(50.0, 0.3, 1.0);
            var stOn = new SimulationState();
            var rOn = TickN(objsOn, connsOn, stOn, 4);
            double qOn = QSucEdge(rOn, ejOn);
            Assert.True(qOn > 1e-9, $"эталонная эжекция не работает: q_suc={qOn * 3600:0.####} м³/ч");

            var (objsOff, connsOff, ejOff, _) = Scene(50.0, 0.3, 1.0);
            ejOff.EjectorRunning = false;
            var stOff = new SimulationState();
            var rOff = TickN(objsOff, connsOff, stOff, 4);
            double qOff = QSucEdge(rOff, ejOff);
            Assert.True(qOff <= 0.05 * qOn, $"пускатель ВЫКЛ не снял подсос: q_suc={qOff * 3600:0.####} м³/ч против {qOn * 3600:0.####} м³/ч (ВКЛ)");
        }

        // ─── П8в п.4: новый эжектор сосёт ~20 % от akt (дефолт K=0.2) ───
        [Fact]
        public void P8v_DefaultEntrainmentRatioIs02_ClampsTo20Percent()
        {
            var ej0 = new SceneObject { Kind = ObjectKind.Ejector };
            Assert.Equal(0.2, ej0.EjectorEntrainmentRatio, 9); // новый дефолт (старые файлы: ProjectData 1.0)
            var (objs, conns, ej, cSuc) = Scene(50.0, 0.3, kEj: null); // без явного K → дефолт 0.2
            Assert.Equal(0.2, ej.EjectorEntrainmentRatio, 9);
            var state = new SimulationState();
            var r = TickN(objs, conns, state, 4);
            Assert.True(r.Converged, "сцена дефолтного K не сошлась");
            double qAct = Math.Abs(QPipe(r, conns[0]));
            double qSuc = QPipe(r, cSuc);
            Assert.True(qAct > 1e-4, "активная струя не течёт");
            Assert.True(qSuc > 0.8 * 0.2 * qAct && qSuc <= 1.08 * 0.2 * qAct,
                $"дефолтный K=0.2 не держит подсос ~20 %: q_suc={qSuc * 3600:0.####} м³/ч, 0.2·q_акт={0.2 * qAct * 3600:0.####} м³/ч");
        }

        // ─── П8в п.10: предельное противодавление останавливает всас ───
        [Fact]
        public void P8v_BackpressureLimitBlocksSuction()
        {
            var (objs, conns, ej, _) = Scene(50.0, 0.3, 1.0);
            var state = new SimulationState();
            var rBase = TickN(objs, conns, state, 4);
            double qBase = QSucEdge(rBase, ej);
            Assert.True(qBase > 1e-9, $"эталонная эжекция не работает: q_suc={qBase * 3600:0.####} м³/ч");
            // давление на выходе эжектора в базовом режиме:
            var outNz = ej.Nozzles.First(n => n.Name == "out");
            double pOutBar = rBase.Nodes.Where(n => n.ObjId == ej.Id && n.NozzleId == outNz.Id).Select(n => n.Pressure).FirstOrDefault();
            Assert.True(pOutBar > 0.05, $"не измерено давление выхода эжектора (pOut={pOutBar:0.###})");

            // Лимит НИЗКИЙ (ниже фактического P вых) — всас останавливается (пересборка по fingerprint).
            var (objsLo, connsLo, ejLo, cSucLo) = Scene(50.0, 0.3, 1.0, bpLimitBar: Math.Max(0.05, pOutBar - 0.2));
            var stLo = new SimulationState();
            var rLo = TickN(objsLo, connsLo, stLo, 4);
            Assert.True(rLo.Converged, "сцена с низким лимитом не сошлась");
            double qLo = QPipe(rLo, cSucLo);
            Assert.True(Math.Abs(qLo) <= 0.05 * qBase,
                $"низкий лимит противодавления {Math.Max(0.05, pOutBar - 0.2):0.###} бар (P вых={pOutBar:0.###}) не снял всас: q_suc={qLo * 3600:0.####} м³/ч против {qBase * 3600:0.####}");

            // Лимит ВЫСОКИЙ — не мешает (пересборка по fingerprint).
            var (objsHi, connsHi, ejHi, cSucHi) = Scene(50.0, 0.3, 1.0, bpLimitBar: pOutBar + 2.0);
            var stHi = new SimulationState();
            var rHi = TickN(objsHi, connsHi, stHi, 4);
            double qHi = QPipe(rHi, cSucHi);
            Assert.True(qHi > 0.5 * qBase,
                $"высокий лимит {pOutBar + 2.0:0.###} бар ошибочно снял всас: q_suc={qHi * 3600:0.####} против {qBase * 3600:0.####}");
        }
    }
}

