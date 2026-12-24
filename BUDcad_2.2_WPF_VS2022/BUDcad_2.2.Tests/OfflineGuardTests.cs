

using System;
using System.IO;
using System.Text;
using TechScheme;
using Xunit;

namespace TechScheme.Tests
{
    // Эталон BUDcad 2.2 v2: OfflineGuard (журнал входов, защита от перевода времени).
    // Один Fact — СЕРИАЛИЗОВАННЫЙ сценарий (xunit гоняет классы параллельно; файл один).
    // Путь: GetFilePath() при доступной записи выбирает BaseDirectory — в тестовой среде
    // это bin тестового проекта; XOR-алгоритм шифрования дублируется из исходника
    // (ключ SecretKey известен в коде — маскировка, не криптография).
    public class V22V2_OfflineGuardTests
    {
        private static string GuardPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bc2core.idx");
        }

        private static string XorProtect(string text, string key)
        {
            byte[] tb = Encoding.UTF8.GetBytes(text);
            byte[] kb = Encoding.UTF8.GetBytes(key);
            for (int i = 0; i < tb.Length; i++) tb[i] = (byte)(tb[i] ^ kb[i % kb.Length]);
            return Convert.ToBase64String(tb);
        }

        [Fact]
        public void OfflineGuard_TimeRollback_Guard()
        {
            string path = GuardPath();
            try
            {
                if (File.Exists(path)) File.Delete(path);

                // 1) Файла нет — защита не срабатывает (первый запуск)
                Assert.False(TechScheme.OfflineGuard.IsTimeRolledBack());

                // 2) Сохранение входа сегодня — откат НЕ обнаружен
                TechScheme.OfflineGuard.SaveLoginDate();
                Assert.True(File.Exists(path));
                Assert.False(TechScheme.OfflineGuard.IsTimeRolledBack());

                // 3) Лог с датой из будущего — откат ОБНАРУЖЕН (сегодня < maxDate)
                File.WriteAllText(path, XorProtect("20990101,", "BUDcad_Super_Secret_2026"));
                Assert.True(TechScheme.OfflineGuard.IsTimeRolledBack());

                // 4) Лог со старой датой (прошлый год) — откат НЕ обнаружен
                File.WriteAllText(path, XorProtect("20250101,", "BUDcad_Super_Secret_2026"));
                Assert.False(TechScheme.OfflineGuard.IsTimeRolledBack());

                // 5) Порченый файл (не Base64) — защита молча НЕ срабатывает (устойчивость)
                File.WriteAllText(path, "not-base64!!!");
                Assert.False(TechScheme.OfflineGuard.IsTimeRolledBack());
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}



