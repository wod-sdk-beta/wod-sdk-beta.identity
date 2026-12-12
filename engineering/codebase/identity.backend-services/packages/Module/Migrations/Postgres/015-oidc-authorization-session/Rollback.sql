-- 015-oidc-authorization-session rollback — drops the session lookup index (PostgreSQL). Ending a session still works, by a scan
-- of every authorization of the person.

DROP INDEX IF EXISTS {{schema}}.ix_identity_oidc_authorizations_session;
