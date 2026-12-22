import { openEnvelope as open, fromBase64Url, toBase64Url, utf8Decode, MAX_CIPHERTEXT, Rejected } from './envelope.mjs';
import { snapshotErrors, canonical } from './snapshot.mjs';

export { fromBase64Url, toBase64Url, snapshotErrors, canonical };
export const MAX_ENVELOPE_TEXT = Math.ceil(MAX_CIPHERTEXT * 4 / 3) + 4096;
const FIELDS = ['format', 'envelope_version', 'alg', 'schema_version', 'revision', 'kid', 'nonce', 'ciphertext', 'tag'];
export const KID = /^[A-Za-z0-9._-]{1,64}$/;

export function openEnvelope(envelope, keyring) {
  if (!envelope || typeof envelope !== 'object' || Array.isArray(envelope) ||
      Object.keys(envelope).length !== FIELDS.length ||
      !FIELDS.every((field) => Object.prototype.hasOwnProperty.call(envelope, field))) {
    throw new Rejected('invalid_envelope');
  }
  if (typeof envelope.kid !== 'string' || !KID.test(envelope.kid)) throw new Rejected('bad_kid');
  if (typeof envelope.ciphertext === 'string' &&
      envelope.ciphertext.length > Math.ceil(MAX_CIPHERTEXT * 4 / 3)) throw new Rejected('too_large');
  return open(envelope, keyring);
}

export function parseDownload(value) {
  if (typeof value !== 'string' && !(value instanceof Uint8Array)) throw new Rejected('invalid_download');
  if (value.length > MAX_ENVELOPE_TEXT) throw new Rejected('too_large');
  try {
    return JSON.parse(typeof value === 'string' ? value : utf8Decode(value));
  } catch {
    throw new Rejected('invalid_envelope');
  }
}

export function acceptUpdate(cache, envelope, keyring) {
  try {
    const payload = openEnvelope(envelope, keyring);
    const body = canonical(payload);
    if (cache && payload.revision < cache.revision) return { cache, outcome: 'rejected:rollback' };
    if (cache && payload.revision === cache.revision) {
      return { cache, outcome: body === cache.canonical ? 'unchanged' : 'rejected:same_revision_conflict' };
    }
    return { cache: { revision: payload.revision, canonical: body, payload }, outcome: 'accepted' };
  } catch (error) {
    return { cache, outcome: 'rejected:' + (error instanceof Rejected ? error.message : 'invalid_envelope') };
  }
}
