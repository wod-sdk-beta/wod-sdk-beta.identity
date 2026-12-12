-- @no-transaction
-- lint-allow: expand-only the DROP INDEX removes only an invalid index of this file's own name, which the CREATE below builds again
-- 015-oidc-authorization-session — find an OIDC authorization by the sign-in session it names (PostgreSQL): every grant hangs off
-- the session's `sid`, kept in the authorization's JSON `properties`, and ending a session looks its grants up by it. Without an
-- index that lookup read every authorization the person ever had.
--
-- The index is on an expression, so IdentityDbContext does not map it and the Migrations test tier reads it apart from the model
-- (OidcSessionIndexSchemaTests). OidcSessionRevocationHandler's query spells the same expression. {{schema}} is
-- Identity:Database:Schema (default identity).
--
-- A `properties` value that is not valid JSON stops the migration: the index expression casts every row, so one such row would fail the
-- build part-way. OpenIddict writes JSON (or NULL) and cannot read any other value, so such a row is damage, not data: the first
-- statement counts them and raises an error naming the count before any index work, and nothing changes. Repair or delete the rows
-- (`DELETE FROM {{schema}}.identity_oidc_authorizations WHERE properties IS NOT NULL AND NOT pg_input_is_valid(properties, 'jsonb')`), then run the migration again. NULL and
-- JSON without a `sid` are fine: they index as NULL (OidcSessionIndexSchemaTests covers all three).
--
-- Expand step only: one new index, no data change. Rules as in 001. Each statement runs on its own, outside a transaction
-- (`@no-transaction`), as CREATE INDEX CONCURRENTLY requires. An interrupted build leaves an INVALID index of the same name that
-- CREATE INDEX IF NOT EXISTS would keep, so the file first drops a same-name index that is invalid and builds it again; a valid
-- one is kept.
DO $$
DECLARE
    broken bigint;
BEGIN
    SELECT count(*) INTO broken FROM {{schema}}.identity_oidc_authorizations
    WHERE properties IS NOT NULL AND NOT pg_input_is_valid(properties, 'jsonb');
    IF broken > 0 THEN
        RAISE EXCEPTION '015-oidc-authorization-session: % authorization row(s) hold a properties value that is not valid JSON; repair or delete them with: DELETE FROM {{schema}}.identity_oidc_authorizations WHERE properties IS NOT NULL AND NOT pg_input_is_valid(properties, ''jsonb''); then run the migration again', broken;
    END IF;
END
$$;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_index AS i
        WHERE i.indexrelid = to_regclass('{{schema}}.ix_identity_oidc_authorizations_session') AND NOT i.indisvalid) THEN
        DROP INDEX {{schema}}.ix_identity_oidc_authorizations_session;
    END IF;
END
$$;

CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_identity_oidc_authorizations_session
    ON {{schema}}.identity_oidc_authorizations (((properties::jsonb) ->> 'sid'));
