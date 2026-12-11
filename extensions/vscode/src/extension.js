const path = require('node:path');
const { createAnalyzer } = require('./targets');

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

  function updateDiagnostics(document) {
    if (!matches(document)) return;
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
        return analyze(document).runnable.map(target => new vscode.CodeLens(range(document, target.call), {
          title: `$(play) Run ${target.name.value}`,
          tooltip: 'Run this target and its dependencies with the .NET CLI',
          command: runCommand,
          arguments: [document.uri, target.name.value],
        }));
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
    vscode.commands.registerCommand(runCommand, async (uri, name) => {
      if (!vscode.workspace.isTrusted) {
        await vscode.window.showWarningMessage('Trust this workspace before running Marmotte targets.');
        return;
      }
      const folder = workspaceFor(uri);
      if (!folder || typeof name !== 'string') return;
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
        const execution = new vscode.ProcessExecution('dotnet', ['run', '--file', file, '--', '--target', name], {
          cwd: path.dirname(file),
        });
        const task = new vscode.Task({ type: 'marmotteTargets', script: file, target: name }, folder, name, 'Marmotte', execution);
        await vscode.tasks.executeTask(task);
      } catch (error) {
        await vscode.window.showErrorMessage(`Could not start the Marmotte target: ${error.message}`);
      }
    }),
  );
  for (const document of vscode.workspace.textDocuments) updateDiagnostics(document);
}

module.exports = { activate, registerFeatures };
