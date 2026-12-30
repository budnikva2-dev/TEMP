# ПАКЕТ 77-И, БЛОК 3 — ЗАДАНИЕ НА ПРАВКУ YASEEK (по фактическому дереву)

**ФАКТИЧЕСКОЕ ДЕРЕВО:** `D:\Работа\И --- И ---\Пробы 1\web\Yaseek 2`
(ASP.NET-проект `src\Yaseek.Api` + `src\Yaseek.Tests`).

**ПРЕЖНИЕ ЗАДАНИЯ:**
- `new_step\yaseek_instruction_75i.md` — НЕДЕЙСТВИТЕЛЬНО (составлено по старому дереву);
- `new_step\yaseek_instruction_76i.md` — действует ЧАСТИЧНО: **раздел 4 «ИЗМЕНЕНИЕ UX ПАРОЛЯ»**
  и **пункт 2.3 о сужении select без `password`** — **ОТМЕНЕНЫ** (см. раздел 1 ниже).
  Остальные разделы 76-И переизложены здесь с проверенными якорями.

---

## 1. ЯВНО ОТМЕНЕНО (санкция владельца, пакет 77-И)

**ОТМЕНЯЮТСЯ** следующие пункты 76-И, их выполнять НЕЛЬЗЯ:

1. Удаление показа пароля в списке пользователей `app.js:6117`.
2. Очистка поля пароля существующего пользователя `app.js:6476`.
3. Удаление механизма `state.admPassShown` `app.js:6503`.
4. «Одноразовый показ пароля при создании/сбросе» вместо постоянного показа.
5. Сужение select без `password` в `GET /api/adm/users` (пункт 2.3 задания 76-И).

**ПРИЧИНА:** владелец подтвердил, что **пароль в панели ПОКАЗЫВАЕТСЯ**.
Панель остаётся `papa-only` (`me.Kind != "papa"` → 403), вызов идёт **серверным ключом**.
Серверная сторона (миграция, `scripts\supabase_01_additive.sql`) хранит открытый пароль
в `users.password` **по санкции владельца** ровно для этого показа.

**Пункт про приложение 005 в панель НЕ включать** — отменён (переделка на 005 отменена,
владелец подтвердил вариант А — выдача входов внутри приложения 001).

---

## 2. Факты разведки по фактическому дереву (проверено, файл:строка)

| Что | Файл:строка | Дословно / факт |
|---|---|---|
| Ключ (выбор) | `SupabaseAdmin.cs:25-31` | `Key`: env `SUPABASE_ADMIN_KEY`, иначе publishable |
| Признак сервисного | `SupabaseAdmin.cs:34` | `public static bool HasServiceKey =>` … (env `SUPABASE_ADMIN_KEY` не пуст) |
| REST-прокси | `SupabaseAdmin.cs:219` | `public static async Task<(bool Ok, string Body, string? Error)> RestAsync(` — **вызова `/rpc/` как метода нет** |
| Список пользователей | `Program.Ep.Adm.cs:102`, `:105`, `:108` | `app.MapGet("/api/adm/users", …)`; `if (me.Kind != "papa") …403`; `$"users?app_id=eq.{appId}&select=*&order=id"); // v14.52: пароль виден папе в правке (как в десктопной админке)` |
| Создание пользователя | `Program.Ep.Adm.cs:173`, `:176` | `app.MapPost("/api/adm/users", …)`; papa-check `:176` |
| Смена пароля | `Program.Ep.Adm.cs:191`, `:194` | `app.MapPut("/api/adm/users/{id:int}", …)`; papa-check `:194` |
| Показ пароля в списке | `wwwroot\app.js:6117` | `${state.admPassShown === u.id && u.password ? '<span class="sub">пароль: ' + esc(u.password) + "</span>" : ""}` |
| Поле пароля в правке | `wwwroot\app.js:6476` | `$("#aumPass").value = u ? (u.password || "") : ""; // v14.52: пароль виден в правке (решение владельца)` |
| Подпись поля | `wwwroot\app.js:6477` | `$("#aumPassLbl").textContent = u ? "Пароль (пусто — не менять)" : "Пароль (обязательно)";` |
| Переключатель показа | `wwwroot\app.js:6503` | `state.admPassShown = u && state.admPassShown !== u.id ? u.id : 0;` |
| Сохранение из модалки | `wwwroot\app.js:6602`, `:6609`, `:6610` | `const pass = $("#aumPass").value;` … `PUT adm/users/{id}` … `POST adm/users` |
| Вкладки админки | `wwwroot\index.html:591-595` | `<div class="seg adm-seg" id="admSeg">` + `data-tab="users" / "history" / "code" / "activity"` |
| Модалка пользователя | `wwwroot\index.html:620` | `<label id="aumPassLbl">Пароль (обязательно)</label>` |

Дневной код (`CodeSalt`/`CodeAlphabet`/`TzMinutes`/`DailyCode`) — см. 76-И раздел 0.1; в этом
задании **НЕ МЕНЯЕТСЯ**.

---

## 3. `src\Yaseek.Api\SupabaseAdmin.cs` — два новых члена (рядом с `RestAsync`, строка 219)

```csharp
/// <summary>Вызов серверной функции Supabase (/rpc/<fn>) с ключом из Key.</summary>
public static async Task<(bool Ok, string Body, string? Error)> RpcAsync(string function, string json)
```
— `POST` на `BaseUrl + "rpc/" + function`, заголовки `apikey: Key`, `Authorization: Bearer Key`,
`Content-Type: application/json`, тот же `Http.Timeout`; ошибки — в формате `RestAsync`.

```csharp
/// <summary>true — можно звать approve_request/reject_request/set_user_password (нужен сервисный ключ).</summary>
public static bool CanCallServiceRpc => HasServiceKey;
```

---

## 4. `src\Yaseek.Api\Program.Ep.Adm.cs` — пароль через RPC, «Запросы входа»

### 4.1 Создание пользователя (`POST /api/adm/users`, строка 173)

После успешного `RestAsync(HttpMethod.Post, "users", json)` взять `id` созданной строки из ответа
(`Prefer: return=representation` уже стоит в `RestAsync`) и вызвать **`rpc/set_user_password`**:

```csharp
var (ok2, body2, err2) = await SupabaseAdmin.RpcAsync("set_user_password",
    $"{{\"p_user_id\": {newId}, \"p_password\": \"{JsonEscape(dto.Password)}\"}}");
```

— функция сама пишет обе колонки: `password` (открытый, для показа в панели) и
`password_hash = crypt(pwd, gen_salt('bf', 10))`.
Если `RpcAsync` не прошёл — вернуть `502` с текстом ошибки (не оставлять пользователя без хеша молча).

### 4.2 Смена пароля (`PUT /api/adm/users/{id:int}`, строка 191)

Если `dto.Password != null` — после `PATCH users?id=eq.{id}` вызвать
`RpcAsync("set_user_password", $"{{\"p_user_id\": {id}, \"p_password\": \"{JsonEscape(dto.Password)}\"}}")`.
Поле `password` в PATCH можно оставить (фаза 2 отдельной санкцией).

### 4.3 Список пользователей (`GET /api/adm/users`, строка 108) — ВАРИАНТ ВЛАДЕЛЬЦА

Было:
```
$"users?app_id=eq.{appId}&select=*&order=id"
```
Стало:
```
$"users?app_id=eq.{appId}&select=id,app_id,username,password,logins_left&order=id"
```
В выборке **ОСТАЁТСЯ `password`** (показ пароля в панели сохранён санкцией владельца),
убирается **ТОЛЬКО `password_hash`**. Эндпоинт остаётся `papa-only` (проверка `:105`).
Комментарий `// v14.52: пароль виден папе в правке…` — сохранить.

### 4.4 Новые эндпоинты «Запросы входа» (только `me.Kind == "papa"`, только сервисный ключ)

1. `GET /api/adm/login-requests?status=pending` →
   `RestAsync(HttpMethod.Get, "login_requests?status=eq.pending&select=id,app_id,username,machine_id,status,logins_grant,created_at,expires_at,approved_at,used_at&order=created_at.desc")`.
   В select **НЕ включать** `code_hash` и `request_secret_hash` никогда.
2. `POST /api/adm/login-requests/{id}/approve` (тело `{ "loginsGrant": <int> }`) →
   `RpcAsync("approve_request", $"{{\"p_request_id\": \"{id}\", \"p_logins_grant\": {grant}}}")`.
   Функция возвращает **ОТКРЫТЫЙ `code` ОДИН РАЗ** — вернуть его фронту, в `server.log` не писать.
3. `POST /api/adm/login-requests/{id}/reject` → `RpcAsync("reject_request", $"{{\"p_request_id\": \"{id}\"}}")`.
4. Если `!SupabaseAdmin.HasServiceKey` — **`503`** с текстом
   «Нужен SUPABASE_ADMIN_KEY (service_role): approve/reject недоступны с publishable-ключом».

---

## 5. `src\Yaseek.Api\wwwroot\app.js` + `index.html` — вкладка «Запросы входа»

- `index.html:591-595`: добавить пятую кнопку в `#admSeg`:
  `<button type="button" data-tab="requests">Запросы входа</button>`.
- `app.js:43` (state): добавить `admRequests: [], admReqCode: "",`.
- `admRender` (диспетчер вкладок): добавить ветку
  `else if (state.admTab === "requests") admRenderRequests();` перед `else admRenderCode();`.
- Новые функции по образцу `admRenderUsers`/`admLoadUsers`:
  `admLoadRequests()` → `api("/api/adm/login-requests?status=pending")`,
  `admRenderRequests()` → таблица (логин, машина, создан, статус, кнопки Approve/Reject).
- **Код показывается ОДИН раз**: после `approve` показать `code` в модалке/`alert`, в `state`
  его НЕ хранить, повторно не запрашивать (в БД только bcrypt-хеш).
- `admLoadAll`: добавить `try { await admLoadRequests(); } catch {}`.

**Показ пароля НЕ ТРОГАТЬ:** `app.js:6117`, `:6476`, `:6477`, `:6503`, `:6602`, `:6609`, `:6610`
остаются как есть (санкция владельца).

---

## 6. Тесты Yaseek (`src\Yaseek.Tests\`, по образцу `SupabaseAdminTests.cs`)

- `DailyCode_MatchesBudcadAlphabet_AndLength` — `CodeForDate("20260101")`: длина 8, все символы из
  `0123456789DFGJLNQRSUVWZ` (константы совпадают с BUDcad).
- `RpcAsync_BuildsRpcPath` — путь `rpc/<fn>` строится.
- `AdmEndpoints_ApproveReject_RequireServiceKey` — без `SUPABASE_ADMIN_KEY` вызовы `approve_request`/
  `reject_request`/`set_user_password` не должны происходить (отказ 503 / `CanCallServiceRpc == false`).
- `AdmUsers_SelectKeepsPassword_ButDropsPasswordHash` — в select списка пользователей есть
  `password` и НЕТ `password_hash`.

---

## 7. ГРАНИЦЫ (чего НЕ делать)

- НЕ менять `CodeSalt`, `CodeAlphabet`, `DailyCode`, `CodeForDate`, `TzMinutes` (эталон кодов BUDcad);
- НЕ менять `Program.Ep.Auth.cs` (локальный вход Yaseek, `Users.Pass`);
- НЕ удалять `users.password` (фаза 2 отдельной санкцией);
- НЕ выдавать `service_role`-ключ в браузер и не писать его в `app.js`/`index.html`;
- НЕ удалять показ пароля и НЕ сужать select без `password` (отменено пакетом 77-И);
- НЕ включать в панель приложение 005 (отменено);
- НЕ применять `scripts\supabase_01_additive.sql` (это делает владелец), НЕ трогать физику/расчёты BUDcad.
