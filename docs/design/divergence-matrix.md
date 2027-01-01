# Matriz de divergências — Desktop × Figma

Referência: `docs/design/figma/` (PNGs 2×; 1440×900 DIP). Capturas finais: `docs/design/validation/after/` (build publicado, API de staging, dados reais — nada foi criado).

Prioridade: **P1** afeta função ou leitura · **P2** visível ao comparar lado a lado · **P3** detalhe fino.

| # | Prio | Tela | Figma | Implementado | Motivo |
|---|------|------|-------|--------------|--------|
| 1 | P2 | Carteira / Watchlist | Placeholder "IMG" no avatar do ativo | Iniciais do ticker (3 letras) | A API não tem campo de logo; não há SVG/imagens exportadas. |
| 2 | P2 | Novo investimento | Tile "Identidade do ativo" com "+" para enviar logo | Tile mostra prévia das iniciais; sem upload | Mesmo motivo do #1 — inventar upload exigiria mudar API. |
| 3 | P2 | Watchlist | Texto de demonstração | "Nenhum ativo acompanhado ainda." / lista real | Sem dados falsos no ambiente real. |
| 4 | P2 | Nova recorrência | Checkbox "Lançamento fixo (recorrente)" | Mapeado para `AutoConfirm` (efetiva automaticamente) com tooltip | Toda recorrência já é fixa; o único booleano real do contrato é AutoConfirm. |
| 5 | P3 | Nova recorrência | Sem campo de intervalo | Intervalo fixo = 1 | Figma não mostra o campo; regra existente aceita 1. |
| 6 | P3 | Novo gasto / Nova receita | Só o checkbox "fixo" | Ao marcar, aparecem Periodicidade, "A cada" e "Efetivar automaticamente" | Fluxo existente cria a recorrência a partir desses campos; escondidos por padrão para manter o layout do Figma. |
| 7 | P3 | Nova categoria | Ícone da prévia em tinta | Ícone da prévia na cor escolhida | Única forma de a cor escolhida aparecer na prévia. |
| 8 | P3 | Nova categoria | 6 ícones fixos + "+" | "+" abre "Mais ícones" (ícones de linha já existentes) | O "+" do Figma não tem destino desenhado. |
| 9 | P3 | Rebalanceamento | — (não desenhado) | Diálogo de simulação no padrão DialogFrame; cripto fora das classes-alvo | Lógica existente do ViewModel; nada é registrado. |
| 10 | P3 | Diálogos | Botão "Fechar" sem foco | Foco inicial em "Cancelar" | Evita tooltip sobre a moldura e Enter confirmando ação destrutiva. |
| 11 | P3 | 720 px de altura | Layout 1440×900 | Densidade compacta (< 1360 × < 800): títulos e paddings menores, corpo dos diálogos rolável | Evita corte de conteúdo em 1280×720. |
| 12 | — | Todas | Raios de 16 a 24, bordas brancas translúcidas, títulos grandes | Raios de 6 a 12, bordas em tom mais claro do fundo, títulos menores em SemiBold, rótulos técnicos em Cascadia Mono | Pedido do usuário em 31/12/2026: mesma família visual do AI Lab. |
| 13 | — | Dashboard e Investimentos, modo de edição | Página inteira visível | Só a barra, a grade e o painel de propriedades | Pedido do usuário em 31/12/2026. |
| 14 | 04, 05 | Transações e Contas | Duas telas | Uma tela, Movimentos: carteira em camadas, totais e barras por dia no topo, lançamentos agrupados por dia abaixo | Pedido do usuário (31/12/2026) |

## Problemas pré-existentes mantidos (não alterei regra de negócio)

| Prio | Onde | Problema |
|------|------|----------|
| ~~P1~~ corrigido | Editar investimento | A edição agora envia o `IsPinned` atual do ativo (aprovado pelo usuário em 10/12). |
| ~~P1~~ corrigido | Editar investimento | A edição agora envia a conta e a data de compra do formulário (pré-preenchidas com os valores atuais; aprovado pelo usuário em 10/12). |
| P2 | Validação de ticker | Sair do campo ticker revalida e sobrescreve nome/preço atual já digitados. |
| P3 | Novo gasto/receita | Ao marcar "fixo", a recorrência começa no período seguinte (regra existente). |

## Corrigido nesta rodada (cola de apresentação, contrato inalterado)

- Nova categoria: o "Limite mensal" digitado era descartado; agora vai em `MonthlyBudgetLimit` (campo já existente no contrato).

## Revisão independente (rodada 2, 10/12/2026)

Revisor independente comparou as capturas reais com o Figma. Correções no commit 7c7ae12:

| Prio | Tela | Achado | Status |
|------|------|--------|--------|
| P0 | Nova receita / Nova recorrência | Valor "R$ 0,00" sumia do bloco de valor (campo focado ficava vazio) | Corrigido; aguarda captura com API |
| P1 | Todos os diálogos | Recuo ~64 px em vez de 32 (padding nativo do ContentDialog somado) | Corrigido; aguarda captura com API |
| P1 | Novo investimento | Largura 1178 em vez de 1238 e conteúdo espremido | Corrigido (1236, limitado à janela); aguarda captura |
| P1 | Nova conta | Chips Ameixa/Grafite/Papel que não existem no Figma | Removidos |
| P1 | Login / Cadastro | Divisão 611/463 e formulário centralizado | Corrigido: 640/80/463/161 e formulário a ~90 px do topo do cartão (login, 1440) — validado |
| P1 | Carteira / Watchlist | Colunas da lista de ativos espalhadas para a direita | Corrigido (pesos do Figma); aguarda captura |

Revalidado logado em 10/12 (build publicado e capturas em `validation/after/`): valor da receita/recorrência, recuo dos diálogos (a causa real era `ContentDialogPadding` = 32,28 global, agora 0), Novo investimento sem corte em 1280 e 1440, colunas da Carteira, Nova conta sem chips. O botão Fechar deixou de ser parada de Tab (Esc fecha): os diálogos abrem no primeiro campo e a dica "Fechar · Esc" não cobre mais a moldura.

P2 corrigidos e validados (1440): toggle de Configurações com trilho 48×26 e botão grande; amostras de cor 32 px e nome da prévia em creme (Nova categoria); placeholder creme na Busca global e no valor dos diálogos; colunas de Transações (Categoria 389, Valor 700, Status 865 vs Figma 390/700/865).

P2 ainda pendentes: checkbox pequeno do Figma; forma das ondas do Login; espaçamentos do calendário de Recorrências e "Neste mês"; tamanho do saldo em Contas; larguras do grid inferior em 1920; prefixo "R$ " nos campos numéricos; altura das linhas da Busca global (o estilo já define 40 px; não reproduzi os 46 medidos).

Divergência mantida de propósito: o rodapé do Login mostra "Conectado a 127.0.0.1:5000" em vez de "Dados demonstrativos · ambiente de apresentação", porque o app usa dados reais e o texto do Figma seria falso.

## Telas de análise (12/12/2026, mockups em `figma/analytics`)

| Mockup | App | Motivo |
|---|---|---|
| Selo "dados ilustrativos" | Selo com o mês atual no Dashboard | O app usa dados reais |
| Abas coladas à esquerda, sem ícone | Abas com ícone e recuo, como na Carteira (Figma 07) | Um só padrão de abas no app |
| Legendas citam a cor por escrito ("VERDE POSITIVO"); Alocação pinta o texto | Marcador na cor real e texto neutro: traço para linhas, quadrado para barras, células e anel | Pedido do leo em 12/12 |
| Detalhe do ativo só com texto | Gráfico de preço mês a mês à esquerda e os mesmos dados à direita | Pedido do leo em 12/12 |
| Filtros de período em Projeções | Horizonte e botão "Ajustar meta e premissas" | A projeção depende do prazo da meta, não de um período passado |
| R$/% em Comparativos | Sem essa troca | Índices não têm valor em reais |
| Filtro de instituição na Watchlist | Período, classe e ativo | Ativo acompanhado não tem conta |
| P/VP na Watchlist | Ausente | A API não tem fonte para esse dado |
| Visão geral termina em "Quem moveu a carteira" | Mais uma linha: saldo, gastos do mês e recorrências | Já existiam no Dashboard e continuam úteis |

A paleta do Figma não separa bem âmbar e verde para daltônicos. Legenda, tooltip com o nome da série e tabelas compensam.
