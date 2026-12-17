-- Valida as chaves estrangeiras da FI14 depois que o inventário mostrar zero órfãos.
-- A migração AddReferentialIntegrity criou as chaves como NOT VALID: linhas novas já são conferidas,
-- as antigas só depois deste script. Se ainda houver órfão, o VALIDATE falha, nada muda e o erro diz qual chave.
--
--   docker compose exec -T postgres psql -U <usuário> -d <banco> -f - < deploy/release/validar-chaves.sql

\set ON_ERROR_STOP on
begin;
alter table balance_snapshots validate constraint "FK_balance_snapshots_accounts_AccountId";
alter table investment_snapshots validate constraint "FK_investment_snapshots_investments_InvestmentId";
alter table investments validate constraint "FK_investments_accounts_AccountId";
alter table recurring_transaction_runs validate constraint "FK_recurring_transaction_runs_recurring_transactions_Recurring~";
alter table recurring_transaction_runs validate constraint "FK_recurring_transaction_runs_transactions_GeneratedTransactio~";
alter table recurring_transactions validate constraint "FK_recurring_transactions_accounts_AccountId";
alter table recurring_transactions validate constraint "FK_recurring_transactions_expense_categories_ExpenseCategoryId";
alter table recurring_transactions validate constraint "FK_recurring_transactions_income_categories_IncomeCategoryId";
alter table transactions validate constraint "FK_transactions_accounts_AccountId";
alter table transactions validate constraint "FK_transactions_accounts_DestinationAccountId";
alter table transactions validate constraint "FK_transactions_expense_categories_ExpenseCategoryId";
alter table transactions validate constraint "FK_transactions_income_categories_IncomeCategoryId";
alter table transactions validate constraint "FK_transactions_investments_InvestmentId";
alter table transactions validate constraint "FK_transactions_recurring_transactions_RecurringTransactionId";
commit;

select conname, convalidated from pg_constraint where contype = 'f' and not convalidated order by 1;
