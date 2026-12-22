import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';
import { memoryFiles, runSequence, vectorKeyring, vectorOutcome } from '../lib/self-test-runner.mjs';

const read = (file) => readFileSync(file, 'utf8');
const contracts = new URL('../../../docs/finance-sync/contracts/', import.meta.url);
const json = (file) => JSON.parse(read(new URL(file, contracts)));
const fixture = (name) => json('fixtures/snapshot/' + name);
const vectors = json('crypto/vectors.v1.json');
const source = read(new URL('../FinanceSyncModule.js', import.meta.url));
const context = vm.createContext({
  module: { exports: {} }, crypto: undefined, TextEncoder: undefined, TextDecoder: undefined,
  atob: undefined, btoa: undefined, Buffer: undefined,
});
vm.runInContext(source, context);
const sync = context.module.exports;
const keyring = vectorKeyring(sync, vectors);
const getKey = (kid) => vectors.keyring[kid];
const valid = vectors.cases[0].envelope;
const rotated = vectors.cases[1].envelope;
const plain = (value) => JSON.parse(JSON.stringify(value));
const update = (fs, envelope, keys = getKey) => sync.refresh({
  cache: sync.createCache(fs, keys), getKey: keys,
  client: { fetch: async () => JSON.stringify(envelope) }, path: 'latest.enc',
});

for (const vector of vectors.cases) {
  test('bundle ' + vector.id, () => {
    assert.equal(vectorOutcome(sync, vector, keyring), vector.expect);
    if (vector.id === 'V01-valid') {
      assert.deepEqual(plain(sync.openEnvelope(vector.envelope, keyring)), fixture('valid-2026-12.json'));
    }
  });
}
for (const sequence of vectors.sequences) {
  test('persisted cache ' + sequence.id, async () => {
    const { outcomes, finalRevision } = await runSequence(sync, vectors, sequence);
    assert.deepEqual(outcomes, sequence.expect);
    assert.equal(finalRevision, sequence.final_revision);
  });
}

const invalidDir = new URL('fixtures/snapshot/invalid/', contracts);
for (const name of readdirSync(invalidDir).filter((file) => file !== 'expected-errors.json')) {
  test('rejects snapshot ' + name, () => {
    const expected = fixture('invalid/expected-errors.json')[name];
    const errors = sync.snapshotErrors(fixture('invalid/' + name));
    assert.ok(expected === 'schema' ? errors.length > 0 : errors.some((message) => message.includes(expected)), errors.join(', '));
  });
}
for (const [name, expected] of Object.entries(fixture('expected-kpis.json'))) {
  test('valid snapshot and exact KPIs ' + name, () => {
    const snapshot = fixture(name);
    assert.equal(sync.snapshotErrors(snapshot).length, 0);
    assert.deepEqual(plain(sync.calculateKpis(snapshot)), expected);
  });
}
test('integer goal progress, including unavailable positions', () => {
  const snapshot = fixture('valid-2026-12.json');
  assert.deepEqual(plain(sync.calculateGoals(snapshot)), [{
    id: 'goal_res1', metric: 'net_worth', target_minor: 1000000, current_minor: 526830, remaining_minor: 473170,
  }]);
  snapshot.positions_complete = false;
  assert.equal(sync.calculateGoals(snapshot)[0].remaining_minor, null);
});
test('large cent totals stay exact', () => {
  const snapshot = fixture('valid-sem-posicoes.json');
  snapshot.accounts[0].opening_balance_minor = Number.MAX_SAFE_INTEGER;
  snapshot.transactions = [{ ...snapshot.transactions[0], kind: 'income', amount_minor: 10 }];
  assert.equal(sync.calculateKpis(snapshot).cash_balance_minor, 9007199254741001n);
});

test('interrupted promotion leaves the encrypted previous revision available', async () => {
  const records = new Map();
  const fs = memoryFiles(records);
  assert.equal((await update(fs, valid)).outcome, 'accepted');
  const result = await update({ ...fs, move: () => { throw new Error('io'); } }, rotated);
  assert.equal(result.outcome, 'cache_failed');
  assert.equal(result.snapshot.revision, 142);
  assert.deepEqual([...records], [['snapshot-142.enc', JSON.stringify(valid)]]);
});
test('malformed download and offline refresh retain last valid state', async () => {
  const fs = memoryFiles();
  await update(fs, valid);
  for (const fetch of [async () => '{', async () => { throw new Error('offline'); }]) {
    const result = await sync.refresh({ client: { fetch }, path: 'latest.enc', cache: sync.createCache(fs, getKey), getKey });
    assert.equal(result.snapshot.revision, 142);
    assert.notEqual(result.outcome, 'accepted');
  }
});
test('missing rotated key preserves cached revision floor', async () => {
  const fs = memoryFiles();
  await update(fs, rotated);
  const result = await update(fs, valid, (kid) => kid === valid.kid ? getKey(kid) : undefined);
  assert.equal(result.outcome, 'rejected:rollback');
  assert.equal(result.snapshot, null);
});
test('out-of-order network completion keeps the newest revision', async () => {
  const fs = memoryFiles();
  let finish;
  const first = sync.refresh({
    client: { fetch: () => new Promise((resolve) => { finish = resolve; }) },
    path: 'latest.enc', cache: sync.createCache(fs, getKey), getKey,
  });
  await update(fs, rotated);
  finish(JSON.stringify(valid));
  assert.equal((await first).outcome, 'rejected:rollback');
  assert.deepEqual(fs.list(), ['snapshot-143.enc']);
});
test('closed schema rejects inherited names and impossible dates', () => {
  const snapshot = fixture('valid-2026-12.json');
  snapshot.period.start = '2026-02-30';
  snapshot.constructor = {};
  const errors = [...sync.snapshotErrors(snapshot)];
  assert.ok(errors.includes('$.period.start: invalid'));
  assert.ok(errors.includes('$.constructor: not allowed'));
  assert.throws(() => sync.openEnvelope({ ...valid, extra: 1 }, keyring), /invalid_envelope/);
});
test('GitHub adapter produces a private raw request through a fake transport', async () => {
  const token = 'PLACEHOLDER_TOKEN';
  let status = 200;
  const client = sync.githubClient({
    repo: 'example/private-sync', getToken: () => token,
    request: async (url, headers) => {
      assert.equal(url, 'https://api.github.com/repos/example/private-sync/contents/folder/latest%20copy.enc');
      assert.equal(headers.Accept, 'application/vnd.github.raw+json');
      assert.equal(headers.Authorization, 'Bearer ' + token);
      return { status, body: 'envelope' };
    },
  });
  assert.equal(await client.fetch('folder/latest copy.enc'), 'envelope');
  status = 401;
  await assert.rejects(client.fetch('folder/latest copy.enc'), /http_status/);
  await assert.rejects(client.fetch('../latest.enc'), /configuration/);
});
test('small, medium and large views keep balances, coverage and privacy distinct', () => {
  const snapshot = fixture('valid-2026-12.json');
  const view = (family, outcome = 'accepted', hide = false) => sync.buildView({ family, snapshot, outcome, hide });
  assert.equal(view('small').metrics.length, 1);
  assert.equal(view('small').metrics[0].value, 'R$ 5.118,30');
  assert.equal(view('medium').metrics.length, 4);
  const large = view('large', 'download_failed');
  assert.equal(large.metrics[4].value, 'R$ 5.268,30');
  assert.equal(large.goals.length, 1);
  assert.deepEqual([...large.alerts], ['Desatualizado', 'Cobertura parcial']);
  assert.equal(large.stamps.length, 2);
  const hidden = view('large', 'accepted', true);
  assert.ok(hidden.metrics.every((metric) => metric.value === '••••'));
  assert.equal(hidden.goals[0].value, '•••• / ••••');
  const empty = sync.buildView({ snapshot: null, outcome: 'download_failed' });
  assert.equal(empty.metrics.length, 0);
  assert.deepEqual([...empty.alerts], ['Sem dados disponíveis', 'Falha na atualização']);
});
test('generated on-device self-test reports all 23 cases', async () => {
  const lines = [];
  let completed = false;
  context.console = { log: (line) => lines.push(line) };
  context.importModule = () => sync;
  context.Script = { complete: () => { completed = true; } };
  const script = read(new URL('../FinanceSync-SelfTest.js', import.meta.url));
  await vm.runInContext('(async () => {\n' + script + '\n})()', context);
  assert.equal(lines.at(-1), 'PASS 23 / FAIL 0');
  assert.equal(completed, true);
});
