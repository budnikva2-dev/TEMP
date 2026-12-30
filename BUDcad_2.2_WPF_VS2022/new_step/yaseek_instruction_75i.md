> **⚠ НЕДЕЙСТВИТЕЛЬНО (ПАКЕТ 76-И, БЛОК 4.1).**
> Это задание составлено по СТАРОМУ дереву `D:\Работа\И --- И ---\Репозитории GITHUB\Yaseek\yaseek`.
> Фактическое дерево — `D:\Работа\И --- И ---\Пробы 1\web\Yaseek 2`; номера строк и часть методов там другие.
> Актуальное задание: `new_step\yaseek_instruction_76i.md`. Ниже — только архив.

# ПАКЕТ 75-И, БЛОК 4.2 — ЗАДАНИЕ НА ПРАВКУ YASEEK (УСТАРЕЛО)

Рабочее дерево: `D:\Работа\И --- И ---\Репозитории GITHUB\Yaseek\yaseek`
(дамп `CRM1\TEMP\yaseek\yaseek-v15.08_full_code.txt` — НЕ трогать, это не дерево).

Фаза 1 пакета: BUDcad-клиент уже умеет `rpc/verify_login`, `rpc/log_code_login`,
`rpc/request_login`, `rpc/poll_request`, `rpc/redeem_code` (файл
`scripts/supabase_01_additive.sql` в репозитории BUDcad). В Yaseek ещё нужно:
писать `password_hash`, раздел «Запросы входа» и вызовы `approve_request`/`reject_request`
сервисным ключом.

---

## 0. Факты разведки (file:line, дословно)

| Что | Файл:строка | Значение |
|---|---|---|
| Соль дневного кода | `src\Yaseek.Api\SupabaseAdmin.cs:18` | `private const string CodeSalt = "BUDcad_Secret_Salt_2026";` — совпадает с BUDcad |
| Алфавит | `src\Yaseek.Api\SupabaseAdmin.cs:19` | `private const string CodeAlphabet = "0123456789DFGJLNQRSUVWZ";` — совпадает (23 символа) |
| Длина и алгоритм | `src\Yaseek.Api\SupabaseAdmin.cs:81-85` | `MD5(yyyyMMdd + CodeSalt)`, `hash.Take(8)` — совпадает с `ActivationForm.GenerateDailyCode` |
| Часовой пояс | `src\Yaseek.Api\SupabaseAdmin.cs:38-45` | `UtcNow.AddMinutes(TzMinutes)` (по умолчанию +300, env `ADM_TZ_OFFSET_MINUTES`); BUDcad — `DateTime.Now` (локальное время машины). Расхождение возможно, если ПК клиента НЕ в UTC+5 |
| Ключ | `src\Yaseek.Api\SupabaseAdmin.cs:24-32`, `:33` | `Key` = env `SUPABASE_ADMIN_KEY` иначе publishable; `HasServiceKey` |
| REST-прокси | `src\Yaseek.Api\SupabaseAdmin.cs:53-79` | `RestAsync(method, path, json)` — только таблицы, вызова `/rpc/` нет |
| Создание пользователя | `src\Yaseek.Api\Program.cs:940-955` | строка 951 пишет `password` ОТКРЫТЫМ ТЕКСТОМ, `password_hash` не пишется |
| Смена пароля | `src\Yaseek.Api\Program.cs:957-980` | строка 974 `"password": ...` — хеш не обновляется |
| Список пользователей | `src\Yaseek.Api\Program.cs:917-926` | `users?app_id=eq.{appId}&select=*` — пароль уходит в браузер |
| История входов | `src\Yaseek.Api\Program.cs:928-938` | `login_history?user_id=eq.{userId}...` |
| Дневной код | `src\Yaseek.Api\Program.cs:982-988` | `GET /api/adm/dailycode` |
| Фронт, вызовы админки | `src\Yaseek.Api\wwwroot\app.js:5149-5150` | `PUT /api/adm/users/{id}` и `POST /api/adm/users` |
| Фронт, Adm | `app.js:38`, `:5003`, `:5012`, `:5037`, `:5046`, `:4914`, `:4948`, `:4973` | `admTab`, `admOpen`, `admLoadAll`, `admRender`, `admOpenUserModal`, `admRenderUsers`, `admRenderHistory`, `admRenderCode` |

---

## 1. `src\Yaseek.Api\SupabaseAdmin.cs` — два новых метода (файл: строки 53-79)

Добавить рядом с `RestAsync`:

- `public static async Task<(bool Ok, string Body, string? Error)> RpcAsync(string function, string json)`
  — POST на `BaseUrl + "rpc/" + function`, заголовки `apikey`/`Authorization: Bearer Key`
  (как в `RestAsync`), `Content-Type: application/json`, таймаут тот же 15 с; ошибку
  возвращать в том же виде `"Supabase " + (int)code + ": " + body`.
- `public static bool CanCallServiceRpc => HasServiceKey;` — `approve_request`/`reject_request`
  разрешены только с сервисным ключом (RLS на `login_requests` политик для anon не имеет,
  поэтому publishable-ключ всё равно не пройдёт; проверять явно и отдавать 503).

## 2. `src\Yaseek.Api\Program.cs` — запись `password_hash`

### 2.1 Создание пользователя (`POST /api/adm/users`, строки 940-955)
После вставки (или вместо одиночной вставки) — записать хеш:

- **Вариант A (рекомендуемый, без новых пакетов в Yaseek):** добавить в БД функцию
  `public.set_user_password(p_user_id int, p_password text)`, `SECURITY DEFINER`,
  `search_path = public, extensions, pg_temp`, владелец `postgres`, `GRANT EXECUTE ... TO service_role`
  (`REVOKE ... FROM PUBLIC`), тело:
  `UPDATE public.users SET password = p_password, password_hash = crypt(p_password, gen_salt('bf', 10)) WHERE id = p_user_id;`
  Файл — `scripts\supabase_02_set_password.sql` (в репозитории BUDcad; фаза 1 SQL не меняется).
  Yaseek после вставки строки в `users` (в ответе `RestAsync` приходит representation → взять `id`)
  вызывает `SupabaseAdmin.RpcAsync("set_user_password", $"{{\"p_user_id\": {id}, \"p_password\": \"{JsonEscape(pass)}\"}}")`.
- **Вариант B (альтернатива):** добавить в `Yaseek.Api.csproj` пакет `BCrypt.Net-Next`
  и писать в том же POST сразу два поля: `\"password_hash\": \"{BCrypt.Net.BCrypt.HashPassword(pass, 10)}\"`.
- В любом варианте после успешной записи открытый пароль в `users.password` ОСТАВЛЯЕТСЯ
  (фаза 2 его удалит — в этом пакете не удалять).

### 2.2 Смена пароля (`PUT /api/adm/users/{id}`, строки 957-980)
Если `dto.Password != null` — дополнительно обновить хеш (тем же способом, что в 2.1),
не полагаясь на то, что пользователь существовал до миграции.

### 2.3 Чтение (`GET /api/adm/users`, строки 917-926)
Сузить `select=*` до `select=id,app_id,username,logins_left,password` (без `password_hash`),
чтобы хеш никогда не уходил в браузер. `password` пока остаётся (папа видит открытый пароль).

## 3. `src\Yaseek.Api\Program.cs` — раздел «Запросы входа» (новые эндпоинты)

Все — только `me.Kind == "papa"` (как остальные `api/adm/*`), ключ сервисный (`HasServiceKey`).

1. `GET /api/adm/login-requests?status=pending` →
   `SupabaseAdmin.RestAsync(HttpMethod.Get, "login_requests?status=eq.pending&select=id,app_id,username,machine_id,status,logins_grant,created_at,expires_at,approved_at,used_at&order=created_at.desc")`.
   `code_hash` и `request_secret_hash` в `select` НЕ включать.
2. `POST /api/adm/login-requests/{id}/approve` с телом `{ "loginsGrant": <int> }` →
   `SupabaseAdmin.RpcAsync("approve_request", $"{{\"p_request_id\": \"{id}\", \"p_logins_grant\": {grant}}}")`;
   ответ содержит ОТКРЫТЫЙ `code` — вернуть его фронту РОВНО ОДИН РАЗ (в БД хеш, повторно взять нельзя);
   в `server.log` код не писать.
3. `POST /api/adm/login-requests/{id}/reject` → `SupabaseAdmin.RpcAsync("reject_request", ...)`.
4. Отказ при отсутствии сервисного ключа: `503` с текстом
   «Нужен SUPABASE_ADMIN_KEY (service_role): approve/reject недоступны с publishable-ключом».

## 4. `src\Yaseek.Api\wwwroot\app.js` — UI раздела

- В `state.admTab` (строка 38) добавить третий таб `"requests"` (рядом с `"users"`/`"history"`).
- `admLoadAll` (строка 5012): добавить `await admLoadRequests();`.
- Новые функции по образцу существующих: `admLoadRequests()` (вызов `GET /api/adm/login-requests?status=pending`),
  `admRenderRequests()` (таблица: логин, машина, создан, статус, кнопки), обработчик
  `approve` → показать `code` в модалке/alert ОДИН РАЗ и не сохранять его в `state`
  (в `state` хранить только id/статус), `reject` → отправить reject и обновить список.
- В `admRender` (строка 5037) добавить ветку рендера новых табов.

## 5. Тесты Yaseek (`src\Yaseek.Tests\`, по образцу `SupabaseAdminTests.cs`)

- `DailyCode_MatchesBudcadAlphabet_AndLength` — `CodeForDate("20260101")`: длина 8, все символы из
  `0123456789DFGJLNQRSUVWZ` (константы уже совпадают — проверить инвариант).
- `RpcPath_IsBuilt_ForFunctions` — сборка пути `rpc/<fn>` (если вынести в отдельный метод).
- `AdmEndpoints_ApproveReject_RequireServiceKey` — при отсутствии `SUPABASE_ADMIN_KEY` методы
  `approve_request`/`reject_request` не должны вызываться (ожидается отказ 503).

## 6. ЧЕГО НЕ ДЕЛАТЬ (границы пакета)

- не менять `CodeSalt`, `CodeAlphabet`, `DailyCode` (совпадают с BUDcad — это эталон);
- не удалять `users.password` и не удалять колонку `password` (фаза 2);
- не выдавать `service_role`-ключ браузеру и не писать его в `app.js`/`index.html`;
- не менять `routing.json`/`allowlist`-логику, не трогать физику/расчёты BUDcad;
- не применять `scripts\supabase_01_additive.sql` без владельца.
