# 0000. Record architecture decisions

- **Status:** Accepted
- **Date:** 2026-11-27

## Context

This project is a portfolio. Reviewers want to know *why* each tool and pattern was chosen, not just what was built. Decisions so far live in the [specification](../specification.md) and in chat history, which a reader can't see.

## Decision

Record each significant decision as a short Architecture Decision Record (ADR) in `docs/adr/`, numbered in order and written from [template.md](template.md).

- An ADR is never edited to reverse a decision. A new ADR supersedes it, and the old one's status links to the new one.
- Requirement IDs (for example ARCH-01 or TH-01) link an ADR to the specification. The specification says *what* the system does, and the ADR says *why* it's built that way.

## Consequences

- New contributors and reviewers can trace the reasoning without reading the whole history.
- Writing an ADR adds a small cost to each significant change. Routine choices (library patch versions, naming) don't need one.
