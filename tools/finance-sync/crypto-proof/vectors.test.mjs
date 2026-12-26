// Opens the server-side vectors (generated in Python with `cryptography`) using only @noble/ciphers.
// WebCrypto and the text/base64 globals are removed before the reader is loaded, so a hidden dependency
// on them fails here instead of on the phone.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const contracts = new URL('../../../docs/finance-sync/contracts/', import.meta.url);
const vectors = JSON.parse(readFileSync(new URL('crypto/vectors.v1.json', contracts), 'utf8'));
const snapshot = JSON.parse(readFileSync(new URL('fixtures/snapshot/valid-2026-12.json', contracts), 'utf8'));

for (const name of ['crypto', 'TextEncoder', 'TextDecoder', 'atob', 'btoa', 'Buffer']) {
  Object.defineProperty(globalThis, name, { value: undefined, configurable: true, writable: true });
}
const { openEnvelope, acceptUpdate, fromBase64Url, toBase64Url, aad, Rejected } = await import('./envelope.mjs');
const { snapshotErrors } = await import('./snapshot.mjs');
const { gcm } = await import('@noble/ciphers/aes.js');

const keyring = Object.fromEntries(Object.entries(vectors.keyring).map(([kid, key]) => [kid, fromBase64Url(key)]));

test('runs without WebCrypto or text/base64 globals', () => {
  assert.equal(globalThis.crypto, undefined);
  assert.equal(globalThis.TextDecoder, undefined);
});

for (const vector of vectors.cases) {
  test(`${vector.id} -> ${vector.expect}`, () => {
    let outcome = 'ok';
    let payload;
    try {
      payload = openEnvelope(vector.envelope, keyring);
    } catch (error) {
      if (!(error instanceof Rejected)) throw error;
      outcome = error.message;
    }
    assert.equal(outcome, vector.expect);
    if (vector.id === 'V01-valid') assert.deepEqual(payload, snapshot);
    if (vector.id === 'V02-rotated-key-next-revision') assert.deepEqual(payload, { ...snapshot, revision: 143 });
  });
}

test('JS encryption with the same key and nonce is byte-identical to the server', () => {
  const check = vectors.encrypt_check;
  const sealed = gcm(keyring[check.kid], fromBase64Url(check.nonce), aad(check.kid, check.schema_version, check.revision))
    .encrypt(fromBase64Url(check.plaintext_b64u));
  assert.equal(toBase64Url(sealed.subarray(0, sealed.length - 16)), check.ciphertext);
  assert.equal(toBase64Url(sealed.subarray(sealed.length - 16)), check.tag);
});

test('every single-bit flip of the valid tag is rejected', () => {
  const good = vectors.cases.find((c) => c.id === 'V01-valid').envelope;
  const tag = fromBase64Url(good.tag);
  for (let bit = 0; bit < 128; bit++) {
    const flipped = tag.slice();
    flipped[bit >> 3] ^= 1 << (bit & 7);
    assert.throws(() => openEnvelope({ ...good, tag: toBase64Url(flipped) }, keyring), (e) => e.message === 'auth_failed');
  }
});

test('a key of the wrong size or a prototype kid is not a key', () => {
  const good = vectors.cases.find((c) => c.id === 'V01-valid').envelope;
  assert.throws(() => openEnvelope({ ...good, kid: '__proto__' }, keyring), (e) => e.message === 'unknown_kid');
  assert.throws(() => openEnvelope(good, { 'k-test-1': keyring['k-test-1'].subarray(0, 16) }), (e) => e.message === 'unknown_kid');
});

for (const sequence of vectors.sequences) {
  test(`${sequence.id}: ${sequence.expect.join(' -> ')}`, () => {
    const envelopes = Object.fromEntries(vectors.cases.map((c) => [c.id, c.envelope]));
    let cache = null;
    const outcomes = sequence.steps.map((step) => {
      const result = acceptUpdate(cache, envelopes[step], keyring);
      cache = result.cache;
      return result.outcome;
    });
    assert.deepEqual(outcomes, sequence.expect);
    assert.equal(cache.revision, sequence.final_revision);
  });
}

test('the JS payload validation rejects every invalid snapshot fixture and accepts the valid ones', () => {
  const folder = new URL('fixtures/snapshot/', contracts);
  const expected = JSON.parse(readFileSync(new URL('invalid/expected-errors.json', folder), 'utf8'));
  for (const [name, message] of Object.entries(expected)) {
    const problems = snapshotErrors(JSON.parse(readFileSync(new URL(`invalid/${name}`, folder), 'utf8')));
    const fromSchema = message === 'schema' && problems.length > 0;
    assert.ok(fromSchema || problems.some((p) => p.includes(message)), `${name}: ${JSON.stringify(problems)}`);
  }
  for (const name of ['valid-2026-12.json', 'valid-sem-posicoes.json']) {
    assert.deepEqual(snapshotErrors(JSON.parse(readFileSync(new URL(name, folder), 'utf8'))), [], name);
  }
});
