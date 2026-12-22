import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';

const read = (file) => readFileSync(new URL(file, import.meta.url), 'utf8');
const vectors = JSON.parse(read('../../../docs/finance-sync/contracts/crypto/vectors.v1.json'));
const envelope = vectors.cases[0].envelope;
const bundle = read('../FinanceSyncModule.js');

function runtime(globals, keychain = new Map()) {
  const context = vm.createContext({
    ...globals, module: { exports: {} },
    Keychain: {
      contains: (key) => keychain.has(key),
      get: (key) => keychain.get(key),
      set: (key, value) => keychain.set(key, value),
    },
  });
  vm.runInContext(bundle, context);
  context.importModule = () => context.module.exports;
  return (file) => vm.runInContext('(async () => {\n' + read(file) + '\n})()', context);
}

test('Scriptable widget entry refreshes manually, hides values and shows cache when offline', async () => {
  const files = new Map();
  const rendered = [];
  let complete = 0;
  let requests = 0;
  let widget;
  let offline = false;
  let previews = 0;
  const root = '/local/FinanceSync';
  const fm = {
    libraryDirectory: () => '/local',
    joinPath: (parent, name) => parent + '/' + name,
    fileExists: (file) => files.has(file),
    createDirectory: () => files.set(root, null),
    listContents: () => [...files.keys()].filter((key) => key.startsWith(root + '/'))
      .map((key) => key.slice(root.length + 1)),
    readString: (file) => files.get(file),
    writeString: (file, value) => files.set(file, value),
    move(from, to) {
      files.set(to, files.get(from));
      files.delete(from);
    },
    remove: (file) => files.delete(file),
  };
  class Stack {
    setPadding() {}
    addSpacer() {}
    layoutHorizontally() {}
    layoutVertically() {}
    addStack() { return new Stack(); }
    addText(value) {
      rendered.push(value);
      return {};
    }
    async presentLarge() { previews++; }
  }
  const config = { runsInWidget: true, widgetFamily: 'large' };
  const args = { widgetParameter: 'hide' };
  const run = runtime({
    ListWidget: Stack, Color: class {},
    config, args,
    Font: { semiboldSystemFont: () => null, systemFont: () => null },
    FileManager: { local: () => fm, iCloud: () => assert.fail('Unexpected iCloud cache') },
    UUID: { string: () => 'test-id' },
    Request: class {
      constructor(url) { assert.equal(url, 'https://api.github.com/repos/example/private/contents/latest.enc'); }
      async loadString() {
        requests++;
        assert.equal(this.headers.Authorization, 'Bearer PLACEHOLDER_TOKEN');
        assert.equal(this.onRedirect(), null);
        if (offline) throw new Error('offline');
        this.response = { statusCode: 200 };
        return JSON.stringify(envelope);
      }
    },
    URLScheme: { forRunningScript: () => 'scriptable:///run?scriptName=FinanceSync' },
    Script: { setWidget: (value) => { widget = value; }, complete: () => { complete++; } },
  }, new Map([
    ['finance-sync.repo', 'example/private'],
    ['finance-sync.path', 'latest.enc'],
    ['finance-sync.token', 'PLACEHOLDER_TOKEN'],
    ['finance-sync.key.' + envelope.kid, vectors.keyring[envelope.kid]],
  ]));

  await run('../FinanceSync.js');
  assert.match(widget.url, /parameter=large%2Chide$/);
  assert.ok(rendered.includes('••••'));
  assert.ok(rendered.every((line) => !line.includes('R$')));
  assert.equal(files.get(root + '/snapshot-142.enc'), JSON.stringify(envelope));

  offline = true;
  config.runsInWidget = false;
  delete config.widgetFamily;
  delete args.widgetParameter;
  args.queryParameters = { parameter: 'large' };
  await run('../FinanceSync.js');
  assert.equal(requests, 2);
  assert.equal(previews, 1);
  assert.equal(complete, 2);
  assert.ok(rendered.includes('Desatualizado'));
  assert.ok(rendered.includes('R$ 5.118,30'));
});

test('Scriptable setup adds a rotated key without exposing or replacing other entries', async () => {
  const messages = [];
  const rotated = vectors.cases[1].envelope.kid;
  const keychain = new Map([
    ['finance-sync.token', 'PLACEHOLDER_TOKEN'], ['finance-sync.repo', 'example/private'],
    ['finance-sync.path', 'latest.enc'], ['finance-sync.key.' + envelope.kid, vectors.keyring[envelope.kid]],
  ]);
  const secure = [];
  const run = runtime({
    Alert: class {
      addTextField() {}
      addSecureTextField(label) { secure.push(label); }
      addAction() {}
      addCancelAction() {}
      async presentAlert() { messages.push(this.title); return 0; }
      textFieldValue(index) { return [rotated, vectors.keyring[rotated], '', '', ''][index]; }
    },
    console: { log: () => assert.fail('Setup logged output') },
    Script: { complete() {} },
  }, keychain);
  await run('../FinanceSync-Setup.js');
  assert.deepEqual(messages, ['Finance Sync', 'Configuração salva']);
  assert.deepEqual(secure, ['Chave base64url', 'Token do GitHub']);
  assert.equal(keychain.get('finance-sync.key.' + rotated), vectors.keyring[rotated]);
  assert.equal(keychain.get('finance-sync.key.' + envelope.kid), vectors.keyring[envelope.kid]);
  assert.equal(keychain.get('finance-sync.token'), 'PLACEHOLDER_TOKEN');
});
