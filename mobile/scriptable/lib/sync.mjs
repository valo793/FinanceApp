import { acceptUpdate, parseDownload, openEnvelope, canonical, KID, MAX_ENVELOPE_TEXT } from './reader.mjs';
import { fromBase64Url } from './envelope.mjs';

function keyringFor(envelope, getKey) {
  const keyring = Object.create(null);
  const kid = envelope?.kid;
  if (typeof kid === 'string' && KID.test(kid)) {
    try {
      keyring[kid] = fromBase64Url(getKey(kid));
    } catch {
      // A missing or malformed Keychain entry is treated as an unknown key.
    }
  }
  return keyring;
}

// FS paths are relative to a dedicated local cache directory. move publishes to a new
// filename in the same directory. Readers ignore temp files and choose the highest revision.
export function createCache(fs, getKey) {
  const file = (revision) => 'snapshot-' + revision + '.enc';
  function revisions() {
    return fs.list().map((name) => /^snapshot-([1-9][0-9]*)\.enc$/.exec(name))
      .filter(Boolean).map((match) => Number(match[1])).filter(Number.isSafeInteger)
      .sort((a, b) => b - a);
  }
  return {
    read() {
      const revision = revisions()[0];
      if (revision === undefined) return null;
      try {
        const envelope = parseDownload(fs.read(file(revision)));
        const payload = openEnvelope(envelope, keyringFor(envelope, getKey));
        if (payload.revision !== revision) throw new Error('cache_revision');
        return { revision, canonical: canonical(payload), payload };
      } catch {
        // Keep the revision floor even if the previously validated envelope cannot open.
        return { revision, canonical: null, payload: null };
      }
    },
    write(revision, envelope) {
      const temp = fs.tempName();
      try {
        fs.write(temp, JSON.stringify(envelope));
        fs.move(temp, file(revision));
      } finally {
        try { fs.remove(temp); } catch { /* A temp file is never a committed revision. */ }
      }
      try {
        for (const older of revisions().filter((value) => value < revision)) fs.remove(file(older));
      } catch {
        // Retention is best effort after the atomic promotion point.
      }
    },
  };
}

export async function refresh({ client, path, cache, getKey }) {
  let envelope;
  let outcome;
  try {
    const download = await client.fetch(path);
    try {
      envelope = parseDownload(download);
    } catch (error) {
      outcome = 'rejected:' + error.message;
    }
  } catch {
    outcome = 'download_failed';
  }

  // Read after the async operation. There is no await between comparison and promotion.
  let previous;
  try {
    previous = cache.read();
  } catch {
    return { snapshot: null, outcome: 'cache_failed' };
  }
  if (outcome) return { snapshot: previous?.payload ?? null, outcome };
  const update = acceptUpdate(previous, envelope, keyringFor(envelope, getKey));
  if (update.outcome === 'accepted') {
    try {
      cache.write(update.cache.revision, envelope);
    } catch {
      return { snapshot: previous?.payload ?? null, outcome: 'cache_failed' };
    }
  }
  return { snapshot: update.cache?.payload ?? null, outcome: update.outcome };
}

export function githubClient({ repo, getToken, request }) {
  return {
    async fetch(path) {
      const token = getToken();
      if (!token || typeof repo !== 'string' || !/^[\w.-]+\/[\w.-]+$/.test(repo) || typeof path !== 'string') {
        throw new Error('configuration');
      }
      if (repo.split('/').some((part) => part === '.' || part === '..')) throw new Error('configuration');
      const segments = path.split('/');
      if (segments.some((part) => !part || part === '.' || part === '..')) throw new Error('configuration');
      const url = 'https://api.github.com/repos/' + repo + '/contents/' + segments.map(encodeURIComponent).join('/');
      const response = await request(url, {
        Accept: 'application/vnd.github.raw+json',
        Authorization: 'Bearer ' + token,
        'X-GitHub-Api-Version': '2022-11-28',
        'Cache-Control': 'no-cache',
      });
      if (response.status !== 200) throw new Error('http_status');
      if (response.body.length > MAX_ENVELOPE_TEXT) throw new Error('too_large');
      return response.body;
    },
  };
}
