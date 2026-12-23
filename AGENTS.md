# AGENTS — Mandatory Instructions for AI Coding Agents

Read this file before inspecting or editing the NOVA repository.

## Required Pre-Change Reading
1. Read [`README.md`](README.md), [`PROJECT_STATUS.md`](PROJECT_STATUS.md), [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md), and [`ROADMAP.md`](ROADMAP.md) before making any changes.
2. Inspect the actual implementation files involved before proposing replacements or refactors.

## Non-Negotiable Engineering Rules
3. Preserve all existing working features and user data (settings, DPAPI-encrypted keys, vault, memory, tasks). Do not delete legacy code (`WindowsNotch/`) until unified parity is verified.
4. Avoid unrelated UI redesigns while fixing bugs, restoring baselines, or modifying core services.
5. Never delete, skip, or weaken tests to make CI pass.
6. Never weaken security controls (`NovaToolActionGate`, `NovaModuleRegistry`, `NovaSecretRedactor`, `NovaPromptInjectionShield`, `NovaUpdateSecurity`) to make tests pass.
7. Never store API keys or secrets in plaintext, source code, URL query strings, skill packages, or logs.

## Required Documentation Updates
8. Update [`docs/development/CHANGE_IMPACT_LOG.md`](docs/development/CHANGE_IMPACT_LOG.md) for every meaningful code, workflow, or governance change.
9. Update [`CHANGELOG.md`](CHANGELOG.md) under `[Unreleased]` whenever user-visible functionality, behavior, or security changes.
10. Update [`FEATURE_MATRIX.md`](FEATURE_MATRIX.md) whenever a feature's implementation, test, or runtime verification status changes.
11. Update [`TEST_REPORT.md`](TEST_REPORT.md) after executing tests or CI verification (with exact commands, exit codes, and counts).
12. Update [`PROJECT_STATUS.md`](PROJECT_STATUS.md) when the active phase, blockers, or overall health changes.
13. Update [`DECISIONS.md`](DECISIONS.md) when making a lasting architectural decision.

## Evidence, Honesty & Release Discipline
14. Use only the strict status values: `NOT_STARTED`, `PLANNED`, `IN_PROGRESS`, `IMPLEMENTED`, `TESTED`, `VERIFIED`, `BLOCKED`, `REGRESSION`. Never label code `VERIFIED` merely because it compiles, and never invent test results, commit hashes, dates, screenshots, or release assets.
15. In every final report, explicitly state: files changed, tests executed (and their results), failures/blockers, environment limitations (e.g., Linux vs Windows `.NET 8`), and remaining risks.
16. Never publish a GitHub Release, push a release tag, or overwrite an existing tag (such as `v5.0.0`) without explicit human release authorization.
17. Run `python3 scripts/validate-project-docs.py` after documentation changes.
