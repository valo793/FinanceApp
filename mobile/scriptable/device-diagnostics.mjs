import vectors from '../../docs/finance-sync/contracts/crypto/vectors.v1.json';
import { runSequence, vectorKeyring, vectorOutcome } from './lib/self-test-runner.mjs';

export async function run() {
  const sync = importModule('FinanceSyncModule');
  let pass = 0;
  let fail = 0;
  function record(id, ok) {
    if (ok) pass++;
    else fail++;
    console.log(id + ' ' + (ok ? 'PASS' : 'FAIL'));
  }
  const keyring = vectorKeyring(sync, vectors);
  for (const vector of vectors.cases) record(vector.id, vectorOutcome(sync, vector, keyring) === vector.expect);
  for (const sequence of vectors.sequences) {
    try {
      const { outcomes, finalRevision } = await runSequence(sync, vectors, sequence);
      record(sequence.id, finalRevision === sequence.final_revision &&
        JSON.stringify(outcomes) === JSON.stringify(sequence.expect));
    } catch {
      record(sequence.id, false);
    }
  }
  console.log('PASS ' + pass + ' / FAIL ' + fail);
  Script.complete();
}
