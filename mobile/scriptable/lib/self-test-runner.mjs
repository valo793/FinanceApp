export function memoryFiles(files = new Map()) {
  let next = 0;
  return {
    list: () => [...files.keys()],
    read: (name) => files.get(name),
    write: (name, value) => files.set(name, value),
    move(from, to) {
      if (!files.has(from) || files.has(to)) throw new Error('move_failed');
      files.set(to, files.get(from));
      files.delete(from);
    },
    remove: (name) => files.delete(name),
    tempName: () => 'pending-' + next++ + '.tmp',
  };
}

export function vectorKeyring(sync, vectors) {
  return Object.fromEntries(Object.entries(vectors.keyring).map(([kid, value]) => [kid, sync.fromBase64Url(value)]));
}

export function vectorOutcome(sync, vector, keyring) {
  try {
    sync.openEnvelope(vector.envelope, keyring);
    return 'ok';
  } catch (error) {
    return error.message;
  }
}

export async function runSequence(sync, vectors, sequence) {
  const envelopes = new Map(vectors.cases.map((vector) => [vector.id, vector.envelope]));
  const fs = memoryFiles();
  const getKey = (kid) => vectors.keyring[kid];
  const outcomes = [];
  let finalRevision;
  for (const step of sequence.steps) {
    const cache = sync.createCache(fs, getKey);
    const client = { fetch: async (id) => JSON.stringify(envelopes.get(id)) };
    const result = await sync.refresh({ cache, client, path: step, getKey });
    outcomes.push(result.outcome);
    finalRevision = result.snapshot?.revision;
  }
  return { outcomes, finalRevision };
}
