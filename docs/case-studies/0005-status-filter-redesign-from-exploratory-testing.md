# Case study 0005: a better status filter, found by using the page

> **Date:** 2026-12-13 · **Status:** changed and passing on the local stack; not yet committed or deployed
> **Evidence:** screenshots in [`evidence/0005/`](evidence/0005/), taken on the local stack with the same seed data and searches before and after the change
> **Note:** the screenshots show the page as it was on 2026-12-13. Its labels have since moved to Title Case (spec UI-08, 2026-12-21), so "Any status" now reads "Any Status", and "Pending approval" reads "Pending Approval".

## Summary

The contract list's filters had just been extended for audits (SR-01, spec v0.21), and the new E2E tests for them passed. The project's owner then opened the page on the local stack and used it the way an auditor would. Two things were wrong that no test had flagged, because the tests were written against the page as it was built:

1. **The status filter hid its own state.** It was a multi-select list box three rows tall. Selected statuses scrolled out of view, so with Expired and Terminated selected the box showed *Pending approval, Approved, Active* and half of *Expired*. Selecting more than one status needed Ctrl or Shift, which the page never mentioned.
2. **Dates were in two formats.** The table showed `2026-11-13`, but the date filters showed `dd/mm/yyyy`, the browser's locale format for its native date picker. A user copying a date from the table into a filter had to reorder it.

The status filter is now a dropdown with a **+** button, and the selected statuses are listed beside it as badges, each with **×** to remove it, on a row of their own. Every date is shown and entered as `YYYY-MM-DD` (new spec rule UI-06).

## Before and after

**Before: an audit search** (Expired and Terminated contracts that ended between 2020-01-01 and 2026-12-31). The two selected statuses can't be seen, the date filters read `01/01/2020` and `31/12/2026` while the results read `2026-11-13`, and a stray red dot sits under the form.

![Before: an audit search](evidence/0005/before-contracts-filtered.png)

**After: the same search.** The selected statuses are listed by name in their status colours, and the date filters match the table.

![After: the same search](evidence/0005/after-contracts-filtered.png)

**Before: the page as it opens.** The status box shows three of seven statuses with no hint that more can be selected, and dates in the table break across lines (`2026-12-` / `27`).

![Before: the page as it opens](evidence/0005/before-contracts.png)

**After: the page as it opens.** "Any status" says what no selection means, the date placeholders show the format to type, and dates and references stay on one line.

![After: the page as it opens](evidence/0005/after-contracts.png)

## What happened

| Step | Change |
|---|---|
| Audit filters built and tested (`fc4bb42`) | Counterparty, value, date range, owner and "Needs my action" filters. E2E tests drove the status box with Playwright's `selectOption(['Expired', 'Terminated'])` and passed |
| Owner tests the page by hand | Finds the status box hides its selections and needs Ctrl/Shift, and that date filters and table dates use different formats. Asks for a dropdown with +, a list of the selected statuses beside it on a third row, and `YYYY-MM-DD` everywhere |
| Before screenshots | Taken first, so the case study shows the page the owner saw |
| Change | Status picker and badges; text date inputs with a `YYYY-MM-DD` pattern and placeholder on the filters, the contract form and the renew form. While comparing the screenshots, two smaller defects turned up and were fixed: the empty error summary rendered as a red dot, and table dates and references wrapped mid-value |
| Tests | The status filter and date tests moved to `contracts/contract-search.spec.ts` and now act as a user does: pick a status, press +, press ×. Full suite passes on the local stack in Chromium and Firefox |

## Why the tests didn't catch it

- **Automation doesn't use the page the way people do.** `selectOption` sets several options on a multi-select in one call. It never needs Ctrl, never scrolls, and never has to see which options are selected. Every test passed while the control was hard for a person to use.
- **The tests asserted what was built, not whether it was usable.** They checked that a status filter existed and filtered correctly. Nothing in the spec said selections must be visible or that dates must be entered in the format they're shown in, so nothing tested it. Both are now spec rules (SR-01, UI-06), which gives the tests something to hold the page to.
- **Native controls vary by browser and locale.** The date picker's format comes from the browser, not the app. A test run in one locale never sees what a user in another sees.

## How the new design is tested

The new tests describe the behaviour the owner asked for, so a regression to the old control would fail them:

- With nothing selected the filter says **Any status**, and the picker offers all seven statuses.
- **+** lists the status beside the picker, removes it from the picker, and filters the results to it.
- **×** removes the status from the list, puts it back in the picker, and widens the results.
- Adding and removing statuses keeps the other filters' values.
- All seven statuses can be selected at once, leaving the picker empty.
- Every date filter is a text field with the `YYYY-MM-DD` placeholder, and every date in the table matches `YYYY-MM-DD`.
- A typed date range filters the list and stays in the form.

The + and × buttons submit the form, so the filter works without JavaScript and each change is a URL that can be bookmarked or shared, as before.

## Lessons

- **Use the page by hand after the tests pass.** Exploratory testing found problems a green suite can't: a control that works but is hard to use, and inconsistencies between parts of a page.
- **Turn a usability finding into a rule, then a test.** "Selected statuses are always visible" and "dates are entered as they're shown" are now in the spec, so the tests can hold the page to them.
- **Take the before screenshot before changing anything.** It's the only record of what the user saw, and comparing before and after screenshots turned up two more defects.
