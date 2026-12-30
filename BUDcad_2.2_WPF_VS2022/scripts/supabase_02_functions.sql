-- =============================================================================
-- BUDcad 2.2 — ПАКЕТ 80-И, ФАЗА 2: функции списания входов.
-- Supabase / PostgreSQL. Применяется ОДИН раз целиком в SQL-редакторе Supabase
-- под ролью postgres (после scripts\supabase_01_additive.sql).
--
-- ЧТО ДЕЛАЕТСЯ:
--   1.1 Снимается устаревшая перегрузка approve_request(uuid, int) — это
--       функция (не таблица), её снятие разрешено пакетом.
--   1.2 Создаётся spend_login(int, text, text) под контракт клиента 002:
--       проверка пары логин/пароль (bcrypt через password_hash либо открытый
--       password, пока он не удалён фазой 2), атомарное списание входа
--       (UPDATE ... WHERE logins_left > 0 RETURNING) и запись в login_history.
--
-- ЧЕГО ЗДЕСЬ НЕТ (запрещено пакетом):
--   * ни одного удаления, очистки или закрытия прав на таблицы и политики;
--   * ни одного изменения таблиц и существующих функций, кроме п. 1.1;
--   * ни одного GRANT, кроме anon (и только если роль anon существует).
-- =============================================================================

-- =============================================================================
-- 1.1 Снятие устаревшей перегрузки approve_request(uuid, int)
-- =============================================================================
DROP FUNCTION IF EXISTS public.approve_request(uuid, int);

-- =============================================================================
-- 1.2 spend_login — атомарное списание входа
-- =============================================================================
CREATE OR REPLACE FUNCTION public.spend_login(
    p_app_id int, p_username text, p_password text)
RETURNS TABLE (ok boolean, user_id int, message text)
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = public, extensions, pg_temp
AS $$
DECLARE v_user public.users%ROWTYPE; v_left int; v_status text;
BEGIN
    SELECT * INTO v_user FROM public.users u
      WHERE u.app_id = p_app_id AND u.username = p_username LIMIT 1;
    IF NOT FOUND THEN
        INSERT INTO public.login_history (user_id, status) VALUES (NULL, 'Отказ: неверный логин/пароль');
        RETURN QUERY SELECT false, 0::int, 'не найдена пара логин/пароль'::text; RETURN;
    END IF;
    IF v_user.password_hash IS NOT NULL THEN
        IF v_user.password_hash <> crypt(coalesce(p_password,''), v_user.password_hash) THEN
            INSERT INTO public.login_history (user_id, status) VALUES (v_user.id, 'Отказ: неверный логин/пароль');
            RETURN QUERY SELECT false, 0::int, 'не найдена пара логин/пароль'::text; RETURN;
        END IF;
    ELSE
        IF v_user.password IS NULL OR v_user.password = '' OR v_user.password <> coalesce(p_password,'') THEN
            INSERT INTO public.login_history (user_id, status) VALUES (v_user.id, 'Отказ: неверный логин/пароль');
            RETURN QUERY SELECT false, 0::int, 'не найдена пара логин/пароль'::text; RETURN;
        END IF;
    END IF;
    UPDATE public.users u SET logins_left = u.logins_left - 1
      WHERE u.id = v_user.id AND u.logins_left > 0
    RETURNING u.logins_left INTO v_left;
    IF v_left IS NULL THEN
        INSERT INTO public.login_history (user_id, status) VALUES (v_user.id, 'Отказ: входы закончились');
        RETURN QUERY SELECT false, v_user.id, 'лимит входов исчерпан'::text; RETURN;
    END IF;
    v_status := CASE WHEN v_left = 0 THEN 'Использован последний вход' ELSE 'Успешный вход' END;
    INSERT INTO public.login_history (user_id, status) VALUES (v_user.id, v_status);
    RETURN QUERY SELECT true, v_user.id, 'вход выполнен'::text;
END; $$;

ALTER FUNCTION public.spend_login(int, text, text) OWNER TO postgres;
REVOKE EXECUTE ON FUNCTION public.spend_login(int, text, text) FROM PUBLIC;

DO $$ BEGIN IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname='anon') THEN
    GRANT EXECUTE ON FUNCTION public.spend_login(int, text, text) TO anon; END IF; END $$;
