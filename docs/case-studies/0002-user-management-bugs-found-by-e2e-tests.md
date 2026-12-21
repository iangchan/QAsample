# Case study 0002: two user-management bugs, caught by failing tests before the fix

> **Date:** 2026-12-12 to 2026-12-13 · **Status:** fixed and passing on the local stack; not yet committed or deployed (see [Outcome](#outcome))
> **Evidence:** [Playwright run against dev 0.1.19](evidence/0002/playwright-run-2026-12-12.txt) · [dotless email accepted](evidence/0002/dotless-email-localhost-accepted.png) · [demo account editable](evidence/0002/demo-account-editable.png) · failing tests committed in [`c73842c`](https://github.com/iangchan/QAsample/commit/c73842c)
> **Note:** the screenshots show the app as it was on 2026-12-12. Its labels have since moved to Title Case (spec UI-08, 2026-12-21), so "Save roles" now reads "Save Roles".

## Summary

The Admin › Users screens had two bugs, each against a written requirement:

1. **The new-user form accepted email addresses on dotless domains**, such as `user@localhost` or `user@example`. Every user is a person, so their address should be on a real, dotted domain. The project's owner spotted this by using the form.
2. **Demo accounts could be edited and deactivated**, against DM-02. The check existed in the app and had unit tests, but the seeder never marked any account as a demo account, so the check never ran. The E2E tests found this one.

The work followed a test-first order: the failing tests were committed first, as evidence of the bugs, and the fixes came later in their own change. That way the history shows the tests catching the bugs, not just passing after them.

## What happened

| When | Event |
|---|---|
| 2026-12-12 | Before the tests were written, the owner noticed the new-user form accepted a dotless domain and asked whether the tests would find it |
| 2026-12-12 | The AI-written E2E tests found a different bug: `viewer2`, a seeded demo account, could have its roles changed and be deactivated (DM-02) |
| 2026-12-12 | The owner named the dotless-domain bug. Tests for `@example` and `@localhost` were added; against dev 0.1.19, both failed along with DM-02 ([run](evidence/0002/playwright-run-2026-12-12.txt)). The form showed "User e2e.df2f4586 created." for `@localhost` |
| 2026-12-12 | The failing tests and evidence were committed as `c73842c`, with no fix |
| 2026-12-13 | A third failing test joined them: AUTH-05 exempts demo accounts from lockout, and the lockout test showed `viewer2` still locked after 5 failures, for the same reason as DM-02 |
| 2026-12-13 | Both bugs fixed (below). On dev, the four failing tests still fail until the fix is deployed |

## Why they happened

### Dotless email domains

The form validated the address with ASP.NET's `[EmailAddress]` attribute, which only checks for a single `@` with text either side. `user@localhost` is a valid address by the standards, since a mail server can deliver to a host name. No rule said that users' addresses must be on a public domain, so nothing checked for one. The spec had no rule for it either.

### Demo accounts

DM-02 was built in three places that each looked complete:

- the `IsDemoAccount` column, defaulting to false (§5);
- the service check, `RequireNotDemo`, with a unit test that passed because the test created its own demo user;
- the edit page, which disables the controls and shows a notice for demo accounts.

Nothing set the flag to true. The unit test checked the rule given a demo account, and nothing checked that any demo account existed. Only a test against the real, seeded app could see the gap.

## Resolution

**Dotless domains: new requirement AUTH-08** (spec v0.20). A user's email address must be on a dotted domain. `UserAdminService.CreateAsync` now rejects an address whose domain doesn't have two or more non-empty labels, and shows "Enter an email address on a full domain, like name@example.com." The rule is in the application service, not the form, so it holds for any future way of creating users. Unit tests cover `@localhost`, `@example`, a leading, trailing or doubled dot, and a missing domain, plus accepted addresses such as `first.last@mail.example.co.uk`.

**Demo accounts: the seeder sets the flag** (DM-02, spec v0.20). Every seeded account is now a demo account, not one per role: all of them share the seed password, which the demo site makes public, so any of them could be locked out or edited by a visitor. This also turns on the AUTH-05 lockout exemption, which depended on the same flag.

## Outcome

Unit tests pass (8 of them new for AUTH-08). Against the local compose stack built from the fix, the full E2E suite passed on 2026-12-13, including the four tests that had failed:

- Create user › rejects an email address on a dotless domain (`@example` and `@localhost`)
- Edit user › demo accounts can't be changed (DM-02)
- Account lockout › never locks a demo account, whose password is public (AUTH-05)

The run against dev, once the fix is deployed, will be recorded here.

## What this demonstrates

- **Commit the failing test before the fix.** The history then shows what was broken and how it was caught, and the same test proves the fix.
- **A rule can be implemented and still never apply.** The demo-account check, its unit test and its UI were all correct. The data that switched it on was missing. End-to-end tests over the real seed found what unit tests over hand-built data couldn't.
- **Exploratory use still finds what tests miss.** The dotless-domain bug was found by a person using the form, because no requirement described it. The fix added the requirement as well as the check.

## Gaps and follow-ups

- **Existing users aren't rechecked.** AUTH-08 applies when a user is created. There's no way to change a user's email yet, and the seeded addresses are all on `example.test`.
- **Prod's sign-in page doesn't list the demo accounts yet** (DM-01), so the public-password reasoning applies once prod exists.
