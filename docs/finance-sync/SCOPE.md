# FinanceApp | Escopo de implementação — Finance Sync

**Versão:** 1.0 · 21/12/2026  
**Destinatário:** agente implementador  
**Objetivo:** automatizar a ingestão de extratos bancários e entregar um widget financeiro offline-first ao iPhone, sem disponibilizar a API ou o banco de dados na internet.

## 1. Instrução de trabalho

Implemente uma evolução incremental do FinanceApp existente, não um novo aplicativo. Leia este documento e o repositório antes de alterar código. Confirme a arquitetura real e registre o baseline (branch, SHA, testes, migrations e infraestrutura). Os nomes de serviços, schemas e arquivos novos deste escopo são sugestões, não afirmações sobre estruturas já existentes. Aproveite as abstrações do projeto e evite refatorações alheias ao objetivo.

**Não comece pelo redesign do WinUI, por um aplicativo iOS nativo ou por integração com Open Finance.** Entregue uma fatia vertical funcional com um único banco e arquivos sintéticos antes de expandir para outros provedores. Não declare tarefas concluídas sem evidência executável.

## 2. Contexto verificado e premissas

- Código existente: https://github.com/valo793/FinanceApp, branch padrão `main`, visibilidade pública confirmada em 21/12/2026.
- O README consultado confirma .NET 10, API ASP.NET Core, PostgreSQL/EF Core, WinUI 3, worker de recorrência, JWT/refresh token e projetos Api, Application, Domain, Infrastructure, Contracts, Worker e Desktop, além de tests, docs e deploy.
- Ambiente previsto: servidor Proxmox, VM 200 Debian, hostname `dataplataform`; confirme configuração atual, recursos e caminho de deploy antes de instalar componentes. A aplicação é utilizada na intranet; o desktop pessoal não deve ser necessário ao funcionamento da ingestão.
- Fontes inicialmente pretendidas: extratos bancários encaminhados a um e-mail exclusivo do FinanceApp, começando pelo Nubank **se houver um arquivo real encaminhável e recorrente**. Formatos, frequência e disponibilidade de cada banco ainda precisam ser validados.
- Ferramentas pretendidas: Python, PySpark local, PostgreSQL, .NET, GitHub e Scriptable para iOS. Usar JavaScript no dispositivo para cálculos e widgets. Não pressupor WebCrypto ou outra API criptográfica disponível no Scriptable sem teste.
- O servidor é a autoridade sobre transações e regras de negócio; GitHub é transporte de snapshots, não banco de produção; telefone é consumidor read-only com cache durável.
- Entregáveis não exigem cobrança adicional recorrente nem serviços pagos como condição de funcionamento; verificar franquias e termos atuais antes de escolher componentes.

## 3. Fluxo alvo

```mermaid
flowchart TD
    A[Bancos: extratos por e-mail] --> B[E-mail pessoal: regras de encaminhamento]
    B --> C[Caixa exclusiva FinanceApp]
    C --> D[Python: polling, validação, download]
    D --> E[Bronze: arquivos brutos locais]
    E --> F[Silver: PySpark, normalização e qualidade]
    F --> G[Gold: lote reconciliado]
    G --> H[Serviço de importação .NET]
    H --> I[(PostgreSQL existente)]
    J[FinanceApp Desktop / API] --> I
    I --> K[Outbox / alteração de revisão]
    K --> L[Publisher local: snapshot + criptografia]
    L --> M[GitHub: repositório privado de sync]
    M --> N[iPhone: Scriptable + cache local]
    N --> O[KPIs e widgets Small/Medium/Large]
    P[GitHub Actions: CI com dados sintéticos] -. valida contratos e código .-> H
    P -. valida testes do snapshot .-> L
```

Todas as conexões do servidor para Gmail e GitHub são **de saída**. Nada de abrir portas na WAN, expor PostgreSQL, habilitar API pública ou instalar runner para código não confiável na VM de produção. O workflow hospedado do GitHub não terá acesso direto à LAN. O computador pessoal pode permanecer desligado.

**Atualização significa:** dado recebido e confirmado no FinanceApp → revisão publicável → próxima atualização permitida pelo iOS. Não há promessa de saldo bancário em tempo real, nem de frequência exata de atualização do widget.

## 4. Ingestão e camadas de dados

### 4.1 Caixa de entrada e captura

- Criar conta ou caixa dedicada, sem acesso a e-mails pessoais além dos que o usuário encaminhar. Preferir regras de encaminhamento explícitas no e-mail pessoal e validar a entrega dos anexos, inclusive quando o provedor exige confirmação.
- Começar com um fluxo Gmail API/OAuth, escopo de leitura mínimo necessário (validar no provedor); tratar autorização inicial, renovação, revogação e falha de autenticação. Não coletar usuário/senha nem automatizar navegação em internet banking.
- Job local Python executado por timer/worker (intervalo configurável, sugestão inicial 15–30 min). Usar cursor durável e janela de recuperação; não depender de mensagens não lidas como único estado. Implementar catch-up, bloqueio contra sobreposição, backoff e execução manual/reprocessamento.
- Identificar remetentes/formatos esperados, MIME real, extensão, limites de tamanho e hash SHA-256. Encaminhamento modifica cabeçalhos; origem aparente não é prova suficiente de autenticidade. Tratar anexos como dados não confiáveis. Não executar macros, comandos ou links contidos em e-mails.
- Preservar identidade da mensagem e anexo, timestamps, hash, origem reconhecida, status de ingestão e motivo de falha. Arquivo desconhecido, corrompido, malformado ou sem mapeamento inequívoco → quarentena, sem gerar transações.
- Não marcar/deletar e-mails como mecanismo de integridade. Não exigir que a caixa de e-mail permaneça como único backup. Definir retenção e permissões do volume bruto.

### 4.2 Bronze, Silver, Gold

| Camada | Saída | Regra |
|---|---|---|
| Bronze | Anexo original imutável + manifesto técnico | Arquivos/manifests em volume privado; hashes evitam reingestão desnecessária. |
| Silver | Parquet normalizado | Leitura PySpark, parsing determinístico, tipagem, mapeamento da instituição/conta, tratamento de erros. |
| Gold | Lote canônico de importação + relatório de qualidade | Validação, deduplicação, reconciliação, indicação de conflitos e proveniência. |
| Serving | Entidades oficiais PostgreSQL do FinanceApp | Persistir via caso de uso de domínio/importação; fonte única de verdade. |

PySpark em execução local `local[N]`, sem cluster permanente, sem exposição da UI Spark, sem adicionar Kafka/Airflow/Databricks/Fabric nesta fase. Dimensionar N, memória JVM, diretório temporário e limites após medir recursos/concorrência reais; não deixar Spark ocioso consumindo capacidade. Usar Parquet simples e funções testáveis; Delta Lake somente se houver requisito demonstrável.

Separar adaptadores por instituição/formato. Primeiro CSV; incluir OFX/XLSX apenas conforme necessidade real, PDF/OCR como entrega posterior caso o banco não disponibilize formato estruturado. Não manter uma segunda base transacional concorrente na Gold.

### 4.3 Contrato canônico e integridade

Congelar um contrato v1 compartilhado antes de dividir tarefas. Campos conceituais:

- owner/account scope (vincular a conta oficial, nunca presumir pelo texto do e-mail), instituição, identificador externo quando fornecido, ID interno estável;
- moeda ISO, valor assinado em unidades mínimas (centavos para BRL, sem float), data contábil/efetiva e timestamp quando disponível; precisão, locale, fuso e formato explícitos;
- natureza (receita, despesa, transferência, ajuste etc.), descrição normalizada, referência de contrapartida quando necessária, estado, proveniência (hash/linha/identificador de origem);
- período do extrato, saldo inicial/final quando disponíveis, versão da origem e status de reconciliação.

Evitar duplicidade de anexos e transações mesmo com reenvio, alteração de nome, extratos sobrepostos, falhas/retries e backfill. Preferir IDs bancários; sem ID confiável, usar fingerprint determinístico com tratamento de ocorrências e conflito, preservando operações legítimas idênticas. Não confundir duplicidade com duas compras iguais. Transferências internas não são receita/despesa consolidada; pagamento de fatura não duplica gastos já registrados (definir base caixa/competência e equivalências). Estornos, ajustes e correções não são inseridos silenciosamente como novos fatos. Distinguir data do extrato da data da movimentação.

Validar total/saldo quando o extrato oferecer referência; diferença fica explícita e impede confirmação automática do lote conforme política. Se saldo inicial/final não estiver disponível, marcar cobertura incompleta/não reconciliada, sem inventar saldo. Não deduzir patrimônio de extratos de conta corrente sem posições atualizadas de investimento.

## 5. Importação no FinanceApp existente

1. Inventariar modelos, mapeamentos EF Core, migrations, regras de autenticação/ownership, endpoints de criação/alteração/exclusão e worker. Comparar com o contrato de importação.
2. Adotar serviço de aplicação .NET de importação em lote com idempotency key e transação atômica (API interna autenticada em LAN/loopback, ou interface de job equivalente). Python não deve escrever diretamente nas tabelas de negócio ignorando EF, auditoria e domínio. Pode escrever em área/staging separada se justificado, com permissões limitadas.
3. Reutilizar entidades e regras existentes. Adicionar tabelas/colunas somente nas migrations justificadas, com FK/unique constraints, auditoria, isolamento de usuários/contas e compatibilidade dos dados atuais.
4. Modos dry-run, import, replay e consulta de estado. Status explícitos (recebido, validado, importado, rejeitado, pendente de revisão). Nenhuma importação duplicada após timeout quando resultado for desconhecido.
5. Ao concluir a mesma transação de negócio, registrar mudança relevante no outbox ou mecanismo equivalente durável. Cobrir criação, edição, exclusão, importação, estorno, recorrência e alterações de saldo/posição que afetem métricas. Evitar eventos em duplicidade, processar somente após commit; revisão monotônica persistente e coalescência por janela, com publish at-least-once e idempotência.
6. A UI desktop e os endpoints existentes precisam continuar funcionando. Se houver correção de classificação, refletir no snapshot seguinte; nenhuma dependência do iPhone ou GitHub para o funcionamento normal de FinanceApp.

## 6. Mobile Snapshot e GitHub

### 6.1 Contrato de sincronização

Preferir snapshot **completo e limitado**, substituindo o anterior, não uma cadeia de deltas cuja perda possa alterar saldos. Ex.: mês atual e anteriores configuráveis, saldo de abertura reconciliado por conta e série histórica de patrimônio já consolidada onde aplicável. Reduzir exposição: enviar identificadores pseudônimos de contas, valores/tipos/datas necessários aos KPIs e posição agregada; não transportar extratos, nome de estabelecimentos, CPF, e-mail, números de conta, chaves, tokens ou descrições sensíveis.

Exemplo sintético de payload claro antes de criptografar (e não do arquivo a publicar):

```json
{
  "schema_version": 1,
  "revision": 142,
  "generated_at": "2026-12-21T21:00:00Z",
  "data_as_of": "2026-12-21T18:00:00Z",
  "currency": "BRL",
  "period": {"start": "2026-12-01", "end": "2026-12-31"},
  "account_opening_balances": [
    {"id": "acc_01", "amount_minor": 800000, "reconciled": true}
  ],
  "transactions": [
    {"id": "t1", "account_id": "acc_01", "date": "2026-12-21", "kind": "income", "amount_minor": 150000},
    {"id": "t2", "account_id": "acc_01", "date": "2026-12-21", "kind": "expense", "amount_minor": -25000}
  ],
  "positions": [],
  "coverage": {"complete": false, "sources": []}
}
```

Os campos finais serão definidos no checkpoint de contrato. Tipos/convenções de sinal e base financeira devem ser versionados. Calcular saldo por conta a partir de abertura + movimentações apropriadas; calcular entradas/saídas consolidadas excluindo transferências internas; mostrar patrimônio apenas com ativos/passivos/posições válidos e sem dupla contagem. Tratar estornos, primeiro saldo, período, posições defasadas, multisaldo e riscos de dupla contagem nos testes. Metas e orçamentos são dados explícitos de configuração, não números inventados. Sem cobertura confirmada, exibir indicador de parcialidade/último saldo conhecido.

### 6.2 Transporte e segurança (obrigatório)

- Repositório principal `valo793/FinanceApp` é **público**: código, contratos, testes sintéticos e documentação sem segredos. Criar/aprovar separadamente um **novo repositório privado** (ex.: `SYNC_REPO`, nome a confirmar). Jamais publicar dados reais no repo principal, issues, logs, artifacts de CI ou releases.
- Publisher local lê uma visão transacional consistente e gera arquivo criptografado autenticado (AEAD, por exemplo AES-GCM com biblioteca madura). Definir envelope versionado, algoritmo, key ID, nonce único por chave/arquivo, ciphertext e tag. Autenticar metadados pertinentes; validar interoperabilidade com iPhone antes de fixar biblioteca/algoritmo. Não inventar criptografia. Provar com vetores de teste cruzados e teste de adulteração. Se Scriptable não suportar implementação auditável e validada, bloquear sync real e propor alternativa segura; sem downgrade para texto claro.
- Chave gerada localmente por fonte criptograficamente segura, provisionada fora do GitHub e dos prompts. Chave e credencial de leitura no Keychain do Scriptable; chave e credencial de escrita armazenadas em secret store/arquivo com permissões restritas no servidor. Separar tokens e limitar ao repo privado (read-only para telefone; write mínimo para publisher). Documentar rotação/revogação, nunca colocar token em URL, código, Git ou logs.
- Publicar um arquivo `latest.enc` (nome sugerido), por atualização condicional / comparação de versão remota, apenas após validar o snapshot. Tratar conflito, rate limit, indisponibilidade e retry; revisão não publicada continua na fila. Não gerar commits em execução sem mudanças. Evitar publicação por transação individual. Não rebaixar revisão por publish concorrente ou replay.
- Histórico Git pode reter indefinidamente versões criptografadas e metadados de publicação. Definir retenção e alternativa de transporte antes de crescimento excessivo; apagar arquivo do HEAD não apaga histórico, e revogar um token não revoga bytes já baixados. Minimizar janela, tamanho e campos, planejar rotação de chave e não usar repositório de código como histórico financeiro.
- GitHub Actions executa CI, valida contratos/código e testes com fixtures sintéticas, não lê e-mail real, não acessa a LAN, não recebe chave de descriptografia e não precisa rodar a cada snapshot. A atualização real é um job local. Qualquer workflow de produção adicional requer aprovação e desenho separado.

## 7. iPhone — Scriptable

Desenvolver JavaScript modular, instalável no Scriptable sem Xcode/conta de desenvolvedor da Apple, com instruções de importação e configuração inicial.

- Cliente privado HTTPS autenticado para baixar o snapshot. Verificação de revisão, versão compatível, tamanho, autenticação do envelope e validação de payload antes de uso. Rejeitar versão antiga/adulterada; guardar cache em arquivos locais não sincronizados para nuvem, preferencialmente preservar arquivo criptografado e descriptografar quando necessário; escrita atômica do último estado válido. Tratar falta de chave/token sem apagar cache válido.
- Cálculo local em centavos e com funções puras: saldo, entradas, saídas, resultado, progresso de meta, compromissos ou posições quando dados disponíveis. Sem acesso para editar transações nesta fase.
- Widget Small (saldo/patrimônio escolhido + data), Medium (entradas, saídas, saldo/resultado), Large (KPIs, evolução e meta opcional). Utilizar identidade Finance existente (wordmark/rosa, visual escuro coerente), sem reescrever desktop ou recriar interface de terceiros. Dados fictícios para preview.
- Exibir carimbo da última origem dos dados e última sincronização, distinguir cache offline/defasado e cobertura incompleta. Tempo máximo de defasagem configurável e estado inicial sem dados. Solicitar refresh periódico conforme API suportada, mas o sistema decide quando executar. Disponibilizar refresh manual pelo app/script e um modo de ocultação dos valores para privacidade na tela inicial.
- Testar no iPhone real do usuário: instalação, autenticação, Wi-Fi/5G fora da LAN, troca de chave, offline, nova revisão, versão incompatível, arquivo ruim, expiração de credencial, todos os tamanhos. Não afirmar execução em iOS apenas porque testes Node passaram.

## 8. Execução em fases e critérios de aceite

| ID | Entrega e gate obrigatório | Evidência |
|---|---|---|
| FS-00 | Auditoria baseline, mapa de mudanças e decisões; provar leitura de fixture e prova criptográfica JS/.NET ou Python; contrato congelado | SHA, saída dos testes, schema e vetores sintéticos, plano de migration/rollback. |
| FS-01 | Email → Bronze idempotente + Silver/Gold com um formato bancário sintético; teste real só depois de configuração autorizada | Mesma mensagem duas vezes, erro de formato, reprocessamento, repetição legítima, arquivo em quarentena. |
| FS-02 | Importação atômica no domínio + outbox | Testes de isolamento, duplicidade, rollback, correção/exclusão, transferências e reconciliação; dados existentes preservados. |
| FS-03 | Publisher local → repo privado (staging separado) | Revisão produzida só após commit, retry e conflito, nenhum texto claro em Git/logs, consumo simulado. |
| FS-04 | Scriptable + integração ponta a ponta | Fixtures e vetores interoperáveis, KPIs idênticos aos esperados, offline, adulteração, migração de contrato, teste iPhone com 5G e PC pessoal desligado. |
| FS-05 | Deploy controlado na VM + operação | Runbook, timer, recursos medidos, logs sanitizados, backup/restauração, retorno ao release anterior; aceite do usuário para produção. |

FS-01 e preparos de FS-04 podem ocorrer em paralelo **após** FS-00. A validação final de FS-04 espera FS-02/03. Não expandir para vários bancos antes de uma fatia vertical idempotente passar. Cada gate deve apontar teste/comando, resultado PASS/FAIL/NOT RUN e bloqueios; NOT RUN não é PASS.

### Cenários mínimos transversais

- Dois bancos/contas com operações iguais; reenvio e sobreposição; correção de registro; importação interrompida; transferência entre contas; compra + pagamento de cartão; estorno; saldo não reconciliado.
- Atualização manual via desktop e importação disparando o mesmo fluxo de publicação; falha entre commit e publish; restart; execução concorrente; ausência de mudanças; indisponibilidade do Gmail/GitHub.
- Usuário A não lê/edita registros de B; tokens expiram/rodam; log nunca expõe dados ou credenciais; backup local de dados e chave com política própria.
- Snapshot antigo, inválido, adulterado ou incompatível rejeitado; persistência do último estado válido; KPIs sem dupla contagem; origem temporal visível.
- Build/testes existentes sem regressão e integração em ambiente de staging com contas/fixtures artificiais.

## 9. Operação, performance e fora de escopo

- Instrumentar quantidade de anexos/lotes/linhas, duplicidades, falhas por motivo, atraso da última ingestão válida, tamanho e revisão do snapshot, tempos de job, uso máximo de CPU/RAM/disco; sem conteúdo financeiro nos logs.
- Preferir timers/worker existentes, execução incremental e paralelismo limitado. Não reprocessar todo histórico por padrão; backfill em lotes com CLI. Definir limites reais após medir na VM e evitar dependências duplicadas.
- Deploy repetível, sem root desnecessário, configuração fora do Git, sem tocar firewall/SSH/LAN sem necessidade explícita. Testar restauração de banco, volume e segredo; alterações de produção, provisionamento OAuth/credenciais e retenção final precisam de aprovação.
- Não incluído neste escopo: Open Finance pago, scraping bancário, automação do app de banco, leitura irrestrita de e-mail, cloud data warehouse, app iOS nativo/Apple Watch, sincronização bidirecional, trading automatizado, UI desktop nova. Adicionar novos bancos depois do MVP.
- Entregar código versionado, migrations, testes/fixtures, scripts de deploy, documentação de setup e operação, documentação de contrato e matriz de aceite. O documento 02 define a distribuição de responsabilidade, a ordem de execução e os prompts.

**Definição de pronto:** um extrato sintético (e, após autorização, uma amostra controlada real) entra pela caixa dedicada, é transformado e importado uma única vez, as revisões são sincronizadas de forma autenticada/criptografada para o iPhone, e o widget exibe cálculos coerentes com a base mesmo fora da intranet. Não se depende do desktop pessoal, não há nova superfície pública de entrada na VM e não há segredos/dados reais em artefatos públicos.
