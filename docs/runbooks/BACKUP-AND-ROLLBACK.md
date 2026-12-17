# Staging backup, rollback and burn-in runbook

Covers Gate A items 8 (backup/rollback rehearsal) and 9 (burn-in) in
`docs/GO-LIVE-UNIFIED-PLAN.md`. Everything runs from GitHub Actions with the
deploy service principal (`AZURE_CREDENTIALS`), so no laptop tooling is needed.
The repo is public and so are Actions logs: the workflows print settings,
pass/fail and counts only.

## What protects what

| Asset | Protection | How to restore |
|---|---|---|
| Postgres `sims` (db `postgres`) | Azure automated backups, point-in-time restore within the retention window | `az postgres flexible-server restore` to a **new** server, then repoint `ConnectionStrings--DefaultConnection` in Key Vault `simskey` and restart `sims-api-test` |
| App code (API + frontend) | Every main push is tagged `sims-api:<sha>` / `sims-frontend:<sha>` in ACR | **Ops - Roll back staging** workflow |
| Documents (`smmimsdocuments`) | Blob soft delete / versioning, if enabled (the check reports it) | Undelete or promote a prior version |
| Config / secrets | Key Vault `simskey` secret versions + soft delete | Restore the previous secret version |

## Rule: migrations only go forward

The API runs `Database.MigrateAsync()` on startup. A code-only rollback is safe when
the target commit already contains the latest migration. Rolling back past a migration
leaves old code on a newer schema: do that only together with a database restore to a
point before the migration. The rollback workflow checks this and refuses unless
`allow_schema_rollback` is ticked.

## Rehearsal steps

1. **Backup check** (read-only): run *Ops - Backup check and restore drill* with
   `mode=check`. Record retention days, earliest restore point, geo-redundancy, HA,
   blob soft delete/versioning, and how many SHA-tagged images ACR keeps.
2. **Restore drill**: same workflow, `mode=restore-drill`. It restores staging to a new
   scratch server `sims-restore-drill-<run id>` as of N minutes ago, opens a firewall
   rule for the runner only, checks it connects, that the latest EF migration matches the
   repo, and that core tables have rows, then deletes the scratch server. Live staging
   is not touched. Record the restore duration (the database recovery time).
3. **Rollback drill**: run *Ops - Roll back staging* with the previous main SHA and
   `confirm=ROLLBACK`. Staging restarts on the older images (a minute or two of
   downtime). Confirm the summary shows the target images and healthy smoke tests,
   then sign in and open a policy.
4. **Roll forward**: run the same workflow with the current main SHA (or push to main).
   Confirm health again.
5. Record results (date, SHAs, timings, anything that failed) in the plan's WS8 section.

## Burn-in (Gate A item 9)

*Staging burn-in monitor* is scheduled hourly, though GitHub delays crons under load and it can run only every few hours. Each run checks API live/ready and the frontend, and pulls App Insights 5xx and exception counts for the last 6 hours, so the windows overlap. A red run means a health failure or an untriaged server error in that window.

- Window: starts after the rehearsal; **5 consecutive business days**.
- Pass: no failed health checks, every 5xx/exception triaged, and no open P0/P1 at the end.
- A new P0/P1 (or an unexplained outage) restarts the window once it is fixed.
- Triaged, non-blocking exceptions go in `KNOWN_PROBLEMS` in the workflow, each with a reason. They are still listed but don't turn the run red. As of 2026-12-16 the only entry is the XeroTokenService client-credentials failure, because Xero isn't connected on staging.
- Turn the scheduled workflow off after Gate A sign-off (Actions → workflow → Disable).

## Not covered on staging (do before production)

Raise backup retention to 35 days, enable HA, decide geo-redundant backup (it can only
be set when the server is created), and repeat this rehearsal on the production stack.

## Rehearsal log

### 2026-12-16 (staging)

- **Backup check:** Postgres `sims` Standard_B1ms in East US 2 zone 1. Retention is 7 days, geo-redundant backup is off, HA is off, and the earliest restore point is 2026-12-10. The deploy principal **can't see** storage account `smmimsdocuments`, so blob soft delete and versioning are unverified. ACR holds about 550 API and 480 frontend SHA-tagged images.
- **Restore drill: passed** (run 49885514974). Point-in-time restore to a scratch server took **6–7 min**. The copy connected, its EF migration matched the repo, core tables had rows, and the server was deleted afterwards. Earlier attempts failed on Azure `SkuNotAvailable` (no Burstable capacity in a zone, 3 of 5 tries), so the drill now retries across zones. Plan for that during a real restore: try another zone, or temporarily pick a non-Burstable SKU. The deploy principal also can't read Key Vault, so the drill sets a one-off password on the scratch server only.
- **Rollback: passed** (run 49889046636). The rollback went from `97ad8f2` to `8bd21cd`, a code-only change. The schema guard passed, and the API was healthy again about 7 min after the deploy started, with roughly 1 min of failed health checks.
- **Roll forward:** run 49890704270 went back to `97ad8f2`. It reported healthy after 1 min, which exposed a gap: the health checks can't tell the old container from the new one. Fixed by the build stamp (`/health/version`, frontend `/version.txt`). Deploy and rollback now wait for the stamp to match.
- **Build stamp check (2026-12-16, deploy of `1e8b7bd`):** the frontend served the new build at once, but the API took about 3 more minutes after health went green. That confirms the old container answers health checks during a swap.
- **Burn-in first look (2026-12-16):** health was green. Over 4 hours there were 33 requests, 0 5xx responses and one exception (XeroTokenService client credentials, a background worker, triaged as known). p95 was 9.9 s, probably cold starts after the deploys; watch it.
- **Follow-ups:** grant the deploy principal Reader on `smmimsdocuments` (or check blob protection in the portal). Repeat the roll-forward once stamped images exist.
