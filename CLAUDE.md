# FinanceApp — notes for Claude

## Desktop UI (WinUI 3, .NET 10, WindowsAppSDK 1.8)

- **The Figma in `docs/design/figma/` is the spec** (PNG exports at 2×: 2880×1800 → 1440×900 DIP). Code is the functional reference only. No SVG exports exist.
- **Visual language (31/12/2026, the owner's request, wins over the Figma on these points):** same family as the owner's AI Lab. Near-black background, radii of 6–12 (dialog and dock 16), 38 px buttons, SemiBold headings, Cascadia Mono for short technical labels only. Layout and content still follow the Figma.
  - Card and field borders use `FaEdgeBrush`: a slightly lighter tone of the surface, brighter at the top. Never a white or ink border.
  - `FaEyebrowText` and `FaTickText` are mono; `FaMicroText` is running text. Do not put sentences in mono.
- Progress and known divergences: `docs/design/progress.md`, `docs/design/divergence-matrix.md`. Before/after captures: `docs/design/validation/`.
- Do not change API contracts, backend, DB, auth or financial rules as part of visual work. ViewModel changes only for presentation.

### Build / run

```powershell
dotnet build src/FinanceApp.Desktop/FinanceApp.Desktop.csproj -c Debug -p:Platform=x64 -v q -nologo
dotnet test tests/FinanceApp.UnitTests
dotnet publish .\src\FinanceApp.Desktop\FinanceApp.Desktop.csproj -c Release -r win-x64 --self-contained false -o .\artifacts\desktop-staging\win-x64
```

- A XAML compiler failure shows only as `MSB3073` (XamlCompiler.exe exited 1) — look for the real error above it, or for a missing StaticResource at runtime.
- The app talks to the **remote staging API** through an SSH tunnel: `Api__BaseUrl=http://127.0.0.1:5000/`. Never start a local API instead.
- Launchers: `run_app.ps1` / `run_app.vbs` / the "FinanceApp Staging" shortcut all go through `tools/desktop/Start-FinanceAppStaging.ps1`, which runs the **published** build in `artifacts/desktop-staging/win-x64` — republish after UI changes.

### Backend, database and analytics

- Plan, decisions and open questions: `docs/plans/analytics-charts-plan.md`. Only the user deploys; their guides are `deploy/analytics/DEPLOY.md` (first deploy) and `deploy/analytics/ATUALIZAR-IMAGENS.md` (new images, no migration).
- Local PostgreSQL, for rehearsals and integration tests only: `pwsh tools/devdb/devdb.ps1 start|stop|status|reset`. It listens on 127.0.0.1:55432 and lives in `%USERPROFILE%\FinanceApp-devdb`; to remove it, stop it and delete that folder.
- Integration tests are skipped unless `FINANCEAPP_TEST_PG` is set: `$env:FINANCEAPP_TEST_PG='Host=127.0.0.1;Port=55432;Username=postgres'; dotnet test tests/FinanceApp.IntegrationTests`. They create and drop their own databases and refuse a non-loopback host.
- After changing a migration, regenerate `deploy/analytics/*.sql` (idempotent scripts) and rehearse them. `dotnet-ef` is not installed here.
- Positions come only from `PositionLedger` (confirmed transactions plus `investment_events`). Code that sets quantity or average price directly must call `AddMissingPositionEventAsync`, or the next transaction erases the change.
- Calculations are pure code in `FinanceApp.Domain/Analytics`; `AnalyticsService` only loads, combines and rounds. Returns are fractions (0.0062 = 0.62%).
- Yahoo has no cryptocurrency in reais: `YahooFinancePriceService` answers `XXX-BRL` with `XXX-USD` times the dollar of the day. Every caller gets the converted price.
- Tesouro Direto bonds have the official daily price: a ticker such as `TD-SELIC-2029` (kind and year of maturity, `TreasuryBonds`; Renda+ and Educa+ use the year of the last payment) goes to `TreasuryPriceSource`, everything else to Yahoo (`MarketPriceRouter`). Half-yearly coupons are not recorded as income.
- `lca` (LCI and LCA) follows its indexer like `cdb` and pays no income tax.
- The API must keep working with the desktop version already installed: only add endpoints and optional fields.
- Income tax (FI17) is an estimate of a full redemption today, pure code in `Domain/Analytics/IncomeTax.cs`: regressive table per application (oldest units leave first) plus IOF under 30 days, only for `cdb` and `tesouro`. It reaches the desktop as the optional `tax` of each asset in `analytics/performance` and is shown in the asset detail. Stocks (R$ 20 mil exemption), funds (come-cotas) and DARF are not done.
- The desktop reads every page of `transactions` (the API gives at most 100). Lançamentos KPIs come from `dashboards/overview?from&to`, the Recorrências calendar from `recurring/occurrences` (with an older API, `RecurrenceDates` works them out). An account with entries, recurrences or assets cannot be deleted, only deactivated.

### Analytics UI

- Views in `Controls/Analytics/` (built in C# from `Parts`, base `AnalyticsView`), charts in `Controls/Charts/` (`TrendChart`, `BarChart` on `ChartSurface`), tabs in `Controls/OrganicTabs.cs`. Dashboard hosts Visão geral and Projeções; Investimentos hosts Performance, Comparativos and Watchlist.
- Legends are colour marks from `Parts.Legend`/`Parts.Swatch` with neutral text; never write a colour's name. `OrganicTabs` must be a direct child of the Grid that holds its panel, or the panel's border shows under the selected tab.
- Format figures with `AnalyticsText` (no-break spaces, hidden values). Wrap running text in `AnalyticsText.Prose`.
- `AssetChart` is the monthly chart of every asset detail. It draws market quotes or the return of an indexed asset, never the `candlesticks` answer of an asset without a ticker (the API interpolates it). With an API older than the conversion of `XXX-BRL` crypto, it does that conversion itself.
- With an API that lacks `/analytics`, the views show an error card and the Watchlist falls back to the plain list. Keep that working.

### Movimentos (accounts and entries)

- `TransactionsPage` holds both; there is no accounts page. Account dialogs live in `Pages/AccountActions.cs`, the overlapping cards in `Controls/CardFan.cs`, the daily bars in `Controls/FlowStrip.cs`.
- The page is a grouped `ListView` with everything else in its header, so it scrolls whole and the rows stay virtualised (`ShellLayout` handles that shape). `scroll:` finds the list by its name.
- Totals of all accounts come from the server. With an account selected they are the sum of its confirmed entries (`EntryFigures.FlowOf`), in its currency: the API has no figure per account.
- After writing an entry, reload the accounts too: their balances are on the same screen.
- Probes: `probe:card:<index>` selects a card (`-1` clears), `probe:month:all|yyyy-MM`.

### Dashboard Studio (customizable dashboards)

- Code in `Studio/` (host split in `StudioHost.*.cs`), pure model in `Studio/Model/` (grid engine, history, catalog, styles, JSON), tested in `tests/FinanceApp.UnitTests/Studio/`. Evidence per stage in `docs/design/validation/studio/ds01…ds05`.
- Widget kind ids (`WidgetCatalog`) and style keys (`PropertySchema`) are stored in users' layout files: never rename one. Layout files are versioned (`LayoutJson`, format `financeapp.dashboard-studio`), hold no figures or credentials, and live in `%LOCALAPPDATA%\FinanceApp\studio\<hash of the JWT sub>\<screen>.json`.
- Styling goes through `StyleApplier`, which stores each element's original value (attached property) so undo restores it. Appearance changes never fetch; a widget's own data filters (`data.*`, `data.scope=local`) do.
- While editing, `EditingFocus` hides what cannot be edited (header, tabs, filters, month cards, dock) and `StudioHost.Fit` makes the dotted grid and the property panel end at the same line. A page that hosts a studio passes its non-editable elements to `EditingFocus`. The bar's exit button reads "Concluir" when clean and "Cancelar" when there are changes.
- Probe commands: `probe:studio:<cmd>` (see `StudioHost.Probe.cs`). '#' starts a comment in the probe file: pass colours as bare hex, and select duplicates (`kind#2`) through commands that act on the selection. `closewindow:` in the capture script closes the window through UIA.

### Visual validation

- Synthetic data, DEBUG only: `python tools/desktop/make-fixture.py` makes a folder of API answers; pass it as `-Fixture <dir>` to the capture script. It replaces the API and moves the app's local files into `<dir>/appdata`, so the saved session and preferences stay untouched. `FINANCEAPP_FIXTURE_DELAY=<ms>` shows loading states.
- `scroll:<percent>` scrolls the page; `probe:chart:<index>` shows every chart's tooltip and `probe:chart:` hides it. Figures contain U+00A0, so names such as "+ R$ 510" need it in `invoke:`.

- `tools/desktop/Capture-FinanceAppWindow.ps1 -Executable <exe> -Width 1280 -Height 720 -OutDir <dir> -Steps 'wait:6000','invoke:Transações','shot:name'`
  - Drives the app **only through UI Automation** (`invoke:`, `toggle:`, `expand:`, `focus:` by automation name). Never add synthetic mouse/keyboard input — it lands in whatever window the user has focused.
  - `-SignedOut` starts without restoring the session (login screens) without logging the user out.
- Validate at 1280×720, 1440×900 and 1920×1080. Compact density kicks in below 1360 wide or 800 tall.

### Conventions

- Tokens/styles: `Themes/Tokens.xaml`, `Themes/Controls.xaml` (`Fa*` keys). Buttons derive from `FaButtonBase` (hover/press layers, 0.97 press scale).
- Dialogs: `Style="{StaticResource FaDesignedDialogStyle}"` + `fa:DialogFrame` (eyebrow, heading, primary text, `PrimaryRequested` for validation). From code: `DesignedDialog.Create(...)` / `DesignedDialog.ConfirmAsync(...)`. No native `ContentDialog` look anywhere. Only one dialog can be open at a time.
- Motion goes through `Controls/Motion` and must respect `Motion.AnimationsEnabled` (reduced motion).
  - Spec and evidence: `docs/motion/spec.md`, `docs/motion/progress.md`, `docs/motion/evidence/`. Curve: cubic-bezier(.22,1,.36,1) (`MotionTokens.Ease*`; in XAML use Spline key frames with `KeySpline="0.22,1 0.36,1"`).
  - Levels: Completo / Reduzido (140 ms fades only) / Desativado, chosen in Configurações › Movimento (`%LOCALAPPDATA%\FinanceApp\motion.txt`); Windows "animation effects" off caps it at Reduzido.
  - Fa control templates use `fa:MotionStateManager` so state transitions only animate at Completo.
  - Figures use `Motion.CountUp(text, key)`: never restart from zero after the first reveal of the session.
  - Ambient loops must stop when hidden, when the window is inactive and below Completo (the Watchlist orbit cost ~16 % CPU when left running).
- Effects that mirror the COMPOSE HTML live in `Controls/MotionFx.cs` (decode, scramble, type wipe, curtain, track, shared highlight, skeleton…), `PointerFx.cs` (spotlight, tilt) and `SuccessMark.cs`; per-item status in `docs/motion/audit.md`. Use a dispatcher timer, not `CompositionTarget.Rendering`, for per-frame code that must finish (the render tick pauses while the window is occluded).
- Dock page transitions: `Controls/PageTransitions.cs` (catalogue, default Diagonal Wipe; chosen in Configurações › Aparência, stored in `%LOCALAPPDATA%\FinanceApp\transition.txt`). Probe: `probe:go:<Kind>:<tag>`.
- Micro-interactions live in `Controls/MicroFx.cs`: `fa:MicroFx.Hover="Fill|Underline|Border|Icon"`, `FieldTrace`, `DrawCheck`, `Dropdown`, `TooltipReveal` (set in the `Fa*` styles), dock magnification, Soft Dissolve (dock navigation), Palette Dissolve (privacy), `RollText`, FLIP. Toasts stack (max 3) in `InfoBarService`. Don't animate `UIElement.Rotation`/facades on template parts that you also touch via `GetElementVisual` (native crash); the ComboBox chevron uses its own glyph with a `RotateTransform`.
- Dynamic evidence: `burst:name:count[:ms]` (~12–20 ms/frame + 8-frame strip). Pointer effects are validated with `probe:sweep[:name]` / `probe:leave` / `probe:magnet:<text>` (DEBUG-only `MotionProbe`, no OS input); also `probe:curtain`, `probe:login-success`, `probe:toast-success`, `probe:skeleton`, `hover:`/`unhover:`, `field:`, `open:`/`close:` (ComboBox; UIA Expand is refused when the window is not foreground), `switch:`, `tooltip:`, `dock`, `privacy`, `toast-stack`, `savesync`, `roll`. Leave a `wait:` between two probe steps (the probe file is locked briefly). Bursts include popup windows.
- Dialog morph (`Controls/DialogMorph.cs`) animates the `DialogFrame`, never the ContentDialog template parts: taking the Composition visual of `BackgroundElement` breaks pointer hit-testing in the dialog (UIA Invoke still works, so captures miss it). After motion changes in dialogs run `probe:hittest` and check `%LOCALAPPDATA%\FinanceApp\Logs\probe-hittest.txt`. For the morph in captures use `focus:<button>` then `invoke:<button>`.
- Capture steps also include `select:Name` (ComboBox items via SelectionItemPattern). A capture run that throws leaves its app instance open: stop it by its process id.
- Repository files are CRLF; when scripting replacements, normalise line endings or use the Edit tool.
