# Binder capacity SOP (WS15)

How SMM keeps written premium inside each binding authority's premium income limit.
Binder figures (limits, periods, references) live only in SIMS configuration, never in this repo.

## Set up (once per binder period)
1. Admin › Programs & UW › **Binder Capacity** › Add limit.
2. Pick the binder section (program › carrier › line of business).
3. Enter the binder reference (e.g. the UMR), the period start and end from the binder schedule, and the premium income limit.
4. Leave State blank for the section aggregate. Add a separate limit per state only where the binder caps a state.
5. Basis: gross written premium unless the binder states the limit net of commission.
6. Thresholds: warn at 85% and refer over 100% unless the binder or management sets other points.
7. When the binder renews, add a new limit for the new period. Periods for the same section and state cannot overlap.

## How SIMS counts premium
- Every posted invoice on a policy under that program, carrier and line counts, including endorsements; return-premium invoices reduce the total; voided invoices are ignored.
- A policy counts in the binder period that contains its effective (inception) date.
- A state cap uses the insured's state.

## At bind
- The bind dialog shows a warning once the bind would take a binder to the warn threshold.
- Past the refer threshold the bind is stopped and an authority approval request is raised in the authority approval queue. A user with underwriting authority approval can bind; record why in the approval notes (e.g. the lead underwriter agreed an increase).

## Monitoring (before the first live bind and monthly after)
1. Open Binder Capacity (or the `operations/binder-capacity` report) at each month-end with the bordereaux.
2. Any binder at Warning: tell management and the lead underwriter and agree whether to ask for more capacity.
3. Any binder Over limit: stop new binds on that section until an increase is agreed in writing; file the agreement with the binder.
4. Reconcile the written figure to the bordereaux gross premium for the same period; investigate differences.
