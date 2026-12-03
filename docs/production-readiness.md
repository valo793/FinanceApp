# Production readiness

Updated: 2026-12-03

FinanceApp is not approved for production yet. Deployment must stop when any
blocking item below is open.

## Current gates

| Gate | Status | Evidence |
| --- | --- | --- |
| Secrets outside Git | Implemented locally | API/worker accept absolute `*File` paths; Compose mounts files from ignored `deploy/secrets/`. |
| JWT fallback removed | Pass | Missing/short keys throw; issuer and audience are mandatory; tests cover failure cases. |
| Database exposure | Pass in candidate | PostgreSQL has no `ports`; API publishes only `127.0.0.1:18081`. Runtime validation still requires CP02. |
| User isolation | Partial / blocker | Negative account list/get tests pass. Equivalent API-level coverage is still required for transactions, categories, wallets, recurring items, investments and preferences. |
| Vulnerable packages | Pass | NuGet audit on 2026-12-03 reports no vulnerable package for the API. |
| Windows solution build | Pass | Release build completes with warnings only on .NET SDK 10.0.404. |
| Linux backend CI | Candidate | Workflow now builds API/worker and runs tests on `ubuntu-latest`; it has not run remotely yet. |
| Runtime container gate | Blocker | Requires CP02 Docker build, immutable base image digests and health/firewall tests on the VM. |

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
