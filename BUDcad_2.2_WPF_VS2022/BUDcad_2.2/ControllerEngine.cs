

﻿
// ============================================================================
// BUDcad 2.2 — ControllerEngine.cs
// ПИД-регуляторы: закон управления, анти-windup (условное интегрирование при насыщении),
// чтение PV с датчиков, логирование через Logger.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Linq;

namespace TechScheme
{
    /// <summary>
    /// ПИД-регуляторы. Не участвуют в гидросети; на каждом тике читают PV
    /// (расход/давление/температуру/уровень) и пишут MV в положение арматуры
    /// на выбранной трубе.
    /// 
    /// Схема вызова (в MainForm.OnSimTick после HydraulicEngine.SimulateTick):
    ///   ControllerEngine.UpdateControllers(objects, connections, hydResult, dt);
    /// </summary>
    public static class ControllerEngine
    {
        /// <summary>dt в секундах. Один и тот же для всех регуляторов за тик.</summary>
        public static void UpdateControllers(
            List<SceneObject> objects,
            List<SceneConnection> connections,
            HydraulicResult res,
            double dt)
        {
            if (objects == null || dt <= 0) return;

            foreach (var ctrl in objects.Where(o => o != null && o.Kind == ObjectKind.Controller))
            {
                double pv = ReadPv(ctrl, objects, res);
                double error = ctrl.PidSetpoint - pv;

                ctrl.PidIntegral += error * dt;
                ctrl.PidIae += Math.Abs(error) * dt;

                // v53 (B7, аудит): D-составляющая — по ИЗМЕРЕНИЮ (PV), а не по ошибке:
                // ступенька уставки больше не даёт derivative kick (клапан не дёргается).
                // Производная с фильтром первого порядка (tau_f ≈ 0.1·Td); при Td=0 фильтр
                // вырождается. Знак минус: PV растёт → MV вниз (стандартная форма «D по PV»).
                double dtSafe53 = Math.Max(dt, 1e-9);
                double dPv53 = double.IsNaN(ctrl.PidPrevPv) ? 0.0 : (pv - ctrl.PidPrevPv) / dtSafe53;
                double tauF53 = 0.1 * Math.Max(0.0, ctrl.PidTd);
                ctrl.PidDpvFilt += (dtSafe53 / (tauF53 + dtSafe53)) * (dPv53 - ctrl.PidDpvFilt);
                ctrl.PidPrevPv = pv;
                ctrl.PidPrevError = error; // сохраняется для диагностики/журнала (в MV не входит)

                // ПИД в дискретной форме:
                //   MV = Kp·(e + (1/Ti)·∫e·dt + Td·de/dt)
                // При Ti = 0 интегральная составляющая отключена (P-регулятор).
                // При Td = 0 дифференциальная составляющая отключена (PI-регулятор).
                double mv;
                if (ctrl.PidKp <= 0)
                {
                    // Нулевой Kp — некорректно. Держим текущее положение.
                    mv = ctrl.PidOutput;
                }
                else
                {
                    double integralTerm = ctrl.PidTi > 1e-9
                        ? ctrl.PidIntegral / ctrl.PidTi
                        : 0.0;
                    double derivativeTerm = ctrl.PidTd > 1e-9
                        ? -ctrl.PidTd * ctrl.PidDpvFilt
                        : 0.0;
                    mv = ctrl.PidKp * (error + integralTerm + derivativeTerm);
                }

                // Ограничение MV = положение клапана 0..1
                // v55.15 (реестр п.89): насыщение определяется по НЕклампнутому mv ДО rate-limit.
                // Раньше проверка шла ПОСЛЕ rate-limit: сырой mv уходит в 1.2, но медленный привод
                // (rate << 1) держит выход внутри 0..1 → saturated=false → интегратор успевает
                // уйти в разнос за время «растянутого» подъёма (классический windup).
                double mvSat89 = Math.Max(0.0, Math.Min(1.0, mv));
                ctrl.PidOutput = mvSat89;
                bool saturated89 = mvSat89 <= 0.0 || mvSat89 >= 1.0;
                bool errorDrivesOut89 = (mvSat89 <= 0.0 && error < 0) || (mvSat89 >= 1.0 && error > 0);
                if (saturated89 && errorDrivesOut89)
                {
                    // Откат последнего приращения — интеграция «заморожена» на насыщении
                    ctrl.PidIntegral -= error * dt;
                }
                // v55.5 (реестр п.22): rate limit MV (привод клапана) — скорость изменения задания
                // ограничена ActuatorRatePerSec: резкие скачки ошибки не «дёргают» клапан.
                // Первый тик — привязка к текущему положению (сентинел −1).
                double rateMV22 = Math.Max(0.01, ArmatureFitting.ActuatorRatePerSec) * Math.Max(0.01, dt);
                if (ctrl.PidPrevMv < 0) ctrl.PidPrevMv = ctrl.PidOutput;
                ctrl.PidOutput = Math.Max(ctrl.PidPrevMv - rateMV22, Math.Min(ctrl.PidPrevMv + rateMV22, ctrl.PidOutput));
                ctrl.PidPrevMv = ctrl.PidOutput;

                if (!ctrl.PidObserveOnly)
                    ApplyControllerOutput(ctrl, connections);
            }
        }

        /// <summary>Сброс накопленного состояния ПИД (интегратор, ошибка, IAE).</summary>
        public static void Reset(SceneObject ctrl)
        {
            if (ctrl == null || ctrl.Kind != ObjectKind.Controller) return;
            ctrl.PidIntegral = 0.0;
            ctrl.PidPrevError = 0.0;
            ctrl.PidPrevPv = double.NaN; ctrl.PidDpvFilt = 0.0; // v53 (B7): сброс фильтра D
            ctrl.PidIae = 0.0;
            ctrl.PidOutput = 0.0;
        }

        // =====================================================================
        //  PV: что читаем с датчика
        // =====================================================================
        private static double ReadPv(SceneObject ctrl, List<SceneObject> objects, HydraulicResult res)
        {
            if (res == null) return 0;

            // Приоритет 1: датчик, заданный пользователем
            if (ctrl.PidSensorObjId > 0)
            {
                var sensor = objects.FirstOrDefault(o => o.Id == ctrl.PidSensorObjId);
                if (sensor != null)
                    return ReadSensorPv(ctrl.PidMode, sensor, res, objects); // v49/v55.1: узел ИЛИ труба; Level — поиск ёмкости (п.36/53)
            }

            // Приоритет 2: если датчик не задан, но задана труба — PV = расход на трубе
            if (ctrl.PidTargetConnId > 0 && ctrl.PidMode == ControllerMode.Flow)
            {
                var edge = res.FindEdge(ctrl.PidTargetConnId);
                if (edge != null) return Math.Abs(edge.Q * 3600.0);
            }

            return 0;
        }

        /// <summary>v49 (разбор п.3): единая точка чтения PV по датчику. Датчик «на трубе» —
        /// показания по связи (SensorOnPipeReading), врезанный — по узлу сети. Публичный
        /// статический метод — покрывается эталоном ReadSensorPv_*. </summary>
        public static double ReadSensorPv(ControllerMode mode, SceneObject sensor, HydraulicResult res, List<SceneObject> objects = null)
        {
            if (sensor == null || res == null) return 0;
            if (sensor.SensorOnPipe)
            {
                var pr49 = HydraulicEngine.SensorOnPipeReading(res, sensor);
                if (!pr49.ok) return 0;
                switch (mode)
                {
                    case ControllerMode.Flow: return pr49.q * 3600.0;
                    case ControllerMode.Pressure: return double.IsNaN(pr49.p) ? 0 : pr49.p;
                    case ControllerMode.Temperature: return double.IsNaN(pr49.t) ? 0 : pr49.t;
                    default: return 0;
                }
            }
            var node = res.Nodes.FirstOrDefault(n => n.ObjId == sensor.Id && (n.NozzleId > 0 || n.IsVesselPad)); // v2.3-п1.2: слитой узел подушки
            if (node == null) return 0;
            switch (mode)
            {
                case ControllerMode.Flow: return HydraulicEngine.ComputeFeedQ(res, node.Key);
                case ControllerMode.Pressure: return double.IsNaN(node.Pressure) ? 0 : node.Pressure;
                case ControllerMode.Temperature: return double.IsNaN(node.Temperature) ? 0 : node.Temperature;
                case ControllerMode.Level:
                    {
                        // v55.1 (ревью GPT-5.5 п.4 / реестр пп.36+53): датчик уровня не хранит уровень —
                        // читаем уровень с ПОДКЛЮЧЁННОЙ ёмкости. Врезной датчик имеет ДВА узла (in/out).
                        if (objects != null)
                        {
                            if (sensor.Kind == ObjectKind.Tank || sensor.Kind == ObjectKind.Separator || sensor.Kind == ObjectKind.Reactor)
                                return Math.Max(0.0, Math.Min(1.0, sensor.LiquidLevel));
                            var sensorNodes = res.Nodes.Where(n => n.ObjId == sensor.Id && (n.NozzleId > 0 || n.IsVesselPad)).ToList(); // v2.3-п1.2
                            foreach (var sn in sensorNodes)
                            {
                                foreach (var e in res.Edges)
                                {
                                    if (e.NodeAKey != sn.Key && e.NodeBKey != sn.Key) continue;
                                    string otherKey = (e.NodeAKey == sn.Key) ? e.NodeBKey : e.NodeAKey;
                                    var other = res.Nodes.FirstOrDefault(n => n.Key == otherKey);
                                    if (other == null) continue;
                                    var owner = objects.FirstOrDefault(o => o.Id == other.ObjId);
                                    if (owner != null && (owner.Kind == ObjectKind.Tank || owner.Kind == ObjectKind.Separator || owner.Kind == ObjectKind.Reactor))
                                        return Math.Max(0.0, Math.Min(1.0, owner.LiquidLevel));
                                }
                            }
                        }
                        return sensor.LiquidLevel; // без objects — прежнее поведение (совместимость)
                    }
                default: return 0;
            }
        }

        // =====================================================================
        //  MV → арматура
        // =====================================================================
        /// <summary>Лог (подключается MainForm; ревью v16 У1.3): диагностика неверной арматуры.</summary>
        public static Action<string> Logger;

        // v55.15 (реестр п.102): число арматур — ПО КОНТРОЛЛЕРУ (static на все регуляторы
        // показывал «последнее» значение при нескольких ПИД на разных трубах).
        private static readonly Dictionary<int, int> _totalFittingsByCtrl = new Dictionary<int, int>();
        public static int TargetFittingCountFor(int ctrlId) => _totalFittingsByCtrl.TryGetValue(ctrlId, out int v102) ? v102 : 0;

        private static void ApplyControllerOutput(SceneObject ctrl, List<SceneConnection> connections)
        {
            if (connections == null) return;
            var conn = connections.FirstOrDefault(c => c.Id == ctrl.PidTargetConnId);
            // v23: «(не выбрано)» (PidTargetFittingIndex = -1) — тихий выход без спама в лог,
            // оператор ещё не выбрал арматуру (осознанное состояние, не ошибка).
            if (ctrl.PidTargetFittingIndex < 0) return;

            if (conn == null || conn.Branches == null)
            {
                Logger?.Invoke($"«{ctrl.Name}»: целевая труба не найдена (Id={ctrl.PidTargetConnId}) — MV не применяется.");
                return;
            }

            int globalIdx = 0; int total = 0;
            bool applied = false;
            foreach (var branch in conn.Branches)
            {
                if (branch?.Fittings == null) continue;
                foreach (var fitting in branch.Fittings)
                {
                    if (fitting == null) continue;
                    if (globalIdx == ctrl.PidTargetFittingIndex)
                    {
                        fitting.Open = Math.Max(0.0, Math.Min(1.0, ctrl.PidOutput));
                        applied = true;
                    }
                    globalIdx++; total++;
                }
            }
            _totalFittingsByCtrl[ctrl.Id] = total;
            if (!applied)
                // Раньше молча игнорировалось — оператор видел «арматура есть, MV не меняется» (ревью v16 У1.3)
                Logger?.Invoke($"«{ctrl.Name}»: арматура с индексом {ctrl.PidTargetFittingIndex} не найдена; на трубе «{conn.Name}» доступны индексы 0..{Math.Max(0, total - 1)}.");
        }
    }
}
// ==============================================================================

// ==============================================================================

// ==============================================================================



