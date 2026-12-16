# SIMS Internal UAT Script — DALE GL, Georgia

> **Purpose:** the staff-facing script for Gate A (internal UAT) in `docs/GO-LIVE-UNIFIED-PLAN.md`. Testers work the scripts below on the **test environment** (`sims-frontend-test`), record Pass / Fail / Blocked with a note, and log every failure in the findings table at the end.
> **Scope:** Lloyd's of London – DALE – General Liability, **Georgia only** (decided 2026-12-08). AL, MS and TX follow once GA passes. Beazley IM (WS5 Part B) is out of scope.
> **Relationship to the WS5 checklist:** `docs/WS5-COMPANY-SETUP-TEST-CHECKLIST.md` T1–T18 is the engineering proof that the program is configured correctly. This script is the same journey written for the people who will use SIMS every day, plus the daily workflows the checklist does not cover.

---

## 0. Before you start

| # | Check | Result |
|---|---|---|
| 0.1 | You can sign in with your Microsoft account and see the dashboard. | |
| 0.2 | Your role is the one you'll have at go-live (Underwriter, CSR, Accounting, Admin). Note it here: ______ | |
| 0.3 | Outbound email is redirected to the staging sink (`Email__RedirectAllTo`), so nothing reaches a real agent or insured. Confirm with the admin before sending anything. | |
| 0.4 | Use **test data only**. Prefix every insured name with `UAT -` (e.g. `UAT - Pine Ridge Logging`). Never enter a real client's name, FEIN, address or loss history. | |

**Recording results:** Pass = matched the expected result. Fail = didn't (add a finding). Blocked = couldn't run because an earlier step failed. Known gap = listed in §9 as expected behaviour today.

---

## 1. New business: submission to quote

| # | Step | Expected | Result / note |
|---|---|---|---|
| 1.1 | Create insured `UAT - <name>`, state **GA**, entity type set (LLC/Corp/etc.), mailing address. | Insured saves; Mailing Address shows on the insured page. | |
| 1.2 | Create a GL submission for that insured on program LONGLEAF → Lloyd's of London – DALE → GL. | Submission created; clearance runs. | |
| 1.3 | Create a second submission for the same insured. | Duplicate-submission clearance warning appears. Withdraw/decline the duplicate. | |
| 1.4 | On the GL submission enter coverages: Each Occurrence $1M, PCO Agg $2M, Med $5K, TRIA off. | General Aggregate auto-fills $2M; PA&I auto-fills $1M; values persist after reload. | |
| 1.5 | Add classification **97111** with payroll **$500,000**, and Logging & Lumbering limit **$1M**. | Description auto-fills; row saves. | |
| 1.6 | Create a quote on the DALE GL program and rate it. | Quote total **$8,586.63** (7,806 + 780.63 L&L). Line breakdown shows the 97111 line and `GL-END-LL`. | |
| 1.7 | Remove the payroll from the classification and re-rate. | Clear "missing exposure" error naming the row — never a $0 rate. Put the payroll back. | |
| 1.8 | Set schedule modifier 0.90 with no reason. | Rating refuses with "reason required". Add a reason; re-rate succeeds. Reset to 1.00. | |
| 1.9 | Set AI count = 3 in Additional Interests and re-rate. Then add 2 **named** additional insureds and re-rate. | First rate shows a $150 AI line; after naming two it shows $100 (named records replace the count, no double charge). | |

## 2. Proposal

| # | Step | Expected | Result / note |
|---|---|---|---|
| 2.1 | From the quote, generate the proposal. | Longleaf GL proposal from the Doc Library template: insured, limits, class rows, premium, fees and claims handler (Sedgwick) all filled; **no leftover `{{…}}` tags**. | |
| 2.2 | Email the proposal to a test agent. | Email lands in the staging sink with the PDF attached; a communication is filed on the quote. | |

## 3. Bind and issue

| # | Step | Expected | Result / note |
|---|---|---|---|
| 3.1 | Select policy forms on the quote and bind. | Bind succeeds. Policy number follows **LLY-GL-{YY}-{#####}-00** with YY = the policy's effective year. | |
| 3.2 | Open the invoice. | Invoice is **Posted**; premium = quote total; **GA surplus lines tax line present with the correct amount** (record the amount); commission stamped. | |
| 3.3 | Issue the policy (preview, then Issue). | Packet contains the GA package forms (GA SL notice LMA9043, NMA2868, dec CG DS 01 10 01, schedules, mandatory exclusions). Dec premium = invoice premium. NMA2868 "Dated" = issue date. No leftover tags. | |
| 3.4 | Check the issued packet for blanks. | Form of business, mailing address, limits, class schedule and locations filled. Record any blank field and which form. | |
| 3.5 | Post-bind tasks. | Expected follow-up tasks appear (e.g. Diligent Search / Affidavit where GA requires them). | |

## 4. Mid-term changes

| # | Step | Expected | Result / note |
|---|---|---|---|
| 4.1 | Policy → **Endorse** → start a draft. Add a classification or raise payroll, then re-rate the draft. | Draft opens at the policy's current annual premium; preview shows the change list and a pro-rata additional premium in whole dollars. | |
| 4.2 | Issue the endorsement. | New policy version; invoice for the additional premium; IL 12 01 Policy Changes document generated with "In consideration of the premium $…" and the change list. | |
| 4.3 | Start a draft that **lowers** premium. | Preview calculates the return, but issuing is blocked (return premium accounting is not built — known gap §9). | |
| 4.4 | Issue a cancellation notice. | Pending cancellation transaction + notice document; policy stays active until completed. | |
| 4.5 | Complete the cancellation (on a separate test policy). | Policy status flips to Cancelled. Accounting books **nothing** — known gap §9; record it, don't chase. | |
| 4.6 | Policy → **Start renewal**. | Renewal quote created on the current GL_v2 rate version; on bind the renewal keeps the base number and ends **-01**. | |

## 5. Accounting

| # | Step | Expected | Result / note |
|---|---|---|---|
| 5.1 | Billing → find the new-business invoice (filter by policy). | Invoice listed; receivable, carrier payable and commission rows match. | |
| 5.2 | Record a receipt for the full amount and apply it. | Invoice shows Paid; cash application recorded; ledger balanced. | |
| 5.3 | Accounting → Xero Account Map. | Every SIMS GL account used above has a Xero mapping (1100 Trust → clearing account, not the bank). | |
| 5.4 | Period Close page. | Loads without error. | |

## 6. Bordereaux month-end

| # | Step | Expected | Result / note |
|---|---|---|---|
| 6.1 | Bordereaux Workbench → premium preview for the bind month. | Each transaction appears in the **later of its effective date and invoice date** (e.g. an endorsement effective 1/1 billed 2/1 reports in February; one effective 6/15 billed in December reports in June), with gross, commission and net-due-carrier. | |
| 6.2 | Create the run, then export. | London BDX + Account Current XLSX download; UMR and coverholder fields filled; validation summary clear. | |
| 6.3 | Create a second run for the same month. | Run #2 is created; run #1 is unchanged. Note whether the same items appear again (they will today — known gap §9). | |

## 7. Reports, dashboard, claims, loss runs

| # | Step | Expected | Result / note |
|---|---|---|---|
| 7.1 | Reports → Written premium; Pipeline funnel; UW workload. | The UAT bind appears under DALE / GL / GA; funnel counts submission → bound. | |
| 7.2 | Dashboard. | Bound-premium figure and task cards reflect the work above. | |
| 7.3 | Policy → Loss Run → PDF. | Landscape loss run PDF from the "Loss Run" Doc Library template; "no claims" is fine before the claims import. | |
| 7.4 | Claims list (users with `claims.view`). | Page loads; users without the permission can't see it. | |

## 8. Roles and access

| # | Step | Expected | Result / note |
|---|---|---|---|
| 8.1 | Sign in as an Underwriter (non-admin). | Sees submissions, quotes, policies, reports; cannot open Admin pages. | |
| 8.2 | As a CSR. | Can create/edit insureds and notes; cannot bind or issue. | |
| 8.3 | As a user without **Manage Document Library Templates**. | Can generate documents, but cannot create, save or delete Doc Library templates. | |
| 8.4 | Tasks: reassign a task and set out-of-office. | Reassignment email lands in the sink; new tasks route around the out-of-office user. | |

---

## 9. Known gaps — expected today, don't log as new findings

- **Return premium** (negative endorsements, cancellations, APD/IM deletions) is calculated but blocked or books zero accounting until WS11.
- **Reinstatement** books no accounting (WS11).
- **Bordereaux** can report the same item on two runs; there is no "mark submitted" yet (WS7).
- **Producer licensing, subjectivities and SL tax** are not hard bind blocks yet (WS12/WS13/WS13a). If 3.2 shows no SL tax line, that *is* a finding for the GA config.
- **Binder capacity** is not tracked (WS15) — monitor written premium manually.
- **Xero sync** fails until GL accounts are mapped (5.3).

## 10. Findings log

| # | Script step | Tester | What happened | Expected | Severity (P0/P1/P2) | Status |
|---|---|---|---|---|---|---|
| | | | | | | |

**Sign-off:** UAT exits when every step above is Pass or Known gap, and no P0/P1 finding is open. Tester ______ Date ______ · Owner ______ Date ______
