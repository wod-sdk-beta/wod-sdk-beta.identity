-- 017-telegram-updates — the ledger of the Telegram updates the instance's bot already handled (PostgreSQL).
--
-- TelegramUpdateDispatcher inserts one row per update id as the first statement of the unit that handles the update, so an update the
-- webhook or polling delivers twice is handled once; a handler that fails rolls the row back with the rest of its unit. The job
-- identity-retention-telegram-updates deletes rows past Identity:Retention:TelegramUpdateRetention (2 days by default) by handled_at.
--
-- IdentityDbContext maps it column for column; the Migrations test tier compares the two. {{schema}} is
-- Identity:Database:Schema (default identity).
--
-- Expand step only: one new table, no data change. Rules as in 001: no foreign keys, instants are timestamptz, lengths are the
-- model's; bot_user_name is as wide as identity_telegram_links.bot_user_name.
CREATE TABLE IF NOT EXISTS {{schema}}.identity_telegram_updates (
    bot_user_name varchar(64) NOT NULL,
    update_id     bigint      NOT NULL,
    handled_at    timestamptz NOT NULL,
    CONSTRAINT pk_identity_telegram_updates PRIMARY KEY (bot_user_name, update_id)
);

CREATE INDEX IF NOT EXISTS ix_identity_telegram_updates_handled_at
    ON {{schema}}.identity_telegram_updates (handled_at);
