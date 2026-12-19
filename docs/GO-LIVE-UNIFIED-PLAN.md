# SIMS — Unified Go-Live Plan (Internal UAT / Staging → Live Business)

> **Owner:** Jeremiah O'Donovan · **Created:** 2026-06-08 · **Reaudited & restructured:** 2026-06-10 · **Merged with the 13-lane setup audit:** 2026-07-04 · **Status refresh (code + live staging config re-verified):** 2026-12-02 · **Status refresh (PRs #4–#28):** 2026-12-14 · **Targets:** (1) Internal UAT on staging; (2) **Live business** — real submissions, binds, issuance, premium accounting, carrier reporting, and regulatory compliance.
>
> **What this is:** the single coordination doc. The 2026-07-04 edition reconciles the 6-10 plan against actual code (23 stale claims corrected — Gate A was much closer than recorded) and merges the setup audit: 13 parallel review lanes + 18-claim adversarial verification (16 CONFIRMED / 2 PARTIAL / 0 refuted). **Finding-level detail lives in `docs/SETUP-AUDIT-2026-07-04.md`** (IDs like A1.2/B4/W7 below refer to it). The WS5 execution checklist is `docs/WS5-COMPANY-SETUP-TEST-CHECKLIST.md`; the running WS5 fix queue is `docs/WS5-FINDINGS.md`.
>
> **How to use it:** Work top-to-bottom by workstream; §7 is the sequence. P0 blocks the stated gate; P1 before that gate is exited; P2 during/after. Gates: **Gate A (internal UAT)**, **Gate B (live business)** — §2.

---

## 1. Where SIMS actually is (verified against code, 2026-07-04)

**Complete and verified (do not re-plan):**

- **Program configuration + Program-SOT contract** — nested Program > Carrier > LOB > State with canonical FKs enforced across fees, bordereaux profiles, surplus lines, form packages, proposal configs, policy numbers, commissions, rating assignments. Orphan-audit endpoint **now has a UI button** (Batch 0). Trigger violations now surface as **409s with the rule message** (P0001/23505/23503 exception mapper, Batch 0) instead of generic 500s.
- **Underwriting control layer** — clearance, referrals, published controls, stage-aware checklists, post-bind gate, authority-approval spine, manager queue. *(Caveat: Bind-stage checklist blockers and writeup Required conditions are NOT enforced at bind — WS13a.)*
- **Rating engine** — **IM_v1 + GL_v2** (GL_v1 retired 2026-07-01; GL cut over directly to authoritative with golden-value verification, not via shadow toggles). AI/WOS/PNC via the global engine with count-at-quote. Versioning, bind-locked snapshots, per-LOB shadow toggles *(shadow rater is hard-coded to IM — GL/AL/APD toggles are non-functional; WS6)*. **Corrections queued (WS5-R Batch 4): IM territory modifiers are seeded but never applied (~47–91% underrating), IM endorsement charges contradict the workbook, minimum premiums are NOT seeded and GL_v2 ignores the field, parity fixtures are formula-derived rather than workbook-derived.**
- **Policy lifecycle** — endorse / cancel / reinstate / rewrite / non-renew / renew endpoints; cancellation notice flow with effective-date math and legal-requirement snapshots. *(Reinstatement books zero accounting — joins WS11 scope. Endorsement issuance and start-renewal have no UI callers — WS5-R Batch 3.)*
- **Policy issuance documents** — `PolicyAssemblyService` end-to-end: state-scoped form packages, Mandatory/Conditional triggers, PDF fill/merge, `IssuedPolicyPacket` with SHA-256 + version/transaction linkage.
- **Bordereaux pipeline** — profiles admin (readiness = required tabs + UMR statics; YoA auto-derived from transaction effective year; reconciliation optional for the London flow per F8), premium preview, frozen snapshot runs, validation engine, CSV/XLSX export, London BDX + Account Current, Workbench UI. (Integrity gaps: §WS7.)
- **Production reports** — all six live: renewals-upcoming, bound-by-period, hit-ratio-by-carrier, **written premium, submission pipeline funnel, UW workload** (bdd20ac).
- **Claims (WS10)** — backend **and frontend** done: scoped reads/writes, batch-keyed valuations, import hardening, claims list/import UI, loss-run downloads + CSV endpoint. Only operational data loads remain.
- **Accounting core** — invoice → receipt → cash application → disbursement chain, double-entry ledger, trust account, distribution sweeps, reconciliation + aging reports, atomic numbering, **live Xero integration** (QBO replaced, 46fa34f). *(Xero gaps: journal export can double-post on resync; pending_journal_syncs retry queue is dead code; GL account map has no admin UI — WS5-R/WS8.)*
- **Security closeout** — C1/H1/H2/M1/L2 **and ClaimsService scoping** fixed and verified. AuthController `[AllowAnonymous]` scoped; **M3 idempotency** live end-to-end (server filter + client `Idempotency-Key` on every mutating request, 46fb235). Refresh-token-reuse revocation and inactive-user blocks correct.
- **UI closeout** — WS4 + WS4-R fully closed (four API clients, BDX CSV auth download, Tasks card, sidebar parity, 404, Login).
- **CI/deploy** — deploy.yml gates on backend build+tests, tsc, lint, frontend build, dependency audit, **and post-deploy smoke tests against the real regional hostnames**. App Insights SDK wired (2a76e86) — **connection string not yet configured, telemetry silently no-ops (WS8)**. Startup validator: JWT/DB/Blob/**Xero×3**/Graph secret/origins/malware provider. *(The old QBO-sandbox prod guard was deleted in the swap and needs a Xero replacement — WS8.)*

**The frontier (2026-07-04):** two fronts. (1) **Financial correctness for live business** — return premium + reinstatement, SL fail-closed, BDX once-only, notices (WS11–WS13, unchanged P0 spine of Gate B). (2) **Setup integrity** — the audit's fail-open family (commissions→0%, policy numbers→legacy fallback, fee CalcType→$0), lifecycle-integrity family (soft-delete/unique-index 500s, unguarded deactivation/deletion), dead admin knobs, and seed defects — now owned by **WS5-R** and sequenced against the Part A checklist.

**Shipped since 2026-07-04 (status refresh 2026-12-02; no code commits after 2026-08-06):**
- **UI audit** (`docs/UI-AUDIT-2026-07-05.md`) — Batches 0–6 + Batch 7 safe slice shipped 2026-07-05/06: UTC date bugs, admin config traps, UW workflow unblockers, billing money-safety + guardrails, error-visibility sweep (45 pages), cache coherence, nav/permission gating + unsaved-change guards (incl. endorsement **Issue** and **Start renewal** buttons), admin ergonomics, shared vocabulary (`US_STATES`, etc.). Cosmetic refactors deferred.
- **WS5 findings F12–F16** — Company License registry + CSV bulk import (b810acc, 2d68522); SL setup references a company license and shows the payee from the fee (ac5f919); policy-number format token picker + Vehicles repeat block (c91461d); policy forms authored in the Doc Library (54e3ffc).
- **WS5-R Batch 2 A2.1** — soft-delete-filtered unique indexes on carriers / rating assignments / PN sequences + duplicate-name check (e8b4dae).
- **Surplus Lines module** (2026-08-01/06) — dead "Filing handling" payee/vendor UI removed (the fee engine is the SL tax + payee SOT; DB columns left dormant) (1406470); state-aware merge tags `{{SurplusLines.StampingWording}}` / `{{SurplusLines.RequiredNotice}}` (21c8117); post-bind Diligent Search / Affidavit follow-up tasks from the state setup flags (39ab3b6); shared `SurplusLinesSetupResolver` + tests (c3e4f17).
- **Fee admin** — a duplicate fee code now returns `DUPLICATE_CODE` 400 instead of a 500 (bc35c20).
- **Submission intake Phase 1** (WS16) — Claude-vision intake worker live on staging, verified end-to-end 2026-07-15.
- **Migration fix** — `PolicyEntitySeparation` over-escaped quotes that failed on any pre-separation DB (2fe9ecb).
- **Infra finding** — staging's effective DB connection comes from Key Vault `simskey` (→ the `postgres` DB, fully migrated). The App Service app setting pointed at an empty, stale `ims_db`; it has been aligned to `postgres`. Effective config precedence: Key Vault > app setting > appsettings.json.
- Tests: **526** service + **34** rating tests green (2026-08-06).

**Shipped 2026-12-08 → 12-14 (PRs #4–#28, GA-first per the 2026-12-08 scope decision):**
- **DALE GL GA is configured and bindable on staging.** 56-form package "Lloyd's of London - DALE - General Liability - GA" (43 fixed-wording forms + data forms built on the ISO/SMM page images); GL merge fields + repeat blocks (#4); class-count trigger, Named Insured interest type (#6); LOB-scoped AI/WOS blocks (#9); TRIA-purchased trigger (#10); Doc Library forms pass the issue check (#17); issue date reaches the packet (#18). Test policy bound and issued: 50 forms, 83 pages, no leftover tags.
- **Policy numbering:** LloydsGL sequence → `LLY-GL-{YY}-{SEQ:00000}`, YY from the effective date; new business `-00`, renewals keep the base number and step `-01`, `-02` (#22 — closes the `RenewalBehavior` half of A3.2).
- **Proposals:** template-driven for GL/IM/APD/AL, nothing hard-wired (#12, #24, #25); Claims Handlers admin (TPA per program/carrier/LOB/state, `{{Claims.*}}`). Staging: GL + APD proposal setups; Sedgwick assigned to DALE GL.
- **Endorsements:** draft → re-rate → diff → pro-rata whole-dollar premium → issue with IL 12 01 Policy Changes from the Doc Library (#20, #21, #23, #26, #27). Return-premium endorsements issue as credit notes (WS11, 2026-12-16).
- **Workflows/tasks:** event-driven task automation, unassigned queue, reassignment emails, out-of-office (#5); event-triggered and scheduled emails (#8).
- **Accounting:** Xero Account Map admin page (#13 — closes A3.3 UI); invoice/receipt sequence migration fixes (#14, #15); Period Close + stale-deploy crash fixes (#11); commission on written premium + invoice policy filter (#23).
- **Loss run PDF** from a Doc Library "Loss Run" template (#19).
- **WS2 P1 closed:** Doc Library template writes require `document-library.manage` (#28).
- **UAT script:** `docs/UAT-SCRIPT.md` (GA DALE GL, staff-facing).
- Tests: **614** service + **34** rating (2026-12-14).

---

## 2. Definition of ready — two gates

### Gate A — Internal UAT (staff testing on staging)

1. ~~Working tree committed; CI green; EF drift clean.~~ ✅ (526 service + 34 rating tests + vuln audit + post-deploy smoke, 2026-08-06)
2. ~~Config fails closed in staging; operational items.~~ ✅ (punch list done 2026-06-11; Postgres firewall deferred to VNet)
3. ~~Backend authorization passes ownership-scope audit.~~ ✅ (incl. ClaimsService scoping)
4. ~~Broken-link/placeholder list zero; High-priority pages match the UI guide.~~ ✅
5. One full program configured end-to-end and bindable. ◐ **GA bindable and issued (2026-12-11): numbering, 56-form package, proposal done. Open: confirm GA SL tax fee version rate + GA SL state setup + DALE UMR on the program/BDX profile; formal lifecycle pass T1–T18 (`docs/UAT-SCRIPT.md`); then AL/MS/TX.**
6. ~~Production visibility for the launch program.~~ ✅ (six reports live)
7. Loss-run capability. ◐ code done; **operational**: Sedgwick import + role grants
8. Deployed with health checks; backup/rollback rehearsal. ◐ deployed + healthy + smoke-tested; App Insights ✅ 2026-12-15; **rehearsal run 2026-12-16**: DB point-in-time restore drill and code rollback/roll-forward passed (log in `docs/runbooks/BACKUP-AND-ROLLBACK.md`); open: verify document-storage soft delete/versioning
9. CI gates green; burn-in with no open P0/P1. ◐ gates green; burn-in pending
10. ~~Four broken frontend API clients fixed.~~ ✅

**Also before UAT exit (not gating UAT start): WS5-R Batches 1–3** — fail-closed money/identity, lifecycle integrity, UI wiring (§WS5-R).

### Gate B — Live business

Everything in Gate A, plus:

1. **Return premium exists** — midterm/flat cancellation and negative endorsement produce credit invoice, payable reduction, SL-tax reversal, commission chargeback, balanced ledger, negative BDX row. **Scope extended 2026-07-04: reinstatement books the accounting mirror (re-charge premium/tax/commission, RN row on BDX)** — today it books zero. (§WS11)
2. **SL tax fails closed** — filing-state bind with no SL tax + stamping lines is blocked; `SlHomeState` drives calc; **`FilingRequired` config wired to `quote.IsFilingState`**. (§WS12)
3. **Single source of premium truth** — dec page = ledger = BDX. (§WS11)
4. **Once-and-only-once carrier reporting** — BDX run stamping + mark-submitted closure. (§WS7)
5. **Cancellation notices compliant** — statutory minimums enforced from the in-system chart (**Kentucky chart data + state-normalization fix required first**); proof-of-mailing; additional-interest copies. (§WS13)
6. **Claims scoped and correct.** ✅ code-side; operational loads remain. (§WS10)
7. **Staff can operate daily workflows in the UI** — claims ✅, BDX CSV ✅; **open: endorsement-issue + start-renewal buttons (WS5-R Batch 3)**.
8. **Producer licensing** — model built (F9a ✅); **open: bind-time hard block for the risk state + expiration report**. (§WS13)
9. **NEW — Binding-authority capacity**: written premium tracked against binder aggregates; at minimum a monitored utilization report + SOP before first live bind, bind-time guard by end of Gate B. (§WS15)
10. **NEW — Sanctions screening**: documented OFAC screening SOP with evidence captured at bind/payee-creation (build automation post-UAT). (§WS13a)
11. **NEW — Subjectivities enforced at bind**: Bind-stage blocker checklist items actually block; open subjectivities render on the binder. (§WS13a)
12. **NEW — Quote validity**: Declined/stale quotes cannot bind; effective-date changes at bind force re-rate; validity window per program. (§WS5-R Batch 1 / Q10)

---

## 3. Workstreams

### WS0 — Stabilize the working tree ✅ DONE
CI green (~509 backend tests, tsc, lint, build, vuln audit, post-deploy smoke), EF drift clean.

### WS1 — Config hardening — ✅ round 1 done / round 2 folded into WS8 ops
Round 1 complete (validator fails closed on JWT/DB/Blob/Xero×3/Graph/origins/malware provider; secrets out of source; punch list done 2026-06-11 except Postgres firewall→VNet). **Stale-claim corrections:** validator no longer checks QBO anything; `Qbo__WebhookVerifierToken` app setting is dead — remove; `XeroSettings.WebhookKey` is bound but no webhook endpoint exists — drop or build. Round-2 items (Xero prod-org guard, malware whitelist, mailbox validation, AllowedHosts, Key Vault logging, API-key log hygiene) are listed under **WS8 ops** so there is one ops punch list.

### WS2 — Authorization & data-scope — ✅ P0/P1 closed / P2 backlog extended by audit
Done: C1, H1, H2, M1, L2, ClaimsService scoping, AuthController `[AllowAnonymous]` scoping, M3 idempotency **server half** (filter + store + `[Idempotent]` on the three billing POSTs) **and client half** (below).
- [x] **(P1) DocumentTemplatesController write guard** (S1 ✓) — POST/PUT/DELETE have no permission policy; any authenticated user (incl. ReadOnly) can alter/delete the templates behind issued documents. Add admin policy or a document-library-manage permission. *(Re-verified 2026-12-02: still `[Authorize]` only — the last open WS2 P1.)* **DONE 2026-12-14 (#28):** new `document-library.manage` permission (Admin auto-granted) on POST/PUT/DELETE; reads stay open; Doc Library UI hides write actions.
- [x] (P1) **Client idempotency headers** (A3.4 ✓) — DONE 2026-07-05 (46fb235): the axios client stamps a UUID `Idempotency-Key` on every mutating request, so M3 works end-to-end.
- [ ] (P2) **Guard parity**: carrier AI-rates writable at `UnderwritingManage` via the carrier-scoped controller vs `AdminSystemManage` on the admin surface (S2); `CreateContactLog` unguarded (S3).
- [ ] (P2) **M2 least-privilege tier** (S4): PN sequences / form packages / proposal configs gated at broad `UnderwritingManage` — any UW can reset `NextNumber`. Decide the admin tier and align (also fixes the `/admin/policy-forms`+`/admin/policy-numbers` route-guard inconsistency, UI15).
- [ ] (P2) Entity-scope on the 11 submission child controllers; inbound-email stance. (Role model decided §5.8.)
- [ ] (P2) Security regression tests (Q4 — confirmed still absent): refresh-token-reuse, inactive-user-on-refresh, underwriter-role-seed assertions. Delete the dead `IsInRole("Admin")` in `VoidController:28` **and replace the load-bearing one in `ActivityController:17` with a permission policy** (PD8).
- [ ] (P2) `admin.roles.view` is grantable but never enforced (H12) — wire a read-only roles page or delete the permission.

### WS3 — Open bug fixes — ✅ DONE
Residual NOT_FOUND→400 convention drift across setup controllers (B9) moved to WS5-R Batch 2.

### WS4 / WS4-R — UI alignment & frontend repair — ✅ DONE
- [ ] (P2, 5-min doc task) `docs/ui-broken-links-tracker.md` rows still say "Open" for six fixed items (PD9) — flip to Fixed or deprecate the tracker.

### WS5 — Program / carrier setup — ❌ the open Gate-A blocker (Part A in progress)
Staged GL-first (decided 2026-07-02): **Part A = Lloyd's GL (DALE 1729/Brace)** per the checklist; Part B (Beazley IM) deferred until Part A is clean. Gate-A item 5 flips on Part A alone.
- **2026-07-04: Batch-0 blockers cleared** (commit 20cfba6): payee create path (Phase 4 was unexecutable), orphan-audit UI (Phase 1), BDX profile phantom enums (Phase 7), P0001→409 mapper, staging email sink (T6 protection; `Email__RedirectAllTo` set on sims-api-test), program-config options endpoint for non-admin pickers.
- **2026-12-14 update:** DALE GL GA is past the "Blocks bind" items below — LloydsGL sequence + assignment, GA package and GL proposal setup exist and a GA test policy bound and issued. Still to confirm on staging: GA SL tax fee version rate, GA SL state setup, DALE UMR. The 2026-11-23 inventory below is kept for history.
- **Live config state (staging re-inventoried 2026-11-23):**
  - ✅ GL_v2 Active → DALE GL rating assignment; program spine LONGLEAF → Lloyd's of London - DALE → GL on **AL/GA/MS/TX** (GA added 2026-07-31); DALE GL commission 25%; agent + agent commission; intermediary; AI/WOS/PNC rates; 1 BDX profile; **52 company licenses imported** (AL/GA/MS/TX covered for Jeremiah and SMM).
  - ✅ **T3 golden values verified at engine level** (2026-07-24): the five GL_v2 fixtures are the five T3 scenarios and match the workbook to the penny; 34/34 rating tests.
  - ✅ **Config wall-check** (2026-07-24): every remaining create path is reachable and fails closed with clean 400s — no dead ends. Rule: add a state to the program tree **before** creating that state's scoped config (else `INVALID_PROGRAM_SETUP_PATH`). Build-first: a `PolicyFormTemplate` before adding it to a package; a Quote-scoped, non-Email Doc Library template before a proposal config.
  - ❌ **Blocks bind:** no DALE GL policy-number sequence/assignment (only the Beazley IM `IMTEST` one) → `POLICY_NUMBER_ASSIGNMENT_MISSING`; no DALE GL form package (only Beazley IM packages) → `POLICY_FORMS_REQUIRED`.
  - ❌ **Bind succeeds but numbers are wrong:** **0 fee rule versions** — `TX_SL_TAX` and `GA_SL_TAX` definitions exist (→ ledger 2400 "AP — Tax Filing Service") but carry no rate, so SL tax invoices at $0; AL/MS SL tax and TX stamping definitions missing; 0 payees (needed if a version uses Entity payable routing); **0 SL state setups** (BDX SL-broker columns blank; no post-bind compliance tasks).
  - ❌ No proposal config and no Quote-scoped Doc Library template.
  - ❌ No DALE GL quotes or policies yet → lifecycle tests T1–T18 not started.
  - **Critical path to "bindable":** DALE GL PN sequence → assignment; form template(s) (incl. an SL disclosure using `{{SurplusLines.StampingWording}}`) → package. **Then, for correct invoices:** fee rule versions (+ AL/MS SL tax, TX stamping, payee if Entity routing) → SL setups per state. Then proposal → T1–T18.
- [ ] Configure the GL program end-to-end (Phases 0–9), run lifecycle tests T1–T18, per-state matrix.
- [ ] Run the orphan audit; resolve every finding. *(Audit currently checks hierarchy emptiness only — completeness expansion is WS5-R Batch 2 A2.6.)*
- [ ] Per launch state: SL tax-assertion check (T7) and diligent-effort research → flags.
- [ ] **Checklist corrections** (audit-confirmed counterfactuals): Phase 8/T9 — with Xero unbound, a rollup export marks **Failed** ("Xero is not configured"); no `pending_journal_syncs` rows appear (retry queue is dead code — WS8). Part B Phase 2 — the Beazley IM rating assignment seed was a conditional no-op on a fresh DB; **create it if absent**.
- [ ] Part B (IM) after Part A is clean **and WS5-R Batch 4 IM corrections land** (territory, endorsement charges, AI rates, deductible guard — otherwise the golden values cannot pass).
- Findings log: `docs/WS5-FINDINGS.md` (F1–F11 shipped in batches b6e7d3f, 2db0a04, d65e282, cd23a70, 0612229; F12–F16 shipped 2026-07-05/13 — b810acc, 2d68522, ac5f919, c91461d, 54e3ffc. *That doc's F12–F15 status lines still read LOGGED/DECIDED.*)

### WS5-R — Setup hardening & repair (NEW 2026-07-04; owns the audit fix batches)
Full finding detail: `docs/SETUP-AUDIT-2026-07-04.md`. Engineering rules adopted: (i) dual enforcement — change C# and trigger together; (ii) money/identity lookups fail closed; (iii) no dead admin knobs — wire or hide; (iv) filtered unique indexes wherever soft-delete exists.

**Batch 0 — ✅ DONE 2026-07-04 (20cfba6):** payee CRUD; P0001/23505/23503→409 middleware; orphan-audit UI; BDX enum fix + query-key fix; email sink (+ app setting); program-config options endpoint.

**Batch 1 — fail-open money & identity — ✅ DONE 2026-07-05 (Waves A `aa15a57` / B `3409902` / C `b3ae2fd`, all deployed green; +21 pinning tests, 488 backend tests):**
- [x] Commission fail-closed (A1.1, Q2) — `COMMISSION_SCHEDULE_MISSING` blocks bind when the carrier (or assigned-agent) schedule is absent; resolved rates refreshed onto the quote at bind; explicit 0%-rate rows are the supported concede path; agent-commission picker trimmed to active rateable lines (GL/IM/APD).
- [x] Policy-number fail-closed (A1.2) — program-scoped bind with no assignment → `POLICY_NUMBER_ASSIGNMENT_MISSING` (no silent legacy POL-); sequence delete guarded (`SEQUENCE_IN_USE`); `NextNumber` floor (`NEXT_NUMBER_TOO_LOW`, current-year-scoped for resetting sequences). *(Deferred: `WritingCompanyId` drop/validate — Q6; the fail-closed block now surfaces a WritingCompanyId-set assignment as missing rather than silently disabling it.)*
- [x] Fee-engine traps (A1.3) — unknown CalcType throws (no silent $0); case-insensitive Tax category + state-taxability lookup; CreateDefinition whitelists FeeCategory + validates ledger-account FK; CreateVersion whitelists CalcType + validates fee-definition FK + rejects dormant PercentOfNet; frontend requires a ledger account (UI8). *(Deferred: DB CHECK constraints — service whitelist covers new data, a startup CHECK risks failing on pre-existing rows; `AppliesToFlatCancellations` semantics — Q5. LicenseType/City/OnlyAppliesToIssuanceState were found to be **consumed**, not dead — no change needed.)*
- [x] Bind guards (A1.4) — status whitelist (Declined/Cancelled/Expired → `QUOTE_NOT_BINDABLE`); `RERATE_REQUIRED` on effective-date change when a rating snapshot exists; program path re-validated at the bind effective date; quote LOB ∈ submission LOBs (closes the AL non-bindable bypass). *(Deferred: quote-validity window — Q10.)*
- [x] **Require program on quotes** (A1.5, Q1) — ProgramId mandatory at create + update + bind; quote form's "No program" replaced with a disabled "Select a program…" placeholder and gated.

**Batch 2 — setup lifecycle integrity (P1):**
- [x] Filtered unique indexes + duplicate checks (A2.1 ✓: rating assignments, carriers, PN sequences) — DONE 2026-07-23 (e8b4dae; +2 tests). *(Fee definitions weren't in A2.1; their create path now pre-checks duplicate codes — bc35c20.)*
- [ ] Carrier edit/delete guards (A2.2): `CARRIER_LOB_IN_USE`; delete blocked by program/policy/commission references. Same reference-count pattern for agents, sequences, form templates (D8).
- [ ] Rating assignment guards (A2.3): `Status==Active` on create/update; retire 409 when referenced; update-path overlap re-resolution (companion to F3/F5).
- [ ] Program deactivation semantics (A2.4, Q3 pending): C# pre-checks with clean errors; fee triggers honor `DisabledDate`; today a program with any program-scoped fee rule can never be deactivated.
- [ ] As-of-today→overlap semantics for BDX profiles, policy packages, PN assignments (A2.5 ✓ partial — proposal docs already correct), C# + triggers together.
- [ ] Orphan-audit completeness expansion (A2.6): per-active-path checks (rating resolvable, commission ≥1, PN assignment, ≥1 package w/ Mandatory form, SL setup when filing, BDX profile) — turns the checklist into a machine gate.
- [ ] Referential/validation sweep (A2.7): B7–B14, W13, W15 (NOT_FOUND mapper, AI-rate validation, state-code whitelist, `Enum.IsDefined`, role-permission silent drop, package/template scope checks, form-trigger path validation).

**Batch 3 — UI wiring & consistency (P1/P2, before the lifecycle tests they serve):**
- [x] Endorsement **Issue** button (A3.1) and **Start renewal** button (A3.2 UI half) — both on PolicyDetailPage (UI-audit Batch 4, 2026-07-06; verified 2026-12-02).
- [ ] `RenewalBehavior` numbering on renewal (A3.2 — T13; not yet verified); Xero GL-account-map admin (A3.3 — T9).
- [ ] Picker/form fixes (A3.5): Add-LOB carrier-capability filter (deferred F1 half — data already on the page); copy-state source list; PN admin LOB∩carrier + inactive markers + delete confirms; UW-controls scope through the program spine; shared `US_STATES` constant (8 copies, insured pages omit DC); form-trigger boolean fields (conditional forms can never fire today); manual-invoice LOB select; dead template tags; `AutoLiabilityNonBindable` label; UW picker active-user filter; program-switch edit-state reset; commission error toasts. *(Partial: shared `US_STATES` constant shipped in UI-audit Batch 6 — a few pages still keep local copies; PN format token picker shipped as F13.)*
- [ ] Policy-expiry sweep + endorsement date guard (M7/H9 — S, cheap, stops Active-forever policies during UAT). *(Re-checked 2026-12-02: no expiry sweep exists yet.)*

**Batch 4 — rating & seed corrections (P1; A4.5 during Part A, the rest before Part B):**
- [ ] **IM territory modifiers** (A4.1 ✓ — engine ignores them entirely; ~47–91% underrating; fix formula + call sites, regenerate fixtures from the workbook incl. whole-dollar rounding).
- [ ] IM endorsement charges → workbook values $250/$250/$500 (A4.2, adjudicated) + fix the `Premium>0` no-line filter; move to a versioned factor table.
- [ ] IM AI-rate seed decision + rows (A4.3, Q8); deductible factor 0.00 → reject as ineligible (A4.4).
- [ ] **Kentucky legal chart** (A4.5 ✓): add KY to both Oden seeds **and** the `NormalizeState` map (seed rows alone are insufficient).
- [ ] Minimum-premium decision (A4.7, plan §1 claim was false): confirm workbook intent; wire GL_v2 or hide the field.
- [ ] COA per-state accounts for MD/KY tax + MS/NC/PA stamping (A4.8); GL expansion-state confirmation — **NC outstanding** (Q9 ◐); housekeeping (A4.9: Beazley-assignment checklist step, no in-place reseeds of Active versions, PolicyNumber index filter casing + fresh-DB CI step, PN `FOR UPDATE` concurrency, BDX profile unique-index/cascade migration).

**Batch T — pinning tests (P2, alongside the batches):** trigger-overlap migration test (Q1), PN sequence validation + preview-vs-bind parity (Q2), Update-LOB branch of F1 (Q3), London YoA assertion (Q5). *(Security trio lives in WS2.)*

### WS6 — Rating — ✅ GL_v2 authoritative / IM corrections pending / cutover rescoped
- GL_v2 went authoritative 2026-07-01 with golden values; **the shadow-cutover item now applies to IM only**. GL/AL/APD shadow toggles are non-functional (shadow rater hard-coded to IM_v1) — disable them in UI/API or make the shadow service dispatch by formula (T8); delete the dead `Rating:ShadowMode` appsettings key.
- IM_v1 correctness items: **WS5-R Batch 4** (territory, endorsement charges, deductible, AI rates, fixtures).
- ✅ GL_v2 golden values re-verified 2026-07-24: 34/34 rating tests; the five GL_v2 fixtures match the WS5 T3 workbook scenarios to the penny.
- [ ] Confirm renewal rate-version + endorsement rating policy defaults.
- [ ] Second LOB rater — blocked on actuarial workbook handoff (post-UAT).
- [ ] Rate workbench (post-UAT, decided 2026-07-02); interim rate changes via the `backend/seed/rating/gl_v2` runbook — **new versions only, never mutate a version with rated/bound quotes** (the GL_v2 seed's in-place reseed of v1 must not recur — D14).

### WS7 — Bordereaux — ✅ pipeline done / ❌ reporting-integrity gaps (P0 for Gate B)
Ground-truth annotations (2026-07-04): profile readiness = required tabs + UMR statics; YoA auto-derived from transaction effective year (F2 interim); reconciliation optional for the London flow (F8); profile creation no longer requires tabs/columns up front (F4).
- [x] **(P0) Once-and-only-once ledger** — stamp `BordereauxRunId` at submission; next preview = "≤ periodEnd AND not yet reported"; unreported-prior-items validation row. Test: late invoice appears next run; nothing appears on two submitted runs. *(2026-12-16: `bordereaux_reported_items` ledger, unique per carrier + invoice, written when a run is marked submitted. Preview leaves out anything already reported to the carrier and carries in unreported items dated before the period, back to the profile's first submitted run, flagged `UNREPORTED_PRIOR_PERIOD_ITEM`. Reporting date stays the later of effective date and invoice date.)*
- [x] **(P0, lands with WS11)** Return-premium (and reinstatement) rows flow onto the BDX automatically. *(2026-12-16: cancellation/return-endorsement credit notes and reinstatement invoices are tied to their transactions, so the invoice-driven BDX picks them up as CP/RP/RN rows; confirm each profile's included transaction types.)*
- [x] (P1) Mark-submitted closure state in the Workbench (the stamping hook). *(2026-12-16: run status `Submitted`, Workbench "Mark Submitted" button with an optional sent note; needs generated files and no blocking validation errors; a submitted run's files can't be regenerated.)*
- [ ] (P2) `requireReconciliation` flag is decorative — remove from default profile (F8 cleanup). BDX profile unique-index embeds mutable `IsActive` + runs cascade-delete from profiles — migration (D13, in WS5-R Batch 4 housekeeping).
- [ ] (P2) Carrier settlement netting — manual at launch.
- Post-launch: **Binder (binding-authority period) entity** — per program/carrier/LOB with UMR/section/YoA resolving from the binder period (WS14; resolves the UMR dual-source and F2 end-state).

### WS8 — Deploy, burn-in, UAT, ops — ◐ (ops punch list round 2)
Done: App Insights SDK, deploy.yml backend-build/tests/audit/smoke (2a76e86, 27f46b9, 7a8625e). Set 2026-07-04: `Email__RedirectAllTo` (staging mail sink), `AppSettings__FrontendBaseUrl` (task-email links were localhost).
- Ops note (2026-07-15): staging's effective config comes from Key Vault `simskey`, which loads last and overrides App Service app settings. The DB connection secret points to the `postgres` DB; the stale `ims_db` app setting was aligned to `postgres` so a Key Vault failure can't silently drop the app onto an empty DB. `Intake__Enabled=true` is set on sims-api-test (WS16).
- [x] **App Insights connection string** on sims-api-test — DONE 2026-12-15: workspace-based `sims-api-test-ai` on Log Analytics `sims-test-logs` (simes-test-rg, eastus2, 1 GB/day cap); `APPLICATIONINSIGHTS_CONNECTION_STRING` set; requests arriving. Health endpoints are `/health/live` and `/health/ready`. Original note: (SDK silently no-ops without it — telemetry is currently OFF despite the wiring; T10 ✓-adjacent). *(Re-checked 2026-12-02: still not set.)*
- [ ] **Xero**: per-journal `Idempotency-Key` + per-transaction posted tracking (double-post on resync — X1 ✓ P1); wire the `pending_journal_syncs` enqueue or delete the worker + fix checklist wording (X2 ✓); **prod-org guard** replacing the deleted QBO-sandbox guard (T4); update `docs/deployment.md` secret table (still documents QBO, omits Xero — X5).
- [ ] **Config round 2**: malware-provider value whitelist + prod-NoOp acknowledgment (T5); `GraphApi:MailboxAddress` placeholder validation (T2); AllowedHosts documented/normalized (T9); Key Vault failure logging + per-env vault decision before prod stand-up (T1 ✓ P2-until-prod); auth rate limiter per-IP (T6); `System.Net.Http: Warning` + API keys out of query strings (X3 ✓ partial — keys currently in container logs); empty-Gemini-key guard.
- [ ] Notification double-send: per-send audit saves in TaskNotificationService (X7 — the "worker double-run check").
- [ ] Backup/rollback rehearsal (tooling + runbook added 2026-12-16: `docs/runbooks/BACKUP-AND-ROLLBACK.md`, workflows *Ops - Backup check and restore drill* and *Ops - Roll back staging*; rehearsal run 2026-12-16: restore 6–7 min, rollback about 7 min, see runbook log); Xero production-organisation connection decision; KeyVault managed identity confirmation.
- [x] Full manual UAT script — drafted 2026-12-14 as `docs/UAT-SCRIPT.md` (GA DALE GL). Original scope: (submission → quote → bind → issue; endorsement **via the new Issue button**; cancellation (+return premium once WS11 lands); void approval; manager queue; BDX month-end; claims import + loss run).
- [ ] Burn-in, sign-off. Hourly *Staging burn-in monitor* workflow added 2026-12-16; window = 5 consecutive business days after the rehearsal, no failed health checks, all 5xx/exceptions triaged, no open P0/P1.
- (P2) Dead/inert surfaces — wire or hide (A5.9): workflow `system_events` seed, `PaymentTermsDays`/`BillingMode` consumption, LegiScan panel + permission, AI-settings unconsumed knobs, `UserDelegation` CRUD.

### WS9 — Production reporting — ✅ DONE (all six live)

### WS10 — Claims & loss runs — ✅ DONE except operational
- [ ] Import the launch program's current claims (Sedgwick) + first historical load; grant `claims.view`/`claims.manage` in Role Permissions.

### WS16 — Submission intake automation (NEW 2026-07-06; not gate-blocking)
Design: `docs/SUBMISSION-INTAKE-AUTOMATION-DESIGN.md`; build plan: `docs/SUBMISSION-INTAKE-PHASE1-PLAN.md`.
- ✅ **Phase 1 live on staging** (2026-07-13/17: d7d902a, ce69074, 410d877, 28410c8, 81d58bb, 69dfd7e, 8abfb9c, 68aa9ad). An async `IntakeWorker` renders submission PDFs (PDFtoImage, verified on the Azure Linux host) and sends them to Claude vision (`claude-opus-4-8`, `inference_geo` us). Claude detects form/page boundaries, LOBs and the quoting line and extracts fields, which are persisted to the submission. Verified end-to-end 2026-07-15 on SUB-2026-0004. Enabled (`Intake__Enabled=true`) and human-gated: a job is queued only when someone creates a submission from an inbox email (mailbox `submissionstest@longleaf-ins.com`).
- [ ] (Optional) request Anthropic **ZDR** for the org — currently running without it (no training on data, ~30-day retention, DPA via the Commercial Terms).
- [ ] Phase 2 (deferred): deliverable PDF split + filing, completeness check, account-summary doc, `.msg` un-nest, render-DPI tuning, SubmissionDetailPage intake status chip, admin kill-switch UI; remove the legacy inline Gemini extraction.

---

## 3b. Live-business workstreams

### WS11 — Return premium & financial integrity (P0, critical path to Gate B)
Unchanged core build (earned-premium calculator pro-rata/short-rate/flat, method-selection UX + authority approval, credit-invoice path with commission chargeback + SL reversal, fee-engine negative guards, premium single-source-of-truth) — see §5.1/5.2 decisions. **Scope extensions (2026-07-04):**
- [x] **Core build landed 2026-12-16:** `ReturnPremiumCalculator` (pro-rata per posted-invoice layer, short-rate = Lloyd's NMA2868 days table, rules A/B for terms over a year, flat = all written, minimum-earned % from the program/carrier/LOB setup), method selection + override-with-reason on Complete Cancellation, credit-note invoices (`CR-` prefix) with commission chargeback at the quote rates, negative carrier/fee payables, signed ledger posting, fee-engine negative guards (returns/cancellations/reinstatements move only Tax + StampingFee; minimums skipped; caps mirrored; fees fully earned). Return-premium endorsements unblocked. *Overridden returns need underwriting authority approval (decided 2026-12-16); calculated pro-rata/short-rate/flat returns do not.*
- [x] **Reinstatement accounting** (M1 ✓, built 2026-12-16; decided 2026-12-16: a reinstatement is always effective on the cancellation date and mirrors the return in full; restarting cover later is a rewrite onto a new term): the accounting mirror of the cancellation credit — re-charge premium/SL tax/stamping/commission from the reinstatement date (lapse handling: open question), invoice tied to the RN transaction so it reaches the BDX. Regression: cancel→reinstate nets to zero; CN then RN rows on the BDX.
- [ ] **Intermediary `CreatePayable` branch** (F10/PD15): direct-payable-to-broker when the flag is on (netted London flow needs nothing).
- [ ] Regression list additionally asserts: commission chargeback at the rate paid; `AppliesToFlatCancellations` semantics per Q5 once decided.

### WS12 — Surplus-lines compliance (P0 fail-closed + P1 filing surface)
Unchanged items (SL document merge; SL filing report). **Additions (2026-07-04):**
- [x] **Diligent-effort bind blocker** — DONE 2026-12-19: where the state's SL setup has `DiligentSearchRequired`, bind is hard-blocked (`DILIGENT_EFFORT_MISSING`, no bind-subject-to) until a "Diligent Effort" document is on the submission. GA has the flag off (Jeremiah 2026-12-16), so GA binds are unaffected. The post-bind Diligent Search / Affidavit tasks still fire for filing follow-up.
- [x] **Fail-closed SL tax** — DONE 2026-12-16 (`SurplusLinesComplianceGuard`): bind, policy issue and endorsement issue are blocked when no active SL setup covers the home state (the insured's state) for the program/carrier/LOB on the date (`SURPLUS_LINES_SETUP_MISSING`). Where the setup has `FilingRequired`, the filing license must be present and in date, the linked SL tax (and stamping, if linked) must be the right category, and the fee engine must actually charge them for the premium (`SURPLUS_LINES_TAX_NOT_CHARGED`).
- [x] Wire `SurplusLinesStateSetup.FilingRequired` → `quote.IsFilingState` (W17) — DONE 2026-12-16: the setup sets the flag at quote create/update and again at bind (the quote-form checkbox is gone); the endorsement invoice uses the setup's flag; policy issue is blocked on a bound flag that disagrees with the setup (`SURPLUS_LINES_FILING_MISMATCH`).
- [x] SL fee-link **category check** (W19) — DONE 2026-12-16: enforced on SL setup save (and filing setups must link an SL tax fee) and again at bind.
- [ ] Note: the fee-engine LicenseType trap that silently removes SL tax is fixed in WS5-R Batch 1.
- Shipped 2026-08-01 (supporting, not the fail-closed core): state-aware SL wording merge tags on policy docs (21c8117); post-bind Diligent Search / Affidavit follow-up **tasks** from the state setup flags (39ab3b6) — these are follow-ups (the bind blocker shipped 2026-12-19, above); dead SL-setup payee/vendor fields removed from the UI (1406470).
- [ ] (P2) Cleanup migration: drop the dormant SL-setup payee/vendor columns (`CreateFilingPayable`, `StatePayeeId`, `FilingPayeeId`, `FilingFrequency`, `FilingMethod`, `FilingPortalUrl`, `FilingDueDayOfMonth`, `FilingPaymentTermsDays`).

### WS13 — Issuance & notice compliance (P1)
- [x] Cancellation notices: enforce statutory minimums from the chart — **prerequisite: Kentucky chart rows + `NormalizeState` "KY" mapping (WS5-R Batch 4 A4.5 ✓)**; proof-of-mailing on `PolicyCancellationDetail`; additional-interest copies. **Code done 2026-12-16:** Admin > Licensing & Legal > **Notice Rules** (state / cancellation or non-renewal / reason scope / line → minimum notice + mailing days, citation). Notices below the minimum are refused (`NOTICE_BELOW_STATUTORY_MINIMUM`) and a state with no rule fails closed (`NOTICE_RULE_MISSING`); non-renewal notices are checked too. Proof of mailing (date, method, tracking #, linked proof upload) is recorded on the notice and **required to complete the cancellation** (`PROOF_OF_MAILING_REQUIRED`). Each loss payee / additional insured gets a copy of the same Doc Library notice, addressed via `{{Recipient.*}}`. **Ops: key in the GA (then AL/MS/TX) rows from the Legal Tracker before UAT cancellation tests.**
- [ ] Endorsement documents; binder/certificate at bind (decided §5.5); mandatory-form server guard.
- [x] **Producer licensing**: model ✅ DONE (F9a — per-state licenses w/ expirations, E&O fields, continuous broker agreement, admin UI, `IsQuoteReady`). **Bind-time hard block done 2026-12-16:** the agent must hold a current license for the insured's state (`AGENT_LICENSE_MISSING` / `AGENT_LICENSE_EXPIRED`), and the SL setup's company license must be current (`SL_BROKER_LICENSE_EXPIRED`); no authority override. **License Expirations** report (agent state licenses, agent E&O, company licenses). Still open: decide whether E&O limit/carrier become required; F9b attachments post-UAT.

### WS13a — Bind-integrity & compliance additions (NEW 2026-07-04, P1 Gate B)
- [x] **Subjectivities enforced at bind** (M5): mirror the PostBind gate — `BIND_REQUIREMENTS_INCOMPLETE` for incomplete Bind-stage `IsBlocker` checklist items, authority-approval override; enforce (or fold in) writeup Required conditions; render open subjectivities on the WS13 binder. **Done 2026-12-16:** quote conditions are the subjectivities. Open Bind-stage blockers and Required conditions block bind; "Bind subject to open items" needs `underwriting.authority.approve` (else an approval request is queued). Open subjectivities get a due date (default bind + 30 days), a "Subjectivities - Follow Up" task, clearance (who/when/note) from the policy page, an **Open Subjectivities** report, and `{{#OpenSubjectivities}}` / `{{#Subjectivities}}` merge blocks for a Doc Library binder. Agent notices: attach a workflow email rule (Doc Library email template) to the new `policy.subjectivities.open` event, e.g. a reminder at `SubjectivitiesDueDate-7d`; queued emails are skipped once everything is cleared.
- [ ] **OFAC/sanctions screening** (M4): Gate-B minimum = documented manual SOP + evidence on `ComplianceEvidence` at bind/payee creation; build the SDN screening service + clearance hook post-UAT (vendor vs Treasury list: open).
- [ ] Settlement-currency whitelist (M11): restrict `DefaultCurrencyCode` to USD + BDX validation row (accounting is single-currency; confirm both binders settle USD).

### WS15 — Binding-authority capacity controls (NEW 2026-07-04, Gate B)
Nothing in SIMS tracks written premium against binder authority (M2). Lloyd's binders carry section premium-income limits, per-state/class restrictions, and max line sizes — breaching them is a breach of authority and today would be invisible.
- [x] Capacity config per binder section (program › carrier › LOB, optional per-state cap, binder period, premium limit, gross or net-of-commission basis, warn/refer thresholds) — `binder_capacity_limits`, Admin › Programs & UW › Binder Capacity. **Still to do: enter the DALE and Beazley figures from the binder schedules (config only; never in code).** Max line per risk not built (follow-up).
- [x] Accumulate posted invoice premium (net of WS11 return premium, voids excluded) by policy inception within the binder period; bind dialog warns at the warn threshold (default 85%); over the refer threshold (default 100%) the bind goes to the authority approval queue (`BINDER_CAPACITY_EXCEEDED`; `underwriting.authority.approve` passes); utilization on the admin page and `GET /api/v1/reports/operations/binder-capacity`.
- [ ] **Interim before first live bind**: limits entered + SOP in `docs/BINDER-CAPACITY-SOP.md` followed.
- Open: thresholds and basis now configurable per limit (defaults 85% / 100% / gross); confirm exact binder terms (§5 Q-list).

### WS14 — Post-launch backlog (P2)
Prior list unchanged (PFC workflows, renewal worker, FNOL, treaty model pre-Brace, retention SOP, agent statements, installments). **Additions (2026-07-04):** Binder (binding-authority period) entity (F2 end-state/PD14); premium-audit provisions for payroll-rated GL (Q11 — decide before first expiries; policy wording flag earlier); mid-term BOR/producer-of-record change (M8 — stamp AgentId on invoices when built); per-policy UW-file export for coverholder audits (M9); inspections/loss-control decision (Q12, interim = PostBind checklist items); per-environment Key Vault before prod.

---

## 5. Decisions

Resolved earlier: launch scope; BDX day one; §5.1–5.9 (earned-premium ruleset, fees fully earned, SlHomeState, diligent effort, binder-at-bind, producer licensing hard block, claims valuation cadence, tiered role model, day-one reports).

**Resolved 2026-07-04:**
- **Q1 Program required** — always require a program on quotes; remove "No program". (WS5-R Batch 1)
- **Q2 Zero commission** — rare but legitimate (agent + SMM concede to win an account): absence fails closed; deliberate 0%-rate schedule rows are the supported path.
- **Q9 GL expansion states** — PA/MD/VA/KY intentionally rate on the GA loss-cost column. **NC not yet confirmed** (it is in the same GA-copy set).

**Open (full context in SETUP-AUDIT §11):**
- Q3 program sunset semantics · Q4 legacy `POL-` fallback intent · Q5 `AppliesToFlatCancellations` meaning · Q6 `WritingCompanyId` model-or-drop · Q7 quote LOB vs submission LOBs · Q8 IM AI tariff · Q10 quote-validity days/basis · Q11 premium audits mandated? · Q12 inspections mandated? · NC loss-cost confirm · payment-terms home (per-program-LOB vs carrier default, PD16) · capacity thresholds + basis · OFAC vendor vs Treasury list.

---

## 7. Sequenced path

**To Gate A (internal UAT):**
1. **WS5 Part A** (GL) — *(2026-12-14: GA numbering, package and proposal done; next = confirm GA SL tax/SL setup/UMR, then run `docs/UAT-SCRIPT.md` / T1–T18 on GA, then AL/MS/TX.)* Original order: DALE GL policy numbering → form template(s) + package (now bindable) → fee rule versions + AL/MS SL tax + TX stamping → SL setups per state → proposal template + config → lifecycle tests T1–T18. Live state and blockers: §WS5.
2. ~~**WS5-R Batch 1** (fail-closed money/identity + bind guards + require-program) before the T7–T9 bind tests.~~ ✅ DONE 2026-07-05 (`aa15a57`/`3409902`/`b3ae2fd`). Next: rest of Batch 2 (A2.1 ✅ e8b4dae) alongside the checklist; rest of Batch 3 (Issue + Start-renewal buttons ✅) before T10/T13; Batch 4 A4.5 (KY) during the per-state matrix.
3. ~~**WS2**: DocumentTemplatesController write guard~~ ✅ #28. **WS8**: ~~App Insights connection string~~ ✅ 2026-12-15; rollback rehearsal; ~~UAT script~~ ✅ `docs/UAT-SCRIPT.md`.
4. Burn-in with no open P0/P1.

**To Gate B (live business):**
5. **WS11** return premium + reinstatement ← critical path.
6. **WS12** SL fail-closed + wiring (small, with WS11) + filing report.
7. **WS7** BDX once-only + mark-submitted (before the first real DALE submission).
8. **WS13/WS13a** notices (post-KY-fix) + binder + licensing bind-block + subjectivities gate + OFAC SOP.
9. **WS15** capacity: interim report + SOP before first live bind; guard build in parallel.
10. **WS5-R Batch 4** IM corrections → **WS5 Part B** (Beazley IM) → orphan audit re-run → WS5 fully closed.
11. **WS10** operational loads; **WS8** Xero hardening before first live month-end.

Gate B = §2 checklist fully satisfied with no open P0/P1.

---

## 8. Audit history

- **8.0 / 8.1 / 8.2 (2026-06-08 and 2026-06-10)** — historical. Every High/P1 row in the 6-10 reaudit table was closed by 2026-06-15 (b9b3704, 2e79b95, f46af13, 2a76e86); statuses live in §3.
- **8.3 (2026-07-04) — setup audit**: 13 parallel review lanes (backend validation, frontend pickers, workflow coherence, data/EF, security, integrations/Xero, enum drift, QA, plan drift, missing features, toggles/defaults, seed coherence, half-built) → ~125 findings deduplicated; 18-claim adversarial verification: **16 CONFIRMED / 2 PARTIAL / 0 refuted**. Headline classes: fail-open money/identity lookups; unguarded setup lifecycle edits; dead admin knobs; rating/seed defects (IM territory, KY legal chart); ops-config gaps. All merged into WS2/WS5-R/WS6/WS7/WS8/WS11–WS13a/WS15 above. **Full detail: `docs/SETUP-AUDIT-2026-07-04.md`.**
- **8.4 (2026-07-05) — UI audit**: 6-lane parallel review, ~155 findings (`docs/UI-AUDIT-2026-07-05.md`); Batches 0–6 + Batch 7 safe slice shipped 2026-07-05/06 (see §1 "Shipped since").
- **8.5 (2026-07-24) — WS5 Part A readiness**: staging config inventory, a 6-surface create-path wall-check (no dead ends; create-order and build-first prerequisites recorded in §WS5), and T3 golden values verified at engine level (34/34).
- **8.6 (2026-11-23 / 12-02) — status refresh**: staging config re-inventoried (GA state, GA SL tax and 52 company licenses added since July; DALE GL numbering, package, fee rates, SL setups and proposal still missing). Stale plan claims corrected: client idempotency header shipped; endorsement Issue + Start-renewal buttons shipped; App Insights still unset; DocumentTemplatesController guard still open.
- **8.7 (2026-12-14) — status refresh**: PRs #4–#28 folded in (see §1 "Shipped 2026-12-08 → 12-14"). Gate A item 5 → ◐ (GA bindable); WS2 P1 closed; UAT script drafted. Remaining Gate A: GA SL tax/SL setup/UMR confirmation, GA lifecycle pass, backup/rollback rehearsal, Sedgwick claims import + role grants, burn-in.

## Appendix A — Source-plan crosswalk (additions)

| Workstream | Primary source |
|---|---|
| WS5-R setup hardening | `docs/SETUP-AUDIT-2026-07-04.md` (2026-07-04, 13-lane audit + verification) |
| WS11 reinstatement extension | audit M1 ✓; `PolicyService.cs` ReinstateAsync |
| WS13a bind integrity | audit M4/M5/M11 |
| WS15 capacity | audit M2; DALE 1729 / Beazley AFB 623/2623 binder schedules (obtain terms) |
| WS16 submission intake | `docs/SUBMISSION-INTAKE-AUTOMATION-DESIGN.md`, `docs/SUBMISSION-INTAKE-PHASE1-PLAN.md` |
| UI audit fixes | `docs/UI-AUDIT-2026-07-05.md` |

## Appendix B — Out of scope for UAT (post-launch backlog)
Unchanged from 2026-06-10, plus the WS14 additions listed above.
