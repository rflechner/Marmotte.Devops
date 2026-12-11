import { workflows as english } from './en.js';
import { workflows as french } from './fr.js';
import { makeOrbit } from './orbit.js';
import { ui } from './ui.js';

const PLAYBACK_INTERVAL_MS = 2320;
const language = document.documentElement.lang === 'fr' ? 'fr' : 'en';
const workflows = language === 'fr' ? french : english;
const strings = ui[language];
const byId = id => document.getElementById(id);
const demo = byId('feedback-demo');
const modeButtons = [...demo.querySelectorAll('button[data-mode]')];
const steps = byId('steps');
const terminal = byId('terminal-output');
const next = byId('next'), play = byId('play'), scenePlay = byId('scene-play');
const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
const exitRoute = byId('scene-exit');
const exitNodes = [...exitRoute.querySelectorAll('.exit-node')];
const exitLinks = [...exitRoute.querySelectorAll('.exit-link')];
const graph = makeOrbit(byId('orbit'), byId('scene-body'), byId('scene-labels'), demo.querySelector('.scene-center'), byId('scene-hint'), exitNodes, reducedMotion);
const stageOrder = ['ready', 'push', 'ci'];
let mode = 'local', index = 0, timer = null, stepButtons = [];
let sceneVisible = false, controlsVisible = false, autoPending = true;

function setText(id, value) { byId(id).textContent = value; }

function showSteps() {
  steps.dataset.mode = mode;
  const elements = workflows[mode].steps.map((step, i) => {
    const li = document.createElement('li');
    const button = document.createElement('button');
    const n = document.createElement('span');
    button.type = 'button';
    button.className = 'step';
    if (step.exit) button.dataset.phase = 'exit';
    n.textContent = String(i + 1).padStart(2, '0');
    n.setAttribute('aria-hidden', 'true');
    button.append(n, document.createTextNode(step.short));
    button.setAttribute('aria-label', strings.step(i, step.short));
    button.addEventListener('click', () => { stop(); index = i; render(); });
    li.append(button);
    return li;
  });
  steps.replaceChildren(...elements);
  stepButtons = elements.map(el => el.firstElementChild);
}

function render() {
  const workflow = workflows[mode], step = workflow.steps[index];
  byId('scene').dataset.mode = mode;
  modeButtons.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.mode === mode)));
  const exitIndex = stageOrder.indexOf(step.exit);
  const localTag = step.exit === 'ci' ? strings.validated
    : step.exit === 'push' ? strings.firstPush
    : step.exit === 'ready' ? strings.passing
    : `${strings.tour.toUpperCase()} ${step.lap} / 3`;
  setText('diagram-tag', mode === 'local' ? localTag : workflow.tag);
  setText('diagram-core', workflow.core);
  setText('scene-summary', (step.exit && strings[step.exit]) ?? (step.lap && step.tone === 'error'
    ? strings.failure(step.lap) : workflow.summary));
  exitNodes.forEach((node, i) => {
    node.classList.toggle('active', i === exitIndex);
    node.classList.toggle('complete', i < exitIndex);
  });
  exitLinks.forEach((link, i) => link.classList.toggle('complete', i < exitIndex));
  graph.update(mode, workflow.nodes, step.station, exitIndex);

  stepButtons.forEach((button, i) => {
    if (i === index) button.setAttribute('aria-current', 'step');
    else button.removeAttribute('aria-current');
  });
  setText('step-kicker', step.lap ? `${strings.tour} ${step.lap} / 3 · ${step.location}`
    : mode === 'local' ? `${strings.after} · ${step.location}`
    : `${String(index + 1).padStart(2, '0')} / ${String(workflow.steps.length).padStart(2, '0')} · ${step.location}`);
  setText('step-title', step.title);
  setText('step-description', step.text);
  setText('terminal-title', step.filename);
  setText('terminal-badge', step.location.toUpperCase());
  setText('terminal-status', step.status);
  setText('terminal-place', step.place);
  byId('terminal-status').dataset.status = step.tone;

  const code = document.createElement('code');
  step.lines.forEach(([tone, line], i) => {
    if (i > 0) code.append(document.createTextNode('\n'));
    const span = document.createElement('span');
    if (tone) span.className = 'term-' + tone;
    span.textContent = line;
    code.append(span);
  });
  terminal.replaceChildren(code);
  terminal.scrollTop = terminal.scrollLeft = 0;
  next.textContent = index === workflow.steps.length - 1 ? strings.replay : strings.next;
  renderPlayback();
}

function stop() {
  autoPending = false;
  if (timer !== null) clearInterval(timer);
  timer = null;
  renderPlayback();
}

function renderPlayback() {
  const running = timer !== null;
  const ended = index === workflows[mode].steps.length - 1;
  play.textContent = running ? strings.pause : strings.play;
  scenePlay.textContent = running ? strings.pause : ended ? strings.replayCycle : strings.animate;
  for (const button of [play, scenePlay]) button.setAttribute('aria-pressed', String(running));
  for (const id of ['scene-summary', 'feedback-reading']) byId(id).setAttribute('aria-live', running ? 'off' : 'polite');
}

function start() {
  if (timer !== null) return;
  autoPending = false;
  const last = workflows[mode].steps.length - 1;
  if (index >= last) { index = 0; render(); }
  timer = setInterval(() => {
    if (document.hidden || !(sceneVisible || controlsVisible)) return;
    index++;
    render();
    if (index === last) stop();
  }, PLAYBACK_INTERVAL_MS);
  renderPlayback();
}

function togglePlayback() {
  if (timer === null) start();
  else stop();
}

modeButtons.forEach(button => button.addEventListener('click', () => {
  const newMode = button.dataset.mode;
  if (mode === newMode) return;
  stop();
  mode = newMode;
  index = 0;
  showSteps();
  render();
  if (!reducedMotion.matches) start();
}));
next.addEventListener('click', () => {
  stop();
  index = (index + 1) % workflows[mode].steps.length;
  render();
});
byId('reset').addEventListener('click', () => { stop(); index = 0; render(); });
play.addEventListener('click', togglePlayback);
scenePlay.addEventListener('click', togglePlayback);
reducedMotion.addEventListener('change', event => { if (event.matches) stop(); });
showSteps();
render();

demo.hidden = false;
byId('feedback-fallback').hidden = true;
const observer = new IntersectionObserver(entries => {
  for (const entry of entries) {
    if (entry.target.id === 'scene') sceneVisible = entry.isIntersecting;
    if (entry.target.id === 'feedback-controls') controlsVisible = entry.isIntersecting;
  }
  if ((sceneVisible || controlsVisible) && autoPending && !reducedMotion.matches) start();
}, { threshold: .12 });
observer.observe(byId('scene'));
observer.observe(byId('feedback-controls'));
