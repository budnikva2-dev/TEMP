# ПАКЕТ 76-И, БЛОК 4 — ЗАДАНИЕ НА ПРАВКУ YASEEK (по фактическому дереву)

**ФАКТИЧЕСКОЕ ДЕРЕВО (подтверждено ПК):**
`D:\Работа\И --- И ---\Пробы 1\web\Yaseek 2` (190 файлов, ASP.NET-проект `src\Yaseek.Api` + `src\Yaseek.Tests`).

**ПРЕЖНЕЕ ЗАДАНИЕ `new_step\yaseek_instruction_75i.md` — НЕДЕЙСТВИТЕЛЬНО**
(составлено по дереву `D:\Работа\И --- И ---\Репозитории GITHUB\Yaseek\yaseek` — это другое, старое дерево;
номера строк и часть методов там другие).

---

## ПАКЕТ 77-И: ЧАСТЬ ЗАДАНИЯ 76-И ОТМЕНЕНА (дословно)

Действует НОВОЕ задание `new_step\yaseek_instruction_77i.md` (составлено по тому же фактическому дереву).
В настоящем файле **НЕДЕЙСТВИТЕЛЬНЫ** (отменены владельцем в пакете 77-И):

1. **Раздел 4 «ИЗМЕНЕНИЕ UX ПАРОЛЯ» — ЦЕЛИКОМ** (строки 149-163): удаление показа пароля
   в списке, пустое поле пароля для существующего пользователя, удаление механизма
   `admPassShown`, «одноразовый показ при создании/сбросе».
2. **Пункт 2.3 (строки 116-121) — сужение select без `password`**
   (`select=id,app_id,username,logins_left`).

**ОТМЕНА (санкция владельца):** показ пароля в панели **СОХРАНЯЕТСЯ**; в выборке
`GET /api/adm/users` остаётся `password`, и **убирается ТОЛЬКО `password_hash`**.
Панель остаётся papa-only, ключ серверный.

**ОСТАЛЬНОЕ в 76-И (разделы 1, 2.1, 2.2, 2.4, 3, 5, 6) ОСТАЁТСЯ В СИЛЕ** в редакции
`yaseek_instruction_77i.md` (там оно переизложено с проверенными якорями).

---

## 0. Факты разведки по фактическому дереву (дословно, файл:строка)

### 0.1 Дневной код и часовые пояса — РАСХОЖДЕНИЕ (БЛОК 4.4)

| Что | Файл:строка | Дословно |
|---|---|---|
| Соль | `src\Yaseek.Api\SupabaseAdmin.cs:19` | `private const string CodeSalt = "BUDcad_Secret_Salt_2026";` — совпадает с BUDcad |
| Алфавит | `src\Yaseek.Api\SupabaseAdmin.cs:20` | `private const string CodeAlphabet = "0123456789DFGJLNQRSUVWZ";` — совпадает (23 символа) |
| Ядро кода | `src\Yaseek.Api\SupabaseAdmin.cs:252-256` | `public static string CodeForDate(string dateStr)` … `md5.ComputeHash(Encoding.ASCII.GetBytes(dateStr + CodeSalt))` … `hash.Take(8).Select(b => CodeAlphabet[b % CodeAlphabet.Length])` — совпадает |
| **Часовой пояс** | `src\Yaseek.Api\SupabaseAdmin.cs:245-247` | `public static string DailyCode(int dayOffset)` → `var dateStr = DateTime.UtcNow.AddMinutes(TzMinutes).AddDays(dayOffset)` — **UTC+5** (по умолчанию `TzMinutes` = 300, env `ADM_TZ_OFFSET_MINUTES`, строка 39-44) |
| **В BUDcad** | `BUDcad_2.2\ActivationForm.cs` | `GenerateDailyCode()` считает по **локальной** дате машины (`DateTime.Now`) |

**ФАКТ:** Yaseek генерирует дневной код по дате UTC+5, BUDcad исторически проверял по локальной дате.
**РЕШЕНИЕ (уже принято, БЛОК 2.2 пакета 76-И):** клиент BUDcad принимает **оба** варианта —
ветка входа `login == GenerateDailyCode() || login == GenerateDailyCodeUtc5()`
(`GenerateDailyCodeUtc5` = `DateTime.UtcNow.AddHours(5)`). Правка Yaseek по часовому поясу **НЕ требуется**;
трогать `TzMinutes`/`DailyCode` ЗАПРЕЩЕНО (это опора отображения «Код дня» в админке).
**Что остаётся недоказанным:** совпадение кодов при часовом поясе клиента ≠ UTC+5 проверяется только
на живой машине владельца (в коде — оба варианта).

### 0.2 Ключ и прокси Supabase

| Что | Файл:строка | Дословно |
|---|---|---|
| Публичный ключ | `SupabaseAdmin.cs:18` | `private const string PublishableKey = "sb_publishable_w8KcrbubAxFcol3BiMIDnA_QL0vUNLy";` |
| Выбор ключа | `SupabaseAdmin.cs:25-31` | `public static string Key { get { var env = Environment.GetEnvironmentVariable("SUPABASE_ADMIN_KEY"); return string.IsNullOrWhiteSpace(env) ? PublishableKey : env.Trim(); } }` |
| Признак сервисного | `SupabaseAdmin.cs:34-35` | `public static bool HasServiceKey => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SUPABASE_ADMIN_KEY"));` |
| REST-прокси | `SupabaseAdmin.cs:219-241` | `public static async Task<(bool Ok, string Body, string? Error)> RestAsync(HttpMethod method, string path, string? json = null)` — **вызова `/rpc/` в дереве НЕТ**, только таблицы |

### 0.3 Админка BUDcad (Program.Ep.Adm.cs)

| Что | Файл:строка | Дословно |
|---|---|---|
| Статус | `Program.Ep.Adm.cs:22` | `app.MapGet("/api/adm/status", (HttpContext ctx) =>` |
| Список приложений | `Program.Ep.Adm.cs:34-38` | `app.MapGet("/api/adm/apps", …)` → `"apps?select=*&order=id"` |
| **Список пользователей** | `Program.Ep.Adm.cs:107-108` | `var (ok, body, err) = await SupabaseAdmin.RestAsync(HttpMethod.Get,` / `$"users?app_id=eq.{appId}&select=*&order=id"); // v14.52: пароль виден папе в правке (как в десктопной админке)` |
| История | `Program.Ep.Adm.cs:113` | `app.MapGet("/api/adm/history", async (HttpContext ctx, int userId, string? username, int limit = 0) =>` |
| История (select) | `Program.Ep.Adm.cs:121` | `$"login_history?{SupabaseAdmin.LoginHistoryFilter(userId, username)}&select=id,user_id,username,login_time,status&order=id.desc&limit={lim}");` |
| **Создание пользователя** | `Program.Ep.Adm.cs:173` / `:185-186` | `app.MapPost("/api/adm/users", async (HttpContext ctx, AdmUserIn dto) =>` … `var json = $"{{\"app_id\": {dto.AppId}, \"username\": \"{JsonEscape(dto.Username.Trim())}\", \"password\": \"{JsonEscape(dto.Password)}\", \"logins_left\": {dto.LoginsLeft}}}";` … `SupabaseAdmin.RestAsync(HttpMethod.Post, "users", json)` — **`password_hash` НЕ пишется** |
| **Смена пароля** | `Program.Ep.Adm.cs:191` / `:208-211` | `app.MapPut("/api/adm/users/{id:int}", async (HttpContext ctx, int id, AdmUserPatch dto) =>` … `if (dto.Password != null) parts.Add($"\"password\": \"{JsonEscape(dto.Password)}\"");` … `PATCH users?id=eq.{id}` — **`password_hash` НЕ обновляется** |
| Дневной код | `Program.Ep.Adm.cs:216` | `app.MapGet("/api/adm/dailycode", (HttpContext ctx, int? day) =>` |
| TecHet (003) | `Program.Ep.Adm.cs:238`, `:316`, `:329` | `app.MapPost("/api/adm/tec/create", …)`, `app.MapPost("/api/adm/tec/reset-password", …)`, `SupabaseAdmin.RestAsync(HttpMethod.Post, "admin_commands", SupabaseAdmin.TecCmd("reset_password", payload))` |

### 0.4 Локальный вход Yaseek (Program.Ep.Auth.cs) — НЕ ТРОГАТЬ

`src\Yaseek.Api\Program.Ep.Auth.cs:26` — `var raw = $"{(dto.User ?? "").Trim().ToLowerInvariant()}:{dto.Password ?? ""}";`
`src\Yaseek.Api\Program.Ep.Auth.cs:30` — `var uxL = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Name.ToLower() == (dto.User ?? "").Trim().ToLowerInvariant() && x.Pass == dto.Password); // v14.24`
Это вход в САМ Yaseek (локальная SQLite-таблица `Users`, поле `Pass`). К BUDcad `users`/`password_hash` отношения
не имеет и в этом задании **не меняется**.

### 0.5 Фронтенд админки (wwwroot)

| Что | Файл:строка | Дословно |
|---|---|---|
| Состояние Adm | `app.js:43-44` | `admApps: [], admUsers: [], admHist: [], admAppId: 0, admHistUserId: 0, admHistUsername: "", admActUsername: "", admPassShown: 0, admTecFormOpen: false, admCmds: [], admCmdsErr: null,` … `admCodeDay: 0, admLoaded: false, admBusy: false, admTab: "users"` |
| Приложение по коду | `app.js:6019-6020` | `function admCurApp() { … }` / `function admIsTec() { const a = admCurApp(); return !!a && a.app_code === "003"; } // R60: 002 занят GDC_LOGSCREEN` |
| Список пользователей | `app.js:6104` | `function admRenderUsers() {` |
| **Показ пароля в списке** | `app.js:6117` | `${state.admPassShown === u.id && u.password ? '<span class="sub">пароль: ' + esc(u.password) + "</span>" : ""}` |
| Загрузка | `app.js:6442` / `:6449` | `async function admLoadUsers() {` / `async function admLoadHistory() {` |
| Загрузка всего | `app.js:6420` | `async function admLoadAll() {` |
| Открытие экрана | `app.js:6411` | `async function admOpen() {` |
| **Диспетчер вкладок** | `app.js:6460-6468` | `function admRender() {` … `if (state.admTab === "users") admRenderUsers(); else if (state.admTab === "history") admRenderHistory(); else if (state.admTab === "activity") admRenderActivity(); else admRenderCode();` |
| **Правка пользователя** | `app.js:6470-6483` | `function admOpenUserModal(id) {` … `$("#aumPass").value = u ? (u.password || "") : ""; // v14.52: пароль виден в правке (решение владельца)` … `$("#aumPassLbl").textContent = u ? "Пароль (пусто — не менять)" : "Пароль (обязательно)";` |
| Переключатель показа | `app.js:6503` | `state.admPassShown = u && state.admPassShown !== u.id ? u.id : 0;` |
| Карточка Adm в настройках | `index.html:449-451` | `<div class="card" id="cardAdm" style="display:none">` … `<button id="admOpenBtn" class="adm-chip" type="button">🛠️ Adm</button>` |
| Экран админки | `index.html:585-598` | `<div id="admScreen" hidden>` … `<div id="admBody"></div>` |
| **Вкладки** | `index.html:591-596` | `<div class="seg adm-seg" id="admSeg">` … `data-tab="users"` / `data-tab="history"` / `data-tab="code"` / `data-tab="activity"` |
| Модалка пользователя | `index.html:614-628` | `<dialog id="admUserModal">` … `<label id="aumPassLbl">Пароль (обязательно)</label>` / `<input id="aumPass" autocomplete="new-password">` |

---

## 1. `src\Yaseek.Api\SupabaseAdmin.cs` — два новых члена (рядом с `RestAsync`, строка 241)

Добавить после `RestAsync` (строка 241):

```csharp
/// <summary>Вызов серверной функции Supabase (/rpc/<fn>) с ключом из Key.</summary>
public static async Task<(bool Ok, string Body, string? Error)> RpcAsync(string function, string json)
```
— POST на `BaseUrl + "rpc/" + function`, заголовки `apikey: Key`, `Authorization: Bearer Key`,
`Content-Type: application/json`, тот же `Http.Timeout`; ошибки — в формате `RestAsync`.

```csharp
/// <summary>true — можно звать approve_request/reject_request/set_user_password (нужен сервисный ключ).</summary>
public static bool CanCallServiceRpc => HasServiceKey;
```

## 2. `src\Yaseek.Api\Program.Ep.Adm.cs` — запись хеша и сужение select

### 2.1 Создание пользователя (`POST /api/adm/users`, строки 173-189)
После успешного `RestAsync(HttpMethod.Post, "users", json)` (строка 186) взять `id` созданной строки из ответа
(`Prefer: return=representation` уже стоит в `RestAsync`) и вызвать **`rpc/set_user_password`**:
```csharp
var (ok2, body2, err2) = await SupabaseAdmin.RpcAsync("set_user_password",
    $"{{\"p_user_id\": {newId}, \"p_password\": \"{JsonEscape(dto.Password)}\"}}");
```
— функция сама пишет `password` и `password_hash = crypt(pwd, gen_salt('bf',10))`.
Если `RpcAsync` не прошёл — вернуть `502` с текстом ошибки (не оставлять пользователя без хеша молча).

### 2.2 Смена пароля (`PUT /api/adm/users/{id:int}`, строки 191-214)
Если `dto.Password != null` — после `PATCH users?id=eq.{id}` (строка 211) вызвать
`RpcAsync("set_user_password", $"{{\"p_user_id\": {id}, \"p_password\": \"{JsonEscape(dto.Password)}\"}}")`.
Поле `password` в PATCH можно оставить (фаза 2 его удалит).

### 2.3 Список пользователей (`GET /api/adm/users`, строка 107-108) — **ОТМЕНЕНО ПАКЕТОМ 77-И**

> **НЕДЕЙСТВИТЕЛЬНО (санкция владельца, пакет 77-И):** сужение select без `password` ОТМЕНЕНО.
> Показ пароля в панели СОХРАНЯЕТСЯ; из выборки убирается **ТОЛЬКО `password_hash`**:
> `select=id,app_id,username,password,logins_left`. См. `new_step\yaseek_instruction_77i.md`, раздел 2.3.

~~Сузить select: было
`$"users?app_id=eq.{appId}&select=*&order=id"`
стало
`$"users?app_id=eq.{appId}&select=id,app_id,username,logins_left&order=id"`.
**`password` и `password_hash` в браузер больше НЕ уходят** (см. раздел 4 — смена UX пароля).~~

### 2.4 Новые эндпоинты «Запросы входа» (только `me.Kind == "papa"`, только сервисный ключ)

1. `GET /api/adm/login-requests?status=pending` →
   `RestAsync(HttpMethod.Get, "login_requests?status=eq.pending&select=id,app_id,username,machine_id,status,logins_grant,created_at,expires_at,approved_at,used_at&order=created_at.desc")`.
   В select **НЕ включать** `code_hash` и `request_secret_hash` никогда.
2. `POST /api/adm/login-requests/{id}/approve` (тело `{ "loginsGrant": <int> }`) →
   `RpcAsync("approve_request", $"{{\"p_request_id\": \"{id}\", \"p_logins_grant\": {grant}}}")`.
   Функция возвращает **ОТКРЫТЫЙ `code` ОДИН РАЗ** — вернуть его фронту, в `server.log` не писать.
3. `POST /api/adm/login-requests/{id}/reject` → `RpcAsync("reject_request", $"{{\"p_request_id\": \"{id}\"}}")`.
4. Если `!SupabaseAdmin.HasServiceKey` — `503` с текстом
   «Нужен SUPABASE_ADMIN_KEY (service_role): approve/reject недоступны с publishable-ключом».

## 3. `src\Yaseek.Api\wwwroot\app.js` + `index.html` — вкладка «Запросы входа»

- `index.html:591-596`: добавить пятую кнопку в `#admSeg`:
  `<button type="button" data-tab="requests">Запросы входа</button>`.
- `app.js:43-44` (state): добавить `admRequests: [], admReqCode: "",`.
- `app.js:6460-6468` (`admRender`): добавить ветку
  `else if (state.admTab === "requests") admRenderRequests();` перед `else admRenderCode();`.
- Новые функции по образцу `admRenderUsers`/`admLoadUsers`:
  `admLoadRequests()` → `api("/api/adm/login-requests?status=pending")`,
  `admRenderRequests()` → таблица (логин, машина, создан, статус, кнопки Approve/Reject).
- **Код показывается ОДИН раз**: после `approve` показать `code` в модалке/`alert`, в `state` его НЕ хранить,
  повторно не запрашивать (в БД только bcrypt-хеш).
- `app.js:6420` (`admLoadAll`): добавить `try { await admLoadRequests(); } catch {}`.

## 4. [НЕДЕЙСТВИТЕЛЬНО — ОТМЕНЕНО ПАКЕТОМ 77-И] ИЗМЕНЕНИЕ UX ПАРОЛЯ (обязательный раздел)

> **ВЕСЬ РАЗДЕЛ ОТМЕНЕН ВЛАДЕЛЬЦЕМ (санкция, пакет 77-И).**
> Ниже — только архив. НЕ удалять показ пароля, НЕ сужать select без `password`,
> НЕ менять `app.js:6117`, `:6476`, `:6503`. Актуальное задание:
> `new_step\yaseek_instruction_77i.md`.

После перехода на `password_hash` просмотр существующего пароля **невозможен** — в БД только bcrypt-хеш,
из которого открытый пароль не восстанавливается. Поэтому:

- `app.js:6117` (показ `u.password` в списке под логином) — **УБРАТЬ** (`u.password` из API больше не приходит).
- `app.js:6476` (`$("#aumPass").value = u ? (u.password || "") : "";`) — для существующего пользователя поле
  пароля **ПУСТОЕ**, подпись `app.js:6477` меняется на «Новый пароль (пусто — не менять)».
- `app.js:6503` (`state.admPassShown`) — механизм «показать пароль существующего пользователя» удалить.
- **Новый UX:** «показать пароль ОДИН раз при создании/сбросе»:
  * при `POST /api/adm/users` (создание) сервер возвращает введённый пароль один раз — фронт показывает его
    в модалке/alet с пометкой «сохраните — больше не покажем»;
  * при `PUT` со сменой пароля / `set_user_password` — то же самое: показать один раз, в `state` не хранить.
- `index.html:620` подпись `id="aumPassLbl"` — «Пароль (обязательно)» для нового, «Новый пароль (пусто — не менять)»
  для существующего (динамически из `admOpenUserModal`).

## 5. Тесты Yaseek (`src\Yaseek.Tests\`, по образцу `SupabaseAdminTests.cs`)

- `DailyCode_MatchesBudcadAlphabet_AndLength` — `CodeForDate("20260101")`: длина 8, все символы из
  `0123456789DFGJLNQRSUVWZ` (константы совпадают с BUDcad).
- `RpcAsync_BuildsRpcPath` — путь `rpc/<fn>` строится (если вынести сборку пути).
- `AdmEndpoints_ApproveReject_RequireServiceKey` — без `SUPABASE_ADMIN_KEY` вызовы `approve_request`/
  `reject_request`/`set_user_password` не должны происходить (ожидается отказ 503 / `CanCallServiceRpc == false`).

## 6. ГРАНИЦЫ (чего НЕ делать)

- НЕ менять `CodeSalt`, `CodeAlphabet`, `DailyCode`, `CodeForDate`, `TzMinutes` (эталон кодов BUDcad);
- НЕ менять `Program.Ep.Auth.cs` (локальный вход Yaseek, `Users.Pass`);
- НЕ удалять `users.password` (фаза 2 отдельной санкцией);
- НЕ выдавать `service_role`-ключ в браузер и не писать его в `app.js`/`index.html`;
- НЕ применять `scripts\supabase_01_additive.sql` (это делает владелец), НЕ трогать физику/расчёты BUDcad.
