var __defProp = Object.defineProperty;
var __getOwnPropDesc = Object.getOwnPropertyDescriptor;
var __getOwnPropNames = Object.getOwnPropertyNames;
var __hasOwnProp = Object.prototype.hasOwnProperty;
var __export = (target, all) => {
  for (var name in all)
    __defProp(target, name, { get: all[name], enumerable: true });
};
var __copyProps = (to, from, except, desc) => {
  if (from && typeof from === "object" || typeof from === "function") {
    for (let key of __getOwnPropNames(from))
      if (!__hasOwnProp.call(to, key) && key !== except)
        __defProp(to, key, { get: () => from[key], enumerable: !(desc = __getOwnPropDesc(from, key)) || desc.enumerable });
  }
  return to;
};
var __toCommonJS = (mod) => __copyProps(__defProp({}, "__esModule", { value: true }), mod);

// lib/index.mjs
var index_exports = {};
__export(index_exports, {
  acceptUpdate: () => acceptUpdate,
  buildView: () => buildView,
  calculateGoals: () => calculateGoals,
  calculateKpis: () => calculateKpis,
  canonical: () => canonical,
  createCache: () => createCache,
  fromBase64Url: () => fromBase64Url,
  githubClient: () => githubClient,
  openEnvelope: () => openEnvelope2,
  refresh: () => refresh,
  snapshotErrors: () => snapshotErrors,
  theme: () => theme,
  toBase64Url: () => toBase64Url
});
module.exports = __toCommonJS(index_exports);

// node_modules/@noble/ciphers/utils.js
function isBytes(a) {
  return a instanceof Uint8Array || ArrayBuffer.isView(a) && a.constructor.name === "Uint8Array" && "BYTES_PER_ELEMENT" in a && a.BYTES_PER_ELEMENT === 1;
}
var atitle = (title) => title ? `"${title}" ` : "";
function anumber(n, title = "") {
  if (typeof n !== "number")
    throw new TypeError(atitle(title) + "expected number, got " + typeof n);
  if (!Number.isSafeInteger(n) || n < 0)
    throw new RangeError(atitle(title) + "expected integer >= 0, got " + n);
  return n;
}
function abytes(value, length, title = "") {
  if (isBytes(value) && (length === void 0 || value.length === length))
    return value;
  if (length !== void 0)
    anumber(length, "length");
  const bytes = isBytes(value);
  const ofLen = length !== void 0 ? ` of length ${length}` : "";
  const got = bytes ? `length=${value.length}` : `type=${typeof value}`;
  const message = atitle(title) + "expected Uint8Array" + ofLen + ", got " + got;
  if (!bytes)
    throw new TypeError(message);
  throw new RangeError(message);
}
function clean(...arrays) {
  for (let i = 0; i < arrays.length; i++) {
    arrays[i].fill(0);
  }
}
var isLE = /* @__PURE__ */ (() => new Uint8Array(new Uint32Array([287454020]).buffer)[0] === 68)();
function byteSwap(word) {
  return word << 24 & 4278190080 | word << 8 & 16711680 | word >>> 8 & 65280 | word >>> 24 & 255;
}
function equalBytes(a, b) {
  a = abytes(a);
  b = abytes(b);
  if (a.length !== b.length)
    return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++)
    diff |= a[i] ^ b[i];
  return diff === 0;
}
function _checkExtraAAD(args, withAAD, start = 0) {
  for (let i = start; i < args.length; i++) {
    if (isBytes(args[i]))
      throw new TypeError(withAAD ? "AAD expected as a single argument" : "AAD not supported");
  }
}
function _consumeEncryption(consumed) {
  if (!consumed)
    return true;
  const error = new Error("cannot encrypt() twice with same key + nonce");
  Object.defineProperty(error, "code", { value: "ERR_CIPHER_ENCRYPT_TWICE" });
  throw error;
}
var wrapCipher = /* @__NO_SIDE_EFFECTS__ */ (params, constructor) => {
  function wrappedCipher(key, ...args) {
    abytes(key, void 0, "key");
    if (params.nonceLength !== void 0) {
      const nonce = args[0];
      abytes(nonce, params.varSizeNonce ? void 0 : params.nonceLength, "nonce");
      args[0] = copyBytes(nonce);
    }
    const tagl = params.tagLength;
    const aadStart = params.nonceLength !== void 0 ? 1 : 0;
    if (!params.withAAD)
      _checkExtraAAD(args, false, aadStart);
    if (params.withAAD && args[aadStart] !== void 0)
      abytes(args[aadStart], void 0, "AAD");
    const cipher = constructor(key, ...args);
    const checkOutput = (fnLength, output) => {
      if (output !== void 0) {
        if (fnLength !== 2)
          throw new TypeError("cipher output not supported");
        abytes(output, void 0, "output");
      }
    };
    let consumed = false;
    const wrCipher = {
      encrypt(data, output) {
        consumed = _consumeEncryption(consumed);
        abytes(data, void 0, "data");
        checkOutput(cipher.encrypt.length, output);
        return cipher.encrypt(data, output);
      },
      decrypt(data, output) {
        abytes(data, void 0, "data");
        if (tagl && data.length < tagl)
          throw new Error('"ciphertext" expected length >= tagLength=' + tagl);
        checkOutput(cipher.decrypt.length, output);
        return cipher.decrypt(data, output);
      }
    };
    return wrCipher;
  }
  Object.assign(wrappedCipher, params);
  return wrappedCipher;
};
function copyBytes(bytes) {
  abytes(bytes);
  const res = new Uint8Array(bytes.length);
  res.set(bytes);
  return res;
}

// node_modules/@noble/ciphers/_polyval.js
var BLOCK_SIZE = 16;
var BIG_THRESHOLD = 512;
var R8 = /* @__PURE__ */ (() => {
  const t = new Int32Array(256);
  for (let i = 0; i < 256; i++) {
    let r = 0;
    for (let b = 0; b < 8; b++)
      if (i & 1 << b)
        r ^= 3774873600 >>> 7 - b;
    t[i] = r;
  }
  return t;
})();
var W0 = /* @__PURE__ */ new Int32Array(1024);
var W1 = /* @__PURE__ */ new Int32Array(1024);
var W2 = /* @__PURE__ */ new Int32Array(1024);
var W3 = /* @__PURE__ */ new Int32Array(1024);
var ST = /* @__PURE__ */ new Int32Array(4);
var PAD = /* @__PURE__ */ new Uint8Array(BLOCK_SIZE);
var be32 = (b, i) => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3];
var rbe32 = (b, i) => b[i + 3] << 24 | b[i + 2] << 16 | b[i + 1] << 8 | b[i];
var putBE32 = (o, off, v) => {
  o[off] = v >>> 24;
  o[off + 1] = v >>> 16;
  o[off + 2] = v >>> 8;
  o[off + 3] = v;
};
function fillTables(w0, w1, w2, w3, tables, bits, h0, h1, h2, h3) {
  const n = 1 << bits;
  for (let t = 0; t < tables; t++) {
    const off = t * n;
    w0[off] = 0;
    w1[off] = 0;
    w2[off] = 0;
    w3[off] = 0;
    for (let bit = n >>> 1; bit >= 1; bit >>>= 1) {
      const idx = off + bit;
      w0[idx] = h0;
      w1[idx] = h1;
      w2[idx] = h2;
      w3[idx] = h3;
      const m = -(h3 & 1);
      h3 = h3 >>> 1 | h2 << 31;
      h2 = h2 >>> 1 | h1 << 31;
      h1 = h1 >>> 1 | h0 << 31;
      h0 = h0 >>> 1 ^ 3774873600 & m;
    }
    for (let i = 2; i < n; i <<= 1) {
      const bi = off + i;
      const b0 = w0[bi];
      const b1 = w1[bi];
      const b2 = w2[bi];
      const b3 = w3[bi];
      for (let j = 1; j < i; j++) {
        const ji = off + j;
        const di = bi + j;
        w0[di] = b0 ^ w0[ji];
        w1[di] = b1 ^ w1[ji];
        w2[di] = b2 ^ w2[ji];
        w3[di] = b3 ^ w3[ji];
      }
    }
  }
}
function mulBlock(w0, w1, w2, w3, big, s0, s1, s2, s3) {
  let z0 = 0;
  let z1 = 0;
  let z2 = 0;
  let z3 = 0;
  for (let wi = 3; wi >= 0; wi--) {
    let w = wi === 3 ? s3 : wi === 2 ? s2 : wi === 1 ? s1 : s0;
    if (big) {
      if (wi < 3) {
        const a = z3;
        z3 = z2;
        z2 = z1;
        z1 = z0 ^ a << 31 ^ a << 30 ^ a << 25;
        z0 = a ^ a >>> 1 ^ a >>> 2 ^ a >>> 7;
      }
      const i0 = w >>> 24;
      const i1 = (w >>> 16 & 255) + 256;
      const i2 = (w >>> 8 & 255) + 512;
      const i3 = (w & 255) + 768;
      z0 ^= w0[i0] ^ w0[i1] ^ w0[i2] ^ w0[i3];
      z1 ^= w1[i0] ^ w1[i1] ^ w1[i2] ^ w1[i3];
      z2 ^= w2[i0] ^ w2[i1] ^ w2[i2] ^ w2[i3];
      z3 ^= w3[i0] ^ w3[i1] ^ w3[i2] ^ w3[i3];
    } else {
      for (let k = 0; k < 4; k++) {
        const r = R8[z3 & 255];
        z3 = z3 >>> 8 | z2 << 24;
        z2 = z2 >>> 8 | z1 << 24;
        z1 = z1 >>> 8 | z0 << 24;
        z0 = z0 >>> 8 ^ r;
        const hi = w >>> 4 & 15;
        const lo = (w & 15) + 16;
        z0 ^= w0[hi] ^ w0[lo];
        z1 ^= w1[hi] ^ w1[lo];
        z2 ^= w2[hi] ^ w2[lo];
        z3 ^= w3[hi] ^ w3[lo];
        w >>>= 8;
      }
    }
  }
  ST[0] = z0;
  ST[1] = z1;
  ST[2] = z2;
  ST[3] = z3;
}
function qm8ScratchBlocks(data, fullBytes, rev) {
  let s0 = ST[0], s1 = ST[1], s2 = ST[2], s3 = ST[3];
  if (!rev) {
    for (let p = 0; p < fullBytes; p += 16) {
      let i0 = s3 >>> 24 ^ data[p + 12], i1 = ((s3 >>> 16 ^ data[p + 13]) & 255) + 256;
      let i2 = ((s3 >>> 8 ^ data[p + 14]) & 255) + 512, i3 = ((s3 ^ data[p + 15]) & 255) + 768;
      let z0 = W0[i0] ^ W0[i1] ^ W0[i2] ^ W0[i3], z1 = W1[i0] ^ W1[i1] ^ W1[i2] ^ W1[i3];
      let z2 = W2[i0] ^ W2[i1] ^ W2[i2] ^ W2[i3], z3 = W3[i0] ^ W3[i1] ^ W3[i2] ^ W3[i3];
      let a = z3;
      z3 = z2;
      z2 = z1;
      z1 = z0 ^ a << 31 ^ a << 30 ^ a << 25;
      z0 = a ^ a >>> 1 ^ a >>> 2 ^ a >>> 7;
      i0 = s2 >>> 24 ^ data[p + 8];
      i1 = ((s2 >>> 16 ^ data[p + 9]) & 255) + 256;
      i2 = ((s2 >>> 8 ^ data[p + 10]) & 255) + 512;
      i3 = ((s2 ^ data[p + 11]) & 255) + 768;
      z0 ^= W0[i0] ^ W0[i1] ^ W0[i2] ^ W0[i3];
      z1 ^= W1[i0] ^ W1[i1] ^ W1[i2] ^ W1[i3];
      z2 ^= W2[i0] ^ W2[i1] ^ W2[i2] ^ W2[i3];
      z3 ^= W3[i0] ^ W3[i1] ^ W3[i2] ^ W3[i3];
      a = z3;
      z3 = z2;
      z2 = z1;
      z1 = z0 ^ a << 31 ^ a << 30 ^ a << 25;
      z0 = a ^ a >>> 1 ^ a >>> 2 ^ a >>> 7;
      i0 = s1 >>> 24 ^ data[p + 4];
      i1 = ((s1 >>> 16 ^ data[p + 5]) & 255) + 256;
      i2 = ((s1 >>> 8 ^ data[p + 6]) & 255) + 512;
      i3 = ((s1 ^ data[p + 7]) & 255) + 768;
      z0 ^= W0[i0] ^ W0[i1] ^ W0[i2] ^ W0[i3];
      z1 ^= W1[i0] ^ W1[i1] ^ W1[i2] ^ W1[i3];
      z2 ^= W2[i0] ^ W2[i1] ^ W2[i2] ^ W2[i3];
      z3 ^= W3[i0] ^ W3[i1] ^ W3[i2] ^ W3[i3];
      a = z3;
      z3 = z2;
      z2 = z1;
      z1 = z0 ^ a << 31 ^ a << 30 ^ a << 25;
      z0 = a ^ a >>> 1 ^ a >>> 2 ^ a >>> 7;
      i0 = s0 >>> 24 ^ data[p];
      i1 = ((s0 >>> 16 ^ data[p + 1]) & 255) + 256;
      i2 = ((s0 >>> 8 ^ data[p + 2]) & 255) + 512;
      i3 = ((s0 ^ data[p + 3]) & 255) + 768;
      s0 = z0 ^ W0[i0] ^ W0[i1] ^ W0[i2] ^ W0[i3];
      s1 = z1 ^ W1[i0] ^ W1[i1] ^ W1[i2] ^ W1[i3];
      s2 = z2 ^ W2[i0] ^ W2[i1] ^ W2[i2] ^ W2[i3];
      s3 = z3 ^ W3[i0] ^ W3[i1] ^ W3[i2] ^ W3[i3];
    }
  } else {
    for (let p = 0; p < fullBytes; p += 16) {
      let i0 = s3 >>> 24 ^ data[p + 3], i1 = ((s3 >>> 16 ^ data[p + 2]) & 255) + 256;
      let i2 = ((s3 >>> 8 ^ data[p + 1]) & 255) + 512, i3 = ((s3 ^ data[p]) & 255) + 768;
      let z0 = W0[i0] ^ W0[i1] ^ W0[i2] ^ W0[i3], z1 = W1[i0] ^ W1[i1] ^ W1[i2] ^ W1[i3];
      let z2 = W2[i0] ^ W2[i1] ^ W2[i2] ^ W2[i3], z3 = W3[i0] ^ W3[i1] ^ W3[i2] ^ W3[i3];
      let a = z3;
      z3 = z2;
      z2 = z1;
      z1 = z0 ^ a << 31 ^ a << 30 ^ a << 25;
      z0 = a ^ a >>> 1 ^ a >>> 2 ^ a >>> 7;
      i0 = s2 >>> 24 ^ data[p + 7];
      i1 = ((s2 >>> 16 ^ data[p + 6]) & 255) + 256;
      i2 = ((s2 >>> 8 ^ data[p + 5]) & 255) + 512;
      i3 = ((s2 ^ data[p + 4]) & 255) + 768;
      z0 ^= W0[i0] ^ W0[i1] ^ W0[i2] ^ W0[i3];
      z1 ^= W1[i0] ^ W1[i1] ^ W1[i2] ^ W1[i3];
      z2 ^= W2[i0] ^ W2[i1] ^ W2[i2] ^ W2[i3];
      z3 ^= W3[i0] ^ W3[i1] ^ W3[i2] ^ W3[i3];
      a = z3;
      z3 = z2;
      z2 = z1;
      z1 = z0 ^ a << 31 ^ a << 30 ^ a << 25;
      z0 = a ^ a >>> 1 ^ a >>> 2 ^ a >>> 7;
      i0 = s1 >>> 24 ^ data[p + 11];
      i1 = ((s1 >>> 16 ^ data[p + 10]) & 255) + 256;
      i2 = ((s1 >>> 8 ^ data[p + 9]) & 255) + 512;
      i3 = ((s1 ^ data[p + 8]) & 255) + 768;
      z0 ^= W0[i0] ^ W0[i1] ^ W0[i2] ^ W0[i3];
      z1 ^= W1[i0] ^ W1[i1] ^ W1[i2] ^ W1[i3];
      z2 ^= W2[i0] ^ W2[i1] ^ W2[i2] ^ W2[i3];
      z3 ^= W3[i0] ^ W3[i1] ^ W3[i2] ^ W3[i3];
      a = z3;
      z3 = z2;
      z2 = z1;
      z1 = z0 ^ a << 31 ^ a << 30 ^ a << 25;
      z0 = a ^ a >>> 1 ^ a >>> 2 ^ a >>> 7;
      i0 = s0 >>> 24 ^ data[p + 15];
      i1 = ((s0 >>> 16 ^ data[p + 14]) & 255) + 256;
      i2 = ((s0 >>> 8 ^ data[p + 13]) & 255) + 512;
      i3 = ((s0 ^ data[p + 12]) & 255) + 768;
      s0 = z0 ^ W0[i0] ^ W0[i1] ^ W0[i2] ^ W0[i3];
      s1 = z1 ^ W1[i0] ^ W1[i1] ^ W1[i2] ^ W1[i3];
      s2 = z2 ^ W2[i0] ^ W2[i1] ^ W2[i2] ^ W2[i3];
      s3 = z3 ^ W3[i0] ^ W3[i1] ^ W3[i2] ^ W3[i3];
    }
  }
  ST[0] = s0;
  ST[1] = s1;
  ST[2] = s2;
  ST[3] = s3;
}
function _ghashScratchInit(h0, h1, h2, h3, totalLen) {
  ST[0] = 0;
  ST[1] = 0;
  ST[2] = 0;
  ST[3] = 0;
  const big = totalLen > BIG_THRESHOLD;
  fillTables(W0, W1, W2, W3, big ? 4 : 2, big ? 8 : 4, h0, h1, h2, h3);
  return big ? 1024 : 32;
}
function _ghashScratchReset() {
  ST[0] = 0;
  ST[1] = 0;
  ST[2] = 0;
  ST[3] = 0;
}
function _ghashScratchUpdate(wipeLen, data, rev) {
  const len = data.length;
  const full = len - len % BLOCK_SIZE;
  if (full > 0) {
    if (wipeLen === 1024) {
      qm8ScratchBlocks(data, full, rev);
    } else {
      for (let p = 0; p < full; p += BLOCK_SIZE) {
        if (!rev) {
          mulBlock(W0, W1, W2, W3, false, ST[0] ^ be32(data, p), ST[1] ^ be32(data, p + 4), ST[2] ^ be32(data, p + 8), ST[3] ^ be32(data, p + 12));
        } else {
          mulBlock(W0, W1, W2, W3, false, ST[0] ^ rbe32(data, p + 12), ST[1] ^ rbe32(data, p + 8), ST[2] ^ rbe32(data, p + 4), ST[3] ^ rbe32(data, p));
        }
      }
    }
  }
  if (full < len) {
    PAD.fill(0);
    PAD.set(data.subarray(full));
    try {
      if (wipeLen === 1024)
        qm8ScratchBlocks(PAD, BLOCK_SIZE, rev);
      else if (!rev)
        mulBlock(W0, W1, W2, W3, false, ST[0] ^ be32(PAD, 0), ST[1] ^ be32(PAD, 4), ST[2] ^ be32(PAD, 8), ST[3] ^ be32(PAD, 12));
      else
        mulBlock(W0, W1, W2, W3, false, ST[0] ^ rbe32(PAD, 12), ST[1] ^ rbe32(PAD, 8), ST[2] ^ rbe32(PAD, 4), ST[3] ^ rbe32(PAD, 0));
    } finally {
      PAD.fill(0);
    }
  }
}
function _ghashScratchWord(wipeLen, w0, w1, w2, w3) {
  mulBlock(W0, W1, W2, W3, wipeLen === 1024, ST[0] ^ w0, ST[1] ^ w1, ST[2] ^ w2, ST[3] ^ w3);
}
function _ghashScratchState() {
  return ST;
}
function _ghashScratchDigest(out, off, m0, m1, m2, m3, rev) {
  putBE32(out, off, ST[0] ^ m0);
  putBE32(out, off + 4, ST[1] ^ m1);
  putBE32(out, off + 8, ST[2] ^ m2);
  putBE32(out, off + 12, ST[3] ^ m3);
  if (rev)
    out.subarray(off, off + BLOCK_SIZE).reverse();
}
function _ghashScratchWipe(wipeLen) {
  ST.fill(0);
  PAD.fill(0);
  W0.fill(0, 0, wipeLen);
  W1.fill(0, 0, wipeLen);
  W2.fill(0, 0, wipeLen);
  W3.fill(0, 0, wipeLen);
}

// node_modules/@noble/ciphers/aes.js
var BLOCK_SIZE2 = 16;
var POLY = 283;
function validateKeyLength(key) {
  if (![16, 24, 32].includes(key.length))
    throw new Error('"aes key" expected Uint8Array of length 16/24/32, got length=' + key.length);
}
function mul2(n) {
  return n << 1 ^ POLY & -(n >> 7);
}
function mul(a, b) {
  let res = 0;
  for (; b > 0; b >>= 1) {
    res ^= a & -(b & 1);
    a = mul2(a);
  }
  return res;
}
var sbox = /* @__PURE__ */ (() => {
  const t = new Uint8Array(256);
  for (let i = 0, x = 1; i < 256; i++, x ^= mul2(x))
    t[i] = x;
  const box = new Uint8Array(256);
  box[0] = 99;
  for (let i = 0; i < 255; i++) {
    let x = t[255 - i];
    x |= x << 8;
    box[t[i]] = (x ^ x >> 4 ^ x >> 5 ^ x >> 6 ^ x >> 7 ^ 99) & 255;
  }
  clean(t);
  return box;
})();
var rotr32_8 = (n) => n << 24 | n >>> 8;
var rotl32_8 = (n) => n << 8 | n >>> 24;
var genEncT = (shift) => {
  const t = new Int32Array(256);
  for (let i = 0; i < 256; i++) {
    const s = sbox[i];
    let v = mul(s, 3) << 24 | s << 16 | s << 8 | mul(s, 2);
    for (let k = 0; k < shift; k++)
      v = rotl32_8(v);
    t[i] = v;
  }
  return t;
};
var TE0 = /* @__PURE__ */ genEncT(0);
var TE1 = /* @__PURE__ */ genEncT(1);
var TE2 = /* @__PURE__ */ genEncT(2);
var TE3 = /* @__PURE__ */ genEncT(3);
var xPowers = /* @__PURE__ */ (() => {
  const p = new Uint8Array(16);
  for (let i = 0, x = 1; i < 16; i++, x = mul2(x))
    p[i] = x;
  return p;
})();
var XK = /* @__PURE__ */ new Int32Array(60);
var BLK = /* @__PURE__ */ new Int32Array(4);
var IO_CHUNK = /* @__PURE__ */ new Int32Array(1024);
var CTR_TAIL = /* @__PURE__ */ new Uint8Array(BLOCK_SIZE2);
var AEAD_TAG = /* @__PURE__ */ new Uint8Array(BLOCK_SIZE2);
var le32 = (b, i) => b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24;
var putLE32 = (o, i, v) => {
  o[i] = v;
  o[i + 1] = v >>> 8;
  o[i + 2] = v >>> 16;
  o[i + 3] = v >>> 24;
};
var subWord = (w) => sbox[w & 255] | sbox[w >>> 8 & 255] << 8 | sbox[w >>> 16 & 255] << 16 | sbox[w >>> 24] << 24;
function expandKeyInto(key, out) {
  abytes(key, void 0, "aes key");
  validateKeyLength(key);
  const len = key.length;
  const nk = len >>> 2;
  const totalWords = len + 28;
  for (let i = 0, p = 0; i < nk; i++, p += 4)
    out[i] = le32(key, p);
  for (let i = nk; i < totalWords; i++) {
    let t = out[i - 1];
    if (i % nk === 0)
      t = subWord(rotr32_8(t)) ^ xPowers[i / nk - 1];
    else if (nk > 6 && (i & 7) === 4)
      t = subWord(t);
    out[i] = out[i - nk] ^ t;
  }
  return totalWords;
}
function aesEncBlockXK(s0, s1, s2, s3, totalWords) {
  const rkEnd = totalWords - 4;
  s0 ^= XK[0];
  s1 ^= XK[1];
  s2 ^= XK[2];
  s3 ^= XK[3];
  let t0 = 0, t1 = 0, t2 = 0, t3 = 0;
  for (let k = 4; k < rkEnd - 4; k += 8) {
    t0 = TE0[s0 & 255] ^ TE1[s1 >>> 8 & 255] ^ TE2[s2 >>> 16 & 255] ^ TE3[s3 >>> 24] ^ XK[k];
    t1 = TE0[s1 & 255] ^ TE1[s2 >>> 8 & 255] ^ TE2[s3 >>> 16 & 255] ^ TE3[s0 >>> 24] ^ XK[k + 1];
    t2 = TE0[s2 & 255] ^ TE1[s3 >>> 8 & 255] ^ TE2[s0 >>> 16 & 255] ^ TE3[s1 >>> 24] ^ XK[k + 2];
    t3 = TE0[s3 & 255] ^ TE1[s0 >>> 8 & 255] ^ TE2[s1 >>> 16 & 255] ^ TE3[s2 >>> 24] ^ XK[k + 3];
    s0 = TE0[t0 & 255] ^ TE1[t1 >>> 8 & 255] ^ TE2[t2 >>> 16 & 255] ^ TE3[t3 >>> 24] ^ XK[k + 4];
    s1 = TE0[t1 & 255] ^ TE1[t2 >>> 8 & 255] ^ TE2[t3 >>> 16 & 255] ^ TE3[t0 >>> 24] ^ XK[k + 5];
    s2 = TE0[t2 & 255] ^ TE1[t3 >>> 8 & 255] ^ TE2[t0 >>> 16 & 255] ^ TE3[t1 >>> 24] ^ XK[k + 6];
    s3 = TE0[t3 & 255] ^ TE1[t0 >>> 8 & 255] ^ TE2[t1 >>> 16 & 255] ^ TE3[t2 >>> 24] ^ XK[k + 7];
  }
  t0 = TE0[s0 & 255] ^ TE1[s1 >>> 8 & 255] ^ TE2[s2 >>> 16 & 255] ^ TE3[s3 >>> 24] ^ XK[rkEnd - 4];
  t1 = TE0[s1 & 255] ^ TE1[s2 >>> 8 & 255] ^ TE2[s3 >>> 16 & 255] ^ TE3[s0 >>> 24] ^ XK[rkEnd - 3];
  t2 = TE0[s2 & 255] ^ TE1[s3 >>> 8 & 255] ^ TE2[s0 >>> 16 & 255] ^ TE3[s1 >>> 24] ^ XK[rkEnd - 2];
  t3 = TE0[s3 & 255] ^ TE1[s0 >>> 8 & 255] ^ TE2[s1 >>> 16 & 255] ^ TE3[s2 >>> 24] ^ XK[rkEnd - 1];
  BLK[0] = (sbox[t0 & 255] | sbox[t1 >>> 8 & 255] << 8 | sbox[t2 >>> 16 & 255] << 16 | sbox[t3 >>> 24] << 24) ^ XK[rkEnd];
  BLK[1] = (sbox[t1 & 255] | sbox[t2 >>> 8 & 255] << 8 | sbox[t3 >>> 16 & 255] << 16 | sbox[t0 >>> 24] << 24) ^ XK[rkEnd + 1];
  BLK[2] = (sbox[t2 & 255] | sbox[t3 >>> 8 & 255] << 8 | sbox[t0 >>> 16 & 255] << 16 | sbox[t1 >>> 24] << 24) ^ XK[rkEnd + 2];
  BLK[3] = (sbox[t3 & 255] | sbox[t0 >>> 8 & 255] << 8 | sbox[t1 >>> 16 & 255] << 16 | sbox[t2 >>> 24] << 24) ^ XK[rkEnd + 3];
}
function ctrChunkR12Univ(r1_t0_base, u0_base, u1_base, u2_base, u3_base, lo, kb, isCtrLE, src32, dst32, p, end, o) {
  const m0 = XK[o], m1 = XK[o + 1], m2 = XK[o + 2], m3 = XK[o + 3];
  const m4 = XK[o + 4], m5 = XK[o + 5], m6 = XK[o + 6], m7 = XK[o + 7];
  const m8 = XK[o + 8], m9 = XK[o + 9], m10 = XK[o + 10], m11 = XK[o + 11];
  const m12 = XK[o + 12], m13 = XK[o + 13], m14 = XK[o + 14], m15 = XK[o + 15];
  const m16 = XK[o + 16], m17 = XK[o + 17], m18 = XK[o + 18], m19 = XK[o + 19];
  const m20 = XK[o + 20], m21 = XK[o + 21], m22 = XK[o + 22], m23 = XK[o + 23];
  const m24 = XK[o + 24], m25 = XK[o + 25], m26 = XK[o + 26], m27 = XK[o + 27];
  const m28 = XK[o + 28], m29 = XK[o + 29], m30 = XK[o + 30], m31 = XK[o + 31];
  const k12 = XK[12], k13 = XK[13], k14 = XK[14], k15 = XK[15];
  const k16 = XK[16], k17 = XK[17], k18 = XK[18], k19 = XK[19];
  const k20 = XK[20], k21 = XK[21], k22 = XK[22], k23 = XK[23];
  const k24 = XK[24], k25 = XK[25], k26 = XK[26], k27 = XK[27];
  for (; p < end; p += 4, lo++) {
    const rt0 = r1_t0_base ^ (isCtrLE ? TE0[lo ^ kb] : TE3[lo ^ kb]);
    let s0 = u0_base ^ TE0[rt0 & 255];
    let s1 = u1_base ^ TE3[rt0 >>> 24];
    let s2 = u2_base ^ TE2[rt0 >>> 16 & 255];
    let s3 = u3_base ^ TE1[rt0 >>> 8 & 255];
    let t0 = 0, t1 = 0, t2 = 0, t3 = 0;
    if (o > 12) {
      t0 = TE0[s0 & 255] ^ TE1[s1 >>> 8 & 255] ^ TE2[s2 >>> 16 & 255] ^ TE3[s3 >>> 24] ^ k12;
      t1 = TE0[s1 & 255] ^ TE1[s2 >>> 8 & 255] ^ TE2[s3 >>> 16 & 255] ^ TE3[s0 >>> 24] ^ k13;
      t2 = TE0[s2 & 255] ^ TE1[s3 >>> 8 & 255] ^ TE2[s0 >>> 16 & 255] ^ TE3[s1 >>> 24] ^ k14;
      t3 = TE0[s3 & 255] ^ TE1[s0 >>> 8 & 255] ^ TE2[s1 >>> 16 & 255] ^ TE3[s2 >>> 24] ^ k15;
      s0 = TE0[t0 & 255] ^ TE1[t1 >>> 8 & 255] ^ TE2[t2 >>> 16 & 255] ^ TE3[t3 >>> 24] ^ k16;
      s1 = TE0[t1 & 255] ^ TE1[t2 >>> 8 & 255] ^ TE2[t3 >>> 16 & 255] ^ TE3[t0 >>> 24] ^ k17;
      s2 = TE0[t2 & 255] ^ TE1[t3 >>> 8 & 255] ^ TE2[t0 >>> 16 & 255] ^ TE3[t1 >>> 24] ^ k18;
      s3 = TE0[t3 & 255] ^ TE1[t0 >>> 8 & 255] ^ TE2[t1 >>> 16 & 255] ^ TE3[t2 >>> 24] ^ k19;
      if (o > 20) {
        t0 = TE0[s0 & 255] ^ TE1[s1 >>> 8 & 255] ^ TE2[s2 >>> 16 & 255] ^ TE3[s3 >>> 24] ^ k20;
        t1 = TE0[s1 & 255] ^ TE1[s2 >>> 8 & 255] ^ TE2[s3 >>> 16 & 255] ^ TE3[s0 >>> 24] ^ k21;
        t2 = TE0[s2 & 255] ^ TE1[s3 >>> 8 & 255] ^ TE2[s0 >>> 16 & 255] ^ TE3[s1 >>> 24] ^ k22;
        t3 = TE0[s3 & 255] ^ TE1[s0 >>> 8 & 255] ^ TE2[s1 >>> 16 & 255] ^ TE3[s2 >>> 24] ^ k23;
        s0 = TE0[t0 & 255] ^ TE1[t1 >>> 8 & 255] ^ TE2[t2 >>> 16 & 255] ^ TE3[t3 >>> 24] ^ k24;
        s1 = TE0[t1 & 255] ^ TE1[t2 >>> 8 & 255] ^ TE2[t3 >>> 16 & 255] ^ TE3[t0 >>> 24] ^ k25;
        s2 = TE0[t2 & 255] ^ TE1[t3 >>> 8 & 255] ^ TE2[t0 >>> 16 & 255] ^ TE3[t1 >>> 24] ^ k26;
        s3 = TE0[t3 & 255] ^ TE1[t0 >>> 8 & 255] ^ TE2[t1 >>> 16 & 255] ^ TE3[t2 >>> 24] ^ k27;
      }
    }
    t0 = TE0[s0 & 255] ^ TE1[s1 >>> 8 & 255] ^ TE2[s2 >>> 16 & 255] ^ TE3[s3 >>> 24] ^ m0;
    t1 = TE0[s1 & 255] ^ TE1[s2 >>> 8 & 255] ^ TE2[s3 >>> 16 & 255] ^ TE3[s0 >>> 24] ^ m1;
    t2 = TE0[s2 & 255] ^ TE1[s3 >>> 8 & 255] ^ TE2[s0 >>> 16 & 255] ^ TE3[s1 >>> 24] ^ m2;
    t3 = TE0[s3 & 255] ^ TE1[s0 >>> 8 & 255] ^ TE2[s1 >>> 16 & 255] ^ TE3[s2 >>> 24] ^ m3;
    s0 = TE0[t0 & 255] ^ TE1[t1 >>> 8 & 255] ^ TE2[t2 >>> 16 & 255] ^ TE3[t3 >>> 24] ^ m4;
    s1 = TE0[t1 & 255] ^ TE1[t2 >>> 8 & 255] ^ TE2[t3 >>> 16 & 255] ^ TE3[t0 >>> 24] ^ m5;
    s2 = TE0[t2 & 255] ^ TE1[t3 >>> 8 & 255] ^ TE2[t0 >>> 16 & 255] ^ TE3[t1 >>> 24] ^ m6;
    s3 = TE0[t3 & 255] ^ TE1[t0 >>> 8 & 255] ^ TE2[t1 >>> 16 & 255] ^ TE3[t2 >>> 24] ^ m7;
    t0 = TE0[s0 & 255] ^ TE1[s1 >>> 8 & 255] ^ TE2[s2 >>> 16 & 255] ^ TE3[s3 >>> 24] ^ m8;
    t1 = TE0[s1 & 255] ^ TE1[s2 >>> 8 & 255] ^ TE2[s3 >>> 16 & 255] ^ TE3[s0 >>> 24] ^ m9;
    t2 = TE0[s2 & 255] ^ TE1[s3 >>> 8 & 255] ^ TE2[s0 >>> 16 & 255] ^ TE3[s1 >>> 24] ^ m10;
    t3 = TE0[s3 & 255] ^ TE1[s0 >>> 8 & 255] ^ TE2[s1 >>> 16 & 255] ^ TE3[s2 >>> 24] ^ m11;
    s0 = TE0[t0 & 255] ^ TE1[t1 >>> 8 & 255] ^ TE2[t2 >>> 16 & 255] ^ TE3[t3 >>> 24] ^ m12;
    s1 = TE0[t1 & 255] ^ TE1[t2 >>> 8 & 255] ^ TE2[t3 >>> 16 & 255] ^ TE3[t0 >>> 24] ^ m13;
    s2 = TE0[t2 & 255] ^ TE1[t3 >>> 8 & 255] ^ TE2[t0 >>> 16 & 255] ^ TE3[t1 >>> 24] ^ m14;
    s3 = TE0[t3 & 255] ^ TE1[t0 >>> 8 & 255] ^ TE2[t1 >>> 16 & 255] ^ TE3[t2 >>> 24] ^ m15;
    t0 = TE0[s0 & 255] ^ TE1[s1 >>> 8 & 255] ^ TE2[s2 >>> 16 & 255] ^ TE3[s3 >>> 24] ^ m16;
    t1 = TE0[s1 & 255] ^ TE1[s2 >>> 8 & 255] ^ TE2[s3 >>> 16 & 255] ^ TE3[s0 >>> 24] ^ m17;
    t2 = TE0[s2 & 255] ^ TE1[s3 >>> 8 & 255] ^ TE2[s0 >>> 16 & 255] ^ TE3[s1 >>> 24] ^ m18;
    t3 = TE0[s3 & 255] ^ TE1[s0 >>> 8 & 255] ^ TE2[s1 >>> 16 & 255] ^ TE3[s2 >>> 24] ^ m19;
    s0 = TE0[t0 & 255] ^ TE1[t1 >>> 8 & 255] ^ TE2[t2 >>> 16 & 255] ^ TE3[t3 >>> 24] ^ m20;
    s1 = TE0[t1 & 255] ^ TE1[t2 >>> 8 & 255] ^ TE2[t3 >>> 16 & 255] ^ TE3[t0 >>> 24] ^ m21;
    s2 = TE0[t2 & 255] ^ TE1[t3 >>> 8 & 255] ^ TE2[t0 >>> 16 & 255] ^ TE3[t1 >>> 24] ^ m22;
    s3 = TE0[t3 & 255] ^ TE1[t0 >>> 8 & 255] ^ TE2[t1 >>> 16 & 255] ^ TE3[t2 >>> 24] ^ m23;
    t0 = TE0[s0 & 255] ^ TE1[s1 >>> 8 & 255] ^ TE2[s2 >>> 16 & 255] ^ TE3[s3 >>> 24] ^ m24;
    t1 = TE0[s1 & 255] ^ TE1[s2 >>> 8 & 255] ^ TE2[s3 >>> 16 & 255] ^ TE3[s0 >>> 24] ^ m25;
    t2 = TE0[s2 & 255] ^ TE1[s3 >>> 8 & 255] ^ TE2[s0 >>> 16 & 255] ^ TE3[s1 >>> 24] ^ m26;
    t3 = TE0[s3 & 255] ^ TE1[s0 >>> 8 & 255] ^ TE2[s1 >>> 16 & 255] ^ TE3[s2 >>> 24] ^ m27;
    dst32[p] = src32[p] ^ (sbox[t0 & 255] | sbox[t1 >>> 8 & 255] << 8 | sbox[t2 >>> 16 & 255] << 16 | sbox[t3 >>> 24] << 24) ^ m28;
    dst32[p + 1] = src32[p + 1] ^ (sbox[t1 & 255] | sbox[t2 >>> 8 & 255] << 8 | sbox[t3 >>> 16 & 255] << 16 | sbox[t0 >>> 24] << 24) ^ m29;
    dst32[p + 2] = src32[p + 2] ^ (sbox[t2 & 255] | sbox[t3 >>> 8 & 255] << 8 | sbox[t0 >>> 16 & 255] << 16 | sbox[t1 >>> 24] << 24) ^ m30;
    dst32[p + 3] = src32[p + 3] ^ (sbox[t3 & 255] | sbox[t0 >>> 8 & 255] << 8 | sbox[t1 >>> 16 & 255] << 16 | sbox[t2 >>> 24] << 24) ^ m31;
  }
}
function ctrWordsXK(totalWords, isCtrLE, isCtr32, c0, c1, c2, c3, src32, dst32, n32) {
  let ctrNum = (isCtrLE ? c0 : byteSwap(c3)) >>> 0;
  if (n32 <= 8) {
    for (let p2 = 0; p2 < n32; p2 += 4) {
      if (isCtrLE)
        c0 = ctrNum;
      else
        c3 = byteSwap(ctrNum);
      aesEncBlockXK(c0, c1, c2, c3, totalWords);
      dst32[p2] = src32[p2] ^ BLK[0];
      dst32[p2 + 1] = src32[p2 + 1] ^ BLK[1];
      dst32[p2 + 2] = src32[p2 + 2] ^ BLK[2];
      dst32[p2 + 3] = src32[p2 + 3] ^ BLK[3];
      ctrNum = ctrNum + 1 >>> 0;
      if (!isCtr32 && !isCtrLE && ctrNum === 0) {
        const w2 = byteSwap(c2) + 1 >>> 0;
        c2 = byteSwap(w2);
        if (w2 === 0) {
          const w1 = byteSwap(c1) + 1 >>> 0;
          c1 = byteSwap(w1);
          if (w1 === 0)
            c0 = byteSwap(byteSwap(c0) + 1 >>> 0);
        }
      }
    }
    if (isCtrLE)
      c0 = ctrNum;
    else
      c3 = byteSwap(ctrNum);
    BLK[0] = c0;
    BLK[1] = c1;
    BLK[2] = c2;
    BLK[3] = c3;
    return;
  }
  const k0 = XK[0], k1 = XK[1], k2 = XK[2], k3 = XK[3];
  const k4 = XK[4], k5 = XK[5], k6 = XK[6], k7 = XK[7];
  const k8 = XK[8], k9 = XK[9], k10 = XK[10], k11 = XK[11];
  const o = totalWords - 32;
  const kb = isCtrLE ? k0 & 255 : k3 >>> 24;
  let r1_t0_base, r1_t1_part, r1_t2_part, r1_t3_part;
  if (isCtrLE) {
    const s1c = c1 ^ k1, s2c = c2 ^ k2, s3c = c3 ^ k3;
    r1_t0_base = TE1[s1c >>> 8 & 255] ^ TE2[s2c >>> 16 & 255] ^ TE3[s3c >>> 24] ^ k4;
    r1_t1_part = TE0[s1c & 255] ^ TE1[s2c >>> 8 & 255] ^ TE2[s3c >>> 16 & 255] ^ k5;
    r1_t2_part = TE0[s2c & 255] ^ TE1[s3c >>> 8 & 255] ^ TE3[s1c >>> 24] ^ k6;
    r1_t3_part = TE0[s3c & 255] ^ TE2[s1c >>> 16 & 255] ^ TE3[s2c >>> 24] ^ k7;
  } else {
    const s0c = c0 ^ k0, s1c = c1 ^ k1, s2c = c2 ^ k2;
    r1_t0_base = TE0[s0c & 255] ^ TE1[s1c >>> 8 & 255] ^ TE2[s2c >>> 16 & 255] ^ k4;
    r1_t1_part = TE0[s1c & 255] ^ TE1[s2c >>> 8 & 255] ^ TE3[s0c >>> 24] ^ k5;
    r1_t2_part = TE0[s2c & 255] ^ TE2[s0c >>> 16 & 255] ^ TE3[s1c >>> 24] ^ k6;
    r1_t3_part = TE1[s0c >>> 8 & 255] ^ TE2[s1c >>> 16 & 255] ^ TE3[s2c >>> 24] ^ k7;
  }
  let p = 0;
  while (p < n32) {
    const lo = ctrNum & 255;
    const remWords = 256 - lo << 2;
    const end = p + remWords < n32 ? p + remWords : n32;
    let t1i, t2i, t3i;
    if (isCtrLE) {
      const s0i = ctrNum ^ k0;
      t1i = r1_t1_part ^ TE3[s0i >>> 24];
      t2i = r1_t2_part ^ TE2[s0i >>> 16 & 255];
      t3i = r1_t3_part ^ TE1[s0i >>> 8 & 255];
    } else {
      const s3i = byteSwap(ctrNum) ^ k3;
      t1i = r1_t1_part ^ TE2[s3i >>> 16 & 255];
      t2i = r1_t2_part ^ TE1[s3i >>> 8 & 255];
      t3i = r1_t3_part ^ TE0[s3i & 255];
    }
    const u0_base = TE1[t1i >>> 8 & 255] ^ TE2[t2i >>> 16 & 255] ^ TE3[t3i >>> 24] ^ k8;
    const u1_base = TE0[t1i & 255] ^ TE1[t2i >>> 8 & 255] ^ TE2[t3i >>> 16 & 255] ^ k9;
    const u2_base = TE0[t2i & 255] ^ TE1[t3i >>> 8 & 255] ^ TE3[t1i >>> 24] ^ k10;
    const u3_base = TE0[t3i & 255] ^ TE2[t1i >>> 16 & 255] ^ TE3[t2i >>> 24] ^ k11;
    ctrChunkR12Univ(r1_t0_base, u0_base, u1_base, u2_base, u3_base, lo, kb, isCtrLE, src32, dst32, p, end, o);
    const blocksDone = end - p >>> 2;
    const nextCtr = ctrNum + blocksDone >>> 0;
    if (!isCtr32 && !isCtrLE && nextCtr < ctrNum) {
      const w2 = byteSwap(c2) + 1 >>> 0;
      c2 = byteSwap(w2);
      if (w2 === 0) {
        const w1 = byteSwap(c1) + 1 >>> 0;
        c1 = byteSwap(w1);
        if (w1 === 0)
          c0 = byteSwap(byteSwap(c0) + 1 >>> 0);
      }
      const s0c = c0 ^ k0, s1c = c1 ^ k1, s2c = c2 ^ k2;
      r1_t0_base = TE0[s0c & 255] ^ TE1[s1c >>> 8 & 255] ^ TE2[s2c >>> 16 & 255] ^ k4;
      r1_t1_part = TE0[s1c & 255] ^ TE1[s2c >>> 8 & 255] ^ TE3[s0c >>> 24] ^ k5;
      r1_t2_part = TE0[s2c & 255] ^ TE2[s0c >>> 16 & 255] ^ TE3[s1c >>> 24] ^ k6;
      r1_t3_part = TE1[s0c >>> 8 & 255] ^ TE2[s1c >>> 16 & 255] ^ TE3[s2c >>> 24] ^ k7;
    }
    ctrNum = nextCtr;
    p = end;
  }
  if (isCtrLE)
    c0 = ctrNum;
  else
    c3 = byteSwap(ctrNum);
  BLK[0] = c0;
  BLK[1] = c1;
  BLK[2] = c2;
  BLK[3] = c3;
}
var MAX_ALIGNED_CHUNK = 1073741824;
function ctrCoreXK(totalWords, isCtrLE, isCtr32, c0, c1, c2, c3, src, dst) {
  const len = src.length;
  const full = len - len % BLOCK_SIZE2;
  if (full > 0) {
    if (isLE && ((src.byteOffset | dst.byteOffset) & 3) === 0) {
      let off = 0;
      while (off < full) {
        const chunk = full - off > MAX_ALIGNED_CHUNK ? MAX_ALIGNED_CHUNK : full - off;
        const n32 = chunk >>> 2;
        const s32 = new Int32Array(src.buffer, src.byteOffset + off, n32);
        const d32 = new Int32Array(dst.buffer, dst.byteOffset + off, n32);
        ctrWordsXK(totalWords, isCtrLE, isCtr32, c0, c1, c2, c3, s32, d32, n32);
        c0 = BLK[0];
        c1 = BLK[1];
        c2 = BLK[2];
        c3 = BLK[3];
        off += chunk;
      }
    } else {
      try {
        let off = 0;
        while (off < full) {
          const chunk = full - off > 4096 ? 4096 : full - off;
          const n32 = chunk >>> 2;
          for (let i = 0, p = off; i < n32; i++, p += 4)
            IO_CHUNK[i] = le32(src, p);
          ctrWordsXK(totalWords, isCtrLE, isCtr32, c0, c1, c2, c3, IO_CHUNK, IO_CHUNK, n32);
          c0 = BLK[0];
          c1 = BLK[1];
          c2 = BLK[2];
          c3 = BLK[3];
          for (let i = 0, p = off; i < n32; i++, p += 4)
            putLE32(dst, p, IO_CHUNK[i]);
          off += chunk;
        }
      } finally {
        IO_CHUNK.fill(0);
      }
    }
  }
  if (full < len) {
    aesEncBlockXK(c0, c1, c2, c3, totalWords);
    try {
      putLE32(CTR_TAIL, 0, BLK[0]);
      putLE32(CTR_TAIL, 4, BLK[1]);
      putLE32(CTR_TAIL, 8, BLK[2]);
      putLE32(CTR_TAIL, 12, BLK[3]);
      for (let i = full, pos = 0; i < len; i++, pos++)
        dst[i] = src[i] ^ CTR_TAIL[pos];
    } finally {
      CTR_TAIL.fill(0);
    }
  }
  BLK[0] = c0;
  BLK[1] = c1;
  BLK[2] = c2;
  BLK[3] = c3;
}
function feedAeadLengths(wipeLen, aadLen, dataLen, rev) {
  const aBits = aadLen * 8;
  const dBits = dataLen * 8;
  const ahi = Math.floor(aBits / 4294967296) | 0;
  const alo = aBits | 0;
  const dhi = Math.floor(dBits / 4294967296) | 0;
  const dlo = dBits | 0;
  if (rev)
    _ghashScratchWord(wipeLen, dhi, dlo, ahi, alo);
  else
    _ghashScratchWord(wipeLen, ahi, alo, dhi, dlo);
}
var gcm = /* @__PURE__ */ wrapCipher({ blockSize: 16, nonceLength: 12, tagLength: 16, withAAD: true, varSizeNonce: true }, function aesgcm(key, nonce, AAD, ...extra) {
  _checkExtraAAD(extra, true);
  if (nonce.length < 8)
    throw new Error("aes/gcm: invalid nonce length");
  const tagLength = 16;
  const is96 = nonce.length === 12;
  function initGcm(tw, dataLen) {
    const aadLen = AAD ? AAD.length : 0;
    aesEncBlockXK(0, 0, 0, 0, tw);
    const macLen = is96 ? dataLen + aadLen : dataLen + aadLen + nonce.length;
    const wipeLen = _ghashScratchInit(byteSwap(BLK[0]), byteSwap(BLK[1]), byteSwap(BLK[2]), byteSwap(BLK[3]), macLen);
    let j0;
    let j1;
    let j2;
    let j3;
    if (is96) {
      j0 = le32(nonce, 0);
      j1 = le32(nonce, 4);
      j2 = le32(nonce, 8);
      j3 = 16777216;
    } else {
      _ghashScratchUpdate(wipeLen, nonce, false);
      const nb = nonce.length * 8;
      _ghashScratchWord(wipeLen, 0, 0, Math.floor(nb / 4294967296) | 0, nb | 0);
      const st = _ghashScratchState();
      j0 = byteSwap(st[0]);
      j1 = byteSwap(st[1]);
      j2 = byteSwap(st[2]);
      j3 = byteSwap(st[3]);
      _ghashScratchReset();
    }
    aesEncBlockXK(j0, j1, j2, j3, tw);
    const tm0 = byteSwap(BLK[0]);
    const tm1 = byteSwap(BLK[1]);
    const tm2 = byteSwap(BLK[2]);
    const tm3 = byteSwap(BLK[3]);
    const c3 = byteSwap(byteSwap(j3) + 1 >>> 0);
    return { wipeLen, aadLen, j0, j1, j2, c3, tm0, tm1, tm2, tm3 };
  }
  return {
    encrypt(plaintext) {
      const len = plaintext.length;
      let wipeLen = 0;
      try {
        const tw = expandKeyInto(key, XK);
        const out = new Uint8Array(len + tagLength);
        const g = initGcm(tw, len);
        wipeLen = g.wipeLen;
        const ct = out.subarray(0, len);
        ctrCoreXK(tw, false, true, g.j0, g.j1, g.j2, g.c3, plaintext, ct);
        if (AAD && g.aadLen)
          _ghashScratchUpdate(wipeLen, AAD, false);
        if (len)
          _ghashScratchUpdate(wipeLen, ct, false);
        feedAeadLengths(wipeLen, g.aadLen, len, false);
        _ghashScratchDigest(out, len, g.tm0, g.tm1, g.tm2, g.tm3, false);
        return out;
      } finally {
        XK.fill(0);
        BLK.fill(0);
        if (wipeLen)
          _ghashScratchWipe(wipeLen);
      }
    },
    decrypt(ciphertext) {
      const data = ciphertext.subarray(0, -tagLength);
      const passedTag = ciphertext.subarray(-tagLength);
      const len = data.length;
      let wipeLen = 0;
      try {
        const tw = expandKeyInto(key, XK);
        const g = initGcm(tw, len);
        wipeLen = g.wipeLen;
        if (AAD && g.aadLen)
          _ghashScratchUpdate(wipeLen, AAD, false);
        if (len)
          _ghashScratchUpdate(wipeLen, data, false);
        feedAeadLengths(wipeLen, g.aadLen, len, false);
        _ghashScratchDigest(AEAD_TAG, 0, g.tm0, g.tm1, g.tm2, g.tm3, false);
        if (!equalBytes(AEAD_TAG, passedTag))
          throw new Error("aes-gcm: invalid tag");
        const out = new Uint8Array(len);
        ctrCoreXK(tw, false, true, g.j0, g.j1, g.j2, g.c3, data, out);
        return out;
      } finally {
        XK.fill(0);
        BLK.fill(0);
        AEAD_TAG.fill(0);
        if (wipeLen)
          _ghashScratchWipe(wipeLen);
      }
    }
  };
});

// lib/snapshot.mjs
var DATE = /^\d{4}-\d{2}-\d{2}$/;
var KINDS = ["income", "expense", "refund", "transfer_internal", "card_payment", "investment_contribution", "investment_withdrawal", "investment_income", "adjustment"];
var SIGN = { income: 1, expense: -1, refund: 1, investment_contribution: -1, investment_withdrawal: 1, investment_income: 1 };
var FORBIDDEN = /* @__PURE__ */ new Set(["description", "description_raw", "description_normalized", "merchant", "counterparty_name", "name", "notes", "cpf", "cnpj", "email", "account_number", "agency", "iban", "external_id", "fingerprint", "token", "key", "secret", "password"]);
var ACCOUNT_TYPES = ["checking", "savings", "credit_card", "cash", "investment", "other"];
var int = (v) => Number.isSafeInteger(v);
var str = (re) => (v) => typeof v === "string" && re.test(v);
var oneOf = (values) => (v) => values.includes(v);
var bool = (v) => typeof v === "boolean";
function date(value) {
  if (typeof value !== "string" || !DATE.test(value)) return false;
  const time = Date.parse(value + "T00:00:00Z");
  return Number.isFinite(time) && new Date(time).toISOString().slice(0, 10) === value;
}
function timestamp(value) {
  return typeof value === "string" && /^\d{4}-\d{2}-\d{2}[Tt](?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d+)?(?:[Zz]|[+-](?:[01]\d|2[0-3]):[0-5]\d)$/.test(value) && date(value.slice(0, 10)) && Number.isFinite(Date.parse(value));
}
var has = (object, key) => Object.prototype.hasOwnProperty.call(object, key);
var SHAPES = {
  root: { schema_version: (v) => v === 1, revision: (v) => int(v) && v >= 1, generated_at: timestamp, data_as_of: timestamp, currency: (v) => v === "BRL", minor_unit_exponent: (v) => v === 2, basis: (v) => v === "cash_v1", period: "period", accounts: ["account", 50], transactions: ["transaction", 5e3], positions: ["position", 200], positions_complete: bool, goals: ["goal", 20], coverage: "coverage" },
  period: { start: date, end: date },
  account: { id: str(/^acc_[0-9a-z]{2,32}$/), type: oneOf(ACCOUNT_TYPES), include_in_net_worth: bool, opening_date: date, opening_balance_minor: int, reconciled: bool },
  transaction: { id: str(/^tx_[0-9a-z]{8,32}$/), account_id: str(/^acc_[0-9a-z]{2,32}$/), date, kind: oneOf(KINDS), amount_minor: (v) => int(v) && v !== 0, "transfer_id?": str(/^trf_[0-9a-z]{8,32}$/) },
  position: { id: str(/^pos_[0-9a-z]{8,32}$/), class: oneOf(["fixed_income", "stock", "fund", "crypto", "other"]), value_minor: int, as_of: date, stale: bool },
  goal: { id: str(/^goal_[0-9a-z]{4,32}$/), metric: oneOf(["net_worth", "cash_balance", "monthly_result", "monthly_expenses_cap"]), target_minor: int },
  coverage: { complete: bool, sources: ["source", 100] },
  source: { account_id: str(/^acc_[0-9a-z]{2,32}$/), covered_through: date, status: oneOf(["reconciled", "unreconciled", "manual"]) }
};
function shapeErrors(value, shape, path, errors) {
  if (value === null || typeof value !== "object" || Array.isArray(value)) return errors.push(`${path}: not an object`);
  const spec = SHAPES[shape];
  for (const key of Object.keys(value)) {
    if (FORBIDDEN.has(key)) errors.push(`forbidden field ${key}`);
    else if (!has(spec, key) && !has(spec, `${key}?`)) errors.push(`${path}.${key}: not allowed`);
  }
  for (const [rawKey, check] of Object.entries(spec)) {
    const key = rawKey.replace(/\?$/, "");
    if (!has(value, key)) {
      if (!rawKey.endsWith("?")) errors.push(`${path}.${key}: missing`);
      continue;
    }
    const item = value[key];
    if (typeof check === "string") shapeErrors(item, check, `${path}.${key}`, errors);
    else if (Array.isArray(check)) {
      if (!Array.isArray(item) || item.length > check[1]) errors.push(`${path}.${key}: not a list of at most ${check[1]}`);
      else item.forEach((entry, i) => shapeErrors(entry, check[0], `${path}.${key}[${i}]`, errors));
    } else if (!check(item)) errors.push(`${path}.${key}: invalid`);
  }
}
function localDate(timestamp2) {
  return new Date(Date.parse(timestamp2) - 3 * 3600 * 1e3).toISOString().slice(0, 10);
}
function snapshotErrors(snap) {
  const errors = [];
  shapeErrors(snap, "root", "$", errors);
  if (errors.length) return errors;
  const accounts = new Map(snap.accounts.map((a) => [a.id, a]));
  if (accounts.size !== snap.accounts.length) errors.push("duplicate account id");
  const asOf = localDate(snap.data_as_of);
  if (Date.parse(snap.generated_at) < Date.parse(snap.data_as_of)) errors.push("generated_at before data_as_of");
  const ids = /* @__PURE__ */ new Set();
  const sums = /* @__PURE__ */ new Map();
  const legTypes = /* @__PURE__ */ new Map();
  for (const t of snap.transactions) {
    if (ids.has(t.id)) errors.push(`${t.id}: duplicate id`);
    ids.add(t.id);
    const account = accounts.get(t.account_id);
    if (!account) {
      errors.push(`${t.id}: unknown account`);
      continue;
    }
    if (t.date < account.opening_date) errors.push(`${t.id}: before opening_date`);
    if (t.date > asOf) errors.push(`${t.id}: after data_as_of`);
    const sign = t.kind === "card_payment" ? account.type === "credit_card" ? 1 : -1 : SIGN[t.kind];
    if (sign && t.amount_minor > 0 !== sign > 0) errors.push(`${t.id}: sign of ${t.kind}`);
    if (t.transfer_id !== void 0) {
      if (t.kind !== "transfer_internal" && t.kind !== "card_payment") errors.push(`${t.id}: transfer_id on ${t.kind}`);
      sums.set(t.transfer_id, (sums.get(t.transfer_id) ?? 0n) + BigInt(t.amount_minor));
      legTypes.set(t.transfer_id, [...legTypes.get(t.transfer_id) ?? [], account.type]);
    }
  }
  for (const [id, total] of sums) if (total !== 0n) errors.push(`${id}: legs sum ${total}`);
  if (snap.period.start > snap.period.end) errors.push("period start after end");
  if (snap.positions_complete && snap.positions.some((p) => p.stale)) errors.push("positions_complete with a stale position");
  const sources = /* @__PURE__ */ new Map();
  for (const s of snap.coverage.sources) {
    if (!accounts.has(s.account_id) || sources.has(s.account_id)) errors.push(`coverage source ${s.account_id}: unknown or repeated account`);
    if (s.covered_through > asOf) errors.push(`coverage source ${s.account_id}: source ahead of data_as_of`);
    sources.set(s.account_id, s);
  }
  if (snap.coverage.complete) {
    for (const a of snap.accounts) {
      const s = sources.get(a.id);
      if (!s) errors.push(`coverage complete without a source for ${a.id}`);
      else if (!a.reconciled || s.status === "unreconciled") errors.push("coverage complete with an unreconciled account");
      else if (s.covered_through < asOf) errors.push(`coverage complete with a source behind data_as_of (${a.id})`);
    }
    for (const t of snap.transactions) {
      if (t.kind === "card_payment" && accounts.get(t.account_id)?.type !== "credit_card" && !(legTypes.get(t.transfer_id) ?? []).includes("credit_card")) {
        errors.push(`${t.id}: coverage complete with a card payment whose card account is not in the snapshot`);
      }
    }
  }
  return errors;
}
function canonical(value) {
  if (Array.isArray(value)) return `[${value.map(canonical).join(",")}]`;
  if (value !== null && typeof value === "object") {
    return `{${Object.keys(value).sort().map((k) => `${JSON.stringify(k)}:${canonical(value[k])}`).join(",")}}`;
  }
  return JSON.stringify(value);
}

// lib/envelope.mjs
var MAX_CIPHERTEXT = 1024 * 1024;
var B64U = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
var Rejected = class extends Error {
};
function fromBase64Url(text) {
  if (typeof text !== "string" || !/^[A-Za-z0-9_-]*$/.test(text) || text.length % 4 === 1) throw new Rejected("bad_encoding");
  const out = new Uint8Array(Math.floor(text.length * 3 / 4));
  let bits = 0, value = 0, index = 0;
  for (const char of text) {
    value = value << 6 | B64U.indexOf(char);
    bits += 6;
    if (bits >= 8) {
      bits -= 8;
      out[index++] = value >> bits & 255;
    }
  }
  return out;
}
function toBase64Url(bytes) {
  let out = "", bits = 0, value = 0;
  for (const byte of bytes) {
    value = value << 8 | byte;
    bits += 8;
    while (bits >= 6) {
      bits -= 6;
      out += B64U[value >> bits & 63];
    }
  }
  return bits > 0 ? out + B64U[value << 6 - bits & 63] : out;
}
function asciiBytes(text) {
  const out = new Uint8Array(text.length);
  for (let i = 0; i < text.length; i++) {
    const code = text.charCodeAt(i);
    if (code > 126) throw new Rejected("bad_kid");
    out[i] = code;
  }
  return out;
}
function utf8Decode(bytes) {
  let out = "";
  for (let i = 0; i < bytes.length; ) {
    const b = bytes[i];
    const [size, min] = b < 128 ? [1, 0] : b >= 194 && b < 224 ? [2, 128] : b >= 224 && b < 240 ? [3, 2048] : b >= 240 && b < 245 ? [4, 65536] : [0, 0];
    if (size === 0 || i + size > bytes.length) throw new Rejected("bad_utf8");
    let code = size === 1 ? b : b & 255 >> size + 1;
    for (let k = 1; k < size; k++) {
      if ((bytes[i + k] & 192) !== 128) throw new Rejected("bad_utf8");
      code = code << 6 | bytes[i + k] & 63;
    }
    if (code < min || code > 1114111 || code >= 55296 && code <= 57343) throw new Rejected("bad_utf8");
    out += String.fromCodePoint(code);
    i += size;
  }
  return out;
}
function aad(kid, schemaVersion, revision) {
  return asciiBytes(`financeapp.sync-envelope|v1|A256GCM|${kid}|${schemaVersion}|${revision}`);
}
function openEnvelope(envelope, keyring) {
  if (envelope?.format !== "financeapp.sync-envelope" || envelope.envelope_version !== 1) throw new Rejected("unsupported_envelope");
  if (envelope.alg !== "A256GCM") throw new Rejected("unsupported_alg");
  if (envelope.schema_version !== 1) throw new Rejected("unsupported_schema");
  const revision = envelope.revision;
  if (!Number.isSafeInteger(revision) || revision < 1) throw new Rejected("bad_revision");
  const key = Object.prototype.hasOwnProperty.call(keyring, envelope.kid) ? keyring[envelope.kid] : void 0;
  if (!(key instanceof Uint8Array) || key.length !== 32) throw new Rejected("unknown_kid");
  const nonce = fromBase64Url(envelope.nonce);
  const ciphertext = fromBase64Url(envelope.ciphertext);
  const tag = fromBase64Url(envelope.tag);
  if (nonce.length !== 12) throw new Rejected("bad_nonce");
  if (tag.length !== 16) throw new Rejected("bad_tag");
  if (ciphertext.length > MAX_CIPHERTEXT) throw new Rejected("too_large");
  const sealed = new Uint8Array(ciphertext.length + 16);
  sealed.set(ciphertext);
  sealed.set(tag, ciphertext.length);
  let plaintext;
  try {
    plaintext = gcm(key, nonce, aad(envelope.kid, 1, revision)).decrypt(sealed);
  } catch {
    throw new Rejected("auth_failed");
  }
  const payload = JSON.parse(utf8Decode(plaintext));
  if (payload?.schema_version !== envelope.schema_version || payload.revision !== revision) throw new Rejected("header_payload_mismatch");
  if (snapshotErrors(payload).length) throw new Rejected("invalid_payload");
  return payload;
}

// lib/reader.mjs
var MAX_ENVELOPE_TEXT = Math.ceil(MAX_CIPHERTEXT * 4 / 3) + 4096;
var FIELDS = ["format", "envelope_version", "alg", "schema_version", "revision", "kid", "nonce", "ciphertext", "tag"];
var KID = /^[A-Za-z0-9._-]{1,64}$/;
function openEnvelope2(envelope, keyring) {
  if (!envelope || typeof envelope !== "object" || Array.isArray(envelope) || Object.keys(envelope).length !== FIELDS.length || !FIELDS.every((field) => Object.prototype.hasOwnProperty.call(envelope, field))) {
    throw new Rejected("invalid_envelope");
  }
  if (typeof envelope.kid !== "string" || !KID.test(envelope.kid)) throw new Rejected("bad_kid");
  if (typeof envelope.ciphertext === "string" && envelope.ciphertext.length > Math.ceil(MAX_CIPHERTEXT * 4 / 3)) throw new Rejected("too_large");
  return openEnvelope(envelope, keyring);
}
function parseDownload(value) {
  if (typeof value !== "string" && !(value instanceof Uint8Array)) throw new Rejected("invalid_download");
  if (value.length > MAX_ENVELOPE_TEXT) throw new Rejected("too_large");
  try {
    return JSON.parse(typeof value === "string" ? value : utf8Decode(value));
  } catch {
    throw new Rejected("invalid_envelope");
  }
}
function acceptUpdate(cache, envelope, keyring) {
  try {
    const payload = openEnvelope2(envelope, keyring);
    const body = canonical(payload);
    if (cache && payload.revision < cache.revision) return { cache, outcome: "rejected:rollback" };
    if (cache && payload.revision === cache.revision) {
      return { cache, outcome: body === cache.canonical ? "unchanged" : "rejected:same_revision_conflict" };
    }
    return { cache: { revision: payload.revision, canonical: body, payload }, outcome: "accepted" };
  } catch (error) {
    return { cache, outcome: "rejected:" + (error instanceof Rejected ? error.message : "invalid_envelope") };
  }
}

// lib/sync.mjs
function keyringFor(envelope, getKey) {
  const keyring = /* @__PURE__ */ Object.create(null);
  const kid = envelope?.kid;
  if (typeof kid === "string" && KID.test(kid)) {
    try {
      keyring[kid] = fromBase64Url(getKey(kid));
    } catch {
    }
  }
  return keyring;
}
function createCache(fs, getKey) {
  const file = (revision) => "snapshot-" + revision + ".enc";
  function revisions() {
    return fs.list().map((name) => /^snapshot-([1-9][0-9]*)\.enc$/.exec(name)).filter(Boolean).map((match) => Number(match[1])).filter(Number.isSafeInteger).sort((a, b) => b - a);
  }
  return {
    read() {
      const revision = revisions()[0];
      if (revision === void 0) return null;
      try {
        const envelope = parseDownload(fs.read(file(revision)));
        const payload = openEnvelope2(envelope, keyringFor(envelope, getKey));
        if (payload.revision !== revision) throw new Error("cache_revision");
        return { revision, canonical: canonical(payload), payload };
      } catch {
        return { revision, canonical: null, payload: null };
      }
    },
    write(revision, envelope) {
      const temp = fs.tempName();
      try {
        fs.write(temp, JSON.stringify(envelope));
        fs.move(temp, file(revision));
      } finally {
        try {
          fs.remove(temp);
        } catch {
        }
      }
      try {
        for (const older of revisions().filter((value) => value < revision)) fs.remove(file(older));
      } catch {
      }
    }
  };
}
async function refresh({ client, path, cache, getKey }) {
  let envelope;
  let outcome;
  try {
    const download = await client.fetch(path);
    try {
      envelope = parseDownload(download);
    } catch (error) {
      outcome = "rejected:" + error.message;
    }
  } catch {
    outcome = "download_failed";
  }
  let previous;
  try {
    previous = cache.read();
  } catch {
    return { snapshot: null, outcome: "cache_failed" };
  }
  if (outcome) return { snapshot: previous?.payload ?? null, outcome };
  const update = acceptUpdate(previous, envelope, keyringFor(envelope, getKey));
  if (update.outcome === "accepted") {
    try {
      cache.write(update.cache.revision, envelope);
    } catch {
      return { snapshot: previous?.payload ?? null, outcome: "cache_failed" };
    }
  }
  return { snapshot: update.cache?.payload ?? null, outcome: update.outcome };
}
function githubClient({ repo, getToken, request }) {
  return {
    async fetch(path) {
      const token = getToken();
      if (!token || typeof repo !== "string" || !/^[\w.-]+\/[\w.-]+$/.test(repo) || typeof path !== "string") {
        throw new Error("configuration");
      }
      if (repo.split("/").some((part) => part === "." || part === "..")) throw new Error("configuration");
      const segments = path.split("/");
      if (segments.some((part) => !part || part === "." || part === "..")) throw new Error("configuration");
      const url = "https://api.github.com/repos/" + repo + "/contents/" + segments.map(encodeURIComponent).join("/");
      const response = await request(url, {
        Accept: "application/vnd.github.raw+json",
        Authorization: "Bearer " + token,
        "X-GitHub-Api-Version": "2022-11-28",
        "Cache-Control": "no-cache"
      });
      if (response.status !== 200) throw new Error("http_status");
      if (response.body.length > MAX_ENVELOPE_TEXT) throw new Error("too_large");
      return response.body;
    }
  };
}

// lib/view.mjs
var theme = {
  background: "#101116",
  ink: "#F4EFE7",
  muted: "#B1ABB8",
  pink: "#F34E9C",
  green: "#78D9B1",
  amber: "#E8D48C"
};
var sum = (values) => values.reduce((total, value) => total + BigInt(value), 0n);
function exact(value) {
  return value >= -9007199254740991n && value <= 9007199254740991n ? Number(value) : value;
}
function calculateKpis(snapshot) {
  const balances = new Map(snapshot.accounts.map((a) => [a.id, BigInt(a.opening_balance_minor)]));
  let income = 0n;
  let expenses = 0n;
  for (const transaction of snapshot.transactions) {
    const amount = BigInt(transaction.amount_minor);
    balances.set(transaction.account_id, balances.get(transaction.account_id) + amount);
    if (transaction.date < snapshot.period.start || transaction.date > snapshot.period.end) continue;
    if (transaction.kind === "income" || transaction.kind === "investment_income") income += amount;
    if (transaction.kind === "expense" || transaction.kind === "refund") expenses -= amount;
  }
  const cash = sum(snapshot.accounts.filter((a) => a.include_in_net_worth).map((a) => balances.get(a.id)));
  const kpis = {
    balances_minor: Object.fromEntries([...balances].map(([id, amount]) => [id, exact(amount)])),
    cash_balance_minor: exact(cash),
    income_minor: exact(income),
    expenses_minor: exact(expenses),
    result_minor: exact(income - expenses),
    net_worth_minor: snapshot.positions_complete ? exact(cash + sum(snapshot.positions.map((p) => p.value_minor))) : null,
    coverage_complete: snapshot.coverage.complete
  };
  return kpis;
}
function calculateGoals(snapshot, kpis = calculateKpis(snapshot)) {
  const values = {
    net_worth: kpis.net_worth_minor,
    cash_balance: kpis.cash_balance_minor,
    monthly_result: kpis.result_minor,
    monthly_expenses_cap: kpis.expenses_minor
  };
  return snapshot.goals.map(({ id, metric, target_minor }) => {
    const current = values[metric];
    const remaining = current === null ? null : exact(BigInt(target_minor) - BigInt(current));
    return { id, metric, target_minor, current_minor: current, remaining_minor: remaining };
  });
}
function money(minor) {
  if (minor === null) return "Indispon\xEDvel";
  const value = BigInt(minor);
  const magnitude = value < 0n ? -value : value;
  const whole = String(magnitude / 100n).replace(/\B(?=(\d{3})+(?!\d))/g, ".");
  return (value < 0n ? "\u2212" : "") + "R$ " + whole + "," + String(magnitude % 100n).padStart(2, "0");
}
function stamp(timestamp2) {
  const [date2, time] = new Date(Date.parse(timestamp2) - 108e5).toISOString().split("T");
  return date2.slice(8) + "/" + date2.slice(5, 7) + "/" + date2.slice(0, 4) + " " + time.slice(0, 5);
}
var GOALS = {
  net_worth: "Patrim\xF4nio",
  cash_balance: "Saldo consolidado",
  monthly_result: "Resultado",
  monthly_expenses_cap: "Limite de sa\xEDdas"
};
function buildView({ snapshot, outcome, family = "small", hide = false }) {
  const stale = outcome !== "accepted" && outcome !== "unchanged";
  const view = { family, title: "FinanceApp", metrics: [], stamps: [], alerts: [], goals: [] };
  if (!snapshot) {
    view.alerts.push("Sem dados dispon\xEDveis");
    if (stale) view.alerts.push("Falha na atualiza\xE7\xE3o");
    return view;
  }
  const show = (value) => hide ? "\u2022\u2022\u2022\u2022" : money(value);
  const kpis = calculateKpis(snapshot);
  const accounts = snapshot.accounts.filter((a) => a.type !== "credit_card" && a.include_in_net_worth);
  const balance = accounts.length ? sum(accounts.map((a) => kpis.balances_minor[a.id])) : null;
  if (!accounts.length && !snapshot.transactions.length) view.alerts.push("Sem movimenta\xE7\xF5es");
  view.metrics.push({ label: "Saldo de contas", value: show(balance), tone: "ink" });
  if (family !== "small") {
    view.metrics.push(
      { label: "Entradas", value: show(kpis.income_minor), tone: "green" },
      { label: "Sa\xEDdas", value: show(kpis.expenses_minor), tone: "pink" },
      { label: "Resultado", value: show(kpis.result_minor), tone: "ink" }
    );
  }
  if (family === "large") {
    view.metrics.push({ label: "Patrim\xF4nio", value: show(kpis.net_worth_minor), tone: "ink" });
    view.goals = calculateGoals(snapshot, kpis).slice(0, 1).map((goal) => ({
      label: "Meta \xB7 " + GOALS[goal.metric],
      value: show(goal.current_minor) + " / " + show(goal.target_minor)
    }));
  }
  if (stale) view.alerts.push("Desatualizado");
  if (!kpis.coverage_complete) view.alerts.push("Cobertura parcial");
  view.stamps = ["Dados " + stamp(snapshot.data_as_of), "Gerado " + stamp(snapshot.generated_at)];
  return view;
}
/*! Bundled license information:

@noble/ciphers/utils.js:
  (*! noble-ciphers - MIT License (c) 2023 Paul Miller (paulmillr.com) *)
*/
