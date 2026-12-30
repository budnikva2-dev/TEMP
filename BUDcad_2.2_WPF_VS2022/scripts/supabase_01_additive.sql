-- =============================================================================
-- BUDcad 2.2 — ПАКЕТ 75-И, ФАЗА 1 (БЕЗОПАСНАЯ): аддитивная миграция активации.
-- Supabase / PostgreSQL. Файл ИДЕМПОТЕНТНЫЙ: повторный запуск безопасен.
--
-- ЧТО ДЕЛАЕТСЯ (только добавление):
--   1.1 pgcrypto; в users колонка password_hash (bcrypt), заполнение из
--       открытого password. Открытый пароль ПОКА НЕ УДАЛЯЕТСЯ (фаза 2).
--   1.2 Таблица login_requests + RLS (без политик) + индекс под лимит запросов.
--   1.3 Функции SECURITY DEFINER (владелец postgres, search_path фиксирован):
--       request_login, poll_request, redeem_code, verify_login, log_code_login,
--       approve_request, reject_request.
--   1.4 Права: REVOKE EXECUTE ... FROM PUBLIC; клиентские функции → anon;
--       approve/reject → только service_role. Таблицы НЕ открываются.
--
-- ЧЕГО ЗДЕСЬ НЕТ (запрещено пакетом):
--   * ни одного DROP POLICY / REVOKE на таблицы (закрытие доступа — фаза 2);
--   * ни одного изменения существующих функций (prune_activity и т.п.);
--   * ни одного изменения OfflineGuard / локальной лицензии / кодов.
--
-- ХРАНЕНИЕ ОТКРЫТОГО ПАРОЛЯ (ПАКЕТ 77-И, БЛОК 1.3):
--   users.password хранится ОТКРЫТЫМ ТЕКСТОМ ПО САНКЦИИ ВЛАДЕЛЬЦА — пароль
--   ПОКАЗЫВАЕТСЯ владельцу в панели Yaseek (панель papa-only, вызов идёт
--   серверным ключом Yaseek). Защита — закрытие anon на фазе 2 (доступ к users
--   только серверным ключом). ОСТАТОЧНЫЙ РИСК: бэкап БД и сервисный ключ
--   открывают доступ к открытым паролям; это принятое владельцем решение.
--
-- ПОРЯДОК ПРИМЕНЕНИЯ: один раз целиком в SQL-редакторе Supabase под ролью
-- postgres. Клиент до применения работает по-старому (аддитивность).
--
-- ПРИМЕЧАНИЕ по search_path: в Supabase pgcrypto обычно живёт в схеме
-- `extensions`, поэтому у функций указан `public, extensions, pg_temp`
-- (иначе crypt/gen_salt/digest/gen_random_bytes не разрешаются).
-- =============================================================================

-- =============================================================================
-- 1.1 pgcrypto + users.password_hash
-- =============================================================================
CREATE EXTENSION IF NOT EXISTS pgcrypto;

ALTER TABLE public.users ADD COLUMN IF NOT EXISTS password_hash text;

-- Заполнение bcrypt-хеша из открытого пароля (идемпотентно: только NULL-строки).
-- Схема расширения определяется динамически, чтобы работать и в Supabase
-- (`extensions`), и в обычном PostgreSQL (`public`).
DO $$
DECLARE
    v_schema text;
BEGIN
    SELECT n.nspname INTO v_schema
    FROM pg_extension e
    JOIN pg_namespace n ON n.oid = e.extnamespace
    WHERE e.extname = 'pgcrypto';

    IF v_schema IS NULL THEN
        RAISE NOTICE 'pgcrypto не установлено — заполнение password_hash пропущено';
        RETURN;
    END IF;

    EXECUTE format(
        'UPDATE public.users SET password_hash = %I.crypt(password, %I.gen_salt(''bf'', 10)) ' ||
        'WHERE password_hash IS NULL AND password IS NOT NULL AND password <> ''''',
        v_schema, v_schema);
END $$;

-- =============================================================================
-- 1.2 Таблица login_requests (одноразовый вход) + RLS без политик + индекс
-- =============================================================================
CREATE TABLE IF NOT EXISTS public.login_requests (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    app_id              int,
    username            text,
    machine_id          text,
    request_secret_hash text,          -- sha256(hex) от секрета запроса; сам секрет в БД не хранится
    status              text NOT NULL DEFAULT 'pending'
                        CHECK (status IN ('pending', 'approved', 'rejected', 'used', 'expired')),
    code_hash           text,          -- bcrypt-хеш одноразового кода; открытый код в БД не хранится
    logins_grant        int  NOT NULL DEFAULT 1,
    created_at          timestamptz NOT NULL DEFAULT now(),
    expires_at          timestamptz,
    approved_at         timestamptz,
    used_at             timestamptz
);

-- Доступ только через SECURITY DEFINER функции: RLS включён, ПОЛИТИК ДЛЯ anon НЕТ.
ALTER TABLE public.login_requests ENABLE ROW LEVEL SECURITY;

-- Индекс под лимит запросов «не более 3 с machine_id за час».
CREATE INDEX IF NOT EXISTS login_requests_machine_created_idx
    ON public.login_requests (machine_id, created_at DESC);

-- =============================================================================
-- 1.2а Таблица login_grants (ПАКЕТ 76-И, БЛОК 3.1, вариант А): ВРЕМЕННАЯ выдача —
-- отдельная сущность со сроком и числом использований, привязанная к пользователю
-- приложения (по умолчанию 001 BUDCAD). Постоянный users.logins_left при временном
-- входе НЕ уменьшается — его расходуется только эта таблица.
-- =============================================================================
CREATE TABLE IF NOT EXISTS public.login_grants (
    id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id       int  NOT NULL,
    app_id        int,
    logins_total  int  NOT NULL DEFAULT 1,
    logins_left   int  NOT NULL DEFAULT 1,
    request_id    uuid,
    created_at    timestamptz NOT NULL DEFAULT now(),
    expires_at    timestamptz NOT NULL,
    used_at       timestamptz
);

-- Доступ только через SECURITY DEFINER функции: RLS включён, ПОЛИТИК ДЛЯ anon НЕТ.
ALTER TABLE public.login_grants ENABLE ROW LEVEL SECURITY;

-- Поиск активной выдачи пользователя (расход в redeem_code).
CREATE INDEX IF NOT EXISTS login_grants_user_left_idx
    ON public.login_grants (user_id, expires_at);

-- =============================================================================
-- 1.3 Функции (все: SECURITY DEFINER, search_path фиксирован, владелец postgres)
-- =============================================================================

-- -----------------------------------------------------------------------------
-- request_login: клиент просит одноразовый вход. Возвращает (request_id, secret).
-- Секрет — 32 случайных байта (hex). В БД хранится только его sha256-хеш.
-- Лимит: не более 3 запросов с одного machine_id за час (отказ — исключение BC429).
-- Срок жизни запроса: 30 минут.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.request_login(
    p_app_code   text,
    p_username   text,
    p_machine_id text)
RETURNS TABLE (request_id uuid, request_secret text)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
DECLARE
    v_app_id int;
    v_count  int;
    v_id     uuid := gen_random_uuid();
    v_secret text;
BEGIN
    IF p_username IS NULL OR btrim(p_username) = ''
       OR p_machine_id IS NULL OR btrim(p_machine_id) = '' THEN
        RAISE EXCEPTION 'bad_arguments' USING ERRCODE = 'BC400';
    END IF;

    SELECT a.id INTO v_app_id FROM public.apps a WHERE a.app_code = p_app_code LIMIT 1;
    IF v_app_id IS NULL THEN
        RAISE EXCEPTION 'app_not_found' USING ERRCODE = 'BC404';
    END IF;

    -- Лимит запросов с машины за скользящий час (все статусы, включая отклонённые).
    SELECT count(*) INTO v_count
    FROM public.login_requests r
    WHERE r.machine_id = p_machine_id
      AND r.created_at > now() - interval '1 hour';
    IF v_count >= 3 THEN
        RAISE EXCEPTION 'rate_limit_exceeded' USING ERRCODE = 'BC429';
    END IF;

    v_secret := encode(gen_random_bytes(32), 'hex');

    INSERT INTO public.login_requests
        (id, app_id, username, machine_id, request_secret_hash, status, logins_grant, created_at, expires_at)
    VALUES
        (v_id, v_app_id, btrim(p_username), p_machine_id,
         encode(digest(v_secret, 'sha256'), 'hex'),
         'pending', 1, now(), now() + interval '30 minutes');

    RETURN QUERY SELECT v_id, v_secret;
END;
$$;

-- -----------------------------------------------------------------------------
-- poll_request: опрос статуса запроса. Хеш/код НЕ ОТДАЮТСЯ никогда.
-- Просроченный pending переводится в expired здесь же.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.poll_request(
    p_request_id uuid,
    p_secret     text)
RETURNS TABLE (status text, expires_at timestamptz)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
BEGIN
    UPDATE public.login_requests r
       SET status = 'expired'
     WHERE r.id = p_request_id
       AND r.status = 'pending'
       AND r.expires_at IS NOT NULL
       AND r.expires_at <= now();

    RETURN QUERY
    SELECT r.status, r.expires_at
    FROM public.login_requests r
    WHERE r.id = p_request_id
      AND r.request_secret_hash = encode(digest(coalesce(p_secret, ''), 'sha256'), 'hex');

    IF NOT FOUND THEN
        RAISE EXCEPTION 'not_found' USING ERRCODE = 'BC404';
    END IF;
END;
$$;

-- -----------------------------------------------------------------------------
-- redeem_code: ввод одноразового кода. Атомарно: проверка секрета/срока/хеша кода,
-- пометка used, списание 1 входа ИЗ ВРЕМЕННОЙ ВЫДАЧИ (login_grants),
-- запись login_history. Повторный ввод того же кода невозможен (статус used).
-- ПАКЕТ 76-И (БЛОК 3.1, вариант А): постоянный users.logins_left НЕ уменьшается.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.redeem_code(
    p_request_id uuid,
    p_secret     text,
    p_code       text)
RETURNS TABLE (ok boolean, user_id int, logins_left int)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
DECLARE
    v_row     public.login_requests%ROWTYPE;
    v_user_id int;
    v_left    int;
    v_status  text;
BEGIN
    SELECT * INTO v_row
    FROM public.login_requests r
    WHERE r.id = p_request_id
      AND r.request_secret_hash = encode(digest(coalesce(p_secret, ''), 'sha256'), 'hex')
    FOR UPDATE;

    IF NOT FOUND THEN
        RETURN QUERY SELECT false, NULL::int, NULL::int; RETURN;
    END IF;

    IF v_row.status <> 'approved' THEN
        RETURN QUERY SELECT false, NULL::int, NULL::int; RETURN;
    END IF;

    IF v_row.expires_at IS NULL OR v_row.expires_at <= now() THEN
        UPDATE public.login_requests r SET status = 'expired' WHERE r.id = p_request_id;
        RETURN QUERY SELECT false, NULL::int, NULL::int; RETURN;
    END IF;

    IF v_row.code_hash IS NULL OR v_row.code_hash <> crypt(coalesce(p_code, ''), v_row.code_hash) THEN
        RETURN QUERY SELECT false, NULL::int, NULL::int; RETURN;
    END IF;

    SELECT u.id INTO v_user_id
    FROM public.users u
    WHERE u.app_id = v_row.app_id AND u.username = v_row.username
    LIMIT 1;
    IF v_user_id IS NULL THEN
        RETURN QUERY SELECT false, NULL::int, NULL::int; RETURN;
    END IF;

    -- ПАКЕТ 76-И (БЛОК 3.1, вариант А): списывается ВРЕМЕННАЯ выдача (login_grants),
    -- постоянный users.logins_left НЕ уменьшается. Берём самую раннюю активную выдачу.
    UPDATE public.login_grants g
       SET logins_left = g.logins_left - 1,
           used_at = now()
     WHERE g.id = (
            SELECT g2.id
            FROM public.login_grants g2
            WHERE g2.user_id = v_user_id
              AND g2.logins_left > 0
              AND g2.expires_at > now()
            ORDER BY g2.expires_at, g2.created_at
            LIMIT 1
            FOR UPDATE)
    RETURNING g.logins_left INTO v_left;
    IF v_left IS NULL THEN
        RETURN QUERY SELECT false, v_user_id, 0; RETURN;
    END IF;

    UPDATE public.login_requests r
       SET status = 'used', used_at = now()
     WHERE r.id = p_request_id;
    -- сюда попадаем под блокировкой FOR UPDATE, статус гарантированно 'approved'

    v_status := CASE WHEN v_left = 0 THEN 'Использован последний вход' ELSE 'Успешный вход' END;
    INSERT INTO public.login_history (user_id, status) VALUES (v_user_id, v_status);

    RETURN QUERY SELECT true, v_user_id, v_left;
END;
$$;

-- -----------------------------------------------------------------------------
-- verify_login: вход по логину/паролю. Приложение (apps) ищется ВНУТРИ функции,
-- пароль приходит только в теле запроса. Проверка по password_hash (bcrypt);
-- пока хеш NULL — временно сравнивается открытый password (переход на фазу 2).
-- Списание входа атомарное (logins_left > 0), затем запись login_history.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.verify_login(
    p_app_code text,
    p_username text,
    p_password text)
RETURNS TABLE (ok boolean, user_id int, logins_left int, reason text)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
DECLARE
    v_app_id int;
    v_user   public.users%ROWTYPE;
    v_left   int;
    v_status text;
BEGIN
    SELECT a.id INTO v_app_id FROM public.apps a WHERE a.app_code = p_app_code LIMIT 1;
    IF v_app_id IS NULL THEN
        RETURN QUERY SELECT false, NULL::int, NULL::int, 'app_not_found'; RETURN;
    END IF;

    SELECT * INTO v_user
    FROM public.users u
    WHERE u.app_id = v_app_id AND u.username = p_username
    LIMIT 1;
    IF NOT FOUND THEN
        RETURN QUERY SELECT false, NULL::int, NULL::int, 'no_user'; RETURN;
    END IF;

    IF v_user.password_hash IS NOT NULL THEN
        -- основной путь: bcrypt
        IF v_user.password_hash <> crypt(coalesce(p_password, ''), v_user.password_hash) THEN
            RETURN QUERY SELECT false, v_user.id, NULL::int, 'bad_password'; RETURN;
        END IF;
    ELSE
        -- переходный путь: открытый пароль (фаза 2 его удалит)
        IF v_user.password IS NULL OR v_user.password = ''
           OR v_user.password <> coalesce(p_password, '') THEN
            RETURN QUERY SELECT false, v_user.id, NULL::int, 'bad_password'; RETURN;
        END IF;
    END IF;

    UPDATE public.users u
       SET logins_left = u.logins_left - 1
     WHERE u.id = v_user.id
       AND u.logins_left > 0
    RETURNING u.logins_left INTO v_left;
    IF v_left IS NULL THEN
        RETURN QUERY SELECT false, v_user.id, 0, 'no_logins'; RETURN;
    END IF;

    v_status := CASE WHEN v_left = 0 THEN 'Использован последний вход' ELSE 'Успешный вход' END;
    INSERT INTO public.login_history (user_id, status) VALUES (v_user.id, v_status);

    RETURN QUERY SELECT true, v_user.id, v_left, 'ok';
END;
$$;

-- -----------------------------------------------------------------------------
-- log_code_login: фиксация входа по мастер-/дневному коду (user_id = null).
-- Заменяет прямой POST клиента в login_history (колонки те же: user_id, status).
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.log_code_login(
    p_app_code text,
    p_kind     text)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
BEGIN
    PERFORM 1 FROM public.apps a WHERE a.app_code = p_app_code LIMIT 1;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'app_not_found' USING ERRCODE = 'BC404';
    END IF;

    INSERT INTO public.login_history (user_id, status)
    VALUES (NULL, coalesce(nullif(btrim(coalesce(p_kind, '')), ''), 'вход по коду'));
END;
$$;

-- -----------------------------------------------------------------------------
-- resolve_app: id приложения по app_code (клиентский трекер активности).
-- ПАКЕТ 76-И (БЛОК 2.1): клиент больше НЕ читает таблицу apps — только эта функция.
-- Неизвестный код → NULL (без исключения).
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.resolve_app(p_app_code text)
RETURNS int
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
    SELECT a.id FROM public.apps a WHERE a.app_code = p_app_code LIMIT 1;
$$;

-- -----------------------------------------------------------------------------
-- approve_request: ТОЛЬКО service_role (Yaseek). Генерирует одноразовый код
-- (8 символов из алфавита дневного кода BUDcad), пишет только его bcrypt-хеш,
-- срок 10 минут, возвращает ОТКРЫТЫЙ код ОДИН РАЗ (показать в Yaseek).
-- D3 / БЛОК 3.1–3.2: создаёт пользователя со СЛУЧАЙНЫМ паролем (хеш, пароль никому
-- не известен) и ВРЕМЕННУЮ выдачу в login_grants на p_logins_grant входов;
-- постоянный users.logins_left НЕ меняется.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.approve_request(
    p_request_id  uuid,
    p_logins_grant int DEFAULT 1,
    p_days int DEFAULT 7) -- ПАКЕТ 79-И, блок 3.2: срок выдачи — параметр (санкция владельца: 7 дней, не 30)
RETURNS TABLE (ok boolean, code text, expires_at timestamptz, user_id int, logins_left int)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
DECLARE
    v_role   text;
    v_row    public.login_requests%ROWTYPE;
    v_code   text := '';
    v_grant  int  := greatest(coalesce(p_logins_grant, 1), 1);
    v_user_id int;
    v_left   int;
    v_exp    timestamptz := now() + interval '10 minutes';
    v_grant_exp timestamptz := now() + (greatest(coalesce(p_days, 7), 1) * interval '1 day'); -- ПАКЕТ 79-И, блок 3.2: срок временной выдачи — параметр p_days (дефолт 7 дней, санкция владельца)
    v_grant_id uuid;
    i        int;
    v_byte   int;
    v_pwd    text;
BEGIN
    -- Защита в дополнение к грантам: вызов разрешён только service_role.
    v_role := NULLIF(current_setting('request.jwt.claim.role', true), '');
    IF v_role IS NULL THEN
        v_role := coalesce(
            (NULLIF(current_setting('request.jwt.claims', true), '')::jsonb ->> 'role'), '');
    END IF;
    IF v_role <> 'service_role' THEN
        RAISE EXCEPTION 'forbidden' USING ERRCODE = 'BC403';
    END IF;

    SELECT * INTO v_row
    FROM public.login_requests r
    WHERE r.id = p_request_id
    FOR UPDATE;
    IF NOT FOUND THEN
        RETURN QUERY SELECT false, NULL::text, NULL::timestamptz, NULL::int, NULL::int; RETURN;
    END IF;

    IF v_row.status <> 'pending'
       OR (v_row.expires_at IS NOT NULL AND v_row.expires_at <= now()) THEN
        RETURN QUERY SELECT false, NULL::text, NULL::timestamptz, NULL::int, NULL::int; RETURN;
    END IF;

    -- Код: 8 символов из алфавита дневного кода BUDcad ("0123456789DFGJLNQRSUVWZ").
    -- Небольшой перекос modulo компенсируется одноразовостью и TTL 10 минут.
    FOR i IN 1..8 LOOP
        v_byte := get_byte(gen_random_bytes(1), 0);
        v_code := v_code || substr('0123456789DFGJLNQRSUVWZ', 1 + (v_byte % 23), 1);
    END LOOP;

    -- D3 / БЛОК 3.2: пользователь создаётся со СЛУЧАЙНЫМ паролем.
    -- ПАКЕТ 77-И (БЛОК 1.1): открытый пароль пишется в users.password — по санкции
    -- владельца он ПОКАЗЫВАЕТСЯ в панели Yaseek; вторая колонка — bcrypt-хеш
    -- password_hash. NULL больше не используется. Из самой функции открытый пароль
    -- по-прежнему НЕ возвращается (наружу отдаётся только одноразовый код).
    SELECT u.id INTO v_user_id
    FROM public.users u
    WHERE u.app_id = v_row.app_id AND u.username = v_row.username
    LIMIT 1;

    IF v_user_id IS NULL THEN
        v_pwd := encode(gen_random_bytes(24), 'hex');
        INSERT INTO public.users (app_id, username, password, password_hash, logins_left)
        VALUES (v_row.app_id, v_row.username, v_pwd, crypt(v_pwd, gen_salt('bf', 10)), 0)
        RETURNING id INTO v_user_id;
    END IF;

    -- БЛОК 3.1 (вариант А): временная выдача — отдельная сущность; постоянный
    -- users.logins_left НЕ меняется (ни при создании, ни при пополнении).
    INSERT INTO public.login_grants
        (user_id, app_id, logins_total, logins_left, request_id, created_at, expires_at)
    VALUES
        (v_user_id, v_row.app_id, v_grant, v_grant, p_request_id, now(), v_grant_exp)
    RETURNING id INTO v_grant_id;
    v_left := v_grant;

    UPDATE public.login_requests r
       SET status       = 'approved',
           approved_at  = now(),
           expires_at   = v_exp,
           code_hash    = crypt(v_code, gen_salt('bf', 10)),
           logins_grant = v_grant
     WHERE r.id = p_request_id;

    RETURN QUERY SELECT true, v_code, v_exp, v_user_id, v_left;
END;
$$;

-- -----------------------------------------------------------------------------
-- reject_request: ТОЛЬКО service_role. Отклоняет только pending-запрос.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.reject_request(
    p_request_id uuid)
RETURNS boolean
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
DECLARE
    v_role text;
    v_rows int;
BEGIN
    v_role := NULLIF(current_setting('request.jwt.claim.role', true), '');
    IF v_role IS NULL THEN
        v_role := coalesce(
            (NULLIF(current_setting('request.jwt.claims', true), '')::jsonb ->> 'role'), '');
    END IF;
    IF v_role <> 'service_role' THEN
        RAISE EXCEPTION 'forbidden' USING ERRCODE = 'BC403';
    END IF;

    UPDATE public.login_requests r
       SET status = 'rejected'
     WHERE r.id = p_request_id
       AND r.status = 'pending';
    GET DIAGNOSTICS v_rows = ROW_COUNT;

    RETURN v_rows > 0;
END;
$$;

-- -----------------------------------------------------------------------------
-- set_user_password (ПАКЕТ 76-И, БЛОК 3.3): создание/смена пароля из Yaseek.
-- Пншет и открытый password (до фазы 2), и bcrypt-хеш password_hash ОДНОЙ функцией.
-- ТОЛЬКО service_role: вызывает Yaseek серверным ключом, клиент — никогда.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.set_user_password(
    p_user_id  int,
    p_password text)
RETURNS boolean
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
DECLARE
    v_role text;
    v_rows int;
BEGIN
    v_role := NULLIF(current_setting('request.jwt.claim.role', true), '');
    IF v_role IS NULL THEN
        v_role := coalesce(
            (NULLIF(current_setting('request.jwt.claims', true), '')::jsonb ->> 'role'), '');
    END IF;
    IF v_role <> 'service_role' THEN
        RAISE EXCEPTION 'forbidden' USING ERRCODE = 'BC403';
    END IF;

    IF p_user_id IS NULL OR p_password IS NULL
       OR length(p_password) = 0 OR length(p_password) > 100 THEN
        RAISE EXCEPTION 'bad_arguments' USING ERRCODE = 'BC400';
    END IF;

    UPDATE public.users u
       SET password      = p_password,
           password_hash = crypt(p_password, gen_salt('bf', 10))
     WHERE u.id = p_user_id;
    GET DIAGNOSTICS v_rows = ROW_COUNT;

    RETURN v_rows > 0;
END;
$$;

-- Владелец функций — postgres (как требует фаза 1). Ошибка смены владельца
-- не валит миграцию: она лишь фиксируется в NOTICE.
DO $$
DECLARE
    r record;
BEGIN
    FOR r IN
        SELECT p.oid::regprocedure AS sig
        FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = 'public'
          AND p.proname IN ('request_login', 'poll_request', 'redeem_code',
                            'verify_login', 'log_code_login',
                            'approve_request', 'reject_request', 'resolve_app',
                            'set_user_password')
    LOOP
        BEGIN
            EXECUTE format('ALTER FUNCTION %s OWNER TO postgres', r.sig);
        EXCEPTION WHEN OTHERS THEN
            RAISE NOTICE 'владелец не изменён для %: %', r.sig, SQLERRM;
        END;
    END LOOP;
END $$;

-- =============================================================================
-- 1.4 Права. ВАЖНО: ни один REVOKE НЕ относится к таблицам — только к функциям.
--     Таблицы (users/login_history/apps/login_requests) НЕ открываются и не
--     закрываются в этой фазе.
-- =============================================================================

-- По умолчанию PostgreSQL даёт EXECUTE роли PUBLIC — снимаем для всех функций.
REVOKE EXECUTE ON FUNCTION public.request_login(text, text, text)   FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION public.poll_request(uuid, text)         FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION public.redeem_code(uuid, text, text)    FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION public.verify_login(text, text, text)   FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION public.log_code_login(text, text)       FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION public.approve_request(uuid, int, int) FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION public.reject_request(uuid)             FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION public.resolve_app(text)                FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION public.set_user_password(int, text)     FROM PUBLIC;

-- Клиентские функции — роли anon (клиент ходит с publishable-ключом).
-- approve/reject — только service_role, роли anon НЕ выдаются.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'anon') THEN
        GRANT EXECUTE ON FUNCTION public.request_login(text, text, text) TO anon;
        GRANT EXECUTE ON FUNCTION public.poll_request(uuid, text)       TO anon;
        GRANT EXECUTE ON FUNCTION public.redeem_code(uuid, text, text)   TO anon;
        GRANT EXECUTE ON FUNCTION public.verify_login(text, text, text)  TO anon;
        GRANT EXECUTE ON FUNCTION public.log_code_login(text, text)      TO anon;
        GRANT EXECUTE ON FUNCTION public.resolve_app(text)               TO anon;
    ELSE
        RAISE NOTICE 'роль anon отсутствует — гранты клиентских функций пропущены';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'service_role') THEN
        GRANT EXECUTE ON FUNCTION public.approve_request(uuid, int, int) TO service_role;
        GRANT EXECUTE ON FUNCTION public.reject_request(uuid)       TO service_role;
        GRANT EXECUTE ON FUNCTION public.set_user_password(int, text) TO service_role;
    ELSE
        RAISE NOTICE 'роль service_role отсутствует — гранты approve/reject пропущены';
    END IF;

    -- Подстраховка: даже если anon получит грант по умолчанию — отзываем.
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'anon') THEN
        REVOKE EXECUTE ON FUNCTION public.approve_request(uuid, int, int) FROM anon;
        REVOKE EXECUTE ON FUNCTION public.reject_request(uuid)       FROM anon;
        REVOKE EXECUTE ON FUNCTION public.set_user_password(int, text) FROM anon;
    END IF;
END $$;

-- =============================================================================
-- КОНЕЦ ФАЗЫ 1. Открытые пароли в users.password остаются до фазы 2.
-- Фаза 2 (отдельная санкция): закрытие anon SELECT (по факту БЛОКА 0 клиент
-- НЕ читает activity_minutes — только POST), удаление users.password,
-- перевод Yaseek на password_hash.
-- =============================================================================
