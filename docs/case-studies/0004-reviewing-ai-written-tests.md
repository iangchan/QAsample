# Case study 0004: reviewing the user-management tests an AI wrote

> **Date:** 2026-12-13 · **Status:** tests revised in `6892f42` and `a6615a9`; revised suite passing on dev 0.2.10 apart from the known bugs (see [Outcome](#outcome))
> **Evidence:** the original tests, [`c73842c`](https://github.com/iangchan/QAsample/commit/c73842c) · the revisions, [`6892f42`](https://github.com/iangchan/QAsample/commit/6892f42) and [`a6615a9`](https://github.com/iangchan/QAsample/commit/a6615a9)

## Summary

The Playwright tests for Admin › Users were written by an AI coding assistant (Claude Code) and reviewed by the project's owner. They ran green apart from the two real bugs they found, followed the suite's conventions, and looked complete. Reading them against the spec showed four problems that a passing run can't show:

1. **A test checked the seed data, not the app.** The user list test asserted that `admin1` was Active and `inactive.user` was Deactivated. That only proved how those accounts were seeded, and it implied a rule that doesn't exist: that Admin accounts must be active.
2. **A test depended on a seeded account for no reason.** The duplicate user name test collided with `author1`, so it would break if the seed changed, although the rule has nothing to do with seeded users.
3. **A state change was checked in one place only.** The deactivation test (RB-07) checked the user's own page, but never the user list, which shows the same status for every user.
4. **Display coverage was one example, not every combination.** The user list can show five roles, one dual role and two statuses. The tests checked a few of them, picked from whatever happened to be seeded.

The fix separated two questions the original tests had blurred: **can the list display every combination** (a completeness check, over a seed built for it), and **does the list follow a change** (a transition check, on a user the test creates).

## What happened

| Step | Change |
|---|---|
| AI writes the tests (`c73842c`) | 15 tests over the user list, create, edit and deactivate flows. They find that demo accounts are editable (DM-02). The owner had seen a different bug, that the new-user form accepts dotless email domains such as `user@localhost`, and the dotless-domain tests were added after the owner named it. Both bugs are the subject of case study 0002 |
| Owner review 1 | "You're really just testing the seeding." The list test is rewritten to create a user with two roles, check it's listed as Active, deactivate it and check it's listed as Deactivated. The duplicate-name test now creates the user it collides with. A new test shows an Admin account can be deactivated while another Admin is active (RB-06). Committed as `6892f42` |
| Owner review 2 | RB-07 must also check the user list: Active after creation, Deactivated after deactivation, Active after reactivation |
| AI recommendation, rejected | With RB-07 now checking the list, the AI proposed deleting the list test as redundant. The owner disagreed: one test should show that **every status is possible**, the other that **changes are displayed** |
| Owner review 3 | The seed gets an active and a deactivated account for every role and for Author + Approver (SD-01). The list test checks all 15 accounts. `inactive.user` is removed as redundant. Committed as `a6615a9` |

## Why the problems got through

- **Passing tests look finished.** Every flaw above is in what the tests *don't* check, or in why they check it. None of them causes a failure, so no test run would ever flag them.
- **Reading the seed is the easy route.** Seeded accounts are already there with known roles and statuses, so a test that reads them is short and needs no setup. The cost is that the test stops describing the app and starts describing the seed.
- **One example felt like coverage.** Each flow was tested once, on the most obvious path. Checking every combination of roles and statuses takes deliberate test design: a seed built as a matrix, and a loop over it.
- **The tester's reasoning has to be checked too.** The AI's proposal to delete the list test was internally consistent but wrong. It saw two tests touching the same page as duplicates, missing that they answer different questions.

## Resolution

| Question | Test | Data |
|---|---|---|
| Can the list show every role and status combination? | User list › shows every role and status combination | The seed: an active and a deactivated account for each role and for Author + Approver, listed in `seededAccounts` ([data/users.ts](../../tests/ContractDemo.E2E/data/users.ts)) |
| Does the list follow a change of status? | Deactivate user (RB-07) | A user the test creates, checked on its own page and in the list at each step |
| Can an Admin be deactivated? | Deactivate user › an Admin account can be deactivated… (RB-06) | A created Admin, while `admin1` stays active |
| Is a duplicate user name rejected? | Create user › rejects a user name that is already taken | A created user, whose name the test then reuses |

Two conventions came out of the review, now in the spec file's header comment:

- **Tests that change users create their own**, so they never depend on, or disturb, seeded accounts.
- **Tests read the seed only where the seed is the point**: the combination matrix (SD-01) and the demo-account rules (DM-02).

The list test uses soft assertions, so a failing run reports every wrong row, not just the first.

## Outcome

`a6615a9` was pushed on 2026-12-13 and [deploy run 49066969690](https://github.com/iangchan/QAsample/actions/runs/49066969690) put it on dev as 0.2.10, with the new seed. The full suite then ran against dev in Chromium: **33 passed, 4 failed**.

- The new **every role and status combination** test passed for all 15 seeded accounts.
- The revised **RB-07** test passed, with the list showing Active, Deactivated and Active again.
- The new **RB-06** test passed.
- The 4 failures are the known bugs from case study 0002: the two dotless email domains, DM-02, and the demo lockout test, which depends on the same demo-account flag as DM-02. They're expected to pass once those are fixed.

## What this demonstrates

- **Review tests for intent, not just results.** A test can pass and still assert the wrong thing. Ask of each assertion: if this failed, what would it mean about the app?
- **Separate completeness from transitions.** "Every state can be shown" and "a change is shown" are different properties. They need different data: a fixed matrix for the first, a fresh subject for the second.
- **Make the test data a design choice.** The seed now exists partly to give the tests every combination, and the spec (SD-01) says so, so a change to the seed is visibly a change to coverage.
- **AI-written tests need the same review as human-written ones.** The assistant wrote consistent, conventional tests quickly, and found a real bug. It also took the easy route on test data and once argued for removing coverage. The owner's knowledge of what the screens must show is what closed those gaps.

## Gaps and follow-ups

- **Other pages may have the same pattern.** Other list pages (contracts, approvals) haven't been reviewed for one-example coverage yet.
- **The matrix is kept in two places.** It lives in the seeder (C#) and in `seededAccounts` (TypeScript). A change to one without the other fails the list test, which catches it, but only on an E2E run.
