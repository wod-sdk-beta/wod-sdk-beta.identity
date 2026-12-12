-- @no-transaction
-- lint-allow: expand-only the DROP INDEX removes only an invalid index of this file's own name, which the CREATE below builds again
-- 014-confirmed-phone-unique — one live account per confirmed phone number (PostgreSQL): phone sign-in, the trusted
-- contacts' lookups and the Telegram link all find an account by its confirmed number, so two holders made them pick one
-- by chance.
--
-- IdentityDbContext maps it column for column; the Migrations test tier compares the two. {{schema}} is
-- Identity:Database:Schema (default identity).
--
-- Expand step only: one new unique index. Rules as in 001: no foreign keys, instants are timestamptz. A database that
-- already holds the same number confirmed on several live accounts keeps the oldest holder (the smallest id) confirmed and
-- marks the others unconfirmed, so the index can be built; those people confirm the number again if it is theirs.
--
-- Each statement runs on its own, outside a transaction (`@no-transaction`), as CREATE INDEX CONCURRENTLY requires. An
-- interrupted build leaves an INVALID index of the same name that CREATE INDEX IF NOT EXISTS would keep and the runner
-- would then journal as applied, so the file first drops a same-name index that is invalid and builds it again; a valid
-- one is kept. The DROP is not CONCURRENTLY (a DO block runs in a transaction); it takes its lock under the runner's lock
-- timeout and only on that recovery path.
UPDATE {{schema}}.identity_users AS u
SET is_phone_number_confirmed = false
WHERE u.is_phone_number_confirmed
  AND u.deleted_at IS NULL
  AND u.phone_number IS NOT NULL
  AND EXISTS (
      SELECT 1 FROM {{schema}}.identity_users AS other
      WHERE other.phone_number = u.phone_number
        AND other.is_phone_number_confirmed
        AND other.deleted_at IS NULL
        AND other.id < u.id);

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_index AS i
        WHERE i.indexrelid = to_regclass('{{schema}}.ux_identity_users_confirmed_phone_number') AND NOT i.indisvalid) THEN
        DROP INDEX {{schema}}.ux_identity_users_confirmed_phone_number;
    END IF;
END
$$;

CREATE UNIQUE INDEX CONCURRENTLY IF NOT EXISTS ux_identity_users_confirmed_phone_number
    ON {{schema}}.identity_users (phone_number) WHERE is_phone_number_confirmed AND (deleted_at IS NULL);
