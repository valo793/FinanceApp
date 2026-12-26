# FinanceApp | Guia de execução com agentes — Claude Code + Codex

**Versão:** 1.0 · 21/12/2026  
**Leia primeiro:** `01_FinanceApp_Escopo_Finance_Sync.md` (requisitos, contratos, segurança, fases e critérios de aceite).  
**Objetivo deste guia:** concluir a implementação com menos contexto repetido, menos chamadas e menos conflitos de código.

## 1. Estratégia recomendada

Assumindo que “Cloud” seja Claude/Claude Code, use **Claude como implementador principal** e **Codex como especialista na frente iPhone e auditor de integração/deploy**. Não faça os dois implementarem a mesma feature, nem use ambos para reanalisar todo o repositório a cada sessão.

A melhor economia de tokens vem de um contrato compartilhado, fronteiras nítidas, testes executáveis, branches separadas e notas curtas de handoff. Não é necessário um agente por camada. A distribuição em duas frentes só vale depois do checkpoint FS-00; antes disso os agentes criariam soluções incompatíveis. Se seus limites de uso forem restritos, execute em série por checkpoint, mantendo o mesmo protocolo.

```mermaid
flowchart TD
    A[FS-00: Claude audita repo e congela contratos] --> B[Claude: FS-01 e FS-02]
    A --> C[Codex: cliente móvel e testes sintéticos]
    B --> D[Claude: FS-03 publisher]
    C --> E[Codex: validação do cliente]
    D --> F[Merge e teste ponta a ponta com Codex]
    E --> F
    F --> G[FS-05: Codex deploy staging / teste real com usuário]
    G --> H[Usuário autoriza produção]
```

| Frente | Dono principal | Limite de responsabilidade |
|---|---|---|
| Contratos/baseline FS-00 | Claude; Codex consulta pontual para prova JS | Arquitetura e decisões; vetores sintéticos, sem escrever duas implementações de negócio. |
| Data Engineering FS-01 | Claude | Python, e-mail, Spark, camadas, fixtures e testes dessa frente. |
| Backend FS-02/03 | Claude | .NET, EF, importação, outbox, publisher, segredos abstratos, testes servidor. |
| Widget FS-04 | Codex | Scriptable, criptografia interoperável, cache, KPIs, 3 layouts, testes JS e guia iPhone. |
| Integração/FS-05 | Codex | Revisão de diff, teste staging, deploy, runbook, teste operacional; correções de backend voltam a Claude. |
| Aceite produção | Usuário | Decisões materiais, credenciais reais, teste no iPhone e janela de deploy. |

**Recomendação prática:** deixe Claude fazer FS-00 e, enquanto ele implementa a ingestão/back-end em sua branch, deixe Codex trabalhar só no widget com o contrato e fixtures já congelados. Codex não precisa ter acesso ao banco, e-mail ou VM para desenvolver o widget. A frente local de deploy começa depois dos merges.

## 2. Pacote de contexto que deve ser entregue uma única vez

### Obrigatório desde o começo

- Os dois documentos deste kit (preferencialmente anexar/copiar na pasta docs do repo ou projeto de trabalho). Não copie o histórico inteiro da conversa; a informação necessária está no escopo.
- Repositório `https://github.com/valo793/FinanceApp`, clone atualizado, branch padrão `main` (confirmada), SHA de baseline e acesso de leitura do código. Para implementar, conceda escrita **somente nas branches de trabalho** se o ambiente permitir; não dar push direto em main.
- README, instruções do repo/AGENTS.md, estrutura da solução, docs de arquitetura, migrations, configuração de deploy e testes atuais. Deixar a IA ler arquivos diretamente do clone, não anexar ZIP integral e repo simultaneamente.
- Nomes das instituições que realmente entrarão no MVP, tipos de conta e 1–3 amostras **sintéticas ou sanitizadas** por formato (cabeçalhos, ordem de colunas, separador, encoding, data, valores, saldo quando existente). Incluir casos de reenvio, compra repetida e transferência; não usar extratos reais em prompts, issues ou commits.
- Um pequeno conjunto de resultados esperados (ex.: saldo inicial 100000 centavos, entradas 50000, saídas 20000, saldo final 130000; transferência interna sem efeito líquido). Congelar com a equipe de agentes.
- Informação da VM e staging: hostname `dataplataform`, versão OS/arquitetura a confirmar, CPU/RAM/disco efetivamente alocáveis, método de deploy, rede interna, nome do serviço e portas **não secretas**. Informe se o ambiente de cloud não alcança a LAN: isso é esperado e não justifica abrir portas.
- Para Codex/widget: identidade visual e assets Finance existentes, apenas os necessários (PNG/SVG do wordmark e cores, se o projeto ainda não os contém). Scriptable instalado no iPhone; teste humano do dispositivo disponível no gate apropriado.

### Acessos progressivos (não entregue tudo para todos)

| Recurso | Quando | Quem realmente precisa |
|---|---|---|
| Repositório de código | FS-00 | Ambos; use autorização/Git do ambiente; não compartilhe PAT em chat. |
| Docker/.NET/Python/JDK e banco descartável | FS-00 | Implementador, em ambiente local/cloud isolado com fixtures. |
| Caixa de e-mail exclusiva e OAuth | FS-01 após teste offline | Processo local de ingestão; usuário autoriza OAuth e armazena segredo localmente. |
| Staging / banco de teste | FS-02/03 | Agente de integração ou processo dedicado; credencial restrita por escopo, não dump de produção. |
| Novo repositório privado de sync | FS-03 | Publisher com escrita mínima; Scriptable com leitura mínima; CI não precisa da chave. |
| SSH na VM e deploy | FS-05 | Codex local/usuário, conta limitada e autenticação via chave adequada; staging primeiro. |
| Chave de criptografia real | FS-03/04, só após prova | Publisher e Keychain do iPhone; nunca o chat, Git, CI ou um agente que não precise do segredo. |

**Ação crítica hoje:** o repo principal do FinanceApp está público (confirmado por consulta de metadados). Não adicionar nenhum arquivo financeiro real, JSON claro, token ou chave a ele. Se preparar um repo para sync, mantenha-o privado desde a criação. Os agentes podem trabalhar com fixtures públicas, nunca com dados reais. Não habilite runner self-hosted para executar PRs externos ou código não confiável na sua VM.

## 3. Convenções de colaboração

### Uma fonte de verdade

Sugestão para registrar arquivos no repo (adequar às convenções existentes):

- `docs/finance-sync/SCOPE.md` — documento 01, estável durante a implementação.
- `docs/finance-sync/EXECUTION.md` — este guia.
- `docs/finance-sync/DECISIONS.md` — apenas decisões que mudam contrato/arquitetura, com data e justificativa curta.
- `docs/finance-sync/STATUS.md` — resumo vivo (máximo 60–100 linhas, sobrescrever estado ao avançar).
- `docs/finance-sync/contracts/` — schemas JSON, convenções semânticas e fixtures sintéticas, ou local equivalente já adotado.
- `docs/finance-sync/ACCEPTANCE.md` — tabela de gates e evidências, sem segredos.

Não gerar um plano enorme para cada task, nem duplicar documentação. Uma feature deve ter um responsável, um status e um aceite. Não registrar cadeias de pensamento, logs industriais completos ou dumps em documentos.

### Git / isolamento

1. Leader cria branch de contrato, por exemplo `feat/finance-sync-contract`; congela schema canônico/snapshot, fixtures e vetores após FS-00. Registrar commit e integrar contrato a branch base de trabalho conforme política do repo.
2. Claude: `feat/finance-sync-backend`. Codex: `feat/finance-sync-ios`. Use worktrees ou clones separados. Ambos partem do mesmo commit de contrato.
3. Definir mapa de ownership real após inventário. Exemplo: Claude é dono de `src/FinanceApp.*` (mudanças servidor), diretório de pipeline e testes backend. Codex é dono de `mobile/scriptable/` e testes JS. Não editar os mesmos arquivos de contracts, docs de status ou CI em paralelo: liderar via PR curta, acordar a alteração e atualizar contrato central uma vez.
4. Revisões pequenas por checkpoint. Não rebase/descarte mudanças do outro agente sem consentimento. Merge ordem contrato → backend/publisher → widget (ou widget isolado se testes não dependem do backend) → integração. Arquivo de status deve apontar o SHA efetivamente testado.
5. Produção segue o processo de release existente. Não alterar infraestrutura de produção, migração irreversível, firewall, SSH ou grants reais sem aprovação.

### Handoff compacto (colar no STATUS.md)

```markdown
## FS-XX | [PASS / FAIL / NOT RUN / BLOCKED]
- Owner / branch / SHA:
- Escopo entregue:
- Arquivos/contratos alterados (somente paths relevantes):
- Como executar testes (comandos reais):
- Evidências e resultados:
- Pendências ou riscos:
- Próxima ação (única):
```

Use resultados curtos: comando, número de testes, falha relevante e trecho mínimo. Não requerer outro agente para ler cada diff se a frente está isolada e os testes passam. Auditoria cruzada faz sentido no final de contrato, segurança/crypto e integração.

## 4. Protocolo para economizar tokens e tempo

- Instruir agente a ler primeiro somente AGENTS/README, docs pertinentes, tree de alto nível e pontos de entrada. Usar busca seletiva (`rg`, manifests, nomes de entidades) e abrir arquivos relevantes; não despejar todo repositório, dependências, node_modules, bin/obj, dados ou logs.
- Na sessão inicial, permitir que produza um inventário curto (baseline real + decisões e blockers). Em seguida implementar a fatia; evitar ciclos de “propor plano → reescrever plano → pedir aprovação” para decisões reversíveis já autorizadas pelo escopo.
- Manter uma sessão/sandbox por frente, com contextos atualizados do mesmo repo. Após compactação ou troca de modelo, carregar apenas SCOPE, DECISIONS, STATUS, contrato e diff ativo. Evitar anexar de novo os dois documentos em cada mensagem.
- Usar agente forte no desenho de contratos, regras de integridade, integração e revisão de segurança; para adaptações mecânicas, testes repetitivos e revisão de diffs delimitados, usar modo/modelo mais econômico que o agente/assinatura oferecer. Não assumir que um modelo específico será sempre mais rápido ou barato. Medir minutos/tokens disponíveis e custo de falhas, não usar máximo de raciocínio em todas as tarefas.
- Testar incrementos, não a solução completa a cada linha. Rodar testes relevantes em cada alteração; rodar suíte ampla nos gates e antes de integrar. Reproduzir falha com comando mínimo, consultar documentação somente quando há dúvida concreta, não instalar dependências/SDKs repetidos. Usar caches e lockfiles do projeto.
- Priorizar FS-00 → um formato → endpoint → publisher → widget. Evitar multi-banco, PDF/OCR, serviços novos, refatorações cosméticas e dashboard de observabilidade completo antes do MVP. Defina limite de tentativas (sugestão 2 tentativas focadas por falha não trivial), depois registre o erro e peça decisão apenas se bloqueante.
- Não aprovar artificialmente um teste ausente. Fazer dry-run, simular dados e deixar NOT RUN quando a execução depender de ambiente/credencial/telefone. Nunca usar PASS por inferência.
- A IA não deve pedir confirmação para cada edição/teste benigno, mas é obrigada a parar para ações destrutivas, mudanças de contrato, segredos/produção, custos ou ampliação de superfície de rede. Não desabilitar proteções para “ganhar velocidade”.

## 5. Prompts iniciais para copiar

### Prompt A — Claude Code (engenharia principal)

> Você é o implementador principal do Finance Sync no repositório existente FinanceApp. Leia os documentos 01 e 02 e as instruções do repo. Trabalhe em branch isolada. Sua frente é FS-00 (contrato e baseline), FS-01 (ingestão e Spark), FS-02 (.NET, importação e outbox), FS-03 (publisher). Audite a arquitetura real e faça apenas mudanças necessárias. Comece pelo FS-00: baseline, riscos, caminhos dos pontos de integração, contrato canônico/snapshot, regras de sinais e categorias, fixtures sintéticas, prova de interoperabilidade criptográfica com o cliente (coordenada com Codex) e mapa de arquivos de ownership. Entregue contrato versionado e SHA para Codex antes de alterar outros pontos compartilhados. Depois execute incrementalmente a fatia vertical de um banco, sem esperar revisão de mudanças reversíveis já previstas. Não desenvolva o widget, não refatore WinUI, não exponha a rede, não publique dados reais, não insira credenciais. Integre pelo domínio existente, preserve compatibilidade e teste os critérios de cada gate. Atualize STATUS e entregue commits por fase. Se a VM/e-mail real não estiver acessível, use mocks e deixe explícito o que falta testar; não simule sucesso. Seja econômico no retorno: resumo, arquivos, comandos/resultados, riscos e próximo passo. Não faça deploy de produção.

### Prompt B — Codex (widget, validação e integração)

> Você é o responsável pela frente iOS, revisão de integração e staging do Finance Sync. Leia os documentos 01 e 02, o contrato congelado, fixtures/vetores e o STATUS (SHA do FS-00). Trabalhe em branch/worktree isolada, sem duplicar a frente de Claude. Implemente somente Scriptable: prova da biblioteca criptográfica no runtime alvo, download privado, validação, cache offline, cálculos puros e testes JS, layouts Small/Medium/Large seguindo a identidade Finance, timestamps de cobertura/frescor e guia de instalação. Consuma exclusivamente o contrato e fixtures, sem precisar de banco, e-mail, credenciais reais ou acesso à LAN para começar. Proponha mudanças de contrato via DECISIONS antes de editar compartilhados; não implemente a mesma lógica de ingestão que Claude. Após FS-02/03 integrados, revise o diff de forma focada (segurança, outbox, idempotência, semântica de saldos, compatibilidade), rode testes e valide o fluxo em staging. Prepare FS-05 e a lista de testes reais no iPhone, incluindo 5G com desktop desligado. Não faça deploy em produção sem autorização. Se iOS ou segredo ainda não estiver disponível, registre NOT RUN, sem alegar que funciona em dispositivo real. Entregue commits, comandos/resultados e handoff curto.

### Continuação após compactação (qualquer agente)

> Retome a frente atribuída no STATUS do Finance Sync, na branch/SHA registrada. Leia apenas o escopo, decisões, contrato, diff e arquivos necessários ao checkpoint aberto. Não reinicie o diagnóstico completo. Confirme o ponto de partida, execute a próxima ação e atualize evidências no handoff. Pare se houver conflito de contrato, ação de produção, segredo ou bloqueio. Não repita tarefas já comprovadas.

## 6. Ordem de ações do usuário

1. Clonar/atualizar FinanceApp e verificar se o ambiente Claude tem os arquivos, dependências e Git. Entregar documentos e amostras fictícias; pedir FS-00 com Prompt A.
2. Obter SHA do contrato e fixtures; caso a compatibilidade Scriptable/crypto seja incerta, instalar Scriptable e permitir uma prova local sintética antes de iniciar desenvolvimento de verdade. Repassar SHA/STATUS a Codex com Prompt B.
3. Claude segue ingestão → domínio → publisher; Codex desenvolve widget em paralelo após o gate. Deixar credenciais reais para depois dos testes sintéticos.
4. Preparar caixa dedicada e regras de encaminhamento. Confirmar disponibilidade real dos formatos bancários, frequência e encaminhamento de anexos; autorizar OAuth de forma interativa quando necessário. Se o banco só envia por solicitação manual, documentar essa limitação em vez de prometer automatização inexistente.
5. Criar/aprovar repo privado de sync com credenciais por função; testar em staging com tokens/segredos provisionados fora do chat. Não autorizar mudanças na WAN.
6. Integrar branches; validar todos os gates. Codex pode executar staging via VM/SSH local autorizado. Instalar script e chave no iPhone fora do chat. Testar uma alteração sintética pelo desktop e outra via ingestão, verificar publicação, abrir widget via 5G com PC pessoal desligado, depois offline. Repetir com amostra real autorizada.
7. Autorizar release de produção somente após evidência, runbook e rollback; expandir bancos um de cada vez. Revisar consumo de CPU/RAM e necessidade de Spark local de acordo com medição, sem introduzir cluster.

## 7. Decisões a confirmar somente quando forem necessárias

| Decisão | Default proposto | Quando confirmar |
|---|---|---|
| Primeiro banco/formato | Nubank CSV, se houver arquivo encaminhável válido | FS-00/01; usuário fornece fixture sanitizada. |
| Métrica principal do widget | Saldo de contas ou patrimônio, indicados separadamente | FS-00/04; não misturar saldo com patrimônio/credit card. |
| Período de cache | Mês atual + janela histórica pequena para gráficos | FS-00; limites de snapshot e retenção. |
| Frequência | Ingestão 15–30 min, publicação após mudança confirmada com coalescência | FS-01/03, medir limites reais; iOS sem SLA fixo. |
| Ambiente | Dev/CI sintético, staging isolado, produção após aceite | FS-00/05. |
| Protocolo cripto | AEAD interoperável via biblioteca madura, validar no Scriptable | FS-00; sem fallback claro. |

**Não é necessário comprar ferramenta, criar uma dúzia de agentes ou dar acesso irrestrito à máquina para começar.** O primeiro passo de maior retorno é o contrato + fixture + prova técnica do widget. O sucesso não é medido por quantidade de arquivos gerados, mas por uma transação cruzando a pipeline com integridade e chegando ao celular.
