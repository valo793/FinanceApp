# Motion — progress

Branch `ui/figma-fidelity` (local). Spec and tokens: `docs/motion/spec.md`.

## M1 — infrastructure, shell, dock, page transitions

- `Motion.cs`: COMPOSE tokens (ease, settle, pop; Micro…Long), `MotionPreference` (Completo / Reduzido / Desativado) persisted locally,
  effective level capped by the Windows animation setting, `LevelChanged` event, Storyboard helper with the same curve (`EasedTo`).
- Every primitive (EnterFromBelow, PopIn, SlideIn, Stagger, hover lift) implements Reduced as a 140 ms fade without movement, Off as no animation.
- `EditorialMotion`, `HoverMotion`, `OrbitSignature`, `MainWindow` and the Carteira tabs now read the shared level instead of `UISettings` directly.
- Navigation: frame entrance transition removed (it doubled the pages' own stagger with another curve).
- Dock: indicator glides on the COMPOSE ease (Short); selected label slides in.
- Carteira/Watchlist: organic tab glides (Medium) and the panel slides in from the side it comes from.

Status: Implementado · Compilado · Executado (signed-out). Validated in the app: Login ↔ Cadastro, Full and Reduced (frame captures in
`evidence/`, ~190 ms between frames: the capture tool cannot record faster). Dock, tabs and signed-in pages: **pending** — the stored session
was cleared (see below), validation resumes after the user signs in again.

### Blocker found during M1

`ApiClient.TryRestoreSessionAsync` deletes the stored session on *any* failure, including a network error. The staging tunnel was down
while the app was launched for a capture, so the trusted-device session was erased. Fixing it touches auth/session handling and needs the
user's approval.

## M2 — typography, shared controls, modals, microinteractions
Not started.

## M3 — dashboard, charts, accounts, investments, transactions, recurrences
Not started.

## M4 — operational feedback, preference UI, performance, final validation
Not started (the preference itself exists since M1; the Configurações control comes in M4).
