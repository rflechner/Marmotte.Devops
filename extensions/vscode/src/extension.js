const path = require('node:path');
const { createAnalyzer } = require('./targets');

const { createPlanView } = require('./plan');

const planCommand = 'marmotteTargets.plan';
const runCommand = 'marmotteTargets.run';

async function activate(context) {
  const vscode = require('vscode');
  const analyzer = await createAnalyzer();
  context.subscriptions.push(analyzer);
  registerFeatures(vscode, context, analyzer);
}

function registerFeatures(vscode, context, analyzer) {
  const selector = { language: 'csharp', scheme: 'file' };
  const diagnostics = vscode.languages.createDiagnosticCollection('marmotteTargets');
  const lensChanges = new vscode.EventEmitter();
  const cache = new WeakMap();

  function analyze(document) {
    const cached = cache.get(document);
    if (cached?.version === document.version) return cached.result;
    const result = analyzer.analyze(document.getText());
    cache.set(document, { version: document.version, result });
    return result;
  }

  const matches = document => vscode.languages.match(selector, document) > 0;
  const range = (document, span) => new vscode.Range(document.positionAt(span.start), document.positionAt(span.end));
  const workspaceFor = uri => uri?.scheme === 'file' && vscode.workspace.getWorkspaceFolder(uri);

  const plan = createPlanView(vscode, context, analyze, runTarget);

  function updateDiagnostics(document) {
    if (!matches(document)) return;
    plan.update(document);
    diagnostics.set(document.uri, analyze(document).diagnostics.map(issue => {
      const diagnostic = new vscode.Diagnostic(range(document, issue.range), issue.message, vscode.DiagnosticSeverity.Error);
      diagnostic.source = 'Marmotte Targets';
      diagnostic.code = issue.code;
      return diagnostic;
    }));
  }

  context.subscriptions.push(
    diagnostics,
    lensChanges,
    vscode.workspace.onDidOpenTextDocument(updateDiagnostics),
    vscode.workspace.onDidChangeTextDocument(event => {
      if (event.contentChanges.length) updateDiagnostics(event.document);
    }),
    vscode.workspace.onDidCloseTextDocument(document => diagnostics.delete(document.uri)),
    vscode.workspace.onDidGrantWorkspaceTrust(() => lensChanges.fire()),
    vscode.workspace.onDidChangeWorkspaceFolders(() => lensChanges.fire()),
    vscode.languages.registerCodeLensProvider(selector, {
      onDidChangeCodeLenses: lensChanges.event,
      provideCodeLenses(document) {
        if (!vscode.workspace.isTrusted || !workspaceFor(document.uri)) return [];
        return analyze(document).runnable.flatMap(target => {
          const location = range(document, target.call);
          const name = target.name.value;
          return [
            new vscode.CodeLens(location, {
              title: `$(play) Run ${name}`,
              tooltip: 'Run this target and its dependencies with the .NET CLI',
              command: runCommand,
              arguments: [document.uri, name],
            }),
            new vscode.CodeLens(location, {
              title: `$(play) Run ${name} --no-deps`,
              tooltip: 'Run only this target, skipping its dependencies',
              command: runCommand,
              arguments: [document.uri, name, true],
            }),
            new vscode.CodeLens(location, {
              title: '$(list-ordered) Show plan',
              tooltip: 'Preview the execution order and run individual targets',
              command: planCommand,
              arguments: [document.uri, name],
            }),
          ];
        });
      },
    }),
    vscode.languages.registerDefinitionProvider(selector, {
      provideDefinition(document, position) {
        const offset = document.offsetAt(position);
        const link = analyze(document).definitions.find(({ from }) => from.start <= offset && offset < from.end);
        if (!link) return undefined;
        const target = range(document, link.to);
        return [{
          originSelectionRange: range(document, link.from),
          targetUri: document.uri,
          targetRange: target,
          targetSelectionRange: target,
        }];
      },
    }),
    vscode.commands.registerCommand(planCommand, async (uri, name) => {
      if (!vscode.workspace.isTrusted || !workspaceFor(uri)) return;
      const document = await vscode.workspace.openTextDocument(uri);
      if (matches(document)) plan.show(document, name);
    }),
    vscode.commands.registerCommand(runCommand, (uri, name, noDeps) => runTarget(uri, name, noDeps)),
  );
  for (const document of vscode.workspace.textDocuments) updateDiagnostics(document);

  async function runTarget(uri, name, noDeps = false, beginProgress) {
    if (!vscode.workspace.isTrusted) {
      await vscode.window.showWarningMessage('Trust this workspace before running Marmotte targets.');
      return;
    }
    const folder = workspaceFor(uri);
    if (!folder || typeof name !== 'string') return;
    let progress;
    try {
      const document = await vscode.workspace.openTextDocument(uri);
      if (!matches(document)) return;
      if (document.isDirty && (!await document.save() || document.isDirty)) {
        await vscode.window.showWarningMessage('Save this script before running a Marmotte target.');
        return;
      }
      if (!analyze(document).runnable.some(target => target.name.value === name)) {
        await vscode.window.showWarningMessage('This Marmotte target has changed. Use the updated Run button.');
        return;
      }
      const file = document.uri.fsPath;
      const args = ['run', '--file', file, '--', '--target', name];
      const definition = { type: 'marmotteTargets', script: file, target: name };
      if (noDeps === true) {
        args.push('--no-deps');
        definition.noDeps = true;
      }
      progress = beginProgress?.(document);
      if (beginProgress && !progress) return;
      const options = { cwd: path.dirname(file) };
      if (progress) options.env = progress.env;
      const execution = new vscode.ProcessExecution('dotnet', args, options);
      const taskName = definition.noDeps ? `${name} --no-deps` : name;
      const task = new vscode.Task(definition, folder, taskName, 'Marmotte', execution);
      const taskExecution = await vscode.tasks.executeTask(task);
      progress?.attach(taskExecution);
    } catch (error) {
      progress?.finish(1);
      await vscode.window.showErrorMessage(`Could not start the Marmotte target: ${error.message}`);
    }
  }
}

module.exports = { activate, registerFeatures };
