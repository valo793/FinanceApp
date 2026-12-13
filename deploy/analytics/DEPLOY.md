# Deploy das análises no staging

Este guia leva o banco e o backend das análises para o staging da VM `dataplataform`. **Só o leo executa.** Reserve 20 minutos. O app fica fora do ar por cerca de 2 minutos, no passo 5.

Se as análises já estão no ar e você só quer levar imagens novas, use [ATUALIZAR-IMAGENS.md](ATUALIZAR-IMAGENS.md).

O que muda no servidor: três containers (`migrate`, `api`, `worker`) passam a usar imagens novas, e o banco ganha tabelas e colunas. Volume, secrets, portas e redes ficam como estão.

O ciclo completo foi ensaiado num PostgreSQL 16 local: versão atual do staging → migração → versão nova → volta à versão atual → de novo a nova → rollback do esquema → restauração do backup. As posições ficaram iguais em todas as etapas. **Os comandos Docker abaixo não foram ensaiados**, porque não há Docker no PC de desenvolvimento. Eles seguem o mesmo método de `repair-financeapp-worker.sh`, que já funcionou nessa VM.

## 1. Publicar as imagens

1. Junte o branch `ui/figma-fidelity` na `main` e envie. O workflow **FinanceApp release** monta as imagens.
2. Espere `linux`, `publish` e `scan` ficarem verdes. Não continue com o `scan` vermelho. O alerta alto conhecido, do `Microsoft.Bcl.Cryptography` 10.0.2 (GHSA-jhxf-6qff-p2jg), já foi resolvido com a versão 10.0.16.
3. Baixe o artefato `release-metadata`. O `release.json` traz os dois endereços com digest, usados no passo 2.

## 2. Preparar a VM

Abra uma sessão root (`sudo -i`) e use a mesma sessão até o fim. Troque os dois digests pelos do `release.json`.

```bash
API=ghcr.io/valo793/financeapp-api@sha256:TROQUE
WORKER=ghcr.io/valo793/financeapp-worker@sha256:TROQUE

SHARED=/srv/apps/financeapp/shared
OLD=$SHARED/worker-repair.override.yml
NEW=$SHARED/analytics.override.yml
COMPOSE="docker compose --env-file $SHARED/deploy.env --file $(readlink -f /srv/apps/financeapp/current)/deploy/docker-compose.yml"
sql() { docker exec -i -u postgres financeapp-postgres-1 psql -U financeapp -d financeapp -v ON_ERROR_STOP=1 "$@"; }
```

Confira o estado atual. A API e o PostgreSQL precisam estar `healthy`, e a versão do PostgreSQL precisa ser 13 ou mais nova.

```bash
docker ps --filter label=com.docker.compose.project=financeapp --format '{{.Names}} {{.Status}}'
sql -Atc 'show server_version'
ls -l "$OLD"
```

Crie o arquivo com as imagens novas.

```bash
install -m 0600 /dev/null "$NEW"
cat > "$NEW" <<YAML
services:
  migrate:
    image: $API
  api:
    image: $API
  worker:
    image: $WORKER
YAML
$COMPOSE --file "$NEW" config --quiet && echo OK
```

> O `worker-repair.override.yml` fixa a imagem **antiga** do worker. Com ele, a sincronização de cotações não roda. A partir daqui, use `analytics.override.yml` no lugar dele. Guarde o antigo: ele é o seu rollback.

Baixe as imagens e confira os fusos horários, que a sincronização usa.

```bash
docker pull "$API" && docker pull "$WORKER"
docker run --rm --entrypoint ls "$WORKER" /usr/share/zoneinfo/Europe/London /usr/share/zoneinfo/America/Sao_Paulo
```

Se o `pull` pedir login, o pacote está privado no GHCR. Se algum arquivo de fuso não existir, pare aqui. Nada mudou ainda.

## 3. Backup

```bash
BACKUP=/srv/backups/financeapp/analytics-$(date -u +%Y%m%dT%H%M%SZ).dump
(umask 077; docker exec -u postgres financeapp-postgres-1 pg_dump -Fc -U financeapp -d financeapp > "$BACKUP")
docker exec -i -u postgres financeapp-postgres-1 pg_restore --list < "$BACKUP" | grep -c 'TABLE DATA'
```

O último comando mostra o número de tabelas salvas, que precisa ser maior que 10. Copie o arquivo para fora da VM.

## 4. Guardar as posições atuais

```bash
positions() { sql -Atc 'select "Id", trim_scale("Quantity"), trim_scale("AveragePrice") from investments order by 1'; }
positions > /root/positions-before.txt; wc -l /root/positions-before.txt
```

## 5. Migrar e subir

```bash
$COMPOSE --file "$OLD" stop api worker
$COMPOSE --file "$NEW" run --rm --no-deps migrate; echo "exit $?"
positions | diff /root/positions-before.txt - && echo "posicoes iguais"
```

Espere `exit 0`, uma linha `Analytics backfill: N rows added` e `posicoes iguais`. As linhas `Analytics backfill` listam cada posição que existia sem um lançamento de compra.

- **Deu erro na migração?** Ela é uma transação só: ou entra inteira, ou nada entra. Vá para [Voltar a versão](#voltar-a-versão).
- **Deu certo?** Suba a API e o worker:

```bash
$COMPOSE --file "$NEW" up --detach --no-deps --no-build --pull never api worker
```

## 6. Conferir

```bash
sleep 30; curl -fsS http://127.0.0.1:18081/health; echo
curl -s -o /dev/null -w '%{http_code}\n' http://127.0.0.1:18081/api/v1/analytics/overview
docker ps --filter label=com.docker.compose.project=financeapp --format '{{.Names}} {{.Status}}'
```

Espere `Healthy` e `401`. Um `404` indica que a API antiga continua no ar.

Depois de 2 minutos, veja a sincronização:

```bash
sql -c 'select "SeriesKey", "LastSuccessAt", left("LastError", 80) as erro from market_sync_states order by 1'
sql -c 'select "IndexCode", count(*), max("RefDate") from index_rates group by 1'
```

`index:CDI`, `index:SELIC`, `index:IPCA`, `quote:^BVSP` e `quote:^GSPC` precisam ter `LastSuccessAt`. Erro em um ticker seu quer dizer que o Yahoo não conhece o código. Os outros seguem normais, e o worker tenta de novo a cada hora.

Por último, abra o app no Windows e confira a Carteira e as Transações.

Nos próximos `docker compose up`, inclua sempre `--file "$NEW"`.

## Opcional: apagar os dados fictícios do cadastro antigo

Contas criadas antes desta versão nasceram com ativos e lançamentos inventados (Petrobras, Itaú, Bitcoin, um salário de R$ 8.000). Eles distorcem as análises. O `demo-cleanup.sql` apaga só o que continua igual ao original, só na conta informada. Ativo em que você mexeu fica.

Faça isto depois do passo 6, com um backup novo (repita o passo 3). Copie o arquivo para a VM e simule primeiro:

```bash
sql -v email=SEU_EMAIL < demo-cleanup.sql
```

A simulação lista o que sairia e não altera nada. Se a lista estiver certa, apague:

```bash
sql -v email=SEU_EMAIL -v apply=yes < demo-cleanup.sql
```

Não há como desfazer, a não ser pelo backup. Duas coisas ficam para você:

- O saldo inicial de R$ 50.000 da conta "Corretora XP" também era inventado. Corrija-o pelo app.
- O gráfico antigo de patrimônio ainda guarda saldos diários calculados com os dados fictícios. As análises novas não usam esse histórico.

## Voltar a versão

Use esta opção na maioria dos casos. A versão antiga funciona com o banco novo, então só as imagens voltam.

```bash
$COMPOSE --file "$OLD" up --detach --no-deps --no-build --pull never api worker
```

O que você perde enquanto estiver na versão antiga: as análises param e o bug que zera posição cadastrada volta. Nenhum dado é apagado. Quando subir a versão nova de novo, repita o passo 5; a migração completa o que faltar.

## Desfazer também o banco

Só faça isto se precisar mesmo remover as tabelas. O script **apaga** taxas, impostos, desdobramentos, metas e cotações gravadas, e arredonda quantidades para 4 casas decimais, o que afeta cripto.

1. Volte a versão com o comando acima.
2. Copie `rollback.sql` para a VM e rode:

```bash
sql < rollback.sql
```

## Restaurar o backup

É o último recurso: descarta tudo o que foi lançado depois do passo 3. A restauração vai para um banco novo, e o atual fica guardado com outro nome.

```bash
$COMPOSE --file "$OLD" stop api worker
docker exec -u postgres financeapp-postgres-1 createdb -U financeapp financeapp_restored
docker exec -i -u postgres financeapp-postgres-1 pg_restore -U financeapp -d financeapp_restored --exit-on-error < "$BACKUP"
docker exec -i -u postgres financeapp-postgres-1 psql -U financeapp -d postgres -v ON_ERROR_STOP=1 \
  -c 'alter database financeapp rename to financeapp_before_restore' \
  -c 'alter database financeapp_restored rename to financeapp'
$COMPOSE --file "$OLD" up --detach --no-deps --no-build --pull never api worker
```

## Arquivos desta pasta

| Arquivo | Uso |
|---|---|
| `migration.sql` | O mesmo conteúdo da migração do EF, para leitura. O passo 5 já a aplica. Se preferir aplicar este arquivo à mão, rode o passo 5 depois mesmo assim, porque ele também preenche as posições |
| `rollback.sql` | Desfaz a migração |
| `demo-cleanup.sql` | Opcional: apaga os dados fictícios de uma conta. Simula por padrão |

Para só listar o que o preenchimento faria, depois da migração: `$COMPOSE --file "$NEW" run --rm --no-deps migrate --backfill-analytics --dry-run`.
