const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { randomUUID } = require('node:crypto');

const statuses = new Set(['Running', 'Succeeded', 'Failed', 'Canceled', 'Skipped']);

/**
 * Bridge one VS Code task to the plan. The runner appends a JSON line on
 * each transition. A unique file isolates this run from other workspaces.
 * The caller passes env to dotnet and attaches the resulting task execution.
 */
function trackRun(vscode, name, notify) {
  const file = path.join(os.tmpdir(), `marmotte-${randomUUID()}.jsonl`);
  fs.writeFileSync(file, '', { flag: 'wx', mode: 0o600 });

  const runId = randomUUID();
  let task;
  let stopping = false;

  const results = new Map();
  const durations = new Map();
  let startedAt;
  let offset = 0;
  let closed = false;
  let subscriptions = [];

  function publish(active, outcome) {
    notify({
      name,
      runId,
      stopping: active && stopping,
      active,
      outcome,
      startedAt,
      results: Object.fromEntries(results),
      durations: Object.fromEntries(durations),
    });
  }

  function record(event) {
    if (typeof event.name !== 'string' || !statuses.has(event.status)) return;

    // Targets run sequentially. The live clock is an estimate until the
    // runner reports its own elapsed time for the completed step.
    results.set(event.name, event.status);
    startedAt = event.status === 'Running' ? Date.now() : undefined;

    if (Number.isFinite(event.durationMs) && event.durationMs >= 0) {
      durations.set(event.name, event.durationMs);
    }
  }

  function readCompleteLines() {
    let text;
    try {
      text = fs.readFileSync(file, 'utf8');
    } catch {
      return;
    }

    // Leave the last line for the next poll if the runner is still writing it.
    const end = text.lastIndexOf('\n') + 1;
    if (end <= offset) return;

    for (const line of text.slice(offset, end).trimEnd().split('\n')) {
      try {
        record(JSON.parse(line));
      } catch {
        // A malformed line must not prevent later steps from appearing.
      }
    }

    offset = end;
  }

  // Both task events and panel disposal can finish the same tracker.
  function finish(code) {
    if (closed) return;
    closed = true;
    fs.unwatchFile(file);
    for (const subscription of subscriptions) subscription.dispose();

    // Fast targets can start and finish between two file notifications.
    readCompleteLines();
    fs.rm(file, { force: true }, () => {});

    const canceled = stopping || code === undefined || [...results.values()].includes('Canceled');
    const outcome = canceled ? 'Canceled' : code === 0 ? 'Succeeded' : 'Failed';

    // Preserve completed steps when the process exits without a final event.
    for (const [target, status] of results) {
      if (status === 'Running') results.set(target, outcome === 'Succeeded' ? 'Unknown' : outcome);
    }

    publish(false, outcome);
  }

  fs.watchFile(file, { interval: 150, persistent: false }, () => {
    if (closed) return;
    readCompleteLines();
    publish(true);
  });

  publish(true);

  return {
    env: { MARMOTTE_TARGET_PROGRESS: file },

    attach(execution) {
      if (closed) return;
      task = execution;
      subscriptions = [
        vscode.tasks.onDidEndTaskProcess(event => {
          if (event.execution === execution) finish(event.exitCode);
        }),
        vscode.tasks.onDidEndTask(event => {
          if (event.execution === execution) finish();
        }),
      ];
      if (stopping) task.terminate();
    },

    // All dependencies share one task. A delayed click must never stop a later run.
    stop(requestedId) {
      if (closed || stopping || requestedId !== runId) return;

      stopping = true;
      publish(true);
      // The panel can request cancellation before executeTask resolves.
      task?.terminate();
    },

    finish,
  };
}

module.exports = { trackRun };
