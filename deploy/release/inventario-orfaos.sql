-- Inventário SOMENTE LEITURA, antes de validar as chaves estrangeiras da FI14 (decisão D-08).
-- Conta, para cada chave nova, quantas linhas apontam para um registro que não existe.
-- Não altera nada: roda numa transação só de leitura e termina com ROLLBACK.
--
--   docker compose exec -T postgres psql -U <usuário> -d <banco> -f - < deploy/release/inventario-orfaos.sql
--
-- Os dados fictícios do cadastro antigo têm o próprio script, que por padrão só simula:
--   deploy/analytics/demo-cleanup.sql (sem apply=yes, mostra o que sairia e desfaz tudo).

\set ON_ERROR_STOP on
begin transaction read only;

-- query
select 'FK_balance_snapshots_accounts_AccountId' as constraint_name, count(*) as orphans
  from balance_snapshots x where x."AccountId" is not null and not exists (select 1 from accounts p where p."Id" = x."AccountId")
union all
select 'FK_investment_snapshots_investments_InvestmentId' as constraint_name, count(*) as orphans
  from investment_snapshots x where x."InvestmentId" is not null and not exists (select 1 from investments p where p."Id" = x."InvestmentId")
union all
select 'FK_investments_accounts_AccountId' as constraint_name, count(*) as orphans
  from investments x where x."AccountId" is not null and not exists (select 1 from accounts p where p."Id" = x."AccountId")
union all
select 'FK_recurring_transaction_runs_recurring_transactions_Recurring~' as constraint_name, count(*) as orphans
  from recurring_transaction_runs x where x."RecurringTransactionId" is not null and not exists (select 1 from recurring_transactions p where p."Id" = x."RecurringTransactionId")
union all
select 'FK_recurring_transaction_runs_transactions_GeneratedTransactio~' as constraint_name, count(*) as orphans
  from recurring_transaction_runs x where x."GeneratedTransactionId" is not null and not exists (select 1 from transactions p where p."Id" = x."GeneratedTransactionId")
union all
select 'FK_recurring_transactions_accounts_AccountId' as constraint_name, count(*) as orphans
  from recurring_transactions x where x."AccountId" is not null and not exists (select 1 from accounts p where p."Id" = x."AccountId")
union all
select 'FK_recurring_transactions_expense_categories_ExpenseCategoryId' as constraint_name, count(*) as orphans
  from recurring_transactions x where x."ExpenseCategoryId" is not null and not exists (select 1 from expense_categories p where p."Id" = x."ExpenseCategoryId")
union all
select 'FK_recurring_transactions_income_categories_IncomeCategoryId' as constraint_name, count(*) as orphans
  from recurring_transactions x where x."IncomeCategoryId" is not null and not exists (select 1 from income_categories p where p."Id" = x."IncomeCategoryId")
union all
select 'FK_transactions_accounts_AccountId' as constraint_name, count(*) as orphans
  from transactions x where x."AccountId" is not null and not exists (select 1 from accounts p where p."Id" = x."AccountId")
union all
select 'FK_transactions_accounts_DestinationAccountId' as constraint_name, count(*) as orphans
  from transactions x where x."DestinationAccountId" is not null and not exists (select 1 from accounts p where p."Id" = x."DestinationAccountId")
union all
select 'FK_transactions_expense_categories_ExpenseCategoryId' as constraint_name, count(*) as orphans
  from transactions x where x."ExpenseCategoryId" is not null and not exists (select 1 from expense_categories p where p."Id" = x."ExpenseCategoryId")
union all
select 'FK_transactions_income_categories_IncomeCategoryId' as constraint_name, count(*) as orphans
  from transactions x where x."IncomeCategoryId" is not null and not exists (select 1 from income_categories p where p."Id" = x."IncomeCategoryId")
union all
select 'FK_transactions_investments_InvestmentId' as constraint_name, count(*) as orphans
  from transactions x where x."InvestmentId" is not null and not exists (select 1 from investments p where p."Id" = x."InvestmentId")
union all
select 'FK_transactions_recurring_transactions_RecurringTransactionId' as constraint_name, count(*) as orphans
  from transactions x where x."RecurringTransactionId" is not null and not exists (select 1 from recurring_transactions p where p."Id" = x."RecurringTransactionId")
order by 1;
-- end

select count(*) as users, (select count(*) from transactions) as transactions, (select count(*) from investments) as investments from users;

rollback;
