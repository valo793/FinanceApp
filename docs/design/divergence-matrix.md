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

## Problemas pré-existentes mantidos (não alterei regra de negócio)

| Prio | Onde | Problema |
|------|------|----------|
| ~~P1~~ corrigido | Editar investimento | A edição agora envia o `IsPinned` atual do ativo (aprovado pelo usuário em 10/12). |
| ~~P1~~ corrigido | Editar investimento | A edição agora envia a conta e a data de compra do formulário (pré-preenchidas com os valores atuais; aprovado pelo usuário em 10/12). |
| P2 | Validação de ticker | Sair do campo ticker revalida e sobrescreve nome/preço atual já digitados. |
| P3 | Novo gasto/receita | Ao marcar "fixo", a recorrência começa no período seguinte (regra existente). |

## Corrigido nesta rodada (cola de apresentação, contrato inalterado)

- Nova categoria: o "Limite mensal" digitado era descartado; agora vai em `MonthlyBudgetLimit` (campo já existente no contrato).
