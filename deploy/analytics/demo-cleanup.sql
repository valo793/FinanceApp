-- Remove, de UMA conta, os dados fictícios que o cadastro antigo criava.
-- Sem "apply=yes" é só simulação: mostra o que sairia e desfaz tudo no final.
--
--   simular: psql ... -v email=voce@exemplo.com              -f demo-cleanup.sql
--   apagar:  psql ... -v email=voce@exemplo.com -v apply=yes -f demo-cleanup.sql
--
-- Só sai o que foi criado até 1 minuto depois do cadastro E continua igual ao original.
-- Ativo em que você mexeu (outro lançamento, outra posição, desdobramento) fica, com a compra dele.
-- A conta "Corretora XP", a carteira e as categorias nunca são apagadas.

\set ON_ERROR_STOP on
\if :{?apply}
\else
  \set apply no
\endif
select :'apply' = 'yes' as really_apply \gset

begin;

select count(*) = 1 as user_found from users where lower("Email") = lower(trim(:'email')) \gset
\if :user_found
\else
  \echo 'ERRO: nenhuma conta com esse e-mail. Nada foi alterado.'
  rollback;
  \quit
\endif

create temp table demo_user on commit drop as
select "Id" as id, "CreatedAt" as since, "CreatedAt" + interval '1 minute' as until
from users where lower("Email") = lower(trim(:'email'));

create temp table demo_transactions on commit drop as
select t."Id" as id, t."InvestmentId" as investment_id
from transactions t
join demo_user u on t."UserId" = u.id and t."CreatedAt" between u.since - interval '5 seconds' and u.until
join (values
    ('investment_buy', 'Compra PETR4', 3500.00, 100, 35.00),
    ('investment_buy', 'Compra ITUB4', 6000.00, 200, 30.00),
    ('investment_buy', 'Compra BTC', 17500.00, 0.05, 350000.00),
    ('income', 'Salário Mensal', 8000.00, null, null),
    ('expense', 'Supermercado', 450.00, null, null)
) as seed(kind, description, amount, quantity, price)
    on t."TransactionType" = seed.kind and t."Description" = seed.description and t."AmountActual" = seed.amount
    and t."InvestmentQuantity" is not distinct from seed.quantity and t."UnitPrice" is not distinct from seed.price
where t."Status" = 'confirmed';

create temp table demo_investments on commit drop as
select i."Id" as id, i."Name" as name,
    i."IsWatchlist" = seed.watched
    and (i."Quantity" = 0 or (i."Quantity" = seed.quantity and i."AveragePrice" = seed.average))
    and not exists (select 1 from transactions t where t."InvestmentId" = i."Id" and t."Id" not in (select id from demo_transactions))
    and not exists (select 1 from investment_events e where e."InvestmentId" = i."Id") as untouched
from investments i
join demo_user u on i."UserId" = u.id and i."CreatedAt" between u.since - interval '5 seconds' and u.until
join (values
    ('Petrobras PN', 'PETR4', false, 100, 35),
    ('Itaú Unibanco', 'ITUB4', false, 200, 30),
    ('Bitcoin', 'BTC-BRL', false, 0.05, 350000),
    ('Vale ON', 'VALE3', true, 0, 0),
    ('Apple Inc.', 'AAPL', true, 0, 0)
) as seed(name, ticker, watched, quantity, average)
    on i."Name" = seed.name and i."Ticker" = seed.ticker;

-- A compra de um ativo que fica também fica.
delete from demo_transactions
where investment_id is not null and investment_id not in (select id from demo_investments where untouched);

create temp table demo_balances on commit drop as
select b."Id" as id
from balance_snapshots b
join demo_user u on b."UserId" = u.id and b."CreatedAt" between u.since - interval '5 seconds' and u.until
join accounts a on a."Id" = b."AccountId" and a."CreatedAt" between u.since - interval '5 seconds' and u.until
where b."Balance" in (30000, 30500, 31000, 31500, 32000, 32500, 33000);

\echo
\echo '== Ativos'
select name as ativo, case when untouched then 'APAGAR' else 'manter: foi alterado ou tem outros lançamentos' end as acao
from demo_investments order by name;

\echo '== Lançamentos que saem'
select t."CompetenceDate" as data, t."Description" as descricao, t."AmountActual" as valor
from transactions t join demo_transactions d on d.id = t."Id" order by 1;

\echo '== Histórico diário que sai'
select (select count(*) from investment_snapshots where "InvestmentId" in (select id from demo_investments where untouched)) as de_ativos,
       (select count(*) from demo_balances) as de_saldo;

create temp table balance_before on commit drop as
select a."Id" as id, a."CurrentBalanceCached" as balance from accounts a join demo_user u on a."UserId" = u.id;

delete from investment_snapshots where "InvestmentId" in (select id from demo_investments where untouched);
delete from balance_snapshots where "Id" in (select id from demo_balances);
delete from transactions where "Id" in (select id from demo_transactions);
delete from investments where "Id" in (select id from demo_investments where untouched);

-- Mesma conta que a API faz: saldo inicial mais lançamentos confirmados.
update accounts a
set "CurrentBalanceCached" = a."OpeningBalance" + coalesce((
        select sum(case
            when t."TransactionType" = 'transfer' then
                case when t."DestinationAccountId" = a."Id" then 1 else 0 end - case when t."AccountId" = a."Id" then 1 else 0 end
            when t."AccountId" is distinct from a."Id" then 0
            when t."TransactionType" in ('expense', 'investment_buy') then -1
            else 1 end * coalesce(t."AmountActual", t."AmountExpected", 0))
        from transactions t
        where t."UserId" = a."UserId" and not t."IsDeleted" and t."Status" = 'confirmed'
          and (t."AccountId" = a."Id" or t."DestinationAccountId" = a."Id")), 0),
    "UpdatedAt" = now(), "LockVersion" = a."LockVersion" + 1
from demo_user u
where a."UserId" = u.id and not a."IsDeleted" and exists (select 1 from demo_transactions);

\echo '== Saldo das contas'
select a."Name" as conta, a."OpeningBalance" as saldo_inicial, b.balance as saldo_antes, a."CurrentBalanceCached" as saldo_depois
from accounts a join balance_before b on b.id = a."Id" where not a."IsDeleted" order by 1;

\echo 'O saldo inicial de R$ 50.000 da "Corretora XP" também era fictício. Se a conta aparece acima com esse valor, corrija-o pelo app.'
\echo

\if :really_apply
  commit;
  \echo 'APAGADO.'
\else
  rollback;
  \echo 'SIMULAÇÃO: nada foi alterado. Para apagar, rode de novo com -v apply=yes.'
\endif
