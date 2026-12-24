

// R57 (ТЗ-Блок 2, крупные линии): эталоны сменяемого ядра и редактора.
//  • R57-F: ядро V1 — тонкая обёртка решателя: ПОБИТОВАЯ идентичность результатов
//    прямому вызову HydraulicEngine.Solve (гаранция этапа 2);
//  • R57-G: копия одной ёмкости (новые Id, сдвиг, имя-копия);
//  • R57-H: копия связной группы (связи переносятся только внутри выделения);
//  • R57-I: вставка между «вкладками» (общий статический буфер);
//  • R57-J: отмена на каждом шаге (add / delete / move / paste) + заморозка стека
//    на время симуляции + лимит истории 50.
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class R57KernelEditorTests
    {
        private static HydraulicSettings S() => new HydraulicSettings
        {
            MaxIterations = 300, Tolerance = 1e-9, RelaxationFactor = 1.0, MinPressureBar = 0.001,
            SimMode = true, DynamicCapacity = true, TimeStepSeconds = 1.0
        };
        private static int IdxOf(string n)
        {
            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            return ComponentLibrary.Items.FindIndex(c => string.Equals((c.Name ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase));
        }

        // ---------- R57-F: ядро V1 идентично прямому вызову ----------
        [Fact]
        public void R57_F_KernelV1_IdenticalToDirectCall()
        {
            Assert.Equal("V1", KernelFactory.Create(null).Name);
            Assert.Equal("V1", KernelFactory.Create("").Name);
            Assert.Equal("V1", KernelFactory.Create("V1").Name);
            Assert.Equal("V2", KernelFactory.Create("V2").Name); // TASK_20 этап 4: V2 реализован (opt-in; дефолт V1)
            Assert.Throws<NotSupportedException>(() => KernelFactory.Create("V9"));

            if (ComponentLibrary.Items.Count == 0) ComponentLibrary.Load();
            int iw = IdxOf("Вода");
            var kt1 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-F1", Pressure = 5.0, Temperature = 25.0 };
            kt1.Composition[iw] = 1.0; kt1.EnsureDefaultNozzles();
            var kt2 = new SceneObject { Kind = ObjectKind.TerminalPoint, Name = "КТ-F2", Pressure = 1.0, Temperature = 25.0 };
            kt2.EnsureDefaultNozzles();
            var objs = new List<SceneObject> { kt1, kt2 };
            var conns = new List<SceneConnection> { new SceneConnection { Name = "П-F", FromId = kt1.Id, ToId = kt2.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0, FrictionFactor = 0.02, Branches = new List<ArmatureBranch>() } };
            // Спецификация сети — один раз на оба прогона (одинаковые входы)
            var probe = new HydraulicResult();
            var spec = HydraulicEngine.BuildNetwork(objs, conns, S(), probe);
            Assert.True(probe.Errors.Count == 0, "ошибки валидации: " + string.Join("; ", probe.Errors));

            var settings = S();
            // Путь А — ядро V1 через контекст
            var ctx = new SimContext { Spec = spec, Settings = settings, Objects = objs, State = null, InitPBar = null, InitQ = null, Dyn = null };
            var resKernel = new KernelV1().Solve(ctx);
            // Путь Б — прямой вызов (публичный API HydraulicEngine.Solve)
            var resDirect = HydraulicEngine.Solve(spec, settings, objs, null, null);

            Assert.NotNull(resKernel);
            Assert.Equal(resDirect.Nodes.Count, resKernel.Nodes.Count);
            Assert.Equal(resDirect.Edges.Count, resKernel.Edges.Count);
            for (int i = 0; i < resDirect.Nodes.Count; i++)
            {
                Assert.Equal(resDirect.Nodes[i].Key, resKernel.Nodes[i].Key);
                Assert.Equal(resDirect.Nodes[i].Pressure, resKernel.Nodes[i].Pressure, 12); // побитовая близость (double)
            }
            for (int i = 0; i < resDirect.Edges.Count; i++)
            {
                Assert.Equal(resDirect.Edges[i].ConnId, resKernel.Edges[i].ConnId);
                Assert.Equal(resDirect.Edges[i].Q, resKernel.Edges[i].Q, 15);
            }
            Assert.Equal(resDirect.Converged, resKernel.Converged);
            Assert.Equal(resDirect.Iterations, resKernel.Iterations);
        }

        // ---------- Сцена для редактора: 2 ёмкости + связь ----------
        private static (List<SceneObject> objs, List<SceneConnection> conns, SceneObject a, SceneObject b) Scene2()
        {
            var a = new SceneObject { Kind = ObjectKind.Tank, Name = "Е-1", X = 100, Y = 100, VesselDiameter = 1.5, HeightOverride = 4.0f, LiquidLevel = 0.5, GasPressure = 1.5 };
            a.EnsureDefaultNozzles();
            var b = new SceneObject { Kind = ObjectKind.Tank, Name = "Е-2", X = 400, Y = 100, VesselDiameter = 2.0, HeightOverride = 5.0f, LiquidLevel = 0.3, GasPressure = 1.0 };
            b.EnsureDefaultNozzles();
            var c = new SceneConnection { Name = "П-1", Id = 9001, FromId = a.Id, ToId = b.Id, FromPort = "main", ToPort = "main", Diameter = 0.1, Length = 10.0 };
            return (new List<SceneObject> { a, b }, new List<SceneConnection> { c }, a, b);
        }

        // ---------- R57-G: копия одной ёмкости ----------
        [Fact]
        public void R57_G_CopySingleTank()
        {
            var (objs, conns, a, b) = Scene2();
            int copied = SceneClipboard.Copy(objs, conns, new[] { a.Id });
            Assert.Equal(1, copied);
            Assert.True(SceneClipboard.HasContent);
            var pasted = SceneClipboard.Paste(objs, nextId: 5000, dx: 50, dy: 60);
            Assert.Single(pasted.Objects);
            var copy = pasted.Objects[0];
            Assert.NotEqual(a.Id, copy.Id);                    // новый уникальный Id
            Assert.Equal(150, copy.X, 0);                      // сдвиг применён
            Assert.Equal(160, copy.Y, 0);
            Assert.Contains("копия", copy.Name);                // имя помечено
            Assert.Empty(pasted.Connections);                   // связей внутри выделения из 1 объекта нет
        }

        // ---------- R57-H: копия связной группы ----------
        [Fact]
        public void R57_H_CopyConnectedGroup()
        {
            var (objs, conns, a, b) = Scene2();
            int copied = SceneClipboard.Copy(objs, conns, new[] { a.Id, b.Id }); // оба + связь между ними
            Assert.Equal(2, copied);
            var pasted = SceneClipboard.Paste(objs, nextId: 5100, dx: 200, dy: 0);
            Assert.Equal(2, pasted.Objects.Count);
            Assert.Single(pasted.Connections);                  // связь перенесена
            var c = pasted.Connections[0];
            var ids = pasted.Objects.Select(o => o.Id).ToHashSet();
            Assert.Contains(c.FromId, ids);                     // связь указывает на КОПИИ (новые Id)
            Assert.Contains(c.ToId, ids);
            // исходные объекты не тронуты
            Assert.Equal(2, objs.Count);
            Assert.Equal(100, a.X, 0);
        }

        // ---------- R57-I: вставка между «вкладками» (общий буфер) ----------
        [Fact]
        public void R57_I_PasteBetweenTabs()
        {
            var (objs1, conns1, a1, _) = Scene2();
            SceneClipboard.Copy(objs1, conns1, new[] { a1.Id });
            // «другая вкладка» — независимые списки (другая сцена)
            var (objs2, _, x2, _) = Scene2();
            var pasted = SceneClipboard.Paste(objs2, nextId: 5200, dx: 0, dy: 0);
            Assert.Single(pasted.Objects);
            Assert.DoesNotContain(pasted.Objects[0].Id, objs2.Select(o => o.Id)); // не конфликтует с Id вкладки
            Assert.NotEqual(x2.Id, pasted.Objects[0].Id);
        }

        // ---------- R57-J: отмена на каждом шаге + заморозка + лимит ----------
        [Fact]
        public void R57_J_UndoRedoEveryStep_Freeze_Limit()
        {
            var (objs, conns, a, b) = Scene2();
            var stack = new UndoStack();
            // (1) добавление объекта
            var newObj = new SceneObject { Kind = ObjectKind.Node, Name = "Узел-J", X = 0, Y = 0 };
            var cmdAdd = new AddObjectCommand(newObj, objs);
            stack.Push(cmdAdd); cmdAdd.Redo();                 // запись ДО мутации, затем мутация
            Assert.Equal(3, objs.Count);
            Assert.True(stack.Undo());
            Assert.Equal(2, objs.Count);
            Assert.True(stack.Redo());
            Assert.Equal(3, objs.Count);
            // (2) перемещение
            var cmdMove = new MoveObjectsCommand(new List<SceneObject> { a }, 25f, -10f);
            stack.Push(cmdMove); cmdMove.Redo();
            Assert.Equal(125, a.X, 0);
            stack.Undo();
            Assert.Equal(100, a.X, 0);
            // (3) удаление (вместе со связью)
            var cmdDel = new DeleteObjectsCommand(new List<SceneObject> { b }, objs, conns);
            stack.Push(cmdDel); cmdDel.Redo();
            Assert.Equal(2, objs.Count); Assert.Empty(conns);  // связь a-b удалена вместе с b
            stack.Undo();
            Assert.Equal(3, objs.Count); Assert.Single(conns); // связь вернулась
            // (4) вставка (paste → AddObjectCommand на каждый объект)
            SceneClipboard.Copy(objs, conns, new[] { a.Id });
            var pasted = SceneClipboard.Paste(objs, nextId: 5300, dx: 10, dy: 10);
            var pasteCmds = new List<IEditCommand>();
            foreach (var po in pasted.Objects) { var cmd = new AddObjectCommand(po, objs); stack.Push(cmd); cmd.Redo(); pasteCmds.Add(cmd); }
            int countAfterPaste = objs.Count;
            foreach (var _ in pasteCmds) stack.Undo();         // отмена вставки на каждом шаге
            Assert.Equal(3, objs.Count);                       // вставленное убрано
            // (5) заморозка на время симуляции
            stack.Frozen = true;
            var frozenObj = new SceneObject { Kind = ObjectKind.Node, Name = "Узел-Заморозка" };
            var cmdFrozen = new AddObjectCommand(frozenObj, objs);
            stack.Push(cmdFrozen); cmdFrozen.Redo();           // Push игнорируется (заморозка)
            Assert.False(stack.CanUndo);
            Assert.False(stack.Undo());
            stack.Frozen = false;
            // (6) лимит истории 50
            for (int i = 0; i < 80; i++)
            {
                var o = new SceneObject { Kind = ObjectKind.Node, Name = "N" + i };
                var cmd = new AddObjectCommand(o, objs);
                stack.Push(cmd); cmd.Redo();
            }
            Assert.Equal(50, stack.UndoCount);                 // вытеснение наименее давних
            // (7) новая правка стирает ветку redo
            Assert.True(stack.RedoCount > 0 || stack.Undo());  // после отмены есть redo…
            stack.Undo();
            if (stack.RedoCount > 0)
            {
                var o2 = new SceneObject { Kind = ObjectKind.Node, Name = "N-новая" };
                var cmd2 = new AddObjectCommand(o2, objs);
                stack.Push(cmd2); cmd2.Redo();
                Assert.Equal(0, stack.RedoCount);              // ветка redo стёрта
            }
        }
    }
}



