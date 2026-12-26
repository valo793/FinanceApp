// One-off on-device setup. Secret fields are entered in the dialog and written to Keychain.
const { fromBase64Url, toBase64Url } = importModule('FinanceSyncModule');

async function setup() {
  const prompt = new Alert();
  prompt.title = 'Finance Sync';
  prompt.message = 'Informe o kid e a chave. Na rotação, deixe os demais campos vazios para mantê-los.';
  prompt.addTextField('kid', '');
  prompt.addSecureTextField('Chave base64url', '');
  prompt.addSecureTextField('Token do GitHub', '');
  prompt.addTextField('owner/repo', '');
  prompt.addTextField('Caminho, ex. latest.enc', '');
  prompt.addAction('Salvar');
  prompt.addCancelAction('Cancelar');
  if (await prompt.presentAlert() === -1) return;

  const [kid, key, token, repo, path] = [0, 1, 2, 3, 4].map((i) => prompt.textFieldValue(i).trim());
  let validKey = false;
  try {
    const bytes = fromBase64Url(key);
    validKey = bytes.length === 32 && toBase64Url(bytes) === key;
  } catch { /* Show a generic validation message below. */ }
  const result = new Alert();
  if (!/^[A-Za-z0-9._-]{1,64}$/.test(kid) || !validKey ||
      (repo && !/^[\w.-]+\/[\w.-]+$/.test(repo)) ||
      (path && path.split('/').some((part) => !part || part === '.' || part === '..')) ||
      [['token', token], ['repo', repo], ['path', path]].some(([name, value]) =>
        !value && !Keychain.contains('finance-sync.' + name))) {
    result.title = 'Configuração inválida';
    result.message = 'Confira os campos e o formato da chave. No primeiro uso, preencha todos os campos.';
  } else {
    try {
      Keychain.set('finance-sync.key.' + kid, key);
      for (const [name, value] of [['token', token], ['repo', repo], ['path', path]]) {
        if (value) Keychain.set('finance-sync.' + name, value);
      }
      result.title = 'Configuração salva';
    } catch {
      result.title = 'Falha ao salvar';
      result.message = 'Execute a configuração novamente.';
    }
  }
  result.addAction('OK');
  await result.presentAlert();
}

await setup();
Script.complete();
