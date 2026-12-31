# Progresso — reconstrução do desktop fiel ao Figma

Branch: `ui/figma-fidelity` (local, sem push). Base: `main`. Snapshot do trabalho visual anterior: `cbe1a05`.

## Status por tela / modal

Legenda: Impl = Implementado · Comp = Compilado · Exec = Executado · VisVal = Validado visualmente · FunVal = Validado funcionalmente (navegação, abrir/fechar, validação inline; **nenhum dado foi criado** no staging).

| Figma | Tela / modal | Impl | Comp | Exec | VisVal (1280 / 1440 / 1920) | FunVal | Commit |
|-------|--------------|------|------|------|-----------------------------|--------|--------|
| 01 | Login | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ (sem digitar senha) | 9f056f1, be59690 |
| 02 | Cadastro | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | parcial — não enviei cadastro | 9f056f1, be59690 |
| 03, 10, 11 | Visão geral (Bento) | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ | e0d0d28 |
| 04 | Transações | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ filtros/abas | fb5ea9d |
| 05 | Contas | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ | 249f100 |
| 06 | Recorrências | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ calendário, dia | f08e70f |
| 07 | Carteira | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ detalhes, abas, faixas | fddf7dc |
| 08 | Watchlist | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ | fddf7dc |
| 09 | Configurações | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | parcial — não salvei preferências nem mexi em 2FA | fdcf096 |
| Modal | Nova receita / Novo gasto | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ validação, sem salvar | a81c521 |
| Modal | Compra / venda / rendimento de ativo | ✓ | ✓ | ✓ | ✓ 1280 / ✓ 1440 | ✓ cálculo qtd × preço, sem salvar | a81c521 |
| Modal | Nova conta | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ sem salvar | 249f100 |
| Modal | Novo / Editar investimento | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ sem salvar | 8c208a1 |
| Modal | Nova categoria / Nova fonte | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ cor, ícones, prévia, sem salvar | 8c208a1 |
| Modal | Nova recorrência | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ sem salvar | f08e70f |
| — | Busca global (Ctrl K) | ✓ | ✓ | ✓ | ✓ / ✓ / ✓ | ✓ | c718ed8 |
| — | Menu de perfil, atalhos, sair | ✓ | ✓ | ✓ | ✓ 1280 | ✓ (cancelei o "Sair") | 711b42b |

## Observações das capturas

- Os anéis de foco que aparecem no dock e em botões das capturas vêm da automação (UI Automation dá foco de teclado ao elemento acionado); com mouse eles não aparecem.
- Capturas feitas com o build publicado (`artifacts\desktop-staging\win-x64`), API de staging via túnel, dados reais do usuário. Nenhum registro foi criado, editado ou excluído.

## Testes

- `dotnet test tests/FinanceApp.UnitTests` — 28 aprovados, 0 falhas.

## Pendências conhecidas

Ver `divergence-matrix.md` (inclui problemas pré-existentes que não alterei).

## Telas de análise (12/12/2026)

Capturas em `validation/analytics/`, com dados sintéticos e build Debug.

| Tela | 1280 / 1440 / 1920 | Vazio | API sem análises | Valores ocultos |
|---|---|---|---|---|
| Visão geral | ✓ / ✓ / ✓ | ✓ | ✓ | ✓ |
| Projeções | ✓ / ✓ / ✓ | ✓ | ✓ | ✓ |
| Performance | ✓ / ✓ / ✓ | ✓ | ✓ | ✓ |
| Comparativos | ✓ / ✓ / ✓ | ✓ | mesmo cartão de erro, não capturado | só percentuais |
| Watchlist | ✓ / ✓ / ✓ | ✓ convite | ✓ lista simples | preços de mercado visíveis |
| Painéis de detalhe e "Meta e premissas" | ✓ / ✓ / ✓ | — | — | não capturado |

- `dotnet test tests/FinanceApp.UnitTests`: 114 aprovados.
- Conferido com a API de staging nas três resoluções, com o build publicado. Essas capturas não entram no repositório. "Salvar" em "Meta e premissas" não foi acionado.

## Família visual do AI Lab (31/12/2026)

Capturas em `validation/ai-lab/`, com dados sintéticos e build Debug.

- Dashboard e modo de edição conferidos em 1280×720, 1440×900 e 1920×1080. As demais telas, em pelo menos um dos tamanhos.
- `dotnet test tests/FinanceApp.UnitTests`: 301 aprovados. `probe:hittest` no diálogo de gasto: todos os botões clicáveis.
- Transações e Contas viraram uma tela só, Movimentos (`TransactionsPage`). O usuário escolheu a variante B do rascunho, "Carteira no topo".
  - Os cartões ficam em camadas (`Controls/CardFan`). O selecionado vai para a esquerda, por cima; os outros ficam por baixo, para a direita, alinhados no topo e na base. "Ver todos", Esc ou um segundo clique tiram a seleção.
  - Ao lado ficam entradas, saídas, resultado e as barras por dia (`Controls/FlowStrip`). Clicar num dia filtra; em "Todos os meses", cada par é um mês.
  - Com um cartão escolhido, os totais somam os lançamentos confirmados da conta, na moeda dela. O servidor não tem esse número por conta.
  - A gestão das categorias foi para o botão Categorias.
