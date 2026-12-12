const fs = require('node:fs');
const path = require('node:path');
const { randomBytes } = require('node:crypto');
const { trackRun } = require('./progress');

const planTemplate = fs.readFileSync(path.join(__dirname, '../media/plan.html'), 'utf8');

/**
 * @typedef {{name: string, dependencies: string[]}} Tile
 * @typedef {{index: number, children: Branch[]} | {index: number, reference: true}} Branch
 */

/**
 * Expand each target once. Later edges link back to its card, including cycles.
 * @param {Tile[]} tiles Cards in script order.
 * @returns {Branch[]} Each index points into the same tiles array.
 */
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

// Mark a node before descending to break cycles, then append it after its
// dependencies. A shared dependency receives a single step number.
function executionOrder(root, graph, noDeps) {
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
  return Array.from(ordered, target => target.name.value);
}

/**
 * Keep the full forest in declaration order. The selected plan only affects
 * highlighting and step numbers, so changing focus keeps the layout stable.
 */
function buildPlan({ runnable, graph, diagnostics }, selected, noDeps = false) {
  const root = runnable.find(target => target.name.value === selected);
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
    order: executionOrder(root, graph, noDeps),
    noDeps,
  };
}

/**
 * Manage one plan panel at a time. The extension host owns the document and
 * the task. The webview identifies targets by name and can stop only the current run.
 */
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

  async function handleMessage(webview, message) {
    if (panel?.webview !== webview) return;

    // A hidden webview can be recreated while the task continues in VS Code.
    if (message?.type === 'ready') return webview.postMessage(snapshot());

    if (message?.type === 'stop') return tracker?.stop(message.runId);

    if (message?.type === 'run') {
      const { name, noDeps } = message;
      if (typeof noDeps !== 'boolean' || !model.tiles.some(tile => tile.name === name)) return;

      return runTarget(uri, name, noDeps, document =>
        beginProgress(webview, document, name, noDeps),
      );
    }

    if (message?.type !== 'select') return;
    if (message.name !== '' && !model.names.includes(message.name)) return;

    // The panel may have switched scripts while VS Code opened the document.
    const requested = uri;
    const current = await vscode.workspace.openTextDocument(requested);
    if (uri !== requested || panel?.webview !== webview) return;

    model = buildPlan(analyze(current), message.name);
    webview.postMessage(snapshot());
  }

  function show(document, name) {
    if (panel && uri.toString() !== document.uri.toString()) panel.dispose();
    uri = document.uri;
    model = buildPlan(analyze(document), name);
    const title = `Marmotte.Devops · ${path.basename(uri.fsPath)}`;

    if (panel) {
      panel.title = title;
      panel.reveal();
      panel.webview.postMessage(snapshot());
      return;
    }

    const media = vscode.Uri.joinPath(context.extensionUri, 'media');
    panel = vscode.window.createWebviewPanel(
      'marmotteTargets.plan',
      title,
      vscode.ViewColumn.Active,
      { enableScripts: true, localResourceRoots: [media] },
    );
    const { webview } = panel;

    panel.onDidDispose(() => {
      panel = undefined;
      tracker?.finish();
      progress = undefined;
    });

    webview.onDidReceiveMessage(message => handleMessage(webview, message));
    webview.html = planHtml(
      file => webview.asWebviewUri(vscode.Uri.joinPath(media, file)),
      webview.cspSource,
    );
  }

  context.subscriptions.push({ dispose: () => panel?.dispose() });
  return { show, update };
}

function planHtml(asset, source) {
  const nonce = randomBytes(16).toString('hex');
  const values = {
    assetSource: source,
    nonce,
    stylesheet: `<link rel="stylesheet" href="${asset('plan.css')}">`,
    script: `<script nonce="${nonce}" src="${asset('plan.js')}"></script>`,
    mascot: asset('mascot.png'),
    hiker: asset('hiker.gif'),
  };
  return planTemplate.replace(/\{\{(\w+)\}\}/gu, (_, key) => values[key]);
}

module.exports = { createPlanView, buildPlan, planHtml };
