

// Эталоны: п.107 — дефолт ёмкостной динамики ВКЛ (HydraulicsData) + миграция
// настроек старых проектов при загрузке (MigrateLegacy).
// ==============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    public class IntegrationProbeV5516Tests
    {
        // ---- п.107: дефолт HydraulicsData (сериализуемые настройки) — ВКЛ ----
        [Fact]
        public void HydraulicsData_DefaultDynamicCapacityOn()
        {
            Assert.True(new HydraulicsData().DynamicCapacity, "дефолт HydraulicsData.DynamicCapacity должен быть ВКЛ (v55.16, п.107)");
        }

        // ---- п.107: миграция старых проектов при загрузке ----
        [Fact]
        public void Migration_LegacyProjectEnablesDynamics()
        {
            // Старый проект (Version 48): динамика выключена (старый дефолт) — миграция включает
            var legacy = new HydraulicsData { DynamicCapacity = false };
            var h1 = HydraulicsData.MigrateLegacy(legacy, 48);
            Assert.True(h1.DynamicCapacity, "миграция старого проекта (Version<55) должна включать ёмкостную динамику (п.107)");
            // Новый проект (Version ≥ 55): осознанное false — УВАЖАЕТСЯ (не перетирается)
            var modern = new HydraulicsData { DynamicCapacity = false };
            var h2 = HydraulicsData.MigrateLegacy(modern, 55);
            Assert.False(h2.DynamicCapacity, "осознанный выбор галочкой в проекте v55 не должен мигрироваться");
            // null-безопасность
            var h3 = HydraulicsData.MigrateLegacy(null, 48);
            Assert.True(h3.DynamicCapacity, "отсутствие настроек в старом проекте → дефолт ВКЛ");
        }
    }
}



