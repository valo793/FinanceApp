  # Production readiness

Updated: 2026-12-03

FinanceApp is not approved for production yet. Deployment must stop when any
blocking item below is open.

## Current gates

| Gate | Status | Evidence |
| --- | --- | --- |
| Secrets outside Git | Pass in staging | API/worker read mounted files generated inside the VM; host user cannot read them. |
| JWT fallback removed | Pass | Missing/short keys throw; issuer and audience are mandatory; tests cover failure cases. |
| Database exposure | Pass in staging | PostgreSQL has no host listener; API publishes only `127.0.0.1:18081` and the LAN-IP probe fails. |
| User isolation | Partial / blocker | Negative account list/get tests pass. Equivalent API-level coverage is still required for transactions, categories, wallets, recurring items, investments and preferences. |
| Vulnerable packages | Pass | NuGet audit on 2026-12-03 reports no vulnerable package for the API. |
| Windows solution build | Pass | Release build completes with warnings only on .NET SDK 10.0.404. |
| Linux backend CI | Partial | Unit tests passed in an immutable Linux SDK container; the GitHub workflow has not run remotely yet. |
| Runtime container gate | Pass in staging | Images use immutable base digests; migrations and health passed; resources/logging are bounded. |
| External HTTPS | Blocker | Caddy site, internal DNS/hosts and Windows CA trust are deliberately not enabled. |

## Staging evidence

- Deployed commit: `b11e019de1908e503bc7899fc2cae265d639e794`.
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
