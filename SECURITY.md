# Security Policy

ContractDemo is a portfolio project. Every environment holds **fictional data only**: no real contracts, companies or people.

## Supported versions

Only the latest release on `main` (the version deployed to production) receives fixes.

## Reporting a vulnerability

Please **don't open a public issue** for security problems.

Report it privately through GitHub instead: **Security → Advisories → Report a vulnerability** on this repository. Include:

- what you found and where (URL, endpoint or file)
- steps to reproduce
- the impact you expect
- the version shown in the app's footer, or the output of `/version`

You can expect an acknowledgement within 7 days. Confirmed issues are fixed on `main` and credited in the release notes, unless you'd rather stay anonymous.

## Testing guidelines

- Manual testing of the public demo is welcome. Use the demo accounts listed on the sign-in page.
- Don't run automated scanners or load tests against the production demo. It runs on free-tier resources and would simply go offline for everyone. Run the app locally with `docker compose` instead (see the README).
- Don't attempt to access other people's data, and don't attack the hosting platform (Azure) or GitHub.

## Scope

In scope: the application code in this repository, its container image, and its infrastructure-as-code.

Out of scope: denial of service, social engineering, and vulnerabilities in third-party services that aren't caused by this project's configuration.
