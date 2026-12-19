# 0008. Keep admin functions out of the REST API

- **Status:** Accepted
- **Date:** 2026-11-26
- **Related:** RB-08, API-04, ARCH-01

## Context

Admins manage users and roles and can read the global audit log. Exposing these through the REST API would make them reachable by any script holding a token, which widens the attack surface of the most privileged functions for no product benefit.

## Decision

Admin functions are available **only through the web UI**. The REST API has no admin endpoints, and paths such as `/api/v1/users` return 404, the same as any unknown route.

## Consequences

- A stolen or leaked API token can't be used to grant roles or deactivate users.
- The admin rules still live in the Application layer, so unit and Playwright tests cover them. Bruno doesn't. (Integration tests were planned here too; [0022](0022-no-integration-test-layer.md) dropped them.)
- A test asserts that admin-style API paths return 404 (API-04), so the boundary can't regress silently.
