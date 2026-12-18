## Summary

<!-- What does this change do, and why? -->

## Requirements

<!-- Spec requirement IDs this implements or changes, e.g. LC-05, BR-03. Write "none" for tooling-only changes. -->

## Type of change

- [ ] Feature
- [ ] Bug fix
- [ ] Tests only
- [ ] Pipeline / infrastructure
- [ ] Documentation / specification

## Testing

- [ ] Unit tests added or updated
- [ ] Integration tests added or updated
- [ ] API (Bruno) or UI (Playwright) tests added or updated
- [ ] Tests reviewed for missing categories, not just failures: validation, security (injection, mass assignment, headers), accessibility, concurrency (case studies 0006, 0008)
- [ ] Ran locally with `docker compose`
- [ ] For configuration, header, TLS or infrastructure changes: checked against a deployed environment, not only locally (case study 0009)

<!-- Describe anything tested manually, and anything deliberately not tested. -->

## Checklist

- [ ] The specification is updated if behaviour changed (including its change history)
- [ ] Database migrations are backward-compatible with the previous release (spec DB-03)
- [ ] No secrets, real personal data or real contract data committed
- [ ] New UI elements have `data-testid` attributes (spec UI-01)
- [ ] If the Dockerfile's `COPY` lines changed, `scripts/ci/image-inputs.sh` lists the same paths (CI-07)
