import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { closeSync, mkdtempSync, openSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { calculateKpis, createCache, fromBase64Url, refresh, toBase64Url } from '../lib/index.mjs';
import { memoryFiles } from '../lib/self-test-runner.mjs';

const inputDir = process.env.FINANCESYNC_E2E_DIR;
const consumer = fileURLToPath(new URL('../../../tools/finance-sync/publisher/consume.py', import.meta.url));
const fields = [
  'revision', 'transactions', 'income_minor', 'expenses_minor', 'result_minor',
  'cash_balance_minor', 'net_worth_minor', 'coverage_complete',
];

function run(temporary, command, args, allowedStatuses = [0]) {
  const output = join(temporary, 'stdout');
  const diagnostics = join(temporary, 'stderr');
  const stdout = openSync(output, 'w');
  let stderr;
  let result;
  try {
    stderr = openSync(diagnostics, 'w');
    // File descriptors also work in Windows runners that reject child-process pipes.
    result = spawnSync(command, args, { stdio: ['inherit', stdout, stderr] });
  } finally {
    if (stderr !== undefined) closeSync(stderr);
    closeSync(stdout);
  }
  if (result.error) throw result.error;
  assert.ok(allowedStatuses.includes(result.status),
    `${command} exited with ${result.status ?? result.signal}: ${readFileSync(diagnostics, 'utf8').trim()}`);
  return {
    status: result.status,
    stdout: readFileSync(output, 'utf8'),
    stderr: readFileSync(diagnostics, 'utf8'),
  };
}

test('publisher staging repositories agree with the Scriptable widget',
  { skip: !inputDir && 'FINANCESYNC_E2E_DIR is unset' }, async (t) => {
    const cases = readdirSync(inputDir, { withFileTypes: true })
      .filter((entry) => entry.isDirectory()).map((entry) => entry.name).sort();
    assert.ok(cases.length, 'expected at least one publisher test directory');
    const temporary = mkdtempSync(join(tmpdir(), 'finance-sync-e2e-'));
    t.after(() => rmSync(temporary, { recursive: true, force: true }));
    const totals = { folders: cases.length, withoutLatest: 0, compared: 0, matched: 0,
      decisionsCompared: 0, rejectionsMatched: 0,
      rollbackChecked: 0, rollbackRefused: 0, wrongKeyChecked: 0, wrongKeyRefused: 0 };

    for (const [index, name] of cases.entries()) {
      await t.test(name, async (scenario) => {
        const repo = join(inputDir, name, 'staging.git');
        const keyPath = join(inputDir, name, 'sync.key');
        const git = (args, statuses) => run(temporary, 'git', ['--git-dir', repo, ...args], statuses);
        const branch = git(['symbolic-ref', '--short', 'HEAD']).stdout.trim();
        const latestAt = (ref) => {
          if (git(['rev-parse', '--verify', '--quiet', ref + '^{commit}'], [0, 1]).status === 1 ||
              !git(['ls-tree', ref, '--', 'latest.enc']).stdout.trim()) return null;
          return git(['show', ref + ':latest.enc']).stdout;
        };
        const latest = latestAt(branch);
        if (latest === null) {
          totals.withoutLatest++;
          scenario.diagnostic('Publisher staging has no latest.enc');
          return;
        }

        let envelope;
        try {
          envelope = JSON.parse(latest);
        } catch (error) {
          if (!(error instanceof SyntaxError)) throw error;
        }
        const kid = envelope?.kid;
        const key = readFileSync(keyPath, 'utf8').trim();
        const getKey = (requestedKid) => requestedKid === kid ? key : undefined;
        const cache = createCache(memoryFiles(), getKey);
        const update = (raw, keys, storage) => refresh({
          cache: storage, getKey: keys, client: { fetch: async () => raw }, path: 'latest.enc',
        });

        await scenario.test('current decision and accepted KPIs', async (comparison) => {
          const keyOption = typeof kid === 'string' ? ['--kid', kid] : [];
          const oracle = run(temporary, 'python', ['-I', '-B', consumer, '--repo', repo, '--key', keyPath,
            '--cache', join(temporary, `${index}.json`), '--branch', branch, ...keyOption], [0, 1]);
          const widget = await update(latest, getKey, cache);
          totals.decisionsCompared++;
          assert.ok(oracle.stdout.trim(), `Widget: ${widget.outcome}. Python exited ${oracle.status} ` +
            `without a decision (${oracle.stderr.trim().split(/\r?\n/).at(-1)})`);
          const publisher = JSON.parse(oracle.stdout);
          if (publisher.decision.startsWith('rejected:')) {
            const expected = {
              'rejected: envelope': 'rejected:invalid_envelope',
              'rejected: header mismatch': 'rejected:header_payload_mismatch',
              'rejected: invalid_payload': 'rejected:invalid_payload',
              'rejected: authentication': 'rejected:auth_failed',
            }[publisher.decision.split(' [')[0]];
            assert.equal(oracle.status, 1);
            assert.ok(expected, `Unmapped Python decision: ${publisher.decision}. Widget: ${widget.outcome}`);
            assert.equal(widget.outcome, expected, `Python decision: ${publisher.decision}`);
            assert.equal(widget.snapshot, null);
            assert.equal(cache.read(), null);
            totals.rejectionsMatched++;
            comparison.diagnostic(`Envelope revision ${envelope?.revision}: widget ${widget.outcome}, Python ${publisher.decision}`);
            return;
          }
          assert.equal(oracle.status, 0, `Python decision: ${publisher.decision}`);
          assert.equal(publisher.decision, 'accepted');
          assert.equal(widget.outcome, 'accepted', `Python accepted revision ${publisher.revision}`);
          assert.equal(cache.read()?.revision, widget.snapshot.revision);
          const actual = {
            revision: widget.snapshot.revision,
            transactions: widget.snapshot.transactions.length,
            ...calculateKpis(widget.snapshot),
          };
          totals.compared++;
          const differences = fields.filter((field) =>
            !Object.hasOwn(publisher, field) || !Object.hasOwn(actual, field) ||
            actual[field] !== publisher[field]);
          assert.deepEqual(differences.map((field) => ({
            field, widget: actual[field], publisher: publisher[field],
          })), [], 'Widget and Python values differ');
          totals.matched++;
        });

        const previousRef = branch + '~1';
        const previous = latestAt(previousRef);
        if (previous === null) {
          scenario.diagnostic(`No latest.enc at ${previousRef} to replay`);
        } else if (cache.read() === null) {
          scenario.diagnostic(`No accepted current revision for rollback check against ${previousRef}`);
        } else {
          await scenario.test('previous revision is refused as rollback', async () => {
            totals.rollbackChecked++;
            const currentRevision = cache.read()?.revision;
            const replay = await update(previous, getKey, cache);
            assert.equal(replay.outcome, 'rejected:rollback',
              `Previous revision ${JSON.parse(previous).revision}, cached revision ${currentRevision}`);
            assert.equal(replay.snapshot?.revision, currentRevision);
            assert.equal(cache.read()?.revision, currentRevision);
            totals.rollbackRefused++;
          });
        }

        if (typeof kid !== 'string') {
          scenario.diagnostic('No envelope key ID for the wrong-key check');
          return;
        }
        await scenario.test('wrong key fails authentication', async () => {
          totals.wrongKeyChecked++;
          const wrongKey = fromBase64Url(key);
          wrongKey[0] ^= 1;
          const getWrongKey = (requestedKid) => requestedKid === kid ? toBase64Url(wrongKey) : undefined;
          const wrongKeyCache = createCache(memoryFiles(), getWrongKey);
          const result = await update(latest, getWrongKey, wrongKeyCache);
          assert.equal(result.outcome, 'rejected:auth_failed');
          assert.equal(result.snapshot, null);
          assert.equal(wrongKeyCache.read(), null);
          totals.wrongKeyRefused++;
        });
      });
    }
    t.diagnostic(JSON.stringify(totals));
  });
