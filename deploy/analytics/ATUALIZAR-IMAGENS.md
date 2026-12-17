# Atualizar as imagens: preço de cripto em reais

Este guia leva ao staging a correção do preço do Bitcoin. **Só o leo executa.** Use-o quando o deploy das análises ([DEPLOY.md](DEPLOY.md)) já estiver no ar. Reserve 10 minutos. O app fica fora do ar por alguns segundos, no passo 3.

A fonte de cotações não tem criptomoeda em reais (`BTC-BRL`). O servidor passa a buscar a cotação em dólar e a converter pelo dólar do dia. Isso vale para o preço da Carteira, as análises, o gráfico do ativo e a busca por ticker. **Não há migração**: muda só a imagem da API e do worker.

Ensaiado num PostgreSQL local com a cotação real: em menos de 2 minutos, um Bitcoin salvo a R$ 402.150 passou para R$ 275.148. **Os comandos Docker abaixo não foram ensaiados**, porque não há Docker no PC de desenvolvimento.

## 1. Publicar as imagens

1. Junte o branch `ui/figma-fidelity` na `main` e envie. O workflow **FinanceApp release** monta as imagens.
2. Espere `linux`, `publish` e `scan` ficarem verdes. Não continue com o `scan` vermelho.
3. Baixe o artefato `release-metadata`. O `release.json` traz os dois endereços com digest.

## 2. Preparar a VM

Abra uma sessão root (`sudo -i`) e use a mesma sessão até o fim. Troque os dois digests pelos do `release.json`.

```bash
API=ghcr.io/valo793/financeapp-api@sha256:TROQUE
WORKER=ghcr.io/valo793/financeapp-worker@sha256:TROQUE

SHARED=/srv/apps/financeapp/shared
OLD=$SHARED/analytics-b1da752.override.yml
NEW=$SHARED/crypto-brl.override.yml
COMPOSE="docker compose --env-file $SHARED/deploy.env --file $(readlink -f /srv/apps/financeapp/current)/deploy/docker-compose.yml"
sql() { docker exec -i -u postgres financeapp-postgres-1 psql -U financeapp -d financeapp -v ON_ERROR_STOP=1 "$@"; }
```

`OLD` é o seu rollback, então precisa ser o arquivo que está em uso. Os dois comandos abaixo devem mostrar as mesmas imagens. Se não mostrarem, corrija `OLD` antes de seguir.

```bash
grep image: "$OLD"
docker inspect --format '{{.Config.Image}}' financeapp-api-1 financeapp-worker-1
```

Crie o arquivo novo e baixe as imagens. Nada muda no ar ainda.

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
$COMPOSE --file "$NEW" config --quiet && docker pull "$API" && docker pull "$WORKER" && echo OK
```

Anote o preço atual, para comparar depois:

```bash
sql -c "select \"Ticker\", \"CurrentPrice\" from investments where \"Ticker\" ilike '%-BRL'"
```

## 3. Subir

```bash
$COMPOSE --file "$NEW" up --detach --no-deps --no-build --pull never api worker
```

## 4. Conferir

```bash
sleep 30; curl -fsS http://127.0.0.1:18081/health; echo
docker ps --filter label=com.docker.compose.project=financeapp --format '{{.Names}} {{.Status}}'
```

Espere `Healthy`. Depois de 2 minutos:

```bash
sql -c "select \"Ticker\", \"CurrentPrice\" from investments where \"Ticker\" ilike '%-BRL'"
sql -c "select \"SeriesKey\", \"LastSuccessAt\", left(\"LastError\", 80) as erro from market_sync_states where \"SeriesKey\" like '%BRL%'"
```

O preço precisa ter mudado, e `quote:BTC-BRL` e `quote:USDBRL=X` precisam ter `LastSuccessAt` sem erro. Se o `BTC-BRL` ainda mostrar o erro antigo, espere: o worker tenta de novo em até 1 hora e 15 minutos.

Por último, abra o app e clique no Bitcoin. O aviso sobre o "último preço salvo" some do gráfico. O patrimônio e a rentabilidade mudam, porque antes usavam o preço parado.

Nos próximos `docker compose up`, use `--file "$NEW"` no lugar do arquivo antigo.

## Voltar a versão

```bash
$COMPOSE --file "$OLD" up --detach --no-deps --no-build --pull never api worker
```

O banco não precisa de nada. O Bitcoin fica parado no último preço que recebeu.
