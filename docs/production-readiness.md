  # Production readiness

Updated: 2026-12-11

FinanceApp is not approved for production yet. Deployment must stop when any
blocking item below is open.

## Current gates

| Gate | Status | Evidence |
| --- | --- | --- |
| Secrets outside Git | Pass in staging | API/worker read mounted files generated inside the VM; host user cannot read them. |
| JWT fallback removed | Pass | Missing/short keys throw; issuer and audience are mandatory; tests cover failure cases. |
| Database exposure | Pass in staging | PostgreSQL has no host listener; API publishes only `127.0.0.1:18081` and the LAN-IP probe fails. |
| User isolation | Partial / blocker | Negative service tests now reject cross-user account, category and wallet references in transaction, recurrence and investment writes. API-level tests across all resources remain required before real data. |
| Vulnerable packages | Pass | NuGet audit on 2026-12-03 reports no vulnerable package for the API. |
| Windows solution build | Pass | Release build completes with warnings only on .NET SDK 10.0.404. |
| Linux backend CI | Pass for staging release | GitHub CI run 48901773795 and release run 48901773779 passed for b1da752; 88 local unit tests passed. |
| Runtime container gate | Pass in staging | Images use immutable base digests; migrations and health passed; resources/logging are bounded. |
| External HTTPS | Blocker | Caddy site, internal DNS/hosts and Windows CA trust are deliberately not enabled. |

## Staging evidence

- API/worker image commit: `b1da7526c3c6d003bec2dd449f938d1db4a8f5b0` (CI run 48901773779); the Compose release directory remains `b11e019de1908e503bc7899fc2cae265d639e794` with a root-only analytics override and receipt.
- A gated staging migration created a fresh PostgreSQL backup, retained the volume, and verified API 200, protected analytics route 401, OpenAPI 404 and worker running. Independent loopback checks returned 200/401/404 after apply.
- The Windows desktop was published again in `artifacts/desktop-staging/win-x64`; the existing shortcut launched the new executable.
- Health endpoint: `200 Healthy` over loopback.
- Protected endpoint without JWT: `401`.
- OpenAPI in Production: `404`.
- Release promotion occurs only after an independent SSH acceptance gate.
- Current staging is not reachable directly from the LAN and is not a
  production publication.

## Required secret files

The following files are local operational inputs and must never be committed:

- database connection string, including the database password;
- JWT HMAC key with at least 32 random bytes;
- PostgreSQL bootstrap password.

The deployment receives only file paths through:

- `DB_CONNECTION_SECRET_FILE`;
- `JWT_SIGNING_KEY_SECRET_FILE`;
- `POSTGRES_PASSWORD_SECRET_FILE`.

Do not paste secret values into `.env`, Compose YAML, appsettings, CI variables
printed in logs or shell history. Production should eventually use a dedicated
secret manager; the mounted-file contract is intentionally provider-neutral.

## Image and resource policy

- .NET SDK/runtime and PostgreSQL base images must be supplied by immutable
  `@sha256:` references.
- `FINANCEAPP_IMAGE_TAG` must be the source commit SHA.
- API, worker and database have explicit CPU, memory and PID limits.
- Docker uses the `local` logging driver with bounded rotation.
- Only the API may publish a host port, and only on loopback for Caddy.
