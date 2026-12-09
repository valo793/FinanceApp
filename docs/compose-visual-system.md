# Finance / COMPOSE.SYSTEM v0.9

## Revisão editorial a partir da referência visual

A revisão posterior substitui a composição Ledger inicial: hero tipográfico em duas linhas, painel de saldo em papel claro com tinta escura, resumo mensal escuro ao lado, fluxo de caixa e distribuição em colunas 2:1, navegação expandida com descrições. Mantém os nomes reais das métricas: o saldo não é rotulado como patrimônio consolidado.

Contas agora usam GridView com carteiras e controles existentes; tipos de conta são localizados e números formatados em duas casas. Preferências usam seções expansíveis. Transações mantêm o workspace e filtros; investimentos preservam seus modos e controles analíticos.

EditorialMotion centraliza entradas escalonadas de 280 ms com atraso limitado a 200 ms. OrbitSignature é uma marca decorativa, não um indicador; sua oscilação de 18 segundos para ao sair da página ou desativar a janela. Ambos respeitam a preferência de animações do Windows. Não se animam saldos com valores intermediários artificiais.

LineChart ganhou altura mínima de 220, redesenho ao carregar, grade pontilhada e mensagens para histórico vazio ou com um registro. DonutChart usa legenda abaixo da visualização para evitar overflow em colunas estreitas. Cores iniciais rosa e papel substituem o azul/índigo saturados. Tooltips e dados existentes foram preservados.

Inspeção nativa: dashboard com dados de staging e contas; segunda iteração corrigiu overflow horizontal, legenda e formatação. Build/publicação e suíte existente passaram. A validação visual não equivale a uma regressão completa de todos os fluxos financeiros.

## Direção aprovada: Ledger × Orbit

Em 03/12/2026 foi escolhida a estrutura Ledger com as cores Orbit e uma terceira cor apenas para detalhes. A implementação usa fundo #10121B, superfícies #1C1B29 e #30243B, texto #F7EFF3, secundário #C2B9CD, rosa #FFA9CF e detalhe azul-pervinca #A9BFFF. O blue-periwinkle identifica índices, não receitas ou status financeiro.

Navegação compacta retrátil e busca no cabeçalho; dashboard com saldo e fluxo de caixa no mesmo plano, métricas em trilho lateral; contas com linhas amplas, superfície ameixa e saldos claros; transações com linhas densas; preferências separadas por divisórias. Os contratos e comandos continuam os existentes.

Correção do protótipo: botões de conta recebiam fundo padrão claro do navegador e herdavam texto claro. Agora fundo e texto são explícitos na direção Ledger. No aplicativo, texto principal sobre a superfície mais clara das contas mede 12,90:1; secundário 7,71:1; detalhe azul-pervinca 8,04:1. Estes cálculos não substituem uma auditoria completa de acessibilidade.

O material abaixo registra a exploração anterior. A combinação aprovada acima prevalece sobre a paleta e navegação iniciais.

## Direção

Adaptação nativa WinUI 3 da biblioteca HTML fornecida, sem incorporar WebView, CSS, shaders ou dependências de UI. Identidade editorial: grafite #0D0F14, superfície #151820, papel #F6F3EE e rosa #F379AF. Verde, vermelho e âmbar permanecem reservados a significado financeiro e feedback. O rosa foi clareado em relação ao #F34F99 da referência para leitura sobre superfícies escuras.

## Curadoria da referência

| Estudo | Aplicação |
| --- | --- |
| Editorial Offset / Poster Split | Entrada com narrativa à esquerda e formulário à direita; formulário único em janela estreita. |
| Broken Bento / Signal Desk | Saldo dominante, projeção e movimentos secundários; cartões com borda discreta, distribuição modular e títulos numerados. |
| Editorial Index / Command Palette | Navegação lateral adaptável e acesso visível à busca de comandos já existente, mantendo Ctrl+P e demais atalhos. |
| Soft Dissolve / Sheet Lift | Entrada nativa de página; desativada na inicialização quando Windows desabilita animações. |
| Frost Glass | Profundidade obtida por superfícies foscas opacas e bordas, sem blur contínuo. |
| Accent Fill / Form Validation / Toast Stack | Estados nativos de hover, pressionado, foco e desabilitado; mensagens existentes continuam próximas ao contexto e InfoBar mantém sua severidade. |

Foram examinados os bundles GRID, MOTION, MICRO, PAGE, THEME_HOVER, OBJECTS e CONFIRM embutidos como strings JSON no HTML. Os exemplos interativos usam handlers, timers, requestAnimationFrame, reset de cenas e prefers-reduced-motion. Partículas, metal líquido, magnetismo de cursor, embaralhamento de caracteres, contagens artificiais e cortinas foram descartados por custo, distração e legibilidade financeira. Nenhuma confirmação simulada ou função de desfazer foi transportada para operações reais.

## Composição e interação

- Ritmo espacial: margens de página 32, intervalos 16/24, cartões de raio 12, controles de raio 8.
- Título com índice e ação contextual. Abaixo de 860 pixels de conteúdo, ações descem para outra linha.
- Navegação Auto: painel expandido em janelas amplas, compacto em intermediárias e recolhido nas menores.
- Tipografia principal 32, métricas de saldo 36, textos secundários com contraste reforçado; texto permanece selecionável/legível pelos controles nativos conforme seu comportamento original.
- Controles nativos preservam teclado, foco e estados. Não foram substituídos por elementos desenhados sem acessibilidade.
- Configurações ganharam largura útil; diálogos e cartões de ativos usam a mesma escala espacial.

## Preservação e validação

Bindings, nomes de controles, handlers de negócio, DTOs, endpoints e comandos existentes foram preservados. A busca visível chama a mesma paleta de comandos existente. Não há novo fluxo financeiro ou dados demonstrativos inseridos no aplicativo.

Build e publicação Windows verificadas; comparação dos bindings XAML sem divergências. Entrada conferida no aplicativo nativo. Validação visual autenticada e testes de ponta a ponta das telas com dados dependem do servidor de staging, informado como desligado. A compilação mantém avisos preexistentes do MVVM Toolkit sobre AOT; esta publicação não habilita AOT.

O atalho existente continua apontando para artifacts/desktop-staging/win-x64 por meio do launcher SSH. O ambiente permanece staging.

## Revisão de polimento — dezembro de 2026

- A camada cromática foi fechada em `App.xaml`: `Bg*`, `Border*`, `Text*`, `Accent*`, `Paper` e `Ink` são as únicas fontes de cor da interface.
- Os gráficos reutilizam esses recursos para linhas, áreas, legendas, tooltips, estados vazios e paleta do donut; não há mais cores de protótipo espalhadas pelos componentes XAML.
- A assinatura Orbit é decorativa, respeita `UISettings.AnimationsEnabled` e pausa quando a janela perde foco.
- O estado sem histórico é comunicado explicitamente no gráfico, evitando uma área visual quebrada quando a API ainda não entregou série suficiente.
- A composição responsiva mantém o patrimônio como âncora, o fluxo como leitura principal e o donut como resumo secundário, sem overflow horizontal.
