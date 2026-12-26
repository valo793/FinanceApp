# Finance Sync — status

Para retomar: leia `SCOPE.md`, `DECISIONS.md`, este arquivo, `contracts/CONVENTIONS.md` e o diff ativo.

## Integração | branch `feat/finance-sync`
- Fatura PDF do cartão (26/12/2026): **sem suporte**. O pipeline só tem `nubank_account_csv` (extensão `.csv`, MIME de texto). O contrato já prevê conta `credit_card`, `card_payment` (> 0 na conta cartão, < 0 na corrente, fora de entradas/saídas) e `refund`; o CSV da conta já classifica "Pagamento de fatura" como `card_payment`, então a compra só conta como gasto na conta cartão. Leitura de teste local em `tools/finance-sync/pdf-probe/` (só contagens e conferência de totais, senha por entrada oculta; 4/4 testes com PDF sintético). Falta, antes do FS-05 com fatura: adaptador `nubank_card_invoice_pdf` ajustado ao layout real, ano das linhas `DD MMM` pelo fechamento, data das parcelas, senha do PDF como segredo por binding, PDF no filtro de anexos, conferência de totais como reconciliação e vínculo entre as duas pernas do pagamento.
- Importação automática do Gold (23/12/2026, Codex + orquestradora): `SyncImportWorker` no Worker chama `IImportBatchService` em processo (sem JWT/HTTP), um usuário por instância, allowlist de contas obrigatória, `dry_run` antes de `import`, estado atômico por chave com retries/backoff e `failed` manual, Gold montado só-leitura; desligado por padrão (`FINANCE_SYNC_AUTO_IMPORT_ENABLED`). Serviço de importação, publisher, contrato, API, banco e widget sem mudança. Unit 323/323; integração 89/89 com devdb, incluindo `A_gold_file_is_imported_replayed_and_published_to_the_local_repository`. NOT RUN: symlink real (Windows negou), ACL no host Linux, tudo na VM. Runbook: seção 5 automática/manual, validade e renovação do refresh token OAuth, encaminhamento seletivo no Gmail; guia `deploy/finance-sync/IMPORTACAO-AUTOMATICA.md`.
- Junta `claude/finance-sync-backend-ef12a3` (`65dd756`, FS-01 a FS-03 com a auditoria aplicada) e `claude/finance-sync-ios-761c01` (`de74466`, FS-04). Único conflito: este arquivo (seções somadas).
- Ponta a ponta sintético (22/12/2026): 12 repos de staging gerados pelos testes de integração do publisher (`FINANCESYNC_STAGING_OUT`), lidos pelo código do widget e por `consume.py` em `mobile/scriptable/test/e2e-staging.test.mjs` (só roda com `FINANCESYNC_E2E_DIR`). **38/38 PASS**: 8 snapshots aceitos com revisão, lançamentos, entradas, saídas, caixa, patrimônio e cobertura idênticos; 3 recusas com o mesmo motivo nos dois lados (inclui `latest.enc` como link); 1 pasta sem arquivo; 4 rollbacks e 10 chaves erradas recusados. Corrigido: `consume.py` caía com `JSONDecodeError` num envelope ilegível em vez de recusar. Unit 317/317, contrato 15/15, widget 59/59 + 1 pulado.
- iPhone (22/12/2026, relatado pelo usuário): `FinanceSync-SelfTest` no Scriptable deu 23 pass, 0 fail; o bloqueio de cripto no aparelho do FS-00/FS-04 caiu.
- Repo privado de sync criado pelo usuário (nome fora deste repo público); a API anônima do GitHub responde 404, como esperado para privado.
- Inventário da VM (22/12/2026, só leitura pelo alias SSH): x86_64, Debian 13, 6 CPUs, 8,1 GiB RAM (7,2 disponíveis), 79 GB livres em `/` (`/var/lib/docker` no mesmo disco), Docker 29.10 e Compose 5.8, `git` e Python 3.13 no host, **Java ausente**. Escuta só SSH em todas as interfaces e serviços em loopback (18081, 18090, 2019). O usuário de SSH não acessa o socket do Docker (deploy segue com o usuário, como hoje).
- Lacunas para o FS-05: (1) a imagem do Worker (`aspnet:10.0-azurelinux3.0`) não traz `git`, que o publisher usa; (2) PySpark precisa de Java 17+: rodar o pipeline em contêiner próprio com JRE, sem instalar Java no host; (3) timer/agendamento do pipeline, volume privado do Bronze e segredos (chave de cifra, credencial de escrita do repo de sync, OAuth) fora do Git; (4) nenhuma porta nova.
- Próxima ação: o usuário executa o FS-05 na VM pelo `deploy/finance-sync/RUNBOOK.md` (falta dele: caixa de e-mail/OAuth e amostra sanitizada do Nubank).

## FS-05 | pacote de deploy PASS local; tudo na VM NOT RUN | branch `claude/finance-sync-deploy-2a843a`
- Entrega em `5efab79`, escrita pelo Codex (plugin, uma tarefa, sem Review Gate), auditada aqui. Decisão D-20.
- Worker: `git` e `openssh-clients` via `tdnf` na imagem de runtime; `USER $APP_UID` mantido.
- Pipeline: `tools/finance-sync/pipeline/Dockerfile` (Python por digest + `openjdk-21-jre-headless`, UID 10001, `local[2]`, UI do Spark já desligada no código, `/state` em volume privado, `/tmp` em tmpfs 512 MiB, 2 CPUs, 3 GiB). A imagem é montada na VM: o workflow release publica só API e Worker.
- `deploy/finance-sync/finance-sync.override.yml`: import e publisher com `Enabled=false` por padrão, pipeline no profile `finance-sync`, nenhuma porta nova, secrets por arquivo em `shared/finance-sync/secrets`. Publisher por deploy key SSH via `GIT_SSH_COMMAND` (URL sem credencial, `known_hosts` fixado); o publisher herda o ambiente, então não precisou de mudança de código.
- Agendamento: `finance-sync.timer` a cada 30 min → `run-pipeline.sh` (`flock` sem espera, `timeout 15m`, contêiner de nome reservado). O job vai até o Gold; a importação continua explícita pela API (`dry_run` → `import` → `replay`).
- `generate-key.sh` gera 32 bytes de `os.urandom` em base64url (formato de `SyncEnvelope.LoadKey`), exige diretório 0700 e imprime só o `kid` (`cipher-<16 hex>`, dentro do padrão do envelope). `gmail-job.py` (adaptador de deploy, escopo `gmail.readonly`) faz o login OAuth fora da VM e roda a fonte Gmail existente, com saída do Spark silenciada e só um status fixo no log.
- Runbook: `deploy/finance-sync/RUNBOOK.md` (staging em projeto Compose separado, migration com backup, OAuth, ativação, medição, retorno, restauração, `conflict`/`binding_mismatch`, rotações, testes no iPhone).
- Auditoria Codex do checkpoint de deploy: 10 achados (4 altos, 6 médios), **10 aplicados** em `fb20eec` numa única continuação do Codex. Backup recorrente depois do provisionamento (banco, `/state`, publisher, segredos base e do Sync, `deploy.env`, overrides, par `kid`↔chave) com ensaio de restauração; `pg_restore --no-owner --no-acl`; depois de restaurar ou de voltar à imagem nova, reconciliar e chegar a uma revisão estritamente acima da remota, da do iPhone e de `PublishedRevision` antes de ligar o publisher (o publisher responde `already_published` sem comparar conteúdo: limitação reportada, tratada por procedimento); espera da unit oneshot sair de `activating`/`deactivating` e `flock` antes de mexer no estado; checkout candidato pelo SHA e alvo anterior de `current` registrado; rollback autocontido a partir de `compose.anterior.sh`; `after:` obrigatório na query de um estado novo, backfill só deliberado; `gmail-job.py` loga só contagens (`lotes_gold`, `quarentenas`, `rejeicoes`, `gold_atrasado`) e sai com 4 (a unit fica `failed`) em quarentena, rejeição ou Gold mais velho que `FINANCE_SYNC_GOLD_MAX_AGE_HOURS` (padrão 840); `run-pipeline.sh` recusa (código 5) uma imagem cujo ID difere de `pipeline-image.id`.
- Reportado, fora do escopo: (1) publicar a imagem do pipeline exige mudar `.github/workflows/release.yml`; (2) a fonte Gmail só lê partes com `attachmentId`: CSV no corpo da mensagem não entra no Bronze; (3) `gmail.readonly` lê a caixa inteira: use caixa dedicada e a query com label.
- Passos do usuário na VM (ordem do runbook): 1. publicar um release com o Worker novo e anotar os digests; 2. `sudo -i`, criar `shared/finance-sync-staging` (0700, donos 1654 e 10001), `deploy.env` de staging e escolher o checkout candidato pelo SHA e guardar `current.anterior`, montar a imagem do pipeline (`docker build … --build-arg PYTHON_IMAGE=python:3.13-slim-trixie@sha256:…`) e gravar o ID aprovado em `pipeline-image.id`; 3. `dc config --quiet` com base + release override + `finance-sync.override.yml`; 4. gerar chaves (`generate-key.sh … cipher` e `… pseudonym`), deploy key ed25519 na VM com escrita só no repo de sync, `known_hosts` conferido; 5. backup (`pg_dump`) e migration; 6. login OAuth numa máquina com navegador e copiar `gmail.json` para a VM; 7. `pipeline.json` com a fixture sintética e `after:AAAA/MM/DD` na query, e rodar o pipeline duas vezes (mesmo número de lotes); 8. `FINANCE_SYNC_IMPORT_ENABLED=true`, `dry_run`/`import`/`replay`; 9. `FINANCE_SYNC_PUBLISHER_ENABLED=true` e esperar `published`; 10. medir com `docker stats` e `du`, ler os logs; 11. fazer o backup pós-provisionamento e ensaiar retorno e restauração (com a revisão nova antes de religar o publisher); 12. testes no iPhone; 13. só depois do aceite, repetir em produção e ligar o timer.

## FS-01..FS-03 correção da auditoria Codex | PASS
- Owner / branch / SHA: Claude / `claude/finance-sync-backend-ef12a3` / código em `34d6e17` (sobre `b11fa64`). Uma passada, sem nova rodada de revisão.
- Escopo entregue: os 10 achados conferidos no código, **10 aplicados, 0 recusados** (D-18, D-19); cada um com teste que reprova sem a correção (mutação conferida em 1–2 e 4–10; em 3, o teste exige que nada do remoto vá para o disco, o que o código anterior fazia).
  1. Rollback = imagem anterior, sem SQL; `rollback.sql` removido; `purge.sql` só com `SET financesync.purge = 'yes'`. Teste roda os scripts: reaplicar a migration mantém replay e revisão seguinte; purge sem opt-in falha sem apagar.
  2. Arquivo remoto só conta se abre com a chave e o payload repete a revisão do cabeçalho; senão `conflict`, sem marcar nem sobrescrever (tag adulterada; payload com outra revisão).
  3. Repositório de trabalho bare, publicação por plumbing (`hash-object`/`read-tree`/`commit-tree`), sem checkout; entrada não regular (link) → `conflict`, alvo do link intocado.
  4. Diretório de trabalho vinculado a URL e usuário; outro → `binding_mismatch` sem fetch nem push.
  5. `csv.Error` (campo acima do limite, cabeçalho incluído) → quarentena do arquivo; erro inesperado do adaptador quarentena só o job.
  6. Bronze com entregas por anexo e jobs por (sha256, binding): mesmo arquivo para duas contas → dois lotes; cópia rejeitada não esconde cópia válida.
  7. Tamanho, extensão e MIME rechecados antes do roteamento, também no reprocessamento.
  8. Cursor por fonte (Gmail por usuário+consulta, pasta `.eml`, fake), nunca além do relógio; `.eml` usa o `Received` do servidor, não o `Date`.
  9. `published_revision` e outbox na mesma transação; parada entre os dois não deixa nada pela metade e o ciclo seguinte fecha (`already_published`).
  10. Auditoria da importação gravada pelo serviço na transação do lote (some no rollback; replay não duplica); controller sem escrita própria.
  - Fora dos achados: `tools/finance-sync/contract/__pycache__/*.pyc` fora do controle de versão (`tools/finance-sync/.gitignore`).
- Arquivos/contratos alterados: `tools/finance-sync/pipeline/**`, `src/FinanceApp.Infrastructure/FinanceSync/{GitSyncTarget,SyncPublisher,ImportBatchService}.cs`, `src/FinanceApp.Api/Controllers/SyncController.cs`, `deploy/finance-sync/{purge.sql,LEIA-ME.md}`, testes FinanceSync, `DECISIONS.md` (D-18, D-19). Contrato, schemas e fixtures intactos; nenhum endpoint novo ou alterado na resposta.
- Como executar testes: os mesmos do FS-01 a FS-03 acima.
- Evidências e resultados (21/12/2026, em `34d6e17`): pipeline pytest **20/20 PASS** (4 novos); `check_contract.py` **15/15 PASS**; `export_case_batches.py --check` PASS; unit **317/317 PASS**; integração no devdb **88/88 PASS** (5 novos); build Api e Worker 0 erros.
- Pendências ou riscos:
  - Estado SQLite do pipeline mudou de forma (blobs/deliveries/jobs, cursores por nome): estados anteriores não são migrados (nada implantado).
  - Novos status do publisher (`conflict`, `binding_mismatch`) exigem ação de operador; o runbook do FS-05 precisa dizer como limpar o diretório de trabalho ou o remoto.
  - Rotação de `kid` no publisher: o arquivo remoto sob outra chave vira `conflict` até o publisher ter o novo `kid` (só um `kid` configurado).
  - Demais riscos do FS-01 a FS-03 seguem.
- Próxima ação (única): aceite da orquestradora; FS-05 não iniciado.

## FS-03 | PASS (repo privado real NOT RUN, por escopo)
- Owner / branch / SHA: Claude / `claude/finance-sync-backend-ef12a3` / código em `0490c49` (sobre `16cfab8`).
- Escopo entregue: publisher (D-17). `SnapshotBuilder` monta o snapshot v1 do usuário a partir do banco (contas ativas, lançamentos confirmados até `data_as_of`, kinds importados, posições `Quantity*CurrentPrice` com `stale` após 5 dias, cobertura pela regra do contrato); `SnapshotRules` revalida antes de cifrar; `SyncEnvelope` sela em AES-256-GCM com AAD do contrato e nonce novo por arquivo; `GitSyncTarget` publica `latest.enc` num repositório Git de staging (diretório local / bare de teste) com retry; `MarkPublished` avança `published_revision` e marca o outbox. Revisões acumuladas saem num único arquivo (coalescência). `SyncPublishWorker` roda a cada `IntervalSeconds` quando habilitado. Logs só com status e revisão. Nenhum endpoint, contrato, schema ou fixture mudou.
- Arquivos/contratos alterados: `src/FinanceApp.Infrastructure/FinanceSync/{MobileSnapshot,SnapshotRules,SnapshotBuilder,SyncEnvelope,GitSyncTarget,SyncPublisher}.cs`, `DomainMapping.TypeOf`, `src/FinanceApp.Worker/{SyncPublishWorker,Program}.cs`, `tests/**/FinanceSync*`, `tools/finance-sync/publisher/consume.py`, `DECISIONS.md` (D-17).
- Como executar testes:
  - `pwsh tools/devdb/devdb.ps1 start`; `$env:FINANCEAPP_TEST_PG='Host=127.0.0.1;Port=55432;Username=postgres'; dotnet test tests/FinanceApp.IntegrationTests --filter FinanceSyncPublisher` (com `$env:FINANCESYNC_STAGING_OUT=<dir>` guarda o repo e a chave de teste)
  - `python -I tools/finance-sync/publisher/consume.py --repo <dir>/<id>/staging.git --key <dir>/<id>/sync.key --cache <dir>/cache.json`
  - `dotnet test tests/FinanceApp.UnitTests`
- Evidências e resultados (21/12/2026):
  - Publisher **8/8 PASS** em PostgreSQL: publica e o snapshot decifrado dá entradas 500000, saídas 18170, saldos 241830/120000/0/0; sem mudança → `no_change`; 3 escritas → um arquivo na revisão 4 (saídas 18770); hook `pre-receive` recusa uma vez → retry publica, recusa sempre → `failed` sem marcar, depois recupera; `already_published`; remoto na revisão 99 → `remote_ahead` sem sobrescrever; escrita não commitada / revertida não é publicada; varredura do repo e dos logs sem nomes, descrições, valores ou chaves em claro; URL com credencial recusada.
  - `consume.py` no repo guardado: aceita a revisão 4 (14 lançamentos, entradas 500000, saídas 18770, caixa 361230, patrimônio 361230, cobertura incompleta); 2ª leitura noop; branch com `main~1` recusado como rollback; chave errada → falha de autenticação.
  - Unit **317/317 PASS** (3 novos: vetores do contrato abrem com `SyncEnvelope.Open` e os inválidos falham; ida e volta + cabeçalho autenticado; snapshots válidos passam e os inválidos por regra falham em `SnapshotRules`). Integração completa **83/83 PASS**. Build Api e Worker: 0 erros.
- Pendências ou riscos:
  - Repo privado real, token/deploy key e agendamento na VM NOT RUN (FS-05). A imagem do Worker precisa do `git`.
  - Mensagens de `SnapshotRules` não são idênticas às do oráculo em alguns casos inválidos (id duplicado, cobertura); o teste confere só que há erro.
  - Posições usam `CurrentPrice`/`UpdatedAt`; mudança de preço de mercado não gera revisão (ver FS-02).
  - O widget (FS-04) deve usar o mesmo cache anti-rollback que `consume.py` simula.
- Próxima ação (única): auditoria do FS-01..FS-03 pela orquestradora; depois FS-04/FS-05.

## FS-02 | PASS
- Owner / branch / SHA: Claude / `claude/finance-sync-backend-ef12a3` / código em `a2f357a` (sobre `27bafbf`).
- Escopo entregue: `ImportBatchService` (D-15) — revalida o lote v1 (hashes de identidade, sinais, contadores, status derivado), escopo pelo JWT (owner, conta e contrapartidas do mesmo usuário), plano idêntico ao oráculo (skip, `duplicate_conflict`, `ambiguous_overlap`, `ambiguous_transfer`, pareamento ≤ 3 dias) e aplicação atômica em `InUserTransactionAsync`; modos `dry_run`/`import`/`replay` + status por idempotency key; endpoint `api/v1/sync/import-batches` desligado por padrão (`FinanceSync:Import:Enabled`). Outbox (D-16): `SaveChanges` avança `sync_state.revision` e grava `sync_outbox` na mesma transação, uma revisão por usuário por transação. Migration aditiva `AddFinanceSync` + `deploy/finance-sync/{migration,rollback}.sql` idempotentes e `LEIA-ME.md`. Só endpoint novo: nenhum contrato existente mudou.
- Arquivos/contratos alterados: `src/FinanceApp.{Api,Application,Contracts,Domain,Infrastructure}` (nada no Desktop), `deploy/finance-sync/**`, `tests/**/FinanceSync*`, `tools/finance-sync/pipeline/export_case_batches.py`, `DECISIONS.md` (D-15, D-16). Contrato e fixtures intactos.
- Como executar testes:
  - `pwsh tools/devdb/devdb.ps1 start`; `$env:FINANCEAPP_TEST_PG='Host=127.0.0.1;Port=55432;Username=postgres'; dotnet test tests/FinanceApp.IntegrationTests`
  - `dotnet test tests/FinanceApp.UnitTests`
  - `python -I tools/finance-sync/pipeline/export_case_batches.py --check` (lotes dos CSV para os testes .NET)
- Evidências e resultados (21/12/2026, em `a2f357a`):
  - Integração **75/75 PASS** (51 anteriores + 24 novos). Os 16 casos de `import-cases.json` dão os passos e totais esperados no PostgreSQL. Desligar a regra `ambiguous_overlap` reprova C05 (mutação desfeita).
  - Isolamento: outro usuário não importa para o dono, não lê status nem faz replay; lote próprio com contrapartida em conta alheia → `rejected`. Rollback: falha no 2º save não deixa lançamento, lote, entrada, outbox nem revisão; reenvio importa uma vez e o terceiro é replay. Dry run não grava nem gera revisão. Lote adulterado → `rejected` sem gravar. Exclusão e correção pelo desktop sobrevivem à reimportação sobreposta (3 inseridos, 3 ignorados). Revisões 1..8 consecutivas com 8 escritas concorrentes; edição de conta fora de `InUserTransactionAsync` gera revisão; escrita que falha e auditoria não geram. Desktop: estorno, fatura e RDB viram `adjustment`; entradas 5.000, saídas 331,70.
  - Migration: dados antigos intactos depois de subir e depois de descer. Ensaio dos scripts no devdb: `migration.sql` 2×, `rollback.sql` 2×, `migration.sql` de novo, dados preservados; `has-pending-model-changes`: nenhuma.
  - Unit **314/314 PASS** (24 novos: lotes válidos/inválidos do contrato, normalização, mapeamento de kind).
- Pendências ou riscos:
  - Lote `pending_review` fica gravado; não há fluxo de revisão/liberação ainda (reenviar o mesmo arquivo devolve o mesmo resultado). Precisa de desenho próprio.
  - Pareamento de transferência só com transferências criadas por importação; uma transferência lançada à mão no desktop e depois importada vira duplicata. Idem despesa manual + importada.
  - Mudança de preço de mercado (global) não gera revisão: patrimônio do snapshot só atualiza na próxima mudança do usuário.
  - Imagem nova em banco revertido falha nas escritas: rollback = imagem anterior + `rollback.sql` (LEIA-ME).
  - Endpoint sem restrição de rede própria: depende de JWT e do flag; FS-05 decide LAN/loopback.
- Próxima ação (única): FS-03.

## FS-01 | PASS (teste real de e-mail NOT RUN, por escopo)
- Owner / branch / SHA: Claude / `claude/finance-sync-backend-ef12a3` / base `658134f`; código em `51c9b59`.
- Escopo entregue: pipeline `tools/finance-sync/pipeline/` (D-13, D-14). Bronze: bytes imutáveis por sha256 + manifesto SQLite (mensagens, anexos, arquivos, cursor), janela de recuperação de 72 h, lock contra execução sobreposta, backoff em erro transitório, parada em erro de autenticação; limites de tamanho/extensão/MIME. Roteamento por binding configurado. Silver: PySpark `local[2]` (UI desligada, temp no estado, Spark só sobe quando há arquivo e para em seguida), tudo-ou-nada por arquivo. Gold: lote v1 validado no schema + relatório de qualidade, gravado uma vez por idempotency key. CLI `run --eml-dir`, `drop`, `reprocess`, `status`. `GmailMailSource` mapeia a API sobre um serviço já autorizado; OAuth fica para o FS-05.
- Arquivos/contratos alterados: `tools/finance-sync/pipeline/**`, `DECISIONS.md` (D-13, D-14). Contrato, schemas e fixtures intactos.
- Como executar testes: `cd tools/finance-sync/pipeline; python -m venv .venv; .venv\Scripts\python -m pip install -r requirements.txt; .venv\Scripts\python -m pytest -q` (Java 17+).
- Evidências e resultados (21/12/2026, em `51c9b59`): pytest **16/16 PASS**. Gold do `extrato-conta-2026-12.csv` é igual ao `batches/nubank-conta-a-2026-12.json` e passa `batch_errors` do oráculo. Cenários: mesma mensagem duas vezes → nada novo, Gold intacto; mesmo arquivo renomeado em outro e-mail → `duplicate_file`; `malformado.csv` → quarentena `row 1: invalid date`; cabeçalho desconhecido, `.pdf`, remetente sem rota e anexo grande (bytes não guardados) → quarentena; reprocessamento após adicionar a rota → Gold, os demais continuam em quarentena, rodar de novo não muda nada; repetição legítima sem id → ocorrências 1, 2 e 1 com 3 `entry_id` distintos; mensagem atrasada dentro da janela entra, fora dela não. `check_contract.py`: PASS.
- Pendências ou riscos: e-mail real e Gmail OAuth NOT RUN (sem configuração autorizada). Formato Nubank segue presumido (D-07). Na VM o Spark precisa de Java 17+ e de N/memória medidos (FS-05).
- Próxima ação (única): FS-02.

## FS-04 | PASS sintético em Node; tudo que exige iPhone está NOT RUN
- Owner / branch / SHA: Codex implementou (plugin oficial, `codex:rescue` em modo escrita, uma tarefa, sem Review Gate e sem revisão Codex); Claude conduziu, verificou e commitou. Branch `claude/finance-sync-ios-761c01`, base `658134f` (contrato `176845f`). SHA testado: o commit que adiciona esta seção.
- Escopo entregue (`mobile/scriptable/`): `FinanceSync.js` (widget Small/Medium/Large, refresh manual ao executar no app, parâmetro `hide`), `FinanceSync-Setup.js` (Keychain: `finance-sync.key.<kid>`, `.token`, `.repo`, `.path`; não imprime segredos), `FinanceSync-SelfTest.js` (17 vetores + S01–S06 no aparelho), `FinanceSyncModule.js` (bundle CommonJS para `importModule`, `@noble/ciphers` 2.5.0, gerado por esbuild 0.28.2), `lib/` (envelope, anti-rollback, validação pós-decifragem, cache atômico cifrado, cliente GitHub atrás de interface, KPIs em centavos BigInt, view-model), `test/`, `INSTALL.md` (pt-BR).
- Arquivos/contratos alterados: só `mobile/scriptable/**` e esta seção. Nenhuma proposta em `DECISIONS.md`; contrato, fixtures, vetores, `tools/finance-sync/**` e `src/` intactos.
- Como executar testes: `cd mobile/scriptable; npm ci; npm run build; npm test`.
- Evidências (21/12/2026, Node 26.15.0, conferidas pelo condutor):
  - `npm ci` limpo: OK, 0 vulnerabilidades (a tentativa offline do Codex falhou com `ENOTCACHED`; refeita com rede).
  - `npm run build`: os dois bundles saem byte a byte iguais aos commitados (sha256 conferido).
  - `npm test`: 59/59 PASS, sem rede: 17 vetores pelo bundle, S01–S06 com cache persistido, 22 snapshots inválidos rejeitados, 2 válidos com KPIs exatos de `expected-kpis.json`, promoção interrompida, offline/arquivo corrompido mantém o último estado, chave rotacionada ausente mantém o piso de revisão, respostas fora de ordem, adaptador GitHub com transporte fake, layouts e modo oculto, setup de rotação, self-test do aparelho 23/23 no harness Node.
  - Cores do tema iguais a `Themes/Tokens.xaml` (`FaInk`, `FaPink`, `FaAmber`); o bundle não usa WebCrypto, `TextEncoder/Decoder`, `atob/btoa` nem `Buffer`.
- NOT RUN (exige iPhone real): execução no Scriptable e `importModule` do bundle; self-test no aparelho; setup e leitura do Keychain; download privado real do GitHub com token; widget na tela inicial nos três tamanhos e com `hide`; atualização via 5G com o desktop desligado; modo avião/offline com cache; troca de chave (rotação de `kid`); renderização das fontes/cores no iOS.
- Pendências ou riscos:
  - O título do widget é o texto `FinanceApp` com as cores dos tokens; a marca "finance." (memória do projeto: integrada sem commit no checkout principal) não está neste branch.
  - `esbuild` tem script de postinstall que o npm não executou (`allowScripts`); o build funcionou assim mesmo neste Windows.
  - O cliente lê o arquivo da branch padrão; o caminho e o repositório vêm do publicador (FS-03).
- Próxima ação (única): o usuário roda os testes no iPhone (`mobile/scriptable/INSTALL.md`) depois que o FS-03 publicar um envelope de staging; até lá, só o self-test sintético.

## FS-00 | PASS (com 2 itens NOT RUN abaixo)
- Owner / branch / SHA: Claude / `claude/finance-sync-contract-1e3344` / base `f6337c5`; **contrato e vetores congelados em `176845f`** (após a auditoria Codex; o congelamento anterior `bf8e1fb` está superado). FS-01 e FS-04 partem daqui.
- Escopo entregue: baseline e mapa de integração (`BASELINE.md`); contrato v1 (lote canônico, snapshot móvel, envelope AES-256-GCM) com convenções de sinal, kind, dedupe, reconciliação, cobertura e anti-rollback; fixtures sintéticas Nubank e de um banco/cartão fictícios; 16 casos de importação e KPIs de snapshot em centavos; 3 lotes e 22 snapshots inválidos; 17 vetores cripto e 6 sequências de cache.
- Arquivos/contratos alterados: `docs/finance-sync/**`, `tools/finance-sync/**`, `tests/FinanceApp.UnitTests/FinanceSync/EnvelopeVectorTests.cs`, `.gitattributes` (fixtures `-text`). Nada em `src/`, WinUI, deploy ou CI.
- Como executar testes:
  - `python -I tools/finance-sync/contract/check_contract.py`
  - `python -I tools/finance-sync/contract/make_vectors.py`
  - `cd tools/finance-sync/crypto-proof; npm ci; npm test`
  - `dotnet test tests/FinanceApp.UnitTests`
- Evidências e resultados (21/12/2026, em `176845f`):
  - build Api e Worker: 0 erros; unit tests 292/292.
  - checker: 15/15 PASS. Simular as regressões dos achados 2 e 7 reprova C05 e C15; alterar uma expectativa reprova.
  - Python vectors PASS (17 casos + 6 sequências, rebuild byte a byte); JS 28/28 PASS sem `crypto`, `TextEncoder/Decoder`, `atob/btoa`, `Buffer`; o validador JS rejeita os 22 snapshots inválidos; .NET `AesGcm` 2/2.
- Auditoria Codex (`/codex:adversarial-review`, uma passada, sem nova rodada): 10 achados, **10 aplicados, 0 recusados** (D-09 a D-12):
  1. pernas de transferência reservadas; duas pernas para uma pendente → revisão (C13).
  2. multiplicidade sem id só em dia integral; sobreposição parcial → `ambiguous_overlap` (C05 alterado, C14).
  3. `rows_rejected > 0` → `needs_review`; contadores conferidos (lotes inválidos).
  4. `coverage.complete` exige fonte por conta, reconciliada, até `data_as_of`, e cartão presente (3 snapshots inválidos).
  5. fórmula única de saídas no §2/§5 de `CONVENTIONS.md`.
  6. corte em `data_as_of`: fixture válida movida para 22/12 (saldos iguais); linhas posteriores inválidas.
  7. conflito inclui contrapartida e vínculo de estorno (C15).
  8. `account_type` no lote; perna positiva na conta-cartão válida (C16) e positiva em conta corrente rejeitada.
  9. anti-rollback com sequências S01–S06, inclusive após rotação de `kid`.
  10. validação pós-decifragem (`invalid_payload`, V16) com snapshot completo na rotação (V02).
- Pendências ou riscos:
  - NOT RUN, bloqueio do FS-04: decifrar os vetores no Scriptable do iPhone. `@noble/ciphers` é só ESM; o widget precisa de bundle compatível com `importModule`.
  - NOT RUN: testes de integração (sem PostgreSQL no gate).
  - Formato Nubank presumido (D-07): validar com amostra autorizada no FS-01. Extrato Nubank sem id e sem período declarado cai em `ambiguous_overlap` nos dias de borda.
  - Mapeamento para o domínio de `refund`, `card_payment` sem conta de cartão e aplicação/resgate: aberto para o FS-02 (`BASELINE.md`).
  - Review Gate do Codex não foi ligado (`reviewGateEnabled: false` conferido); a revisão duplicada que esta sessão iniciou foi cancelada.
- Próxima ação (única): abrir FS-01 (Claude) e o preparo do FS-04 (Codex) a partir de `176845f`.
