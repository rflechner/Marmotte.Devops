const { trackRun } = require('./progress');
const path = require('node:path');
const { randomBytes } = require('node:crypto');

// Expand each target once. Later edges link back to its card, including cycles.
function buildForest(tiles) {
  const indices = new Map(tiles.map((tile, index) => [tile.name, index]));
  const dependencies = new Set(tiles.flatMap(tile => tile.dependencies));
  const expanded = new Set();
  function branch(name) {
    const index = indices.get(name);
    if (expanded.has(name)) return { index, reference: true };
    expanded.add(name);
    return { index, children: tiles[index].dependencies.map(branch) };
  }
  const roots = tiles.filter(tile => !dependencies.has(tile.name)).map(tile => branch(tile.name));
  // A cycle can leave a disconnected component without a root.
  for (const { name } of tiles) if (!expanded.has(name)) roots.push(branch(name));
  return roots;
}

function buildPlan({ runnable, graph, diagnostics }, selected, noDeps = false) {
  const root = runnable.find(target => target.name.value === selected);
  const ordered = new Set();
  const visited = new Set();
  function visit(target) {
    if (visited.has(target)) return;
    visited.add(target);
    if (!noDeps) {
      for (const edge of graph.get(target)) visit(edge.target);
    }
    ordered.add(target);
  }
  if (root) visit(root);
  const tiles = runnable.map(target => ({
    name: target.name.value,
    dependencies: graph.get(target).map(edge => edge.target.name.value),
  }));
  return {
    selected: root?.name.value,
    names: runnable.map(target => target.name.value),
    issues: diagnostics.length,
    tiles,
    forest: buildForest(tiles),
    order: Array.from(ordered, target => target.name.value),
    noDeps,
  };
}

function createPlanView(vscode, context, analyze, runTarget) {
  let panel, uri, model, progress, tracker;
  const snapshot = () => ({ ...model, progress });

  function beginProgress(webview, document, name, noDeps) {
    if (tracker || panel?.webview !== webview) return;
    model = buildPlan(analyze(document), name, noDeps);
    progress = undefined;
    webview.postMessage(snapshot());
    tracker = trackRun(vscode, name, state => {
      progress = state;
      if (!state.active) tracker = undefined;
      if (panel?.webview === webview) webview.postMessage({ type: 'progress', progress });
    });
    return tracker;
  }

  function update(document) {
    if (!panel || document.uri.toString() !== uri.toString()) return;
    model = buildPlan(analyze(document), model.selected, model.noDeps);
    panel.webview.postMessage(snapshot());
  }

  function show(document, name) {
    if (panel && uri.toString() !== document.uri.toString()) panel.dispose();
    uri = document.uri;
    model = buildPlan(analyze(document), name);
    const title = `Marmotte · ${path.basename(uri.fsPath)}`;
    if (panel) {
      panel.title = title;
      panel.reveal();
      panel.webview.postMessage(snapshot());
      return;
    }
    const media = vscode.Uri.joinPath(context.extensionUri, 'media');
    panel = vscode.window.createWebviewPanel('marmotteTargets.plan', title, vscode.ViewColumn.Active,
      { enableScripts: true, localResourceRoots: [media] });
    const { webview } = panel;
    panel.onDidDispose(() => {
      panel = undefined;
      tracker?.finish();
      progress = undefined;
    });
    webview.onDidReceiveMessage(async message => {
      if (panel?.webview !== webview) return;
      if (message?.type === 'ready') return webview.postMessage(snapshot());
      if (message?.type === 'run' && typeof message.noDeps === 'boolean'
          && model.tiles.some(tile => tile.name === message.name)) {
        return runTarget(uri, message.name, message.noDeps, document => beginProgress(webview, document, message.name, message.noDeps));
      }
      if (message?.type === 'select' && (message.name === '' || model.names.includes(message.name))) {
        const requested = uri;
        const current = await vscode.workspace.openTextDocument(requested);
        if (uri === requested && panel?.webview === webview) {
          model = buildPlan(analyze(current), message.name);
          webview.postMessage(snapshot());
        }
      }
    });
    webview.html = planHtml(file => webview.asWebviewUri(vscode.Uri.joinPath(media, file)), webview.cspSource);
  }

  context.subscriptions.push({ dispose: () => panel?.dispose() });
  return { show, update };
}

function planHtml(asset, source) {
  const nonce = randomBytes(16).toString('hex');
  return `<!doctype html>
<html lang="en">
<head>
  <meta charset="UTF-8">
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src ${source}; style-src ${source}; script-src 'nonce-${nonce}'">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <link rel="stylesheet" href="${asset('plan.css')}">
  <title>Marmotte Targets</title>
</head>
<body>
  <header><img src="${asset('mascot.png')}" alt=""><strong>Marmotte<span>.Devops</span></strong></header>
  <main>
    <section>
      <div><p>Build targets</p><h1>Execution plan</h1></div>
      <label>Target<select aria-label="Target"></select></label>
    </section>
    <div class="toolbar">
      <div id="summary" role="status"></div>
      <div class="controls">
        <div class="switch" role="group" aria-label="Layout">
          <button id="tree" aria-pressed="true">Tree</button>
          <button id="grid" aria-pressed="false">Grid</button>
        </div>
        <div class="switch">
          <button id="depth" aria-pressed="true" title="Toggle tile depth">3D</button>
        </div>
        <div class="switch zoom" role="group" aria-label="Plan zoom">
          <button id="zoom-out" aria-label="Zoom out" title="Zoom out">−</button>
          <button id="zoom-reset" title="Reset zoom to 100%">100%</button>
          <button id="zoom-in" aria-label="Zoom in" title="Zoom in">+</button>
        </div>
      </div>
    </div>
    <div id="issues" hidden>Check Problems for dependency errors. The preview may be incomplete.</div>
    <div id="run-status" role="status" hidden></div>
    <template id="hiker"><img src="${asset('hiker.gif')}" alt="" width="90" height="48"></template>
    <div class="viewport"><ol></ol></div>
    <footer>Preview from C# declarations. Dynamic dependencies and runtime conditions are evaluated by Marmotte when you run a target.</footer>
  </main>
  <script nonce="${nonce}" src="${asset('plan.js')}"></script>
</body>
</html>`;
}

module.exports = { createPlanView, buildPlan, planHtml };
