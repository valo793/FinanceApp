// Post-decryption validation of the mobile snapshot v1 (CONVENTIONS.md section 5) and the reference cache
// update. A payload that fails here is never shown or stored. Mirrors snapshot_errors in
// tools/finance-sync/contract/check_contract.py; vectors.test.mjs runs both over the same invalid fixtures.

const DATE = /^\d{4}-\d{2}-\d{2}$/;
const KINDS = ['income', 'expense', 'refund', 'transfer_internal', 'card_payment', 'investment_contribution', 'investment_withdrawal', 'investment_income', 'adjustment'];
const SIGN = { income: 1, expense: -1, refund: 1, investment_contribution: -1, investment_withdrawal: 1, investment_income: 1 };
const FORBIDDEN = new Set(['description', 'description_raw', 'description_normalized', 'merchant', 'counterparty_name', 'name', 'notes', 'cpf', 'cnpj', 'email', 'account_number', 'agency', 'iban', 'external_id', 'fingerprint', 'token', 'key', 'secret', 'password']);
const ACCOUNT_TYPES = ['checking', 'savings', 'credit_card', 'cash', 'investment', 'other'];

const int = (v) => Number.isSafeInteger(v);
const str = (re) => (v) => typeof v === 'string' && re.test(v);
const oneOf = (values) => (v) => values.includes(v);
const bool = (v) => typeof v === 'boolean';
function date(value) {
  if (typeof value !== 'string' || !DATE.test(value)) return false;
  const time = Date.parse(value + 'T00:00:00Z');
  return Number.isFinite(time) && new Date(time).toISOString().slice(0, 10) === value;
}
function timestamp(value) {
  return typeof value === 'string' &&
    /^\d{4}-\d{2}-\d{2}[Tt](?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d+)?(?:[Zz]|[+-](?:[01]\d|2[0-3]):[0-5]\d)$/.test(value) &&
    date(value.slice(0, 10)) && Number.isFinite(Date.parse(value));
}
const has = (object, key) => Object.prototype.hasOwnProperty.call(object, key);

// Closed shapes: key -> check; an optional key is marked with a trailing '?'.
const SHAPES = {
  root: { schema_version: (v) => v === 1, revision: (v) => int(v) && v >= 1, generated_at: timestamp, data_as_of: timestamp, currency: (v) => v === 'BRL', minor_unit_exponent: (v) => v === 2, basis: (v) => v === 'cash_v1', period: 'period', accounts: ['account', 50], transactions: ['transaction', 5000], positions: ['position', 200], positions_complete: bool, goals: ['goal', 20], coverage: 'coverage' },
  period: { start: date, end: date },
  account: { id: str(/^acc_[0-9a-z]{2,32}$/), type: oneOf(ACCOUNT_TYPES), include_in_net_worth: bool, opening_date: date, opening_balance_minor: int, reconciled: bool },
  transaction: { id: str(/^tx_[0-9a-z]{8,32}$/), account_id: str(/^acc_[0-9a-z]{2,32}$/), date, kind: oneOf(KINDS), amount_minor: (v) => int(v) && v !== 0, 'transfer_id?': str(/^trf_[0-9a-z]{8,32}$/) },
  position: { id: str(/^pos_[0-9a-z]{8,32}$/), class: oneOf(['fixed_income', 'stock', 'fund', 'crypto', 'other']), value_minor: int, as_of: date, stale: bool },
  goal: { id: str(/^goal_[0-9a-z]{4,32}$/), metric: oneOf(['net_worth', 'cash_balance', 'monthly_result', 'monthly_expenses_cap']), target_minor: int },
  coverage: { complete: bool, sources: ['source', 100] },
  source: { account_id: str(/^acc_[0-9a-z]{2,32}$/), covered_through: date, status: oneOf(['reconciled', 'unreconciled', 'manual']) },
};

function shapeErrors(value, shape, path, errors) {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) return errors.push(`${path}: not an object`);
  const spec = SHAPES[shape];
  for (const key of Object.keys(value)) {
    if (FORBIDDEN.has(key)) errors.push(`forbidden field ${key}`);
    else if (!has(spec, key) && !has(spec, `${key}?`)) errors.push(`${path}.${key}: not allowed`);
  }
  for (const [rawKey, check] of Object.entries(spec)) {
    const key = rawKey.replace(/\?$/, '');
    if (!has(value, key)) {
      if (!rawKey.endsWith('?')) errors.push(`${path}.${key}: missing`);
      continue;
    }
    const item = value[key];
    if (typeof check === 'string') shapeErrors(item, check, `${path}.${key}`, errors);
    else if (Array.isArray(check)) {
      if (!Array.isArray(item) || item.length > check[1]) errors.push(`${path}.${key}: not a list of at most ${check[1]}`);
      else item.forEach((entry, i) => shapeErrors(entry, check[0], `${path}.${key}[${i}]`, errors));
    } else if (!check(item)) errors.push(`${path}.${key}: invalid`);
  }
}

/** Local date (America/Sao_Paulo, fixed UTC-3 since 2019; see DECISIONS D-11) of an RFC 3339 timestamp. */
export function localDate(timestamp) {
  return new Date(Date.parse(timestamp) - 3 * 3600 * 1000).toISOString().slice(0, 10);
}

/** Returns the list of problems; an empty list means the payload may be shown and cached. */
export function snapshotErrors(snap) {
  const errors = [];
  shapeErrors(snap, 'root', '$', errors);
  if (errors.length) return errors;
  const accounts = new Map(snap.accounts.map((a) => [a.id, a]));
  if (accounts.size !== snap.accounts.length) errors.push('duplicate account id');
  const asOf = localDate(snap.data_as_of);
  if (Date.parse(snap.generated_at) < Date.parse(snap.data_as_of)) errors.push('generated_at before data_as_of');
  const ids = new Set();
  const sums = new Map();
  const legTypes = new Map();
  for (const t of snap.transactions) {
    if (ids.has(t.id)) errors.push(`${t.id}: duplicate id`);
    ids.add(t.id);
    const account = accounts.get(t.account_id);
    if (!account) { errors.push(`${t.id}: unknown account`); continue; }
    if (t.date < account.opening_date) errors.push(`${t.id}: before opening_date`);
    if (t.date > asOf) errors.push(`${t.id}: after data_as_of`);
    const sign = t.kind === 'card_payment' ? (account.type === 'credit_card' ? 1 : -1) : SIGN[t.kind];
    if (sign && (t.amount_minor > 0) !== (sign > 0)) errors.push(`${t.id}: sign of ${t.kind}`);
    if (t.transfer_id !== undefined) {
      if (t.kind !== 'transfer_internal' && t.kind !== 'card_payment') errors.push(`${t.id}: transfer_id on ${t.kind}`);
      sums.set(t.transfer_id, (sums.get(t.transfer_id) ?? 0n) + BigInt(t.amount_minor));
      legTypes.set(t.transfer_id, [...(legTypes.get(t.transfer_id) ?? []), account.type]);
    }
  }
  for (const [id, total] of sums) if (total !== 0n) errors.push(`${id}: legs sum ${total}`);
  if (snap.period.start > snap.period.end) errors.push('period start after end');
  if (snap.positions_complete && snap.positions.some((p) => p.stale)) errors.push('positions_complete with a stale position');
  const sources = new Map();
  for (const s of snap.coverage.sources) {
    if (!accounts.has(s.account_id) || sources.has(s.account_id)) errors.push(`coverage source ${s.account_id}: unknown or repeated account`);
    if (s.covered_through > asOf) errors.push(`coverage source ${s.account_id}: source ahead of data_as_of`);
    sources.set(s.account_id, s);
  }
  if (snap.coverage.complete) {
    for (const a of snap.accounts) {
      const s = sources.get(a.id);
      if (!s) errors.push(`coverage complete without a source for ${a.id}`);
      else if (!a.reconciled || s.status === 'unreconciled') errors.push('coverage complete with an unreconciled account');
      else if (s.covered_through < asOf) errors.push(`coverage complete with a source behind data_as_of (${a.id})`);
    }
    for (const t of snap.transactions) {
      if (t.kind === 'card_payment' && accounts.get(t.account_id)?.type !== 'credit_card' && !(legTypes.get(t.transfer_id) ?? []).includes('credit_card')) {
        errors.push(`${t.id}: coverage complete with a card payment whose card account is not in the snapshot`);
      }
    }
  }
  return errors;
}

/** Key-sorted JSON, so two payloads compare by content and not by key order. */
export function canonical(value) {
  if (Array.isArray(value)) return `[${value.map(canonical).join(',')}]`;
  if (value !== null && typeof value === 'object') {
    return `{${Object.keys(value).sort().map((k) => `${JSON.stringify(k)}:${canonical(value[k])}`).join(',')}}`;
  }
  return JSON.stringify(value);
}
