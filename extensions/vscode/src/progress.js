const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { randomUUID } = require('node:crypto');

const statuses = new Set(['Running', 'Succeeded', 'Failed', 'Canceled', 'Skipped']);

// The runner writes one JSON record per transition. Read complete lines only,
// including a final drain for targets that finish between two notifications.
function trackRun(vscode, name, notify) {
  const file = path.join(os.tmpdir(), `marmotte-${randomUUID()}.jsonl`);
  fs.writeFileSync(file, '', { flag: 'wx', mode: 0o600 });
  const results = new Map();
  const durations = new Map();
  let startedAt;
  let offset = 0;
  let closed = false;
  let subscriptions = [];
  function publish(active, outcome) {
    notify({
      name, active, outcome, startedAt,
      results: Object.fromEntries(results),
      durations: Object.fromEntries(durations),
    });
  }
  function read() {
    let text;
    try {
      text = fs.readFileSync(file, 'utf8');
    } catch { return; }
    const end = text.lastIndexOf('\n') + 1;
    if (end <= offset) return;
    for (const line of text.slice(offset, end).trimEnd().split('\n')) {
      try {
        const event = JSON.parse(line);
        if (typeof event.name !== 'string' || !statuses.has(event.status)) continue;
        results.set(event.name, event.status);
        startedAt = event.status === 'Running' ? Date.now() : undefined;
        if (Number.isFinite(event.durationMs) && event.durationMs >= 0)
          durations.set(event.name, event.durationMs);
      } catch { /* Ignore incomplete or unsupported records. */ }
    }
    offset = end;
  }
  function finish(code) {
    if (closed) return;
    closed = true;
    fs.unwatchFile(file);
    for (const subscription of subscriptions) subscription.dispose();
    read();
    fs.rm(file, { force: true }, () => {});
    const outcome = code === undefined || [...results.values()].includes('Canceled')
      ? 'Canceled' : code === 0 ? 'Succeeded' : 'Failed';
    for (const [target, status] of results) {
      if (status === 'Running') results.set(target, outcome === 'Succeeded' ? 'Unknown' : outcome);
    }
    publish(false, outcome);
  }
  fs.watchFile(file, { interval: 150, persistent: false }, () => {
    if (closed) return;
    read();
    publish(true);
  });
  publish(true);
  return {
    env: { MARMOTTE_TARGET_PROGRESS: file },
    attach(execution) {
      if (closed) return;
      subscriptions = [
        vscode.tasks.onDidEndTaskProcess(event => {
          if (event.execution === execution) finish(event.exitCode);
        }),
        vscode.tasks.onDidEndTask(event => {
          if (event.execution === execution) finish();
        }),
      ];
    },
    finish,
  };
}

module.exports = { trackRun };
