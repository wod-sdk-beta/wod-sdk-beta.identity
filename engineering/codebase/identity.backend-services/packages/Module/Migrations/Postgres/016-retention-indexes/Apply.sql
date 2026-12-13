-- @no-transaction
-- lint-allow: expand-only the DROP INDEX removes only an invalid index of this file's own name, which the CREATE below builds again
-- 016-retention-indexes — the expiry and revocation lookups of the retention jobs (PostgreSQL): the jobs identity-retention-refresh-tokens
-- and identity-retention-sessions delete rows by `expires_at` (and, for sessions, `revoked_at`) in batches ordered by id; without an index
-- each batch read the whole table. The other tables the retention jobs sweep (identity_otp_codes, identity_sign_up_requests,
-- identity_device_confirmations, identity_telegram_link_requests, identity_sign_in_log, identity_telegram_messages) are indexed by
-- 004, 007, 011 and their own files already.
--
-- IdentityDbContext maps each index column for column; the Migrations test tier compares the two. {{schema}} is
-- Identity:Database:Schema (default identity).
--
-- Expand step only: three new indexes, no data change. Rules as in 001. Each statement runs on its own, outside a transaction
-- (`@no-transaction`), as CREATE INDEX CONCURRENTLY requires. An interrupted build leaves an INVALID index of the same name that
-- CREATE INDEX IF NOT EXISTS would keep, so the file first drops any same-name index of these three that is invalid and builds it
-- again; a valid one is kept.
DO $$
DECLARE
    broken text;
BEGIN
    FOR broken IN
        SELECT name FROM unnest(ARRAY[
            'ix_identity_refresh_tokens_expires_at',
            'ix_identity_sessions_expires_at',
            'ix_identity_sessions_revoked_at']) AS name
    LOOP
        IF EXISTS (
            SELECT 1 FROM pg_index AS i
            WHERE i.indexrelid = to_regclass('{{schema}}.' || broken) AND NOT i.indisvalid) THEN
            EXECUTE format('DROP INDEX {{schema}}.%I', broken);
        END IF;
    END LOOP;
END
$$;

CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_identity_refresh_tokens_expires_at
    ON {{schema}}.identity_refresh_tokens (expires_at);

CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_identity_sessions_expires_at
    ON {{schema}}.identity_sessions (expires_at);

CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_identity_sessions_revoked_at
    ON {{schema}}.identity_sessions (revoked_at);
