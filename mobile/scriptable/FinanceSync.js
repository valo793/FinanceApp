// Variables used here are provided by Scriptable.
const sync = importModule('FinanceSyncModule');

function entry(name) {
  const key = 'finance-sync.' + name;
  return Keychain.contains(key) ? Keychain.get(key) : undefined;
}

function localFiles() {
  const fm = FileManager.local();
  const root = fm.joinPath(fm.libraryDirectory(), 'FinanceSync');
  if (!fm.fileExists(root)) fm.createDirectory(root, true);
  const local = (name) => fm.joinPath(root, name);
  return {
    list: () => fm.listContents(root),
    read: (name) => fm.readString(local(name)),
    write: (name, value) => fm.writeString(local(name), value),
    move(from, to) {
      if (fm.fileExists(local(to))) throw new Error('revision_exists');
      fm.move(local(from), local(to));
    },
    remove: (name) => { if (fm.fileExists(local(name))) fm.remove(local(name)); },
    tempName: () => 'pending-' + UUID.string() + '.tmp',
  };
}

async function request(url, headers) {
  const req = new Request(url);
  req.headers = headers;
  req.timeoutInterval = 15;
  req.onRedirect = () => null;
  const body = await req.loadString();
  return { status: req.response.statusCode, body };
}

function render(view) {
  const widget = new ListWidget();
  widget.backgroundColor = new Color(sync.theme.background);
  widget.setPadding(12, 12, 12, 12);

  function line(parent, value, size, tone = 'ink', bold = false) {
    const text = parent.addText(value);
    text.font = bold ? Font.semiboldSystemFont(size) : Font.systemFont(size);
    text.textColor = new Color(sync.theme[tone]);
    text.lineLimit = 1;
    text.minimumScaleFactor = 0.65;
  }

  line(widget, view.title, 13, 'pink', true);
  widget.addSpacer(5);
  const columns = view.family === 'small' ? 1 : 2;
  for (let offset = 0; offset < view.metrics.length; offset += columns) {
    const row = widget.addStack();
    row.layoutHorizontally();
    for (const metric of view.metrics.slice(offset, offset + columns)) {
      const cell = row.addStack();
      cell.layoutVertically();
      line(cell, metric.label, 10, 'muted');
      line(cell, metric.value, columns === 1 ? 22 : 16, metric.tone, true);
      row.addSpacer();
    }
    widget.addSpacer(3);
  }
  for (const goal of view.goals) {
    line(widget, goal.label, 11, 'muted');
    line(widget, goal.value, 14, 'ink', true);
  }
  widget.addSpacer();
  for (const alert of view.alerts) line(widget, alert, 10, 'amber', true);
  for (const stamp of view.stamps) line(widget, stamp, 9, 'muted');
  return widget;
}

async function main() {
  const parameter = String(args.widgetParameter ?? args.queryParameters?.parameter ?? '').trim();
  const options = parameter.toLowerCase().split(/[\s,]+/);
  const hide = options.includes('hide');
  const family = config.widgetFamily ?? options.find((option) => ['small', 'medium', 'large'].includes(option)) ?? 'medium';
  let result;
  try {
    const getKey = (kid) => entry('key.' + kid);
    const cache = sync.createCache(localFiles(), getKey);
    const client = {
      fetch() {
        const github = sync.githubClient({ repo: entry('repo'), getToken: () => entry('token'), request });
        return github.fetch(entry('path'));
      },
    };
    result = await sync.refresh({ client, cache, getKey });
  } catch {
    result = { snapshot: null, outcome: 'cache_failed' };
  }

  const widget = render(sync.buildView({ ...result, family, hide }));
  const url = URLScheme.forRunningScript();
  widget.url = url + (url.includes('?') ? '&' : '?') + 'parameter=' +
    encodeURIComponent(family + (hide ? ',hide' : ''));
  widget.refreshAfterDate = new Date(Date.now() + 30 * 60 * 1000);
  if (config.runsInWidget) Script.setWidget(widget);
  else if (family === 'small') await widget.presentSmall();
  else if (family === 'large') await widget.presentLarge();
  else await widget.presentMedium();
  Script.complete();
}

await main();
