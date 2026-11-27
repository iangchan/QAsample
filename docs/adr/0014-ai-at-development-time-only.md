# 0014. Use AI at development time only

- **Status:** Accepted
- **Date:** 2026-11-24 (division of work clarified 2026-11-26)
- **Related:** README "How this was built"

## Context

Part of what this portfolio shows is working effectively *with* AI. But the live app will be used by recruiters and other visitors, and I'm paying for it myself. AI features that call a model at runtime would cost money with every visit, and they'd make the app's behaviour non-deterministic and harder to test.

## Decision

- **No AI features in the app.** Nothing calls a language model at runtime.
- **AI as a development tool:**
  - An AI coding assistant (Claude Code) drafted the specification and the application code, under my direction and review. The speed of that is part of the story.
  - The test automation, test reporting, CI/CD pipeline and infrastructure are my own work, because they're what the portfolio is meant to demonstrate.
  - Later: AI-assisted test generation from the spec or OpenAPI description, and self-healing locators that **propose fixes as pull requests** for me to review. Never automatic changes at runtime.

## Consequences

- Running the app costs no tokens, and its behaviour stays deterministic and fully testable.
- The README states clearly which parts were AI-drafted and which are my own, so reviewers can judge the work honestly.
- Anything AI produces goes through the same review and pull request process as any other change.
