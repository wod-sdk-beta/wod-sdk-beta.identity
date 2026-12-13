-- 016-retention-indexes rollback — drops the three retention indexes (PostgreSQL). The retention jobs still run, by a scan of
-- identity_refresh_tokens and identity_sessions for each batch.

DROP INDEX IF EXISTS {{schema}}.ix_identity_refresh_tokens_expires_at;
DROP INDEX IF EXISTS {{schema}}.ix_identity_sessions_expires_at;
DROP INDEX IF EXISTS {{schema}}.ix_identity_sessions_revoked_at;
