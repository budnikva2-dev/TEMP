# ПАКЕТ 74-И, Блок 6 — подготовка HEN без регенерации (санкция Q6)

## Что здесь НЕ делалось
Регенерация HEN-эталонов НЕ выполнялась (санкция Q6): её делает ПК-агент/владелец
на эталонной машине. Этот файл — только инструкция-команда и инвариант SHA-256.

## Что регенерируется (дословно по коду HenGoldenTests.cs)
- `HenGoldenTests.cs:346` — `private static bool Regen => Environment.GetEnvironmentVariable("HEN_GOLDEN_REGEN") == "1";`
- `HenGoldenTests.cs:345` — `private static string EtalonsDir => Path.Combine(AppContext.BaseDirectory, "Etalons", "Hen");`
- уровень 1 (`*.layout.txt`) и уровень 2 (`*.scene.txt`) — `CheckTextEthalon` (`:213–231`):
  при `Regen` пишет файл и `manifest.txt`, затем намеренно падает:
  «эталоны перегенерированы — зафиксируйте diff (скопируйте Etalons/Hen из <EtalonsDir>
  в исходный каталог тестов) и прогоните пакет ×2 без HEN_GOLDEN_REGEN: <path>»;
- уровень 3 (`*.png`) — `CheckPngEthalon` (`:242–280`), строгий режим по SHA-256 включается
  отдельно: `HEN_GOLDEN_STRICT=1` (`:347`).

## Команда (PowerShell, эталонная машина владельца)
```powershell
cd 'D:\Работа\И --- И ---\Репозитории GITHUB\CRM1\TEMP\BUDcad_2.2_WPF_VS2022'
$env:HEN_GOLDEN_REGEN = '1'
dotnet test 'BUDcad_2.2.Tests\BUDcad_2.2.Tests.csproj' -c Release --no-incremental --filter 'FullyQualifiedName~HenGoldenTests'
# ожидаемый исход: тесты КРАСНЫЕ с сообщением «эталоны перегенерированы — зафиксируйте diff»
# скопировать вывод тестового процесса в дерево:
Copy-Item 'BUDcad_2.2.Tests\bin\Release\net8.0-windows\Etalons\Hen\*' 'BUDcad_2.2.Tests\Etalons\Hen' -Force
Remove-Item Env:HEN_GOLDEN_REGEN
# затем пакет ×2 БЕЗ регенерации:
dotnet test 'BUDcad_2.2.Tests\BUDcad_2.2.Tests.csproj' -c Release --no-incremental --filter 'FullyQualifiedName~HenGoldenTests'
dotnet test 'BUDcad_2.2.Tests\BUDcad_2.2.Tests.csproj' -c Release --no-incremental --filter 'FullyQualifiedName~HenGoldenTests'
```
Примечание: в агентом окружении `dotnet test` в терминале заблокирован политикой — прогон
выполняет ПК-агент/владелец (CodeMerger).

## Инвариант неизменности: ожидаемые SHA-256 шести txt (25.12.2026, HEAD 141e2c8)
Значения совпадают с `BUDcad_2.2.Tests\Etalons\Hen\manifest.txt` (там — верхний регистр).

| Файл | SHA-256 (hex) |
|---|---|
| `HEN_CROSS.layout.txt` | `946cbfb011698b40699844edcb2a1f087fcad657f3c94d8e0d17d9975ef8d275` |
| `HEN_CROSS.scene.txt`  | `2829d855c07262d77479b71b911bf0c95480b887f98ec2437d8f1c6cc0d89b59` |
| `HEN_DEMO.layout.txt`  | `2eabf403b6e31096fae59777187d9de5678664a45bfd84407f2c39ea4d42c4d4` |
| `HEN_DEMO.scene.txt`   | `e769cecf0c153f5f8aea7471de85f0f5e4277ceddaadff93feb86ac36b98720f` |
| `HEN_TWOEX.layout.txt` | `4007d615cbedbb25667352b44cd10e95416c803009bab7e48a51548f51dfa440` |
| `HEN_TWOEX.scene.txt`  | `af8cd0c3a84f2f1b39edbf68e1b28cd3e598b73d4f2b368e60b161eff9e712ac` |

Дополнительно (для сверки, не txt): `manifest.txt` SHA-256 =
`8589bd3f40addbc824d5ea763e2a3db9ab7e3756fc76cab9cd34d9bb347ef9b8`; PNG из manifest:
`HEN_CROSS.png 6A2F5AAD342E36BC72E7E9766EE3E15251392851BC3E43B2491DAA324C9FDEE7`,
`HEN_DEMO.png 357D2A9B2F9A14B5FBB43F1BA51D0924BC7282C22D4A063AECBBB2E5B6CAE26D`,
`HEN_TWOEX.png 0A28D90025C73A8D89056ABF76DE129070A8A86F528DA31BD1F205B9E5287559`.

Проверка после регенерации: для каждого из шести txt пересчитать SHA-256; равенство
таблице — инвариант выполнен; любое расхождение — физика/рендер сместились, откат и
доклад владельцу (не «подгонять» эталон).

## Санкция Q2 (канва)
Канву дальше НЕ перекрашивать: санкция Q2 фиксирует ТЕКУЩУЮ базу; эталонные кадры
(PNG уровня 3) снимает ПК-агент.

## БЛОКЕР Блока 6.1 (docs/): источник отсутствует
Файлы `docs/эжектор_настройки.md` и `docs/сборка_учебной_схемы.md` в дереве отсутствуют:
каталог `docs/` не существует (`Test-Path docs` → False); их нет в дампах
`new_step\tree_dump_68i.txt` / `tree_dump_72i.txt` и манифестах `manifest_68i.txt` /
`manifest_72i.txt` (grep: 0 совпадений по `docs|эжектор|сборка_учебн`);
в git-истории путей нет (`git log --all --name-only -- '*эжектор_настройки*' '*сборка_учебной_схемы*'`
→ пусто; `git ls-files docs` → пусто). Дампа 66 в `new_step` нет.
Имена встречаются ровно один раз — как УПОМИНАНИЕ внутри отчёта пакета 66 (коммит 7a3274a,
файл `.txt` отчёта: «Включить два документа, созданных в пакете 66: docs/эжектор_настройки.md
и docs/сборка_учебной_схемы.md — скриншоты в них тоже переснять»), но не как содержимое.

Вывод: побайтовый источник (содержимое + md5-секция дампа 66) отсутствует; файлы НЕ
синтезированы (синтез = выдумка). Блок 6.1 остаётся НЕВЫПОЛНЕННЫМ до предъявления
дампа 66 владельцем.
