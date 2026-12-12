const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const { after, before, test } = require('node:test');
const { createAnalyzer } = require('../src/targets');
const { registerFeatures } = require('../src/extension');

let analyzer;
before(async () => {
  analyzer = await createAnalyzer();
});
after(() => analyzer?.dispose());

function setup({ trusted = true, save = true } = {}) {
  const source =
    'using static Marmotte.Devops.Build.Targets;\nTarget("Clean", Work);\nTarget("Build & Test", ["clean", "Missing"]);';
  const uri = { scheme: 'file', fsPath: path.resolve('test workspace', 'build.cs') };
  const document = {
    uri,
    version: 1,
    isDirty: true,
    getText: () => source,
    positionAt: offset => offset,
    offsetAt: position => position,
    async save() {
      this.isDirty = !save;
      return save;
    },
  };
  const folder = { name: 'test workspace' };
  const warnings = [];
  const executions = [];
  const diagnostics = new Map();
  const hooks = {};
  const listen = key => callback => {
    hooks[key] = callback;
  };
  const vscode = {
    Uri: { joinPath: (...parts) => parts.join('/') },
    ViewColumn: { Active: 1 },
    EventEmitter: class {
      fire() {}
    },
    Range: class {
      constructor(start, end) {
        Object.assign(this, { start, end });
      }
    },
    CodeLens: class {
      constructor(range, command) {
        Object.assign(this, { range, command });
      }
    },
    Diagnostic: class {
      constructor(range, message, severity) {
        Object.assign(this, { range, message, severity });
      }
    },
    DiagnosticSeverity: { Error: 0 },
    ProcessExecution: class {
      constructor(executable, args, options) {
        Object.assign(this, { executable, args, options });
      }
    },
    Task: class {
      constructor(definition, scope, name, source, execution) {
        Object.assign(this, { definition, scope, name, source, execution });
      }
    },
    commands: {
      registerCommand: (id, fn) => {
        hooks[id.split('.').at(-1)] = fn;
      },
    },
    tasks: {
      executeTask(task) {
        executions.push(task);
        hooks.execution = {
          task,
          terminations: 0,
          terminate() {
            this.terminations++;
          },
        };
        return hooks.execution;
      },
      onDidEndTaskProcess(fn) {
        hooks.end = fn;
        return { dispose() {} };
      },
      onDidEndTask(fn) {
        hooks.stop = fn;
        return { dispose() {} };
      },
    },
    window: {
      createWebviewPanel: () => ({
        onDidDispose() {},
        webview: {
          asWebviewUri: file => file,
          onDidReceiveMessage: fn => {
            hooks.receive = fn;
          },
          postMessage(model) {
            if (model.type === 'progress') hooks.progress = model.progress;
            else hooks.model = model;
          },
        },
      }),
      showWarningMessage: message => warnings.push(message),
      showErrorMessage: message => assert.fail(message),
    },
    languages: {
      createDiagnosticCollection: () => diagnostics,
      match: (_selector, doc) => Number(doc === document),
      registerCodeLensProvider: (_selector, provider) => {
        hooks.lenses = provider;
      },
      registerDefinitionProvider: (_selector, provider) => {
        hooks.definition = provider;
      },
    },
    workspace: {
      isTrusted: trusted,
      textDocuments: [document],
      getWorkspaceFolder: target => (target === uri ? folder : undefined),
      openTextDocument: async () => document,
      onDidOpenTextDocument: listen('open'),
      onDidChangeTextDocument: listen('change'),
      onDidCloseTextDocument: listen('close'),
      onDidGrantWorkspaceTrust: listen('trust'),
      onDidChangeWorkspaceFolders: listen('folders'),
    },
  };
  registerFeatures(vscode, { subscriptions: [] }, analyzer);
  return { hooks, document, uri, folder, warnings, executions, diagnostics, source };
}

test('publishes the three editor features and executes only after an explicit Run', async () => {
  const { hooks, document, uri, folder, executions, diagnostics, source } = setup();
  const lenses = hooks.lenses.provideCodeLenses(document);
  assert.deepEqual(
    lenses.map(lens => lens.command.title),
    [
      '$(play) Run Clean',
      '$(play) Run Clean --no-deps',
      '$(list-ordered) Show plan',
      '$(play) Run Build & Test',
      '$(play) Run Build & Test --no-deps',
      '$(list-ordered) Show plan',
    ],
  );
  const [link] = hooks.definition.provideDefinition(document, source.indexOf('"clean"') + 1);
  assert.equal(link.targetUri, uri);
  assert.equal(
    source.slice(link.targetSelectionRange.start, link.targetSelectionRange.end),
    '"Clean"',
  );
  assert.equal(diagnostics.get(uri)[0].code, 'unknown-dependency');
  assert.equal(executions.length, 0);

  await hooks.run(...lenses[3].command.arguments);
  assert.equal(document.isDirty, false);
  assert.equal(executions.length, 1);
  assert.equal(executions[0].scope, folder);
  assert.equal(executions[0].execution.executable, 'dotnet');
  assert.deepEqual(executions[0].execution.args, [
    'run',
    '--file',
    uri.fsPath,
    '--',
    '--target',
    'Build & Test',
  ]);
  assert.equal(executions[0].execution.options.cwd, path.dirname(uri.fsPath));
  hooks.close(document);
  assert.equal(diagnostics.has(uri), false);
});

test('runs the selected target alone from the --no-deps lens', async () => {
  const { hooks, document, uri, executions } = setup();
  const lenses = hooks.lenses.provideCodeLenses(document);
  assert.deepEqual(lenses[4].range, lenses[3].range);
  await hooks.run(...lenses[4].command.arguments);
  assert.equal(document.isDirty, false);
  assert.equal(executions.length, 1);
  assert.equal(executions[0].name, 'Build & Test --no-deps');
  assert.equal(executions[0].definition.noDeps, true);
  assert.deepEqual(executions[0].execution.args, [
    'run',
    '--file',
    uri.fsPath,
    '--',
    '--target',
    'Build & Test',
    '--no-deps',
  ]);
});

test('preserves analysis in Restricted Mode and refuses to execute a target there', async () => {
  const { hooks, document, uri, warnings, executions, diagnostics } = setup({ trusted: false });
  assert.deepEqual(hooks.lenses.provideCodeLenses(document), []);
  assert.equal(diagnostics.get(uri).length, 1);
  await hooks.run(uri, 'Clean');
  assert.equal(executions.length, 0);
  assert.match(warnings[0], /Trust this workspace/);
});

test('does not execute after a failed save or when a lens no longer matches the script', async () => {
  const failed = setup({ save: false });
  await failed.hooks.run(failed.uri, 'Clean');
  assert.equal(failed.executions.length, 0);
  assert.match(failed.warnings[0], /Save this script/);

  const outdated = setup();
  await outdated.hooks.run(outdated.uri, 'Removed');
  assert.equal(outdated.executions.length, 0);
  assert.match(outdated.warnings[0], /has changed/);
});

test('previews dependencies, switches plans and runs only displayed targets', async () => {
  const { hooks, document, executions } = setup();
  const { command } = hooks.lenses.provideCodeLenses(document)[5];
  assert.equal(command.command, 'marmotteTargets.plan');
  await hooks.plan(...command.arguments);
  await hooks.receive({ type: 'ready' });
  assert.deepEqual(hooks.model.tiles, [
    { name: 'Clean', dependencies: [] },
    { name: 'Build & Test', dependencies: ['Clean'] },
  ]);
  assert.equal(hooks.model.issues, 1);
  assert.equal(document.isDirty, true);
  await hooks.receive({ type: 'select', name: 'Clean' });
  assert.equal(hooks.model.tiles.length, 2);
  assert.deepEqual(hooks.model.order, ['Clean']);
  await hooks.receive({ type: 'run', name: 'Missing', noDeps: false });
  assert.equal(executions.length, 0);

  for (const noDeps of [false, true]) {
    await hooks.receive({ type: 'run', name: 'Build & Test', noDeps });
    assert.deepEqual(hooks.model.order, noDeps ? ['Build & Test'] : ['Clean', 'Build & Test']);
    hooks.end({ execution: hooks.execution, exitCode: 0 });
  }
  assert.equal(executions.length, 2);
  assert.equal(executions[0].execution.args.at(-1), 'Build & Test');
  assert.equal(executions[1].execution.args.at(-1), '--no-deps');
  document.getText = () => '';
  document.version++;
  hooks.change({ document, contentChanges: [{}] });
  assert.deepEqual(hooks.model.tiles, []);
});

test('streams plan results, ignores unrelated tasks and resets for Run only', async () => {
  const { hooks, uri, executions } = setup();
  const name = 'Build & Test';
  await hooks.plan(uri, name);
  await hooks.receive({ type: 'run', name, noDeps: false });
  const file = executions[0].execution.options.env.MARMOTTE_TARGET_PROGRESS;
  fs.appendFileSync(file, '{"name":"Clean","status":"Running"}\n{"name":"Clean",');
  for (let i = 0; i < 50 && !hooks.progress.results.Clean; i++)
    await new Promise(resolve => setTimeout(resolve, 30));
  assert.equal(hooks.progress.results.Clean, 'Running');
  assert.ok(Number.isFinite(hooks.progress.startedAt));
  hooks.end({ execution: {}, exitCode: 1 });
  assert.equal(hooks.progress.active, true);
  await hooks.receive({ type: 'run', name, noDeps: true });
  assert.equal(executions.length, 1);
  fs.appendFileSync(
    file,
    '"status":"Succeeded","durationMs":0}\n{"name":"Build & Test","status":"Failed","durationMs":1234.5}\n',
  );
  hooks.end({ execution: hooks.execution, exitCode: 1 });
  assert.deepEqual(hooks.progress.results, { Clean: 'Succeeded', [name]: 'Failed' });
  assert.deepEqual(hooks.progress.durations, { Clean: 0, [name]: 1234.5 });
  assert.equal(hooks.progress.active, false);
  await hooks.receive({ type: 'run', name, noDeps: true });
  assert.deepEqual(hooks.progress.results, {});
  assert.deepEqual(hooks.progress.durations, {});
  const second = executions[1].execution.options.env.MARMOTTE_TARGET_PROGRESS;
  fs.appendFileSync(second, '{"name":"Build & Test","status":"Running"}\n');
  hooks.stop({ execution: hooks.execution });
  assert.deepEqual(hooks.progress.results, { [name]: 'Canceled' });
});

test('Stop on a dependency terminates the whole run once and preserves completed steps', async () => {
  const { hooks, uri, executions } = setup();
  const name = 'Build & Test';
  await hooks.plan(uri, name);
  await hooks.receive({ type: 'run', name, noDeps: false });
  const file = executions[0].execution.options.env.MARMOTTE_TARGET_PROGRESS;
  fs.appendFileSync(
    file,
    '{"name":"Restore","status":"Succeeded"}\n{"name":"Clean","status":"Running"}\n',
  );
  for (let i = 0; i < 50 && !hooks.progress.results.Clean; i++)
    await new Promise(resolve => setTimeout(resolve, 30));

  assert.equal(hooks.progress.results.Clean, 'Running');
  const stop = { type: 'stop', runId: hooks.progress.runId };
  await hooks.receive(stop);
  await hooks.receive(stop);
  assert.equal(hooks.execution.terminations, 1);
  assert.equal(hooks.progress.stopping, true);
  assert.equal(hooks.progress.active, true);

  hooks.end({ execution: hooks.execution, exitCode: 1 });
  assert.equal(hooks.progress.active, false);
  assert.equal(hooks.progress.outcome, 'Canceled');
  assert.deepEqual(hooks.progress.results, { Restore: 'Succeeded', Clean: 'Canceled' });

  await hooks.receive({ type: 'run', name, noDeps: true });
  await hooks.receive(stop);
  assert.equal(hooks.execution.terminations, 0);
  await hooks.receive({ type: 'stop', runId: hooks.progress.runId });
  assert.equal(hooks.execution.terminations, 1);
  hooks.stop({ execution: hooks.execution });
});

test('reports an immediate first write without waiting for another file change', async t => {
  t.mock.timers.enable({ apis: ['setInterval'] });
  const { hooks, uri, executions } = setup();
  const name = 'Clean';
  await hooks.plan(uri, name);
  await hooks.receive({ type: 'run', name, noDeps: true });

  try {
    const file = executions[0].execution.options.env.MARMOTTE_TARGET_PROGRESS;
    fs.appendFileSync(file, '{"name":"Clean","status":"Running"}\n');
    t.mock.timers.tick(150);
    assert.equal(hooks.progress.results.Clean, 'Running');
  } finally {
    hooks.stop({ execution: hooks.execution });
  }
});
