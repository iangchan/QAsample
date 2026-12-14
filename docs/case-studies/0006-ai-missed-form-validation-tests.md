# Case study 0006: the validation tests an AI didn't write

> **Date:** 2026-12-13 · **Status:** fixed in `e2f2c1d`, deployed to dev as 0.2.14; full suite passing on dev
> **Evidence:** the tests and fixes, [`e2f2c1d`](https://github.com/iangchan/QAsample/commit/e2f2c1d) · the deploy, [run 49179439537](https://github.com/iangchan/QAsample/actions/runs/49179439537) · the specs named below, under [tests/ContractDemo.E2E/tests](../../tests/ContractDemo.E2E/tests)

## Summary

An AI coding assistant (Claude Code) was asked to build E2E tests for the contract lifecycle and for notifications. It wrote 29 tests that covered every transition, the approval rules, separation of duties, renewals and who is notified of what. They all passed, and the assistant reported the work as done.

The project's owner reviewed the tests before committing, and asked one question: **where is the test that the title is required?** There was none. The suite had one form validation test (end date before start date). None of the contract form's other field rules were tested.

The assistant then wrote validation tests for the contract form, and those found two bugs. The owner asked whether the other forms had been checked. They hadn't. Going through every form in the app, and writing the missing tests, found three more problems.

| # | Problem | Where | Found by |
|---|---|---|---|
| 1 | A date typed as `01/02/2027` was saved as 2 January 2027, whatever the user meant | Contract form | Contract form tests |
| 2 | Errors were reported in rounds: fix the empty title, submit, and only then be told the term is too long (breaks CT-06) | Contract form | Contract form tests |
| 3 | The same early return: the new-user form showed the server's rules (roles, email domain, password containing the user name) only after its own checks passed | New-user form | Reading the controller while listing every form's rules |
| 4 | Renewing with a badly formatted or empty date said "The new end date must be after the current end date." The date had arrived as 0001-01-01 | Renew | Renewal date tests |
| 5 | A search filter that couldn't be read gave an error that didn't name the filter, and the typed text disappeared | Contract search | Search tests (made visible by fix 1, which stopped the silent reinterpretation) |

The same rule also read differently depending on whether the browser or the server caught it, for example "The field Value (USD) must be between 0 and 10000000." against "Value must be between 0.00 and 10,000,000.00.". All five problems and the wording are fixed, each with a test.

## What happened

| Step | What happened |
|---|---|
| Request | "Let's build the E2E testing for the contract lifecycle and the notification testing at the same time." |
| AI writes the tests | 18 lifecycle tests, 6 notification tests and 5 clock-driven tests. They find a real bug: a Reviewer who returned a contract landed on "Not found" (spec UI-07). The full suite passes in Chromium and Firefox |
| AI reports done | The report lists the coverage and asks to commit |
| Owner review 1 | "Are you remembering to check validations? I don't see anything that checks that the title field is required." |
| AI writes contract form tests | 33 tests: each of 18 field rules checked as a user meets it and on the server, plus the limits themselves. Bugs 1 and 2 found and fixed |
| Owner review 2 | "Did you go over other validation forms within the app? Like the contract search, new user creation, etc." |
| AI lists every form | A table of every form, what it validates, and what the tests already covered. The user form, sign-in, search, and the comment, reason and renewal-date inputs each had only their headline rules tested |
| AI writes the rest | 66 more tests across those forms. Problems 3 to 5 fixed |

## Why the tests were missed

- **The request named flows, and validation isn't a flow.** "The contract lifecycle" reads as states and transitions, so the assistant tested states and transitions. A tester would treat the forms that start each flow as part of it. The assistant took the request literally.
- **Unit tests made the rules look covered.** The domain rules, such as title length and value range, have unit tests (`ContractValidationTests`). But every bug found here was in the web layer: how a value is read from the form, what the controller does when the form's own checks fail, and what the page shows. Unit tests can't see any of that. Only a test through the real form can.
- **A passing suite looked finished.** Missing tests never fail, so nothing in a green run points at them. Case study [0004](0004-reviewing-ai-written-tests.md) found the same thing about what tests check. This time it was about which tests exist at all.
- **The first fix stayed as narrow as the question.** Asked about the title, the assistant covered the contract form and stopped. It applied the lesson to the rest of the app only when asked a second time.

## Resolution

Every form now has a validation spec built the same way:

- **Rules are a table.** Each row is a rule: the input that breaks it, the field the error belongs to, and the exact message.
- **Each rule is checked twice.**
  - As a user meets it: the error appears on that field and no other, and nothing is saved. Whether the browser or the server catches it is left to the app.
  - On the server, with the browser's checks bypassed by posting the form directly (as a script or a crafted request would). This checks the exact message, because the server is what actually protects the data.
- **The limits themselves are accepted.** For example 3 and 200 characters, $0.00 for an NDA, exactly 10 years, and a 2,000-character comment.
- **Fields that cap typed text are tested for the cap**, and the server is tested with the cap removed.
- **Several broken fields at once** must all be reported, and what was typed kept (CT-06).

| Form | Spec | Tests per browser |
|---|---|---|
| New and edit contract | [contract-form-validation.spec.ts](../../tests/ContractDemo.E2E/tests/contracts/contract-form-validation.spec.ts) | 33 |
| Comments, termination reason, renewal date | [contract-action-validation.spec.ts](../../tests/ContractDemo.E2E/tests/contracts/contract-action-validation.spec.ts) | 20 |
| New user, edit user's roles | [user-form-validation.spec.ts](../../tests/ContractDemo.E2E/tests/admin/user-form-validation.spec.ts) | 32 |
| Sign in | [login.spec.ts](../../tests/ContractDemo.E2E/tests/auth/login.spec.ts) | 3 new |
| Contract search | [contract-search.spec.ts](../../tests/ContractDemo.E2E/tests/contracts/contract-search.spec.ts) | 11 new |

The sign-in tests also compare the wrong-password message with the unknown-user message. Before, they were only checked for being visible, which doesn't prove AUTH-07: that a failed sign-in never reveals whether the account exists.

## Outcome

The full suite runs in Chromium and Firefox against the local stack: **346 passed, 2 skipped** (both skips are unrelated and expected). That's up from 154 passed before validation was covered. The 185 unit tests pass. The spec is at v0.23, with the user field rules written down in §4.2.

`e2f2c1d` passed CI and was deployed to dev as 0.2.14 by [deploy run 49179439537](https://github.com/iangchan/QAsample/actions/runs/49179439537). Against dev:

- **Full suite, Chromium and Firefox: 348 passed, none skipped.** The deployed-footer check, skipped locally, runs there.
- **Isolated suite: 6 passed.** This includes the daily-job tests (activation, expiring soon, expiry, auto-renewal and the 10-year cap), their first run on dev.

## What this demonstrates

- **A tester's checklist includes the inputs, not just the paths.** For every form: required fields, lengths at and past each limit, formats, rules between fields, and all errors at once. Each must be checked as a user meets it and on the server.
- **Test each rule at the layer where it can break.** A rule with unit tests can still be broken by how the web form reads its input or reports its error. That's where all five problems here were.
- **Ask "where else?" after every gap.** A gap found in one form is a reason to check every form. Here, the second look found as many problems as the first.
- **Review AI-written tests for what's missing, not just for what's there.** The assistant wrote conventional, passing tests quickly and found a real bug. It didn't notice a whole category it hadn't covered. The owner's habit of asking "where's the test for X?" is what found it, twice.

## Gaps and follow-ups

- **The API's own validation has no E2E tests.** These tests go through the web forms. The REST API reports the same rules as `400` responses, and nothing tests those through HTTP yet.
- **The browser's own wording still varies.** When the browser's validation script catches a rule first, a few of its messages ("Please enter a value less than or equal to 180.") differ from the server's. The tests check where those errors appear, not their text.
