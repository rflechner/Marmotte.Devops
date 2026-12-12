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
  item.append(top, links, actions);
  return item;
}

let model;
let tree = true;
const treeButton = document.querySelector('#tree');
const gridButton = document.querySelector('#grid');
treeButton.onclick = () => render(true);
gridButton.onclick = () => render(false);

function render(asTree) {
  tree = asTree;
  treeButton.setAttribute('aria-pressed', String(tree));
  gridButton.setAttribute('aria-pressed', String(!tree));
  if (!model) return;
  const { tiles, forest, selected } = model;
  const cards = tiles.map((target, i) => tile(target, selected && i + 1, selected));
  function branch({ index, children, reference }) {
    const node = element('li', '');
    if (reference) {
      const link = element('button', `↗ ${tiles[index].name}`, 'reference');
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
  const hint = tree ? (selected ? 'Numbers show execution order.' : 'Dependencies appear below each target.')
    : (selected ? 'Execution order.' : 'Declaration order.');
  document.querySelector('#summary').textContent = count
    ? `${count} target${count === 1 ? '' : 's'} · ${hint} Run only skips dependencies.`
    : 'No runnable targets found in this script.';
  list.className = tree ? 'tree' : 'grid';
  list.replaceChildren(...(tree ? forest : tiles.map((_, index) => ({ index }))).map(branch));
  const viewport = list.parentElement;
  viewport.scrollLeft = selected && tree ? (viewport.scrollWidth - viewport.clientWidth) / 2 : 0;
}

window.addEventListener('message', ({ data }) => {
  model = data;
  const { names, selected, issues } = data;
  selector.replaceChildren(new Option('All targets', ''), ...names.map(name => new Option(name, name)));
  selector.value = selected || '';
  document.querySelector('h1').textContent = selected ? 'Execution plan' : 'All targets';
  document.querySelector('#issues').hidden = !issues;
  render(tree);
});
vscode.postMessage({ type: 'ready' });
