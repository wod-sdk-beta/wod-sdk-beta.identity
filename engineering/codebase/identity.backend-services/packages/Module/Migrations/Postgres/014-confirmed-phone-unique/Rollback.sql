-- 014-confirmed-phone-unique rollback — drops the unique index on confirmed phone numbers (PostgreSQL). Dev and test
-- recovery only: two live accounts may hold the same confirmed number again; the numbers it unconfirmed stay unconfirmed.

DROP INDEX IF EXISTS {{schema}}.ux_identity_users_confirmed_phone_number;
