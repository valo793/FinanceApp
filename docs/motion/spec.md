# Motion spec — FinanceApp desktop

Reference: `compose_system_microanimations_v09.html` (COMPOSE.SYSTEM v0.9, found in the user's Downloads; not copied into the repo).
`compose_v09.html` was not found on this machine. Tokens live in `src/FinanceApp.Desktop/Controls/Motion.cs` (`MotionTokens`, `Motion`).

## Tokens

| Token | Value | Reference source |
|-------|-------|------------------|
| Ease (primary) | cubic-bezier(0.22, 1, 0.36, 1) | `--ease` |
| Settle | cubic-bezier(0.2, 0.8, 0.2, 1) | transforms .4–.6s |
| Pop | cubic-bezier(0.16, 1, 0.3, 1) | `pop .5s`, `slide .35s` |
| Micro | 170 ms | colour/border/background `.15–.2s` |
| Fast | 240 ms | `transform .2s`, `.25s` |
| Short | 380 ms | `.35–.45s` |
| Medium | 560 ms | `.55–.65s` |
| Long | 720 ms | `.7–.75s` |
| ReducedFade | 140 ms | opacity-only replacement |
| StaggerStep | 55 ms | — |

## Preference

`MotionPreference`: **Completo** (Full), **Reduzido** (Reduced), **Desativado** (Off). Stored in `%LOCALAPPDATA%\FinanceApp\motion.txt`.
Effective level = Off if the user chose Off; otherwise Reduced when Windows "Animation effects" is off; otherwise the user's choice.
Reduced: opacity fades of 140 ms, never translate/scale. Off: final state immediately.

## Animations

| Name | Component | Trigger | Duration | Easing | Start → end | Cancellation | Reduced / Off | Evidence |
|------|-----------|---------|----------|--------|-------------|--------------|---------------|----------|
| Page entrance | Every page (`Motion.Stagger`) | Page Loaded | Medium, step 55–70 ms | Ease | opacity 0, y+14–18 → 1, 0 | New navigation restarts it; frame transition suppressed | Fade 140 / none | `evidence/m1-page-entrance` (Contas via dock) |
| Login ↔ Cadastro | LoginPage | "Criar conta" / "Entrar" | Medium, step 60 | Ease | opacity 0, y+12 → 1, 0 | Next switch restarts | Fade / none | `evidence/m1-login-switch-full`, `-reduced` |
| Dock indicator | MainWindow dock | Navigation | Short | Ease (KeySpline) | x/width of previous item → new item | New Storyboard replaces running one | Jumps | Final state in `m1-page-entrance`; the 380 ms glide ends before the first capturable frame |
| Dock label reveal | Dock selected label | Navigation | Short | Ease | opacity 0, x−8 → 1, 0 | Restarts | Fade / none | pending |
| Dock arrival | Dock | Sign-in | Medium (delay 120) | Ease | y+24, opacity 0 → 0, 1 | — | Fade / none | pending |
| Carteira/Watchlist tab | InvestmentsPage | Tab click | Medium | Ease | organic tab x → new tab; panel x ±28, opacity 0 → 0, 1 | New Storyboard replaces running one | Panel fade / none | `evidence/m1-carteira-tab` (frame 1: tab between the two labels) |
| Search / modal pop | Busca global, menus | Open | Short | Pop | scale 0.96, opacity 0 → 1 | — | Fade / none | pending |
| Card hover lift | Account cards | Pointer enter/exit/cancel/capture lost | Fast | Settle | y 0 → −3 | Exit/cancel animate back | No movement | pending |
| Orbit signature | Investments | Loaded, window active | 9 s loop | linear | rotation | Stops when window inactive or level changes | Stopped | — |
| Toggle knob | ToggleSwitch (Configurações) | IsOn change | 240 ms | Ease (Spline key frames, KeySpline 0.22,1 0.36,1; knob colour via SplineColorKeyFrame) | knob x 0 → 22, track fade to pink | Next toggle reverses | `MotionStateManager`: instant switch | not capturable via UIA (toggle pattern resolves to the label) |
| Button hover | All Fa* buttons | Pointer over / out | Micro 170 ms | Ease (SplineDoubleKeyFrame KeySpline 0.22,1 0.36,1) | hover layer opacity 0 ↔ 1 | Reverses mid-way | Instant colour change | — (pointer-only; UIA cannot hover) |
| Button press / release | All Fa* buttons | Pressed / released | 80 ms in, 240 ms out | linear in, BackEase (amplitude 0.35) out | scale 1 → 0.97 → 1 with slight overshoot | Release reverses | Press scale applied instantly (3 %, kept as tactile feedback), no overshoot | — |
| Modal open | Every DialogFrame | Loaded | Medium, step 60 ms | Ease | value panel, form column(s), footer: opacity 0, y+12 → 1, 0 | Closing removes the dialog | Fade 140 / none | `evidence/m2-modal-open` (frame 1: value panel in, form column still fading) |
| Validation message | DialogFrame error line | Primary blocked by validation | Fast 240 ms | Ease | opacity 0, y+6 → 1, 0 | Replaced by next message | Fade / none | `evidence/m2-validation-error` (end state) |
| Metric count | Dashboard saldo, patrimônio investido, resultado; Carteira atual/aportado; Contas total; Transações entradas/saídas/resultado | Value change | Long 720 ms | Ease (evaluated per frame) | First reveal in the session: 0 → value. Afterwards: last value shown → new value. Unchanged value: no animation | Stops if the binding writes a newer value; masked values never animate nor update the memory | Final value at once | `m3-carteira-intro`, `m3-accounts-count`, `m3-revisit-no-recount` (revisits show the final value), `m3-dashboard-reduced` |
| Bar growth | Dashboard spend bar, Carteira capital bar | First data of the session | Long, delay 120 | Ease | scaleX 0 → 1 from the left edge | — | Fade 140 / none | same as above (frame 1: bars partly grown) |
| Line trace | Dashboard cash chart | First data of the session (when ≥ 2 points) | 1120 ms, delay 200 | Settle | inset clip opens left → right | — | Fade / none | not exercised: the account has 1 cash record (chart hidden) |
| Ring sweep | Carteira allocation donut | First data of the session | 920 ms | Ease | rotation −90° → 0°, opacity 0 → 1 | — | Fade / none | `m3-carteira-intro` (frame 1: ring mid-turn) |
| Calendar mosaic | Recorrências day grid | First build of each visit | Short, 22 ms per diagonal | Ease | opacity 0, y+8 → 1, 0 | Next month rebuilds | Fade / none | `evidence/m3-calendar-mosaic` |
| Row stagger | Transações list | First screenful of containers | Short, step 55 ms | Ease | opacity 0, y+10 → 1, 0 | Recycled containers do not replay | Fade / none | `evidence/m3-transactions-rows` |
| Grid stagger | Dashboard Bento cards (each card), Carteira and Watchlist asset rows | Page Loaded / first rows of the session | Medium, step 55 / 45 ms | Ease | opacity 0, y+18/10 → 1, 0 | New navigation restarts | Fade / none | `m3-revisit-no-recount` (cards mid-stagger) |
| Privacy reveal | Dashboard, Carteira, Contas, Recorrências figures | Hide/show values | Fast 240 ms | Ease | opacity 0.15 → 1 over the new text | Next toggle restarts | Fade 140 / none | — (the toggle is not reachable by UI Automation without changing the user's preference) |
| Continuous track | Recorrências grid | Previous/next month | Medium | Ease | grid x ±36, opacity → 0, 1 from the side of travel | Next click restarts | Fade / none | `evidence/m3-month-track` |
| Selection morph | Recorrências selected day | Day click | Short | Pop | scale 0.92 → 1 around the centre | Next selection | Fade / none | `evidence/m3-day-selection` |
| Event reveal | Recorrências day detail | Day change / data | Short, step 50 | Ease | eyebrow and items: opacity 0, y+10 → 1, 0 | Restarts | Fade / none | `m3-day-selection` |
| Live preview | Gerenciar cartão (Contas) preview card | Account/variant/image change | Fast | Pop | scale 0.98 → 1 | Restarts | Fade / none | — (dialog not exercised: opening it is harmless, but changing art would write the user's local card art) |
| Collapse / reposition | Transações rows | Item removed (confirmed delete) or filter | system RepositionThemeTransition | system | remaining rows slide into place | — | Not added below Completo | — (no delete performed: it would change real data) |
| Insert reveal | Transações rows | Container realised (first 12 indices, incl. a new row at the top) | Short, step 55 | Ease | opacity 0, y+10 → 1, 0 | Recycled containers do not replay | Fade / none | `m3-transactions-rows` |

| Toast arrival / exit | Global InfoBar (top right) | Show / auto-dismiss | Short in, Fast out; success and info leave after 4.5 s | Pop in, Settle out | from y−12, opacity 0 → 0, 1; exit fade + rise 8; a new message while open settles (scale 0.97 → 1) | New message restarts the timer; errors and warnings stay until closed | Fade / instant | — (no safe action triggers a toast without changing data; build and review only) |
| Watchlist orbit sway | InvestmentsPage Watchlist art | Watchlist visible, window active | 9 s, alternate, forever | SineEase | rotation −6° ↔ 6° on a bitmap-cached canvas | Stops on Carteira tab, window deactivated, page unloaded or level below Completo | Stopped | `evidence/m4-performance` (two frames 2 s apart differ only in the art) |

### Items from the brief not implemented (with reason)

| Item | Status | Reason |
|------|--------|--------|
| Dashboard Editorial Type Wipe | not implemented | Headings enter with their section (rise + fade). A per-glyph wipe needs a clip per TextBlock and conflicts with the compact-density font changes; deferred. |
| Dashboard Donut Sweep | not applicable | The dashboard has no donut in the Figma; the Carteira ring sweeps. |
| Dashboard Chart Morph on period change | not applicable | The month selector has only the current month (no other period loads). Figures that change go through Metric count. |
| Universal Skeleton | not implemented | The ViewModels keep the last data, so after the first load pages open with real content; on the very first load cards show their empty states for under a second. A geometry-matched skeleton per card is a new component; deferred. |
| Contas Perspective Tilt, Cursor Spotlight | not implemented | Pointer-only effects; they cannot be validated without synthetic mouse input, which the brief forbids. Cards keep the hover lift. |
| Contas Shared Highlight to details, Tile Shuffle | not applicable | There is no account details view and no sorting of cards. |
| Investimentos sparkline Path Reveal, Candlestick Reveal | not applicable | `LineChart`/`CandlestickChart` exist in Controls but no page in the Figma build uses them. |
| Investimentos Allocation Morph, Tile Shuffle, Icon Arrival, Signal Sweep | not applicable | No in-place allocation change, no sorting, no contextual action icons and no quote refresh action in the UI. |
| Transações Accent Fill on filters | not implemented | Filters are a menu and a combo (no chips); the selected state is a check mark. |
| Transações Success Morph, Undo Window | M4 / not applicable | Success feedback is handled in M4 (operational feedback). There is no safe undo in the API, so no undo window. |
| Recorrências Sheet Lift | covered | "Ver todas" opens a DialogFrame, which uses the modal open stagger (M2). |