const host = window.marmottePlanHost ?? acquireVsCodeApi();
const selector = document.querySelector('select');
const list = document.querySelector('ol');
const select = name => host.postMessage({ type: 'select', name });
selector.onchange = () => select(selector.value);

// Names come from workspace files. Always render them as plain text.
function element(tag, text, className) {
  const node = document.createElement(tag);
  node.textContent = text;
  if (className) node.className = className;
  return node;
}

function tile({ name, dependencies }, step, selected) {
  const item = element('article', '', selected === name ? 'selected' : '');
  item.dataset.name = name;
  if (selected && !step) {
    item.classList.add('outside');
    item.setAttribute('aria-label', `${name} (outside this plan)`);
  }

  const top = element('div', '', 'top');
  if (step) top.append(element('span', String(step).padStart(2, '0'), 'number'));

  const focus = element('button', name, 'name');
  focus.title = `Show plan for ${name}`;
  focus.onclick = () => select(name);
  top.append(focus);

  item.append(top, dependencyLinks(dependencies), element('div', '', 'result'), runActions(name));
  return item;
}

function dependencyLinks(dependencies) {
  const links = element('div', dependencies.length ? 'Depends on' : 'No dependencies', 'links');

  for (const dependency of dependencies) {
    const link = element('button', dependency);
    link.title = `Show plan for ${dependency}`;
    link.onclick = () => select(dependency);
    links.append(link);
  }

  return links;
}

function runActions(name) {
  const actions = element('div', '', 'actions');

  for (const noDeps of [false, true]) {
    const button = element('button', noDeps ? 'Run only' : 'Run', noDeps ? 'solo' : 'run');
    button.title = noDeps ? `Run ${name} --no-deps` : `Run ${name} with dependencies`;
    button.setAttribute('aria-label', button.title);
    const message = { type: 'run', name, noDeps };
    if (model.script) message.script = model.script;
    button.onclick = () => host.postMessage(message);
    actions.append(button);
  }

  const stop = element('button', 'Stop', 'stop');
  stop.title = 'Stop the entire run, including all remaining targets';
  stop.hidden = true;
  actions.append(stop);
  return actions;
}

const labels = {
  Running: 'Running',
  Succeeded: '✓ Succeeded',
  Failed: '✗ Failed',
  Skipped: '– Skipped',
  Canceled: 'Canceled',
  Unknown: 'Result unavailable',
};

function formatDuration(ms) {
  if (ms < 1000) return `${Math.round(ms)} ms`;
  if (ms < 60000) return `${(ms / 1000).toFixed(1)} s`;

  const total = Math.floor(ms / 1000);
  const hours = Math.floor(total / 3600);
  return `${hours ? hours + ' h ' : ''}${Math.floor(total / 60) % 60} min ${total % 60} s`;
}

// Update existing cards in place so task events preserve focus and scroll position.
let timer;

function updateProgress(progress) {
  clearInterval(timer);

  const banner = document.querySelector('#run-status');
  banner.hidden = !progress;
  if (!progress) return;

  const cards = Array.from(list.querySelectorAll('article'));
  const current = Object.keys(progress.results).find(key => progress.results[key] === 'Running');
  // During startup, or for dynamic dependencies without a tile, keep Stop on the requested target.
  const stopTarget = cards.some(card => card.dataset.name === current) ? current : progress.name;
  banner.textContent = progressSummary(progress, current);

  for (const card of cards) {
    updateActions(card, progress, stopTarget);
    updateCard(card, progress);
  }
}

function progressSummary({ active, stopping, name, results, outcome }, current) {
  if (stopping) return `Stopping task for ${name}…`;
  if (active) {
    return current ? `Running ${current}` : `Task in progress · ${name}`;
  }

  const summary = `Task for ${name} · ${labels[outcome]}`;
  if (Object.keys(results).length) return summary;

  // Older runners report only the exit code through the IDE.
  return summary + ' · No step details received. Check the task terminal.';
}

function updateActions(card, { active, stopping, runId }, stopTarget) {
  const showStop = active && card.dataset.name === stopTarget;
  for (const button of card.querySelectorAll('.run, .solo')) {
    button.disabled = active;
    button.hidden = showStop;
  }

  const stop = card.querySelector('.stop');
  stop.hidden = !showStop;
  stop.disabled = stopping;
  stop.textContent = stopping ? 'Stopping…' : 'Stop';
  stop.onclick = showStop ? () => host.postMessage({ type: 'stop', runId }) : null;
}

function updateCard(card, { results, startedAt, durations }) {
  const target = card.dataset.name;
  const status = Object.hasOwn(results, target) ? results[target] : undefined;

  if (card.dataset.status === status && status !== 'Running') return;

  card.dataset.status = status || '';
  const result = card.querySelector('.result');
  result.textContent = labels[status] || '';

  if (status === 'Running') {
    showRunningTarget(result, startedAt);
  } else if (Object.hasOwn(durations, target)) {
    result.append(element('span', formatDuration(durations[target]), 'duration'));
  }
}

// Reuse the host timestamp when rebuilding the view during a run.
function showRunningTarget(result, startedAt) {
  const clock = element('span', '', 'duration');
  result.prepend(document.querySelector('#hiker').content.cloneNode(true));
  result.append(clock);

  function tick() {
    clock.textContent = formatDuration(Math.max(0, Date.now() - startedAt));
  }

  tick();
  timer = setInterval(tick, 100);
}

// Only view preferences are persisted. The host sends a fresh plan on ready.
let model;
const saved = host.getState() ?? {};
let tree = saved.tree ?? true;
// Older Rider sessions saved 100 even when the user never touched the zoom.
let fixedZoom = saved.fixedZoom ?? (saved.zoom != null && saved.zoom !== 100);
let zoom = saved.zoom ?? 100;
let depth = saved.depth ?? true;

const viewport = list.parentElement;
const smaller = document.querySelector('#zoom-out');
const larger = document.querySelector('#zoom-in');
const reset = document.querySelector('#zoom-reset');
const depthButton = document.querySelector('#depth');

function applyLayout() {
  if (host.compactPanel && !fixedZoom) zoom = window.innerWidth <= 900 ? 80 : 100;
  list.style.zoom = String(zoom / 100);
  const breakpoint = host.compactPanel ? 650 * zoom / 100 : 650;
  viewport.classList.toggle('stacked', window.innerWidth <= breakpoint);
  smaller.disabled = zoom <= 50;
  larger.disabled = zoom >= 180;
  reset.textContent = `${zoom}%`;
}

function applyView() {
  applyLayout();
  viewport.classList.toggle('depth', depth);
  depthButton.setAttribute('aria-pressed', String(depth));
  host.setState(host.compactPanel ? { tree, zoom, depth, fixedZoom } : { tree, zoom, depth });
}

function setZoom(value) {
  fixedZoom = true;
  zoom = Math.max(50, Math.min(180, value));
  applyView();
  centerSelection();
}

window.addEventListener('resize', () => {
  if (!model) return;
  applyLayout();
  if (host.compactPanel) centerSelection();
});

smaller.onclick = () => setZoom(zoom - 10);
larger.onclick = () => setZoom(zoom + 10);
reset.onclick = () => setZoom(100);
depthButton.onclick = () => {
  depth = !depth;
  applyView();
};

const treeButton = document.querySelector('#tree');
const gridButton = document.querySelector('#grid');
treeButton.onclick = () => render(true);
gridButton.onclick = () => render(false);

function render(asTree) {
  tree = asTree;
  treeButton.setAttribute('aria-pressed', String(tree));
  gridButton.setAttribute('aria-pressed', String(!tree));
  if (!model) return;

  const { tiles, forest, selected, order } = model;
  const steps = new Map(order.map((name, i) => [name, i + 1]));
  const cards = tiles.map(target => tile(target, steps.get(target.name), selected));

  // A repeated dependency links to its first card. Appending the same DOM
  // node twice would move it away from its original parent.
  function branch({ index, children, reference }) {
    const node = element('li', '');
    if (reference) {
      const link = element('button', `↗ ${tiles[index].name}`, 'reference');
      if (selected && !steps.has(tiles[index].name)) link.classList.add('outside');
      link.title = 'Jump to the existing tile';
      link.onclick = () => cards[index].querySelector('.name').focus();
      node.append(link);
    } else {
      node.append(cards[index]);
      if (children?.length) {
        const group = element('ol', '');
        group.append(...children.map(branch));
        node.append(group);
      }
    }
    return node;
  }

  const roots = tree ? forest : tiles.map((_, index) => ({ index }));
  document.querySelector('#summary').textContent = planSummary(model);
  list.className = tree ? 'tree' : 'grid';
  list.replaceChildren(...roots.map(branch));

  updateProgress(model.progress);
  applyView();
  centerSelection();
}

function planSummary({ tiles, selected, order, noDeps }) {
  const count = tiles.length;
  if (!count) return 'No runnable targets found in this script.';

  if (!selected) {
    return `${count} target${count === 1 ? '' : 's'} · Select a target to highlight its plan.`;
  }

  const hint = noDeps ? 'Run only skips dependencies.' : 'Numbers show execution order.';
  return `${order.length} of ${count} targets in this plan · ${hint}`;
}

function centerSelection() {
  const focus = list.querySelector('.selected');
  if (focus && tree) {
    const bounds = viewport.getBoundingClientRect();
    const card = focus.getBoundingClientRect();
    viewport.scrollLeft += card.left - bounds.left + (card.width - bounds.width) / 2;
  } else viewport.scrollLeft = 0;
}

const main = document.querySelector('main');
const empty = element('div', 'No Marmotte build found. Open a script that calls RunTarget or add a build.cs with a RunTarget call to this project.');
empty.hidden = true;
empty.setAttribute('role', 'status');
main.before(empty);

window.addEventListener('message', ({ data }) => {
  if (data.type === 'noBuild') {
    model = undefined;
    clearInterval(timer);
    list.replaceChildren();
    main.hidden = true;
    empty.hidden = false;
    return;
  }
  if (data.type === 'progress') {
    if (model) model.progress = data.progress;
    updateProgress(data.progress);
    return;
  }

  main.hidden = false;
  empty.hidden = true;
  if (data.script) document.querySelector('section p').textContent = data.script;
  model = data;
  const { names, selected, issues } = data;
  selector.replaceChildren(
    new Option('All targets', ''),
    ...names.map(name => new Option(name, name)),
  );
  selector.value = selected || '';
  document.querySelector('h1').textContent = selected ? 'Execution plan' : 'All targets';
  document.querySelector('#issues').hidden = !issues;
  render(tree);
});

host.postMessage({ type: 'ready' });
