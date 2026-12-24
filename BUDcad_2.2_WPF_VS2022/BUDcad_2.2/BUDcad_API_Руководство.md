
# BUDcad 2.2 — Руководство по API-управлению приложением (v58.9.174, Задачи F/G)

Полный доступ ИИ-агентов к приложению: сцена, симуляция, метрики, экспорт.
Слой: `TechScheme.Api` (BudcadCommandDispatch.cs / BudcadApiServer.cs / BudcadHeadless.cs).
Авто-тест сверки: `BudcadApiTests.Api_Manual_EveryCommandHasSection_AndEverySectionExists`
(каждой команде реестра — раздел ниже; каждый раздел — команде в коде).

---

## 1. Архитектура

```
┌─────────────┐   ┌──────────────────────┐   ┌────────────────────────────┐
│ UI (MainForm)│──▶│ BudcadCommandDispatch │◀──│ Агенты:                    │
│ меню/канва  │   │ (реестр команд,       │   │  (а) headless-CLI --script │
└─────────────┘   │  одна истина команд)  │   │  (б) stdin-конвейер        │
                  └──────────┬───────────┘   │  (в) localhost ://127.0.0.1 │
                             │               └────────────────────────────┘
                             ▼
                 BudcadApiScene (объекты/связи/настройки/состояние)
                             │
                             ▼
             HydraulicEngine.SimulateTick / ProjectSerializer
```

- **Один dispatch для всех**: команды регистрируются один раз; UI-ветка и агенты
  вызывают одни и те же обработчики над одними данными («одна истина команд»).
- **Включение API** — ТОЛЬКО явное действие владельца:
  - headless: сам запуск `BUDcad_2.2.exe --script scenario.json` (или конвейер stdin);
  - localhost-сервер: `BUDcad_2.2.exe --api-port 8765 [--api-token СЕКРЕТ]` —
    сервер поднимается ПОСЛЕ старта UI и работает над живой сценой канваса.
  - **По умолчанию всё ВЫКЛЮЧЕНО**: без ключей нет ни CLI, ни сервера.
- **Безопасность**: сервер биндится строго на `127.0.0.1` (из сети наружу порт не
  доступен); исходящих сетевых вызовов слой не делает; токен (если задан)
  проверяется ДО разбора команды.

## 2. Формат обмена

Запрос (одна строка):
```json
{"command":"sim.tick","args":{"ticks":10},"token":"СЕКРЕТ"}
```
Ответ (одна строка):
```json
{"ok":true,"data":{...}}
{"ok":false,"error":{"code":"UNKNOWN_COMMAND","message":"..."}}
```
`token` обязателен, если сервер запущен с `--api-token`. В headless-CLI и прямом
dispatch токен не используется (файл/stdin — локальное доверенное окружение).

## 3. ПОЛНЫЙ РЕЕСТР КОМАНД

### `scene.new` — новая пустая сцена
Аргументы: нет. Ответ: `{"objects":0,"connections":0}`. Сбрасывает объекты,
связи и состояние симуляции.

### `scene.load` — загрузить проект
Аргументы: `{"path":"C:/scena.budproj"}`. Ответ: `{"path":...,"objects":N,"connections":M}`.
Ошибки: `FILE_NOT_FOUND`, `COMMAND_FAILED` (битый файл).

### `scene.save` — сохранить проект
Аргументы: `{"path":"..."}` (path опционален — по умолчанию путь последней загрузки).
Ответ: `{"path":...}`. Ошибки: `NO_PATH`, `IO_ERROR`.

### `scene.stats` — сводка сцены
Аргументы: нет. Ответ: счётчики объектов/связей, по типам, время/тик симуляции.

### `object.add` — добавить объект
Аргументы:
```json
{"kind":"Tank","name":"Т1","x":0,"y":0,
 "vesselDiameter":1.5,"heightOverride":3.75,"liquidLevel":0.5,
 "gasPressure":1.0,"temperature":25.0,"pressure":5.0,
 "pumpRunning":true,"pumpMaxFlow":50,"pumpMaxDp":3.0,"hxKF":5000.0,
 "composition":{"Вода":100}}
```
`kind` — обязателен (Tank, Separator, TerminalPoint, PipeLine, HeatExchanger,
Pump, Compressor, Reactor, Furnace, Column, Ejector, Controller); остальное
опционально. `composition` — объект «ИмяКомпонента: процент». Штуцеры создаются
автоматически (`EnsureDefaultNozzles`). Ответ: `{"id":N,"name":...,"nozzles":K}`.
Ошибки: `BAD_KIND`, `UNKNOWN_COMPONENT`.

### `object.list` — список объектов
Ответ: массив объектов с ключевыми полями (id, name, kind, уровни, массы, P).

### `object.remove` — удалить объект
Аргументы: `{"id":N}`. Связи с объектом удаляются каскадно. Ошибки: `OBJECT_NOT_FOUND`.

### `connection.add` — добавить связь
Аргументы:
```json
{"fromId":1,"toId":2,"fromPort":"main","toPort":"in","diameter":0.1,"length":10.0,"frictionFactor":0.02}
```
Порты по умолчанию `"main"`. Ответ: `{"id":N,...}`. Ошибки: `OBJECT_NOT_FOUND`.

### `connection.list` — список связей
Ответ: массив связей (id, from/to, порты, диаметр, длина).

### `connection.remove` — удалить связь
Аргументы: `{"id":N}`. Ошибки: `CONNECTION_NOT_FOUND`.

### `sim.settings` — настройки симуляции
Аргументы (частичное обновление):
```json
{"dt":1.0,"simMode":true,"dynamicCapacity":true,"pipeInventory":true}
```
Ответ — актуальные значения.

### `sim.start` / `sim.stop` — флаг «симуляция идёт»
Headless-сцена: тиками управляет `sim.tick`; эти команды ставят/снимают флаг
`running` (виден в `scene.stats` — для агентских сценариев-«обвязок»).
В UI-режиме (сервер над живой сценой) они НЕ дергают таймер UI — используйте
`sim.tick` для расчётных шагов.

### `sim.tick` — прогнать N тиков
Аргументы: `{"ticks":10}` (1 по умолчанию, 1..100000). Каждый тик — полный
`HydraulicEngine.SimulateTick` (гидравлика+термика+массообмен). Ответ: снимок
`Snapshot` (тик, время, объекты с уровнями/массами/P подушки). Ошибки: `SIM_ERROR`
(первые 5 ошибок расчёта).

### `sim.state` — снимок состояния
Аргументы: нет. Ответ: `Snapshot` без прогона.

### `metrics.edges` — потоки по связям
Ответ: `edges[]` — `connId`, `name`, `Q_m3h` (м³/ч), `rho` (кг/м³),
`moleFractions[]`. Если сцена не считалась — выполняет расчёт (не портя
основное состояние). Ошибки: `NO_SOLUTION`.

### `metrics.object` — детальное состояние объекта
Аргументы: `{"id":N}`. Ответ: уровни/массы/P подушки/фазовые составы.
Ошибки: `OBJECT_NOT_FOUND`.

### `export.dump` — снимок сцены в JSON-файл
Аргументы: `{"path":"..."}`. Пишет `Snapshot` (indented JSON, UTF-8).

### `export.report` — отчёт-снимок в JSON
Аргументы: `{"path":"..."}`. Пишет: время + Snapshot + рёбра с Q/ρ/составами +
warnings (до 50). Note: DOCX-отчёт UI (ReportBuilder.WriteDocx) требует растер
схемы (GDI+) — через API недоступен, JSON-отчёт машиночитаем.

### `api.registry` — самоописание
Ответ: массив `{name, help}` всех команд — агент может обнаружить возможности
без документации.

## 4. Жизненный цикл агента (полный, пошаговый)

```json
{"command":"scene.new"}
{"command":"object.add","args":{"kind":"TerminalPoint","name":"КТ-вода","pressure":5.0,"temperature":25.0,"composition":{"Вода":100}}}
{"command":"object.add","args":{"kind":"Tank","name":"Т1","vesselDiameter":1.5,"heightOverride":3.75,"liquidLevel":0.0,"gasPressure":1.0,"composition":{"Вода":100}}}
{"command":"connection.add","args":{"fromId":1,"toId":2,"diameter":0.1,"length":10.0}}
{"command":"sim.settings","args":{"dt":1.0}}
{"command":"sim.tick","args":{"ticks":50}}
{"command":"metrics.object","args":{"id":2}}
{"command":"metrics.edges"}
{"command":"export.dump","args":{"path":"C:/out/state.json"}}
```
Иды в ответах `object.add` — реальные (читайте `data.id`, не предполагайте 1/2).

## 5. Три типа подключений

### (а) Локальный скрипт (headless-CLI)
PowerShell:
```powershell
BUDcad_2.2.exe --script scenario.json          # ответы — построчно в stdout
Get-Content req.json | BUDcad_2.2.exe          # конвейер: строка-запрос → строка-ответ
$LASTEXITCODE                                   # 0 — все ok; 2 — были ошибки
```
Python:
```python
import subprocess, json
open('sc.json','w').write(json.dumps([{"command":"sim.tick","args":{"ticks":5}}]))
r = subprocess.run(['BUDcad_2.2.exe','--script','sc.json'], capture_output=True, text=True)
for line in r.stdout.splitlines(): print(json.loads(line))
```

### (б) ПК-агент (Claude/Codex-подобный)
Агент работает файлами: пишет `scenario.json` → запускает `--script` → читает
`stdout` (или `export.dump`/`export.report` файлы) → сверяет состояние →
следующий сценарий. Для «что вообще умею» — прогнать сценарий с единственной
командой `api.registry`. Состояние между запусками `--script` НЕ сохраняется —
базой служит файл проекта: `scene.save` в конце сессии, `scene.load` в начале.

### (в) Сетевой ИИ → localhost-порт
Владелец запускает: `BUDcad_2.2.exe --api-port 8765 --api-token СЕКРЕТ`
(UI открывается как обычно; в журнале — строка «API: локальный сервер запущен»).
curl:
```bash
curl -s http://127.0.0.1:8765 -d '{"command":"scene.stats","token":"СЕКРЕТ"}'
```
Python requests:
```python
import socket
s = socket.create_connection(('127.0.0.1', 8765))
s.sendall(b'{"command":"sim.tick","args":{"ticks":10},"token":"СЕКРЕТ"}\n')
print(s.recv(65536).decode('utf-8'))   # BOM в начале потока допустим — парсите после '{'
```
Протокол: строки JSON, разделитель `\n`; соединение живо, пока агент не закроет.

## 6. Коды ошибок (полный перечень)

| Код | Причина |
|---|---|
| `SCENE_NULL` | сцена не инициализирована (внутренняя ошибка хоста) |
| `NO_COMMAND` | пустое имя команды / нет поля `command` |
| `UNKNOWN_COMMAND` | команды нет в реестре (в сообщении — весь реестр) |
| `BAD_JSON` | запрос не JSON |
| `BAD_REQUEST` | корень запроса — не объект |
| `FILE_NOT_FOUND` | `scene.load`/`--script`: файла нет |
| `IO_ERROR` | файл не читается |
| `BAD_SCRIPT` | сценарий — не JSON-массив |
| `NO_PATH` | `scene.save` без path и без пути загрузки |
| `BAD_KIND` | `object.add`: неизвестен kind |
| `UNKNOWN_COMPONENT` | `object.add`: компонента нет в библиотеке |
| `OBJECT_NOT_FOUND` | id объекта не найден |
| `CONNECTION_NOT_FOUND` | id связи не найден |
| `SIM_ERROR` | SimulateTick вернул ошибки (первые 5 в сообщении) |
| `NO_SOLUTION` | расчёт для метрик/отчёта не сошёлся |
| `COMMAND_FAILED` | исключение в обработчике (обёрнуто, хост жив) |
| `BAD_TOKEN` | токен не совпадает (сервер) |
| `REQUEST_TOO_LARGE` | запрос больше MaxRequestBytes (сервер) |

## 7. Инварианты и запреты

Через API **нельзя** (команд нет — физически невозможно):
- менять каноны и гейты движка (D97b-канон, Start50, пороги G7/Э14/D97b);
- править тесты, эталоны, файлы конфигурации приложения;
- выполнять сетевые вызовы наружу (слой их не делает);
- обходить лицензирование/активацию при UI-запуске (только headless-CLI их не
  трогает, работая с чистым расчётным ядром).

Самопроверка агента (смоук-команды): `api.registry` → `scene.stats` →
`sim.tick {ticks:1}` — три зелёных ответа значат, что канал жив.

## 8. Раздел владельца: доступ и аудит

- **Выдать доступ**: запустить приложение с `--api-port N`; токен — `--api-token T`
  (рекомендуется для машин с общим доступом). Headless-CLI доступа к сети не
  открывает вообще.
- **Отобрать доступ**: закрыть приложение (сервер умирает вместе с ним) либо
  перезапустить без `--api-port`.
- **Аудит**: `BudcadApiServer.CommandCounts` — счётчики исполненных команд по
  именам, `TotalRequests` — всего; журнал приложения пишет факт старта API
  («API: локальный сервер запущен — ...»). Для построчного лога запросов
  добавьте подписку на `HandleLine` в своей сборке хоста (хук оставлен
  публичным).
- Все ответы/ошибки протоколируются вызывающей стороной (stdout/JSON-файлы) —
  прикладные сценарии стоит вести с `export.dump` в конце каждой сессии.

---
Сверено с реестром `BudcadCommandDispatch` автотестом
`Api_Manual_EveryCommandHasSection_AndEverySectionExists` (каждая команда — раздел,
каждый раздел `### имя` — команда). При добавлении команд: обновить раздел 3 и
этот тест остаётся зелёным автоматически только при синхронной правке.

