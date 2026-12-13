# Retention

Identity keeps every row that only grows for a window, then a periodic job deletes it (ID1-16). The jobs run on the be SDK's `AddPeriodicJob`;
`AddUserAccounts` registers the six `identity-retention-*` jobs through `AddIdentityRetention()`, `AddSignInLog` adds the sign-in log's and `AddTelegramLinks` the
Telegram sweep. Every table exists in every instance (one migration set), so the jobs need no slice check. Safe to call twice: a marker singleton keeps a second call from
registering a job again.

| Job | Table | Deletes rows where | Index |
|---|---|---|---|
| `identity-retention-refresh-tokens` | `identity_refresh_tokens` | `expires_at < now - RefreshTokenGrace` (1 day) | `ix_identity_refresh_tokens_expires_at` (016) |
| `identity-retention-otp-codes` | `identity_otp_codes` | `expires_at <` now minus an hour, or `Otp:SubjectFailureWindow` when longer, so the failure budget still counts the code; runs at most every 15 minutes | `ix_identity_otp_codes_expires_at` (004) |
| `identity-retention-sessions` | `identity_sessions` | `revoked_at` or `expires_at < now - EndedSessionRetention` (30 days) | `ix_identity_sessions_expires_at`, `ix_identity_sessions_revoked_at` (016) |
| `identity-retention-device-confirmations` | `identity_device_confirmations` | `expires_at < now - DeviceConfirmationRetention` (1 day) | `ix_identity_device_confirmations_expires_at` (011) |
| `identity-retention-sign-up-requests` | `identity_sign_up_requests` | `expires_at < now - SignUpRequestRetention` (7 days) | `ix_identity_sign_up_requests_expires_at` (007) |
| `identity-retention-telegram-link-requests` | `identity_telegram_link_requests` | `expires_at < now - TelegramLinkRequestRetention` (1 day) | `ix_identity_telegram_link_requests_expires_at` (004) |
| `identity-retention-telegram-updates` | `identity_telegram_updates` | `handled_at < now - TelegramUpdateRetention` (2 days) | `ix_identity_telegram_updates_handled_at` (017) |
| `identity-sign-in-log-cleanup` | `identity_sign_in_log` | `occurred_at < now - SignInLogOptions.RetentionDays`; every `SignInLogOptions.CleanupInterval`, fixed rate | `ix_identity_sign_in_log_occurred_at` |
| `identity-telegram-sweep` | `identity_telegram_messages` | the `TelegramMessageSweeper` pass; every `TelegramMessageSweepSchedule.Interval`, first pass after one interval, only while the bot is on | ledger index |

## How a pass runs

- `IdentityRetentionSweeper` deletes by id in batches: `DELETE … WHERE id IN (SELECT id … WHERE due ORDER BY id LIMIT BatchSize)`, again while a batch was full, at most `MaxBatchesPerPass` statements; the next pass takes the rest. One log line (event `7305`) per call that deleted rows.
- Each job: `FixedDelay` (the sign-in log: `FixedRate`), first pass one minute after start (the sign-in log: at start), `PassTimeout` 5 minutes. `SingleRunner` is on when the host registered an `ISingleRunnerLease`; without one every replica runs the pass, which is idempotent and cheap.
- A failed pass is logged by the job (the sign-in log keeps events `7302`/`7303`, the sweep `7304`) and the job backs off; the next pass runs on schedule.
- Saving a one-time code no longer prunes; the OTP job owns it.
- Kept as they are: the Telegram link change prune in `SaveChangeAsync` (rare path), OIDC tokens and authorizations (`OidcStorePruner`).

## Tune or switch off

Section `Identity:Retention` (code: `.AddIdentityRetention(o => …)`; the section reloads live and wins over code):

| Key | Default | Note |
|---|---|---|
| `Interval` | `01:00:00` | time between passes of each job; zero or less turns every retention job off (the OTP job runs at most every 15 minutes) |
| `BatchSize` | 1000 | rows per delete statement |
| `MaxBatchesPerPass` | 50 | statements per pass |
| `RefreshTokenGrace`, `EndedSessionRetention`, `DeviceConfirmationRetention`, `SignUpRequestRetention`, `TelegramLinkRequestRetention`, `TelegramUpdateRetention` | 1 d, 30 d, 1 d, 7 d, 1 d, 2 d | positive; a job's own window |

The sign-in log keeps `Identity:SignInLog` options (`RetentionDays`, `CleanupInterval`). To turn one job off, override its options by name: `services.Configure<PeriodicJobOptions>("identity-retention-sessions", o => o.Interval = TimeSpan.Zero)`.

Left out, each needing its own call: `identity_telegram_callbacks`, `identity_app_notices`, `identity_known_devices`.
