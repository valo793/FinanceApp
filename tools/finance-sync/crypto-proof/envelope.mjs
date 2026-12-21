// Reference reader of the Finance Sync envelope v1 (docs/finance-sync/contracts/CONVENTIONS.md, section 6).
// Pure JavaScript: no WebCrypto, TextEncoder/TextDecoder, atob or Buffer, so the same checks can run in
// Scriptable. Mirrors open_envelope in tools/finance-sync/contract/make_vectors.py, in the same order.
import { gcm } from '@noble/ciphers/aes.js';
import { snapshotErrors, canonical } from './snapshot.mjs';

export const MAX_CIPHERTEXT = 1024 * 1024;
const B64U = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_';

export class Rejected extends Error {}

export function fromBase64Url(text) {
  if (typeof text !== 'string' || !/^[A-Za-z0-9_-]*$/.test(text) || text.length % 4 === 1) throw new Rejected('bad_encoding');
  const out = new Uint8Array(Math.floor((text.length * 3) / 4));
  let bits = 0, value = 0, index = 0;
  for (const char of text) {
    value = (value << 6) | B64U.indexOf(char);
    bits += 6;
    if (bits >= 8) {
      bits -= 8;
      out[index++] = (value >> bits) & 0xff;
    }
  }
  return out;
}

export function toBase64Url(bytes) {
  let out = '', bits = 0, value = 0;
  for (const byte of bytes) {
    value = (value << 8) | byte;
    bits += 8;
    while (bits >= 6) {
      bits -= 6;
      out += B64U[(value >> bits) & 63];
    }
  }
  return bits > 0 ? out + B64U[(value << (6 - bits)) & 63] : out;
}

function asciiBytes(text) {
  const out = new Uint8Array(text.length);
  for (let i = 0; i < text.length; i++) {
    const code = text.charCodeAt(i);
    if (code > 0x7e) throw new Rejected('bad_kid');
    out[i] = code;
  }
  return out;
}

// Strict UTF-8: rejects overlong forms, surrogates and truncated sequences.
export function utf8Decode(bytes) {
  let out = '';
  for (let i = 0; i < bytes.length;) {
    const b = bytes[i];
    const [size, min] = b < 0x80 ? [1, 0] : b >= 0xc2 && b < 0xe0 ? [2, 0x80] : b >= 0xe0 && b < 0xf0 ? [3, 0x800] : b >= 0xf0 && b < 0xf5 ? [4, 0x10000] : [0, 0];
    if (size === 0 || i + size > bytes.length) throw new Rejected('bad_utf8');
    let code = size === 1 ? b : b & (0xff >> (size + 1));
    for (let k = 1; k < size; k++) {
      if ((bytes[i + k] & 0xc0) !== 0x80) throw new Rejected('bad_utf8');
      code = (code << 6) | (bytes[i + k] & 0x3f);
    }
    if (code < min || code > 0x10ffff || (code >= 0xd800 && code <= 0xdfff)) throw new Rejected('bad_utf8');
    out += String.fromCodePoint(code);
    i += size;
  }
  return out;
}

export function aad(kid, schemaVersion, revision) {
  return asciiBytes(`financeapp.sync-envelope|v1|A256GCM|${kid}|${schemaVersion}|${revision}`);
}

/** Opens an envelope with a keyring { kid: Uint8Array(32) }; throws Rejected(reason) or returns the payload. */
export function openEnvelope(envelope, keyring) {
  if (envelope?.format !== 'financeapp.sync-envelope' || envelope.envelope_version !== 1) throw new Rejected('unsupported_envelope');
  if (envelope.alg !== 'A256GCM') throw new Rejected('unsupported_alg');
  if (envelope.schema_version !== 1) throw new Rejected('unsupported_schema');
  const revision = envelope.revision;
  if (!Number.isSafeInteger(revision) || revision < 1) throw new Rejected('bad_revision');
  const key = Object.prototype.hasOwnProperty.call(keyring, envelope.kid) ? keyring[envelope.kid] : undefined;
  if (!(key instanceof Uint8Array) || key.length !== 32) throw new Rejected('unknown_kid');
  const nonce = fromBase64Url(envelope.nonce);
  const ciphertext = fromBase64Url(envelope.ciphertext);
  const tag = fromBase64Url(envelope.tag);
  if (nonce.length !== 12) throw new Rejected('bad_nonce');
  if (tag.length !== 16) throw new Rejected('bad_tag');
  if (ciphertext.length > MAX_CIPHERTEXT) throw new Rejected('too_large');
  const sealed = new Uint8Array(ciphertext.length + 16);
  sealed.set(ciphertext);
  sealed.set(tag, ciphertext.length);
  let plaintext;
  try {
    plaintext = gcm(key, nonce, aad(envelope.kid, 1, revision)).decrypt(sealed);
  } catch {
    throw new Rejected('auth_failed');
  }
  const payload = JSON.parse(utf8Decode(plaintext));
  if (payload?.schema_version !== envelope.schema_version || payload.revision !== revision) throw new Rejected('header_payload_mismatch');
  if (snapshotErrors(payload).length) throw new Rejected('invalid_payload');
  return payload;
}

/**
 * Cache update with anti-rollback. `cache` is null or { revision, canonical }; a rejection returns the cache untouched.
 * Returns { cache, outcome } with outcome 'accepted', 'unchanged' or 'rejected:<reason>'.
 */
export function acceptUpdate(cache, envelope, keyring) {
  let payload;
  try {
    payload = openEnvelope(envelope, keyring);
  } catch (error) {
    if (!(error instanceof Rejected)) throw error;
    return { cache, outcome: `rejected:${error.message}` };
  }
  const body = canonical(payload);
  if (cache) {
    if (payload.revision < cache.revision) return { cache, outcome: 'rejected:rollback' };
    if (payload.revision === cache.revision) return { cache, outcome: body === cache.canonical ? 'unchanged' : 'rejected:same_revision_conflict' };
  }
  return { cache: { revision: payload.revision, canonical: body }, outcome: 'accepted' };
}
