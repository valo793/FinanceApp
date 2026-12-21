# Finance Sync — baseline e mapa de integração (FS-00, 21/12/2026)

## Ponto de partida

- Base: `main` em `f6337c53a1e0083a09a2fdd69f00805c4cbcf361` (merge do PR #19, FI17). Branch de contrato: `claude/finance-sync-contract-1e3344`.
- `dotnet build src/FinanceApp.Api/FinanceApp.Api.csproj` → 0 erros. `dotnet build src/FinanceApp.Worker/FinanceApp.Worker.csproj` → 0 erros.
- `dotnet test tests/FinanceApp.UnitTests` → 290/290 aprovados antes do FS-00; 292/292 com os 2 testes de vetores do FS-00.
- Integração (`tests/FinanceApp.IntegrationTests`) não rodada: exige `FINANCEAPP_TEST_PG` (PostgreSQL local). NOT RUN.
- Ambiente local: .NET 10, Python 3.12 (`jsonschema` 4.26, `cryptography` 50.0.2), Node 26.15, sem PySpark (FS-01 instala).

## Migrations existentes (`src/FinanceApp.Infrastructure/Migrations`)

InitialCreate (2026-03-22) · AddInvestmentFields · AddBalanceSnapshotsAndMfaSecret · AddSprint5TablesAndFields · AddInvestmentIndexers · AddInvestmentTransactionFields · AddIsWatchlistToInvestments · AddInvestmentAccountAndPurchaseDate · AddInvestmentIsPinned · AddAnalyticsFoundation (2026-12-11) · HardenAuthentication · AddMarketSplits · AddReferentialIntegrity (2026-12-17, última).

## Modelo atual que o contrato toca

- `Transaction` (`Domain/Entities/Transaction.cs`): `UserId`, `TransactionType` (`income`, `expense`, `transfer`, `investment_buy|sell|yield`, `adjustment`), `Status` (`planned|confirmed|canceled|failed`), `AccountId`, `DestinationAccountId`, `CompetenceDate`, `PaidAt`, `AmountActual/Expected` **decimal positivo** (sinal vem do tipo; `adjustment` aceita sinal), `CurrencyCode`, `OriginType` (hoje `manual`/recorrência), soft delete, `LockVersion`.
- `Account`: `UserId`, `AccountType`, `InstitutionName`, `OpeningBalance`, `CurrentBalanceCached`, `IncludeInNetWorth`, `IsActive`. Saldo = abertura + `BalanceCalculator.CalculateConfirmedDelta` (transferência: −origem, +destino).
- Ownership: todo serviço recebe `userId` do JWT (`ICurrentUserContext`) e filtra por ele; `TransactionService.ValidateRelatedOwnershipAsync` checa contas/categorias/investimento do mesmo usuário.
- Posições: só via `PositionLedger`/`investment_events` (`CustodyService.RecalculatePositionAsync`).

## Endpoints de escrita (todos `[Authorize]`)

`/api/v1/transactions`: POST, PUT `{id}`, DELETE `{id}`, POST `{id}/confirm` · `/api/v1/accounts`: POST, PUT, DELETE (com lançamentos só desativa) · `/api/v{v}/recurring`: POST, PUT, `pause`, `resume` · investimentos em `InvestmentsController` (afetam posições/patrimônio).

## Worker e deploy

- `FinanceApp.Worker`: `RecurringMaterializationWorker` (a cada 1 min, `RecurringMaterializer` dentro de `InUserTransactionAsync`), `SnapshotWorker`, `AssetPriceSyncWorker`, `MarketDataSyncWorker`.
- `deploy/docker-compose.yml`: `postgres` (sem portas publicadas), `migrate`, `api`, `worker`; imagens por SHA. Scripts idempotentes por frente em `deploy/analytics`, `deploy/auth`, `deploy/release` (ensaio de migrations), backup/restauração em `deploy/backup`.

## Onde o Finance Sync entra

| Peça | Ponto de integração |
|---|---|
| Importação em lote (FS-02) | Novo serviço de aplicação ao lado de `TransactionService`, executado inteiro em `FinanceDbContext.InUserTransactionAsync(userId, …)` (`Persistence/UserWrites.cs`: transação EF + `pg_advisory_xact_lock` por usuário), reutilizando o construtor de `Transaction`, a validação de ownership e `RecalculateBalancesAsync`. `OriginType = "import"`. Exposto como endpoint interno autenticado (loopback/LAN) ou job; nunca SQL direto do Python. |
| Outbox na mesma transação | Na mesma `SaveChanges`: interceptor/override em `FinanceDbContext` que, quando o ChangeTracker tem `Transaction`, `Account`, `Investment`, `InvestmentEvent` ou `RecurringTransaction` alterados de um usuário, incrementa `sync_state.revision` daquele usuário e grava uma linha de outbox. Cobre API, worker de recorrência e importação sem editar cada serviço, inclusive as escritas de conta que hoje não passam por `InUserTransactionAsync` (o `SaveChanges` já é atômico). |
| Publisher (FS-03) | Lê revisão > publicada após commit, coalesce por janela, monta snapshot v1, cifra (envelope v1) e publica com atualização condicional. |

## Plano de migration e rollback (FS-02, a confirmar lá)

Uma migration aditiva, sem tocar colunas existentes: `import_batches` (`idempotency_key` único, `user_id`, `account_id` FK, status, resultado), `import_entries` (único `(account_id, dedupe_key)`, `transaction_id` FK, hash do conteúdo), `sync_state` (`user_id` PK, `revision`, `published_revision`) e `sync_outbox`. Script idempotente em `deploy/finance-sync/migration.sql` + `rollback.sql` (drop só das tabelas novas; lançamentos importados continuam como lançamentos normais com `OriginType = "import"`), ensaiado com `deploy/release/rehearse-migrations.sh` e `tools/devdb`. Só o usuário aplica em produção.

## Mapeamento contrato → domínio ainda aberto (decidir no FS-02, sem mudar o contrato)

- `refund`: não há tipo próprio; não pode virar `income` (inflaria entradas no desktop).
- `card_payment` sem conta de cartão cadastrada: `transfer` exige destino; não pode virar `expense` (dupla contagem).
- `investment_contribution`/`withdrawal` vindos do extrato: `investment_buy/sell` exigem investimento, quantidade e preço.
