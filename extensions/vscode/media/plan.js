const vscode = acquireVsCodeApi();
const selector = document.querySelector('select');
const list = document.querySelector('ol');
const select = name => vscode.postMessage({ type: 'select', name });
selector.onchange = () => select(selector.value);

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
  const links = element('div', dependencies.length ? 'Depends on' : 'No dependencies', 'links');
  for (const dependency of dependencies) {
    const link = element('button', dependency);
    link.title = `Show plan for ${dependency}`;
    link.onclick = () => select(dependency);
    links.append(link);
  }
  const actions = element('div', '', 'actions');
  for (const noDeps of [false, true]) {
    const button = element('button', noDeps ? 'Run only' : 'Run', noDeps ? 'solo' : 'run');
    button.title = noDeps ? `Run ${name} --no-deps` : `Run ${name} with dependencies`;
    button.setAttribute('aria-label', button.title);
    button.onclick = () => vscode.postMessage({ type: 'run', name, noDeps });
    actions.append(button);
  }
  item.append(top, links, element('div', '', 'result'), actions);
  return item;
}

const labels = {
  Running: 'Running', Succeeded: '✓ Succeeded', Failed: '✗ Failed',
  Skipped: '– Skipped', Canceled: 'Canceled', Unknown: 'Result unavailable',
};

function formatDuration(ms) {
  if (ms < 1000) return `${Math.round(ms)} ms`;
  if (ms < 60000) return `${(ms / 1000).toFixed(1)} s`;
  const total = Math.floor(ms / 1000);
  const hours = Math.floor(total / 3600);
  return `${hours ? hours + ' h ' : ''}${Math.floor(total / 60) % 60} min ${total % 60} s`;
}

let timer;
function updateProgress(progress) {
  clearInterval(timer);
  const banner = document.querySelector('#run-status');
  banner.hidden = !progress;
  if (!progress) return;
  const { active, name, results, outcome } = progress;
  const current = Object.keys(results).find(key => results[key] === 'Running');
  banner.textContent = active ? (current ? `Running ${current}` : `Task in progress · ${name}`)
    : `Task for ${name} · ${labels[outcome]}`;
  if (!active && !Object.keys(results).length) banner.textContent += ' · No step details received. Check the task terminal.';
  for (const card of list.querySelectorAll('article')) {
    const target = card.dataset.name;
    const status = Object.hasOwn(results, target) ? results[target] : undefined;
    for (const button of card.querySelectorAll('.actions button')) button.disabled = active;
    if (card.dataset.status === status && status !== 'Running') continue;
    card.dataset.status = status || '';
    const result = card.querySelector('.result');
    result.textContent = labels[status] || '';
    if (status === 'Running') {
      result.prepend(document.querySelector('#hiker').content.cloneNode(true));
      const clock = element('span', '', 'duration');
      result.append(clock);
      const tick = () => {
        clock.textContent = formatDuration(Math.max(0, Date.now() - progress.startedAt));
      };
      tick();
      timer = setInterval(tick, 100);
    } else if (Object.hasOwn(progress.durations, target)) {
      result.append(element('span', formatDuration(progress.durations[target]), 'duration'));
    }
  }
}

let model;
const saved = vscode.getState() ?? {};
let tree = saved.tree ?? true;
let zoom = saved.zoom ?? 100;
let depth = saved.depth ?? true;
const viewport = list.parentElement;
const smaller = document.querySelector('#zoom-out');
const larger = document.querySelector('#zoom-in');
const reset = document.querySelector('#zoom-reset');
const depthButton = document.querySelector('#depth');

function applyView() {
  list.style.zoom = String(zoom / 100);
  smaller.disabled = zoom <= 50;
  larger.disabled = zoom >= 180;
  reset.textContent = `${zoom}%`;
  viewport.classList.toggle('depth', depth);
  depthButton.setAttribute('aria-pressed', String(depth));
  vscode.setState({ tree, zoom, depth });
}

function setZoom(value) {
  zoom = Math.max(50, Math.min(180, value));
  applyView();
  centerSelection();
}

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
  const count = tiles.length;
  const hint = model.noDeps ? 'Run only skips dependencies.' : 'Numbers show execution order.';
  document.querySelector('#summary').textContent = selected
    ? `${order.length} of ${count} targets in this plan · ${hint}`
    : count ? `${count} target${count === 1 ? '' : 's'} · Select a target to highlight its plan.`
      : 'No runnable targets found in this script.';
  list.className = tree ? 'tree' : 'grid';
  list.replaceChildren(...(tree ? forest : tiles.map((_, index) => ({ index }))).map(branch));
  updateProgress(model.progress);
  applyView();
  centerSelection();
}

function centerSelection() {
  const focus = list.querySelector('.selected');
  if (focus && tree) {
    const bounds = viewport.getBoundingClientRect();
    const card = focus.getBoundingClientRect();
    viewport.scrollLeft += card.left - bounds.left + (card.width - bounds.width) / 2;
  } else viewport.scrollLeft = 0;
}

window.addEventListener('message', ({ data }) => {
  if (data.type === 'progress') {
    if (model) model.progress = data.progress;
    updateProgress(data.progress);
    return;
  }
  model = data;
  const { names, selected, issues } = data;
  selector.replaceChildren(new Option('All targets', ''), ...names.map(name => new Option(name, name)));
  selector.value = selected || '';
  document.querySelector('h1').textContent = selected ? 'Execution plan' : 'All targets';
  document.querySelector('#issues').hidden = !issues;
  render(tree);
});
vscode.postMessage({ type: 'ready' });
