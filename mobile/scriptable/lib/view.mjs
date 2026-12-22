// FinanceApp Desktop Themes/Tokens.xaml and the FinanceApp wordmark in Pages/LoginPage.xaml.
export const theme = {
  background: '#101116', ink: '#F4EFE7', muted: '#B1ABB8',
  pink: '#F34E9C', green: '#78D9B1', amber: '#E8D48C',
};

const sum = (values) => values.reduce((total, value) => total + BigInt(value), 0n);
function exact(value) {
  return value >= -9007199254740991n && value <= 9007199254740991n ? Number(value) : value;
}

export function calculateKpis(snapshot) {
  const balances = new Map(snapshot.accounts.map((a) => [a.id, BigInt(a.opening_balance_minor)]));
  let income = 0n;
  let expenses = 0n;
  for (const transaction of snapshot.transactions) {
    const amount = BigInt(transaction.amount_minor);
    balances.set(transaction.account_id, balances.get(transaction.account_id) + amount);
    if (transaction.date < snapshot.period.start || transaction.date > snapshot.period.end) continue;
    if (transaction.kind === 'income' || transaction.kind === 'investment_income') income += amount;
    if (transaction.kind === 'expense' || transaction.kind === 'refund') expenses -= amount;
  }
  const cash = sum(snapshot.accounts.filter((a) => a.include_in_net_worth).map((a) => balances.get(a.id)));
  const kpis = {
    balances_minor: Object.fromEntries([...balances].map(([id, amount]) => [id, exact(amount)])),
    cash_balance_minor: exact(cash),
    income_minor: exact(income),
    expenses_minor: exact(expenses),
    result_minor: exact(income - expenses),
    net_worth_minor: snapshot.positions_complete ? exact(cash + sum(snapshot.positions.map((p) => p.value_minor))) : null,
    coverage_complete: snapshot.coverage.complete,
  };
  return kpis;
}

export function calculateGoals(snapshot, kpis = calculateKpis(snapshot)) {
  const values = {
    net_worth: kpis.net_worth_minor,
    cash_balance: kpis.cash_balance_minor,
    monthly_result: kpis.result_minor,
    monthly_expenses_cap: kpis.expenses_minor,
  };
  return snapshot.goals.map(({ id, metric, target_minor }) => {
    const current = values[metric];
    const remaining = current === null ? null : exact(BigInt(target_minor) - BigInt(current));
    return { id, metric, target_minor, current_minor: current, remaining_minor: remaining };
  });
}

function money(minor) {
  if (minor === null) return 'Indisponível';
  const value = BigInt(minor);
  const magnitude = value < 0n ? -value : value;
  const whole = String(magnitude / 100n).replace(/\B(?=(\d{3})+(?!\d))/g, '.');
  return (value < 0n ? '−' : '') + 'R$ ' + whole + ',' + String(magnitude % 100n).padStart(2, '0');
}

function stamp(timestamp) {
  const [date, time] = new Date(Date.parse(timestamp) - 10800000).toISOString().split('T');
  return date.slice(8) + '/' + date.slice(5, 7) + '/' + date.slice(0, 4) + ' ' + time.slice(0, 5);
}

const GOALS = {
  net_worth: 'Patrimônio', cash_balance: 'Saldo consolidado',
  monthly_result: 'Resultado', monthly_expenses_cap: 'Limite de saídas',
};

export function buildView({ snapshot, outcome, family = 'small', hide = false }) {
  const stale = outcome !== 'accepted' && outcome !== 'unchanged';
  const view = { family, title: 'FinanceApp', metrics: [], stamps: [], alerts: [], goals: [] };
  if (!snapshot) {
    view.alerts.push('Sem dados disponíveis');
    if (stale) view.alerts.push('Falha na atualização');
    return view;
  }
  const show = (value) => hide ? '••••' : money(value);
  const kpis = calculateKpis(snapshot);
  const accounts = snapshot.accounts.filter((a) => a.type !== 'credit_card' && a.include_in_net_worth);
  const balance = accounts.length ? sum(accounts.map((a) => kpis.balances_minor[a.id])) : null;
  if (!accounts.length && !snapshot.transactions.length) view.alerts.push('Sem movimentações');
  view.metrics.push({ label: 'Saldo de contas', value: show(balance), tone: 'ink' });
  if (family !== 'small') {
    view.metrics.push(
      { label: 'Entradas', value: show(kpis.income_minor), tone: 'green' },
      { label: 'Saídas', value: show(kpis.expenses_minor), tone: 'pink' },
      { label: 'Resultado', value: show(kpis.result_minor), tone: 'ink' },
    );
  }
  if (family === 'large') {
    view.metrics.push({ label: 'Patrimônio', value: show(kpis.net_worth_minor), tone: 'ink' });
    view.goals = calculateGoals(snapshot, kpis).slice(0, 1).map((goal) => ({
      label: 'Meta · ' + GOALS[goal.metric],
      value: show(goal.current_minor) + ' / ' + show(goal.target_minor),
    }));
  }
  if (stale) view.alerts.push('Desatualizado');
  if (!kpis.coverage_complete) view.alerts.push('Cobertura parcial');
  view.stamps = ['Dados ' + stamp(snapshot.data_as_of), 'Gerado ' + stamp(snapshot.generated_at)];
  return view;
}
