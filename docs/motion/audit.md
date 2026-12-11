# Auditoria de motion — rodada 3 (10/12/2026)

Referência comportamental: `compose_system_microanimations_v09.html` (JS e CSS lidos: laboratório de páginas, micro, objetos,
tipografia, grade, sucesso, toast). Brief completo: `brief.md`. Evidências dinâmicas: `evidence/r3/` (filmstrips de 8 quadros
com o tempo de cada um, tirados de rajadas a ~12–20 ms/quadro, e alguns quadros brutos).

Classificação (estrita):

- **Fiel**: reproduz o algoritmo do HTML: mesma geometria, máscara, curva e fases, com tempos dentro do token.
- **Parcial**: o mecanismo certo existe, mas falta uma fase, um contexto ou um detalhe do HTML.
- **Simplificada**: no lugar do efeito há um fade, um deslocamento simples ou o comportamento nativo do WinUI.
- **Não implementada**: não existe na aplicação.
- **N/A**: a tela não tem o objeto que o efeito anima (está escrito por quê). Não é uma desculpa: onde o objeto existe, o item está classificado acima.

A coluna "antes" é o estado depois de M1–M4 (commit `4cd88c3`), que foi o que o leo avaliou.

## Os 11 efeitos obrigatórios

| Efeito | HTML (como funciona) | Antes (M4) | Agora | Onde | Evidência |
|---|---|---|---|---|---|
| **Glyph Decode** | Timer de 42 ms. O caractere *i* trava quando o progresso passa de `.16 + i/(n−1)·.67`. Os destravados mostram kanji aleatório cinza (#cfd1db); os travados aparecem em creme com um leve brilho. | Não implementada | **Fiel**. `MotionFx.GlyphDecode`: o mesmo limiar por caractere e o timer de 42 ms. Os destravados são *Runs* de kanji cinza, um por quadro, e os travados são agrupados. AutomationProperties.Name recebe o texto final desde o início. Cancela se outro decode começar. Nunca em dinheiro, inputs, erros ou texto com mais de 48 caracteres. | Eyebrows das páginas (1ª revelação da sessão), título do formulário do login/cadastro, eyebrow da Carteira/Watchlist, título do mês em Recorrências | `02-…carteira.png`, `05-…month-decode.png`, `08-login-…png`, `frame-carteira-*.png` |
| **Glyph Scramble** | No hover, 16 quadros de 37 ms. Os glifos 森月和空山光川風星水音 resolvem da esquerda para a direita. | Não implementada | **Fiel**. Propriedade anexada `MotionFx.Scramble`: dispara no hover e no foco de teclado, 16 quadros de 37 ms, mesmos glifos. A largura do botão fica travada (Min/MaxWidth = ActualWidth), então o hitbox não muda. O texto original volta ao final. | Rebalanceamento, Editar contas, Limpar filtros, Hoje, Ver recorrências, Criar conta | `07-…png`, `07b-…crop.png` |
| **Editorial Type Wipe** | Cada linha é uma máscara (overflow hidden). O texto sobe de 120 % para 0 entre 15 % e 60 % do tempo; a 2ª linha atrasa `.13·d`; d = 2150 ms. | Simplificada (rise + fade) | **Fiel**. `MotionFx.TypeWipe`: InsetClip de Composition preso à caixa da linha. A Translation e o BottomInset do clip usam os mesmos keyframes (0/.15 em 120 %, .60 em 0, curva .22,1,.36,1), então o texto atravessa uma janela real. A 2ª linha atrasa `.13·d`. d = 1100–1300 ms: os 2150 ms do HTML ficavam lentos para um cabeçalho de app; a forma da curva é a mesma. | Título de todas as páginas, arte do login (2 linhas), Carteira/Watchlist | `01-…dashboard.png`, `08-…png`, `frame-dashboard-*.png` |
| **Split Curtain** | Dois painéis (#101117 e #f34f99) entram de ∓110 % em d·.48, a página troca coberta e eles saem para ±110 % em d·.52 (d = 820). | Não implementada | **Fiel**. `MotionFx.SplitCurtain`: os mesmos dois painéis no FxLayer, as mesmas fases e a troca de página feita com a tela coberta. Uma nova cortina substitui a que estiver em curso. Em Reduzido ou Desativado só troca a página. | Depois do login (antes do shell autenticado) | `06-split-curtain.png`, `09-success-morph-then-split-curtain-login.png`, `16-reduzido-no-curtain.png` |
| **Continuous Track** | A página antiga vai de x 0 para −100 % e a nova entra de 100 % para 0, ao mesmo tempo, com sombra lateral (d = 820). | Simplificada (slide de 36 px + fade) | **Fiel**. `MotionFx.TrackSwap`: um snapshot (RenderTargetBitmap) do conteúdo antigo sai para −dir·w enquanto o host real entra de dir·w com InsetClip, e os dois ficam lado a lado. A direção segue a navegação. Se outra troca chegar no meio, ela é ignorada até a primeira terminar (sem empilhar snapshots). | Abas Carteira ↔ Watchlist, mês anterior/próximo em Recorrências | `02-…png`, `05-…png` |
| **Shared Highlight** | Um bloco rosa "LABEL ↗" cresce do retângulo do card de origem (raio 2) até a tela inteira em d·.47, a página troca e o bloco sai para cima (−105 %) em d·.53. | Não implementada | **Fiel**. `MotionFx.SharedHighlight`: um CompositionGeometricClip com RoundedRectangleGeometry anima posição, tamanho e raio desde o card até a janela. O rótulo vem junto, e as fases e a saída para cima são as mesmas. | Visão geral › "Ver recorrências" (card Recorrências → Recorrências). O botão "Transações" fica dentro de um flyout, sem card de origem, e mantém a navegação normal. | `04-shared-highlight-…png` |
| **Organic Tab Morph** | O indicador da aba se estica: a borda da frente anda primeiro e a de trás segue com atraso, então ele cobre as duas abas no meio do caminho. | Simplificada (deslizamento rígido) | **Fiel**. `InvestmentsPage.MorphTab`: timer de 16 ms por 640 ms. A borda da frente usa `Ease(t/(1−.22))` e a de trás atrasa .22. A geometria (forma e contorno da aba de pasta) é refeita a cada quadro. Antes era `CompositionTarget.Rendering`, que para quando a janela está ocluída; agora é um timer. | Abas Carteira/Watchlist | `02-…png` (quadro de 108 ms: contorno cobrindo as duas abas) |
| **Cursor Spotlight** | Gradiente radial de 170 px (#f34f9957 → transparente a 80 %) que segue o ponteiro; a opacidade entra e sai em .3 s. | Não implementada | **Fiel**. `PointerFx`: SpriteVisual com CompositionRadialGradientBrush (raio e paradas iguais), recortado no raio 23 do card. O EllipseCenter segue o ponteiro e a opacidade anima em 300 ms. | Cards de conta (Contas) | `03-…png`, `03b-…crop.png` |
| **Perspective Tilt** | perspective 900, rotateX((.5−y)·10°), rotateY((x−.5)·14°), transição .4 s em (.2,.8,.2,1). | Não implementada | **Fiel**. ExpressionAnimation no TransformMatrix do visual: rotação em X e Y em torno do centro, perspectiva com M34 = −1/900, mesmos ângulos e transição de 400 ms. Só altera o visual; o hitbox não muda. | Cards de conta | `03-…png`, `03b-…crop.png` |
| **Path Reveal** | `stroke-dasharray 1`, `stroke-dashoffset` 1 → 0 em 2,4 s (.2,.8,.2,1): o traço é desenhado ao longo do caminho. | Simplificada (recorte retangular que se abria) | **Fiel**. `MotionFx.DrawStroke`: mede o comprimento real da geometria (beziers amostradas) e anima StrokeDashOffset → 0 com KeySpline (.2,.8,.2,1). Ao terminar, limpa o dash. 900–1100 ms em vez de 2,4 s. | Ondas do Saldo (Visão geral), ondas da arte do login, linha do caixa (com ≥ 2 pontos) | `08-…png`, `01-…png`. A linha do caixa não foi exercitada: os dados atuais têm um único registro. |
| **Success Morph** | Anel de 115–130 px. Ocupado: traço 48/97 girando a cada 1,05 s. Concluído: preenche de rosa com pop .86 → 1.07 → 1 (.5 s, .16,1,.3,1) e o check `M15 39 L30 52 L60 20` (traço 8) desenha em .65 s. | Não implementada | **Fiel**. `SuccessMark`: anel girando com o dash a cada 1050 ms enquanto a requisição real está em curso (`IsBusy`). No sucesso, disco com pop .86 → 1.07 → 1 em 500 ms e o check desenhado em 650 ms com o mesmo path. Só aparece depois da resposta real da API. Escala reduzida para o botão (28 px) e o toast (18 px). | Botão Entrar/Criar conta (ocupado → concluído → cortina 320 ms depois), ícone do toast de sucesso | `09-…png`, `09b-…crop.png`, `10-…crop.png` |

## Todas as animações do brief (seções 1–18)

### 1. Tokens e sistema
| Item | Classificação | Nota |
|---|---|---|
| Curva (.22,1,.36,1) | Fiel | `MotionTokens.Ease*`, KeySpline nos Storyboards e `EaseValue` no código |
| Durações (Instant…Stagger) | Fiel | Micro 170, Fast 240, Short 380, Medium 560, Long 720, Stagger 55. Efeitos de página: 820 (default do HTML) |
| Cancelar / interromper | Parcial | Decode, scramble, cortina, morph de aba e contadores cancelam ou retomam do valor mostrado. O Track ignora uma segunda troca enquanto anima, em vez de reverter |

### 2. Transições de página
| Item | Classificação | Nota |
|---|---|---|
| Soft Dissolve | Fiel (rodada 4) | Entre páginas do dock: a página antiga sai em d·.48 (fade, sobe 18 px, desfoque) e a nova entra em d·.52 (fade, sobe de 18 px); d = 640. O desfoque de 10 px é aproximado por 8 cópias do snapshot deslocadas 7 px (sem Win2D). Topo e dock ficam nítidos por cima (`evidence/r4/soft-dissolve-strip.png`) |
| Continuous Track | Fiel | Ver acima; usada nas abas da Carteira e nos meses, não entre páginas do dock |
| Sheet Lift | Fiel | Modais: translateY(106 %) e scale .96 → 1, 520 ms, a partir do topo. O raio 28 → 0 do HTML não se aplica, porque o modal continua arredondado (Figma) |
| Shared Highlight | Fiel | Ver acima |
| Split Curtain (pós-auth) | Fiel | Ver acima |
| Depth Stack, Iris, Mosaic, Diagonal, Type Takeover | Avaliado, não aplicado | Nenhum fluxo do app pede essas transições: as trocas de página usam Soft Dissolve (dock), Track (abas e meses), Shared Highlight (card → página) e Curtain (pós-login). Depth Stack exigiria modais empilhados (só um diálogo pode ficar aberto no WinUI); Iris, Mosaic, Diagonal e Type Takeover seriam uma quinta linguagem de transição sem lugar no Figma |

### 3. Tipografia
| Item | Classificação | Nota |
|---|---|---|
| Glyph Decode | Fiel | Ver acima |
| Editorial Type Wipe | Fiel | Ver acima |
| Glyph Scramble | Fiel | Ver acima |
| Kinetic Underline | Fiel (rodada 4) | `fa:MicroFx.Hover="Underline"`: linha rosa de 4 px que cresce da esquerda (scaleX, 450 ms) no hover ou foco do teclado. Índice das Configurações (`evidence/r4/kinetic-underline-strip.png`) |
| Metric Count | Fiel | 720 ms com a curva do sistema (o HTML usa 1100 ms com 1−(1−p)³, de forma equivalente). Nunca recomeça do zero. Corrigido nesta rodada: o contador parava no meio (às vezes em "R$ 0,00") quando a janela ficava ocluída ou quando uma recontagem interrompia outra. Agora usa um timer de 16 ms que sempre termina no texto exato; validado em 3 inícios seguidos |
| Digit Roll | Fiel (rodada 4) | `MicroFx.RollText`: o valor antigo sai por cima e o novo entra por baixo, numa máscara (ao contrário quando diminui). Contador de pendentes das Recorrências e legenda do histórico da Carteira; só roda quando o valor muda (`evidence/r4/digit-roll-crop.png`, via probe) |

### 4. Dock
| Item | Classificação | Nota |
|---|---|---|
| Indicador | Fiel | Desliza na curva do sistema (Short) |
| Hover lift | Parcial | Camada de hover com transição; sem elevação |
| Magnification | Fiel (rodada 4) | Ícones do dock crescem até 1,3× e sobem até 6 px conforme a distância do ponteiro (queda cosseno em 130 px); só em Completo (`evidence/r4/dock-magnify-crop.png`) |
| Icon Arrival | Fiel (rodada 4) | `Hover="Icon"`: a seta ↗ chega de −19 px com fade e o texto abre espaço. "Ver recorrências" (Visão geral) e "Ver todas" (Recorrências) (`evidence/r4/icon-arrival-strip.png`) |
| Label reveal | Parcial | O rótulo da página ativa entra deslizando; os outros não se revelam no hover |
| Press Compression | Fiel | Escala .97 no FaButtonBase |
| Tooltips | Fiel (rodada 4) | Tooltip Reveal no estilo global: fade, sobe 6 px e escala .96 → 1 a partir da borda de baixo (`evidence/r4/tooltip-reveal-crop.png`) |

### 5. Microinterações
| Item | Classificação | Nota |
|---|---|---|
| Lift | Parcial | Hover de botões e cards com transição; sem a elevação animada do HTML |
| Accent Fill | Fiel (rodada 4) | `Hover="Fill"`: fundo rosa cresce da esquerda (scaleX, 600 ms, .2,.8,.2,1) e o texto vira tinta escura. Chips 1M/3M/1A/Tudo da Carteira (`evidence/r4/accent-fill-strip.png`) |
| Underline | Fiel (rodada 4) | Ver Kinetic Underline |
| Border Trace | Fiel (rodada 4) | `Hover="Border"` (Exportar) e foco de TextBox, PasswordBox e ComboBox, incluindo login e modais: linha de 3 px no topo a partir da esquerda e na base a partir da direita (580 ms), com Focus Glow nos campos (`evidence/r4/border-trace-strip.png`, `evidence/r4/field-trace-retract-strip.png`) |
| Cursor Spotlight | Fiel | Cards de conta |
| Magnetic | Fiel | translate((x−.5)·18, (y−.5)·14), 250 ms seguindo o ponteiro e 400 ms para voltar ao centro. Botões primários "+ Nova …" e "Salvar alterações" (`14-…crop.png`) |
| Perspective Tilt | Fiel | Cards de conta |
| Glyph Scramble | Fiel | |
| Icon Arrival | Fiel (rodada 4) | `Hover="Icon"`: a seta ↗ chega de −19 px com fade e o texto abre espaço. "Ver recorrências" (Visão geral) e "Ver todas" (Recorrências) (`evidence/r4/icon-arrival-strip.png`) |
| Press | Fiel | .97 com assentamento de 240 ms |
| Focus Glow | Fiel (rodada 4) | Halo rosa de 9 px (#F34F99 a 15 %) em volta do campo focado, junto com o Border Trace |
| Toggle Morph | Fiel (rodada 4) | O knob estica (1,4 × .86) no meio do trajeto e volta a ser redondo ao chegar (`evidence/r4/toggle-morph-crop.png`). Item só do brief; o HTML não tem toggle |
| Checkbox Draw | Fiel (rodada 4) | O check é desenhado ao longo do traço (320 ms) em vez de aparecer (`evidence/r4/checkbox-draw-crop.png`, "Lançamento fixo (recorrente)"). Item só do brief |
| Chevron Rotation | Fiel (rodada 4) | O chevron do ComboBox gira 180° ao abrir e volta ao fechar (240 ms). O glifo do template (AnimatedIcon) é trocado por um chevron simples na mesma célula, porque o AnimatedIcon não aceita a rotação (`evidence/r4/chevron-rotation-crop.png`) |
| Tooltip Reveal | Fiel (rodada 4) | Ver Dock › Tooltips |

### 6. Visão geral
| Item | Classificação | Nota |
|---|---|---|
| Type Wipe no cabeçalho | Fiel | Eyebrow com decode na 1ª revelação e título com wipe |
| Grid Stagger | Fiel | `GridStagger`: opacidade, y 22 e escala .96 entre 13 % e 57 % (mosaicIn do HTML), passo 55 ms |
| Metric Count | Fiel | |
| Path Reveal | Fiel | Ondas do Saldo e linha do caixa (ver acima) |
| Donut Sweep | N/A | A Visão geral não tem donut (o design usa uma barra de gastos); o ring da Carteira está em Allocation |
| Bar Growth | Parcial | A barra cresce da esquerda (GrowFromLeft); sem crescimento por segmento |
| Chart Morph | N/A | Nenhum gráfico troca de dados em cena: a Evolução do caixa só muda ao recarregar, e os chips de período da Carteira mudam só a legenda (que agora usa Digit Roll) |
| Skeleton universal | Fiel | `ShowSkeleton`: barras na geometria real de cada texto, forma e botão, com shimmer de 220 px. Na saída: fantasma some entre 43 % e 69 %, conteúdo sobe 7 px entre 48 % e 74 %. Sem atraso artificial: só aparece enquanto a requisição real não respondeu (com o túnel rápido costuma ser invisível). A evidência usa um probe DEBUG que o mantém por 1,4 s (`11-…png`) |
| Privacy Reveal | Fiel (rodada 4) | Ctrl+H usa Palette Dissolve: um snapshot da tela antiga se dissolve sobre a nova (620 ms) (`evidence/r4/palette-dissolve-privacidade-strip.png`). Sem decode em dinheiro, por regra |

### 7. Contas
| Item | Classificação | Nota |
|---|---|---|
| Tilt, Spotlight | Fiel | |
| Lift | Parcial | |
| Shared Highlight | N/A | O card de conta não abre uma página de detalhe |
| Tile Shuffle | Fiel (rodada 4) | FLIP: ao reconstruir a faixa (ativas primeiro), cada card anima da posição antiga para a nova. Com a única conta real de hoje não há movimento para mostrar, e não criei dados falsos (`evidence/r4/tile-shuffle-1-conta-strip.png`) |
| Live Preview | Parcial | A prévia no modal assenta com transição; não é um morph |
| Count | Fiel | |

### 8. Investimentos
| Item | Classificação | Nota |
|---|---|---|
| Organic Tab Morph, Continuous Track | Fiel | |
| Grid Stagger | Fiel | |
| Sparkline Path Reveal | N/A | A Carteira e a Watchlist não desenham sparklines nos dados atuais |
| Candlestick | N/A | Não há gráfico de candles |
| Chart Morph | N/A | Nenhum gráfico troca de dados em cena: a Evolução do caixa só muda ao recarregar, e os chips de período da Carteira mudam só a legenda (que agora usa Digit Roll) |
| Allocation Morph | Parcial | O anel de alocação varre de 0 até o valor (SweepIn); não faz morph entre estados |
| Tile Shuffle, Icon Arrival, Signal Sweep | Avaliado, não aplicado | Os ativos não reordenam em cena, não há link com seta nesta página e não há operação longa real para o Signal Sweep |
| Count | Fiel | |
| Orbit (Watchlist) | Fiel | Loop ambiente que para quando a página está oculta, a janela inativa ou o nível abaixo de Completo |

### 9. Transações
| Item | Classificação | Nota |
|---|---|---|
| Row Stagger | Fiel | Primeiras linhas; virtualização mantida |
| Insert Reveal | Parcial | A nova linha entra com fade e rise; sem abrir espaço antes |
| Collapse Exit | Parcial | As linhas se reposicionam depois de excluir; a linha removida não colapsa |
| Accent Fill / Border Trace | Fiel (rodada 4) | Exportar com Border Trace. Tile Shuffle e Icon Arrival não se aplicam (a lista é ordenada por data) |
| Count | Fiel | Totais |
| Success Morph | Fiel | No toast de sucesso, depois da resposta real |
| Undo | Não implementada | Não é seguro: a exclusão é imediata na API e não há endpoint de restauração (contrato não alterado) |

### 10. Recorrências
| Item | Classificação | Nota |
|---|---|---|
| Continuous Track (meses) | Fiel | Com decode do nome do mês |
| Selection Morph | Parcial | O destaque do dia desliza e assenta; sem deformação |
| Grid Stagger (mosaico do calendário) | Fiel | Diagonal |
| Event Reveal | Fiel (rodada 4) | Os eventos do dia entram com o mosaicIn do HTML (opacidade, y 22, escala .96, passo 45 ms) |
| Progress Tape, State Sequence | Avaliado, não aplicado | Nenhuma operação real tem etapas ou progresso conhecido; percentuais seriam inventados |
| Sheet Lift | Fiel | Modal "Nova recorrência" (`12-…png`) |

### 11. Login
| Item | Classificação | Nota |
|---|---|---|
| Type Wipe | Fiel | "Mais clareza. / Mais possibilidades.", por linha |
| Glyph Decode nos destaques | Fiel | Título do formulário ("Entre na sua conta." / "Crie sua conta.") |
| Campos em stagger | Fiel | 35 ms |
| Border Trace | Fiel (rodada 4) | `Hover="Border"` (Exportar) e foco de TextBox, PasswordBox e ComboBox, incluindo login e modais: linha de 3 px no topo a partir da esquerda e na base a partir da direita (580 ms), com Focus Glow nos campos (`evidence/r4/border-trace-strip.png`, `evidence/r4/field-trace-retract-strip.png`) |
| Success Morph | Fiel | |
| Split Curtain | Fiel | |
| Referências ambientes | Fiel | As ondas da arte são desenhadas por Path Reveal na 1ª carga |

### 12. Configurações
| Item | Classificação | Nota |
|---|---|---|
| Palette Dissolve | Fiel (rodada 4), aplicado à privacidade | O tema claro está desabilitado ("Claro · em breve"), então não há troca de paleta; o mesmo efeito vale para o modo privacidade (Ctrl+H) |
| Toggle Morph | Fiel (rodada 4) | O knob estica (1,4 × .86) no meio do trajeto e volta a ser redondo ao chegar (`evidence/r4/toggle-morph-crop.png`). Item só do brief; o HTML não tem toggle |
| Save Sync | Fiel (rodada 4) | Nas Configurações, selo ao lado de Salvar: Não salvo (ponto âmbar) quando o formulário difere do salvo, Salvando… (ponto pulsando a cada 700 ms) durante a chamada real, Salvo (ponto e fundo rosa) só depois que a API aceita; falha volta para Não salvo (`evidence/r4/save-sync-strip.png`, via probe) |
| Border Trace | Fiel (rodada 4) | `Hover="Border"` (Exportar) e foco de TextBox, PasswordBox e ComboBox, incluindo login e modais: linha de 3 px no topo a partir da esquerda e na base a partir da direita (580 ms), com Focus Glow nos campos (`evidence/r4/border-trace-strip.png`, `evidence/r4/field-trace-retract-strip.png`) |
| Accordion | N/A | Não há Expander nem seção recolhível no app |
| Success Morph | Fiel | No ícone de qualquer toast de sucesso (o mesmo SuccessMark) |

### 13. Modais
| Item | Classificação | Nota |
|---|---|---|
| Sheet Lift | Fiel | |
| Depth Stack | Avaliado, não aplicado | Só um diálogo pode ficar aberto no WinUI; não há pilha |
| Backdrop | Simplificada | Smoke nativo do ContentDialog |
| Campos em stagger | Fiel | 60 ms |
| Focus Glow | Fiel (rodada 4) | Halo rosa de 9 px (#F34F99 a 15 %) em volta do campo focado, junto com o Border Trace |
| Border Trace | Fiel (rodada 4) | `Hover="Border"` (Exportar) e foco de TextBox, PasswordBox e ComboBox, incluindo login e modais: linha de 3 px no topo a partir da esquerda e na base a partir da direita (580 ms), com Focus Glow nos campos (`evidence/r4/border-trace-strip.png`, `evidence/r4/field-trace-retract-strip.png`) |
| Validação | Fiel | A mensagem sobe e o rodapé faz Shake (0, −7, 6, −4, 2, 0 px em 360 ms; só em Completo) (`13-…png`) |
| Dropdown | Fiel (rodada 4) | A lista se revela de cima para baixo (máscara, 380 ms) com os itens em stagger de 25 ms; o chevron gira (`evidence/r4/dropdown-reveal-strip.png`) |
| Checkbox Draw | Fiel (rodada 4) | O check é desenhado ao longo do traço (320 ms) em vez de aparecer (`evidence/r4/checkbox-draw-crop.png`, "Lançamento fixo (recorrente)"). Item só do brief |
| Toggle | Fiel (rodada 4) | Ver Toggle Morph |
| Success, Save Sync | Fiel / N/A | O sucesso aparece no toast. Os modais fecham ao salvar, então não há estado "salvo" para mostrar (Save Sync está nas Configurações) |
| Nunca bloquear a digitação | Fiel | Nenhum efeito tira o foco nem desabilita inputs |

### 14. Loading e feedback
| Item | Classificação | Nota |
|---|---|---|
| Skeleton | Fiel | |
| Orbit | Fiel | |
| Tape, Signal, State Sequence | Avaliado, não aplicado | Sem operação real com etapas ou percentual conhecido. As cargas usam skeleton e orbit |
| Success | Fiel | |
| Save Sync | Fiel (rodada 4) | Nas Configurações, selo ao lado de Salvar: Não salvo (ponto âmbar) quando o formulário difere do salvo, Salvando… (ponto pulsando a cada 700 ms) durante a chamada real, Salvo (ponto e fundo rosa) só depois que a API aceita; falha volta para Não salvo (`evidence/r4/save-sync-strip.png`, via probe) |
| Toast Stack | Fiel (rodada 4) | Pilha de até 3: o novo entra no topo subindo 12 px (350 ms, .16,1,.3,1), os outros descem por FLIP e o mais antigo sai. Sucesso e info somem sozinhos em 5,6 s; erros ficam (`evidence/r4/toast-stack-strip.png`, via probe) |
| Undo | Não implementada | Ver Transações |
| Approval / Publish | N/A | Não há esses fluxos |
| Sem percentuais inventados, sem sucesso antes da resposta | Fiel | |

### 15–18. Preferência, performance, aceite
| Item | Classificação | Nota |
|---|---|---|
| Completo / Reduzido / Desativado | Fiel | Em Reduzido, todos os efeitos novos viram fades de 140 ms: sem decode, wipe, cortina, track, morph, tilt ou spotlight (`15-…png`, `16-…png`). Em Desativado, nada anima |
| Pausar loops quando ocultos | Fiel | Orbit, shimmer do skeleton (removido ao esconder), timers de decode, scramble e contadores |
| 60 FPS, sem vazamento, hitbox | Fiel | A maior parte roda no compositor. Os timers de 16 ms existem só durante o efeito e ficam numa lista viva até parar (sem coleta no meio). CPU ociosa em Debug, 1440×900: Visão geral ~1 %, Contas ~2,5 %, Carteira ~3,8 %, medidos logo após a entrada. O hitbox nunca muda (tilt e magnetic só no visual; o scramble trava a largura) |
| Documentação por animação | Fiel | Este arquivo, `spec.md` (seção da rodada 3) e `progress.md` |

## Como os efeitos de ponteiro foram validados

O Spotlight, o Tilt e o Magnetic dependem do ponteiro. Nenhuma entrada sintética de mouse ou teclado foi enviada ao sistema.
Num build **DEBUG**, `Controls/MotionProbe.cs` observa um arquivo indicado por `FINANCEAPP_MOTION_PROBE`, e o passo `probe:` da
ferramenta de captura escreve nele. O probe alimenta posições simuladas direto no PointerFx e no Magnetic, pela thread de UI do app. Ele também
dispara a cortina, o sucesso do login (só visual) e um toast de sucesso com o texto "Prévia de movimento (DEBUG): nenhum dado foi
alterado.". O probe não chama a API e não grava dados. O build Release não contém o probe.

## Rodada 4 (11/12/2026)

Implementados nesta rodada, todos em `Controls/MicroFx.cs` salvo indicação: Kinetic Underline, Accent Fill, Border Trace, Icon Arrival
(propriedade anexada `fa:MicroFx.Hover`), Border Trace + Focus Glow nos campos (`FieldTrace`, no estilo de TextBox, PasswordBox e ComboBox),
Checkbox Draw, Dropdown reveal + Chevron Rotation, Tooltip Reveal, magnificação do dock, Soft Dissolve entre páginas do dock, Palette Dissolve
(modo privacidade), Digit Roll, Tile Shuffle (FLIP), Toast Stack (`Services/InfoBarService.cs`), Save Sync (`Pages/SettingsPage`), Toggle
Morph (template do ToggleSwitch em `Themes/Controls.xaml`) e Event Reveal com mosaicIn.

Evidências em `evidence/r4/`: faixas de 8 quadros com o tempo de cada um (`*-strip.png`) e recortes ampliados (`*-crop.png`).
Os arquivos `reduzido-*` mostram o mesmo app com Movimento = Reduzido: só fades de 140 ms, sem deslocamento, desfoque ou magnificação.

Notas da validação:
- A captura em rajada agora também pinta as janelas de popup do processo (lista do ComboBox, tooltip), como o `shot:` já fazia.
- Dois crashes foram encontrados e corrigidos durante a validação: o Magnetic chamava `StopAnimation("Translation")` ao descarregar uma
  página sem a translação habilitada (só aparecia agora, porque o Soft Dissolve troca a página de forma diferente); e animar a rotação do
  glifo do ComboBox derrubava o app ao abrir a lista (E_ACCESSDENIED nativo). O chevron agora gira por um `RotateTransform` num glifo próprio.
- Novos comandos do probe DEBUG: `hover:`/`unhover:`, `field:`/`unfield:`, `open:`/`close:` (ComboBox), `switch:` (ToggleSwitch),
  `tooltip:`, `dock`, `privacy`, `toast-stack`, `savesync`, `roll`, `shuffle`. Todos mudam só a tela: nada é salvo e a API não é chamada.
  O `switch:` foi usado duas vezes seguidas, e o formulário voltou a "Salvo" sem salvar.
- Digit Roll, Save Sync e Toast Stack foram mostrados pelo probe porque, com os dados reais, os valores não mudam durante a captura (0 pendentes
  nos dois meses; o histórico da Carteira é o mesmo em todos os períodos). No uso normal eles só rodam com mudança real.

## O que continua fora (com o motivo)

- **Undo**: bloqueado pelo contrato da API (a exclusão é imediata e não há restauração).
- **Chart Morph, Accordion**: N/A, nada no app troca dados de gráfico em cena nem recolhe seções.
- **Progress Tape, Signal Sweep, State Sequence**: avaliados, não aplicados. Não há operação real com etapas ou percentual conhecido.
- **Depth Stack, Iris, Mosaic, Diagonal, Type Takeover**: avaliados, não aplicados (ver Navegação).
- **Palette Dissolve de tema**: o tema claro ainda está desabilitado; o efeito foi aplicado ao modo privacidade.
- Itens ainda **Parcial** fora da lista desta rodada: elevação no hover (Lift), revelação do rótulo do dock no hover, Bar Growth por
  segmento, Allocation Morph, Insert Reveal/Collapse Exit nas transações, Selection Morph no calendário e o backdrop do diálogo.

## Ajustes depois do teste do leo (11/12)

- **Dock**: o ícone crescia a partir da base e subia 6 px, saindo do destaque e desalinhando a fila. Agora cresce em volta do próprio centro
  (até 1,22×), sem subir; só escala de composição, então nada no layout muda (`evidence/r4-fix/dock-antes.png`, `dock-depois.png`).
- **Campos**: o traço eram duas linhas de 2 px só no topo e na base, mais grossas que a borda lateral de 1 px. Agora o traço é o contorno
  arredondado inteiro do campo (1,5 px), revelado por máscara (metade de cima da esquerda, metade de baixo da direita); pronto, tem a mesma
  espessura nos quatro lados e é concêntrico com o halo (`campo-antes-zoom.png`, `campo-depois-zoom.png`, `campo-depois-1280.png`).
- **Abas Carteira/Watchlist**: o topo da aba era cortado (o Path tinha 1 px a mais que a faixa) e os cantos caíam 1 px acima da borda do
  painel; a aba da Carteira ainda pousava sobre o canto arredondado do painel. A faixa ganhou 3 px de folga, o contorno termina exatamente
  no centro da borda do painel e o preenchimento cobre essa borda sob a aba; as abas começam em 34 px para o canto pousar numa reta
  (`abas-*-antes-zoom.png`, `abas-carteira-depois-1440-zoom.png`, `abas-carteira-depois-1280-zoom.png`, `abas-morph-1280.png`).
- O retângulo branco que aparece em algumas capturas das abas é o foco de teclado do WinUI (a ferramenta aciona por UI Automation); com o
  mouse ele não aparece.
- Não validei em 125 %/150 %: mudar a escala de exibição é uma configuração do Windows, que não alterei.
## Rodada 5 — catálogo de transições de página e dock (11/12)

Histórico das transições entre páginas do dock:

| Commit | Transição |
|---|---|
| até `cbe1a05` (antes do rebuild Figma) | `SlideNavigationTransitionInfo` do WinUI (deslizar da direita) |
| `c718ed8` | `EntranceNavigationTransitionInfo` do WinUI |
| `dc88d6d` (M1) até `3c7294b` | sem transição de frame; cada página faz a própria entrada em cascata (`Motion.Stagger`) |
| `c60662f` (rodada 4) | Soft Dissolve (troca a cascata pura) |
| esta rodada | catálogo `Controls/PageTransitions.cs`, escolhido em Configurações › 01 / Aparência › "Transição de páginas" (`%LOCALAPPDATA%\FinanceApp\transition.txt`) |

Padrão: **Corte diagonal** (faixa rosa do Page Lab, 600 ms), a pedido do leo. Opções: Destaque rosa (Shared Highlight), Cortina dividida, Íris radial (foco no item do dock), Mosaico, Tipografia (Type Takeover), Pilha em profundidade, Trilho contínuo (segue a direção do dock), Dissolver suave, Só a entrada em cascata. Overlays ficam na célula da página, abaixo da barra superior e do dock, sem hit-test. Reduzido = fade de 140 ms, Desativado = troca imediata. Probe DEBUG: `probe:go:<Kind>:<tag>` (não grava a preferência).

Dock: só o ícone sob o ponteiro cresce (1,22×, centro). Os ícones são medidos e rasterizados no tamanho ampliado e ficam em repouso reduzidos a 1/1,22, então o hover nunca amplia pixels; o layout continua em 22 px. Evidência em `evidence/r5/` (strips por transição, `dock-hover-zoom.png` em 3×, Reduzido, seletor).
## Rodada 7 — botão vira popup (11/12)

`Controls/DialogMorph.cs` (container transform): o botão que abriu o diálogo cresce até virar o cartão do diálogo (translação + clip arredondado na Composition: posição, tamanho, raio de canto e cor do botão desbotando), o conteúdo entra entre 35 % e 90 % e, no fim, uma luz rosa fraca percorre a borda uma vez (600 ms). 460 ms com curva de entrada e saída (.6,0 / .2,1), para os primeiros quadros ficarem no botão enquanto o template ainda faz o fade. Ao fechar (Cancelar, Esc ou enviar) o cartão volta para o botão em 300 ms e o botão reaparece. O botão fica oculto enquanto o diálogo está aberto. A sombra própria do cartão sai durante o morph (não é recortada pelo clip e aparecia como fantasma) e volta no fim.

Origem: o botão focado quando o diálogo abre, desde que o usuário tenha acabado de pressioná-lo (ponteiro, Enter ou Espaço, registrados em `MainWindow` com handledEventsToo). Diálogos de atalho de teclado não fazem morph. Em DEBUG o botão focado basta (a ferramenta de captura usa foco UIA + invoke e nunca pressiona). Reduzido = fade de 140 ms; Desativado = imediato; sem origem = Sheet Lift como antes.

O X dos diálogos saiu: todo diálogo com `DialogFrame` tem um botão de rodapé que fecha (Cancelar, ou "Fechar" como única ação no diálogo de atalhos), e Esc continua fechando.

Limite: o caminho real de clique (ponteiro) não foi exercitado por mim, porque não uso entrada sintética; as capturas usam o caminho DEBUG. Evidência em `evidence/r7/`.
## Rodada 9 — login em duas metades e troca animada (11/12)

O papel ocupa uma metade inteira da janela (de ponta a ponta, sem margem nem cantos) e o formulário fica na outra. "Criar conta" desliza o papel para a direita como uma superfície só (680 ms, curva padrão, FLIP: muda de coluna e anima a translação a partir da posição antiga), enquanto o formulário some no lugar (170 ms) e reaparece na metade esquerda com um pequeno deslize (420 ms, a partir de 200 ms). "Entrar" faz o caminho inverso. O texto do papel troca com o Glyph Decode. Reduzido: fades de 140 ms; Desativado: troca direta. Com o papel à direita, os botões da janela (minimizar/maximizar/fechar) ficam escuros para aparecerem sobre o papel. O foco vai para o primeiro campo na troca.

Halo de foco dos campos (`MicroFx.FieldTrace`): de 9 px para 3 px (alfa 0x40) em todos os formulários, porque o halo maior era cortado pelos contêineres. O formulário do login ganhou 4 px de folga lateral (o ScrollViewer recorta o conteúdo).

Evidência em `evidence/r9/` (1280, 1440, 1920, Reduzido).
## Rodada 10 — botões dos popups sem resposta (11/12)

Regressão da rodada 7: com o morph botão → popup, os botões dos diálogos não recebiam o clique do mouse (UI Automation Invoke funcionava, por isso as capturas não pegaram). Causa: obter o visual de Composition do `BackgroundElement` do ContentDialog (o cartão) faz o XAML testar o clique do diálogo numa posição deslocada. Correção: o morph agora anima só o `DialogFrame` (translação + clip arredondado), e o cartão some por propriedades XAML (fundo, borda e sombra transparentes, inclusive dos painéis pintados entre o cartão e o frame) enquanto o `MorphSurface` do frame desenha o cartão; no fim tudo volta e o clip sai. Visual igual ao anterior.

Regressão: `probe:hittest` (DEBUG, `Controls/HitTestReport.cs`) confere, para cada botão dos popups abertos (ou da página, sem popup), se ele é o alvo do clique no seu centro, e grava em `%LOCALAPPDATA%\FinanceApp\Logs\probe-hittest.txt`. Rodar depois de qualquer mudança de motion em diálogos. Evidência em `evidence/r10/`.