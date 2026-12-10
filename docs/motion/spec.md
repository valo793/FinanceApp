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
| Toggle knob | ToggleSwitch (Configurações) | IsOn change | 240 ms | CubicEase out (XAML VisualTransition; no bezier easing in XAML) | knob x 0 → 22, track fade to pink | Next toggle reverses | `MotionStateManager`: instant switch | not capturable via UIA (toggle pattern resolves to the label) |
| Button hover | All Fa* buttons | Pointer over / out | Micro 170 ms | CubicEase out | hover layer opacity 0 ↔ 1 | Reverses mid-way | Instant colour change | — (pointer-only; UIA cannot hover) |
| Button press / release | All Fa* buttons | Pressed / released | 80 ms in, 240 ms out | linear in, BackEase (amplitude 0.35) out | scale 1 → 0.97 → 1 with slight overshoot | Release reverses | Press scale applied instantly (3 %, kept as tactile feedback), no overshoot | — |
| Modal open | Every DialogFrame | Loaded | Medium, step 60 ms | Ease | value panel, form column(s), footer: opacity 0, y+12 → 1, 0 | Closing removes the dialog | Fade 140 / none | `evidence/m2-modal-open` (frame 1: value panel in, form column still fading) |
| Validation message | DialogFrame error line | Primary blocked by validation | Fast 240 ms | Ease | opacity 0, y+6 → 1, 0 | Replaced by next message | Fade / none | `evidence/m2-validation-error` (end state) |
