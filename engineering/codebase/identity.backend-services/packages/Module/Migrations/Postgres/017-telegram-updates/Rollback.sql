-- 017-telegram-updates rollback — drops the ledger of handled Telegram updates (PostgreSQL). The bot then handles an update twice when
-- Telegram delivers it twice, as it did before the ledger.

DROP TABLE IF EXISTS {{schema}}.identity_telegram_updates;
