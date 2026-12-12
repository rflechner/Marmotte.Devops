const path = require('node:path');
const { Language, Parser } = require('@vscode/tree-sitter-wasm');

const namespace = 'Marmotte.Devops.Build';
const targetType = `${namespace}.Targets`;

/**
 * Reuse the WASM parser across edits. Each analysis owns a short-lived syntax
 * tree, so only plain values and source offsets may escape readTargets.
 */
async function createAnalyzer() {
  const wasmDir = path.dirname(require.resolve('@vscode/tree-sitter-wasm'));
  await Parser.init({ locateFile: filename => path.join(wasmDir, filename) });

  const parser = new Parser();
  parser.setLanguage(await Language.load(path.join(wasmDir, 'tree-sitter-c-sharp.wasm')));

  return {
    analyze(source) {
      if (!source.includes('Marmotte') || !source.includes('Target'))
        return indexTargets([], false);

      const tree = parser.parse(maskFileDirectives(source));
      try {
        return readTargets(tree.rootNode);
      } finally {
        tree.delete();
      }
    },
    dispose: () => parser.delete(),
  };
}

// .NET file directives are not C# grammar tokens. Only mask the script preamble,
// preserving UTF-16 offsets and leaving source strings and comments untouched.
function maskFileDirectives(source) {
  const trivia = /\s+|\/\/[^\r\n]*|\/\*[\s\S]*?\*\/|#![^\r\n]*|#:[^\r\n]*/y;
  const prefix = [];
  let end = 0;
  let match;
  while ((match = trivia.exec(source)) !== null) {
    const token = match[0];
    prefix.push(token.startsWith('#:') ? ' '.repeat(token.length) : token);
    end = trivia.lastIndex;
  }
  return prefix.join('') + source.slice(end);
}

// Resolve the supported C# import forms once per file. A local Target function
// shadows calls through a static import but leaves qualified calls available.
function createTargetMatcher(root) {
  const globals = root.namedChildren.filter(node => node.type === 'global_statement');
  const shadowed = globals.some(
    node =>
      node.firstNamedChild?.type === 'local_function_statement' &&
      ['Target', '@Target'].includes(node.firstNamedChild.childForFieldName('name')?.text),
  );

  let staticImport = false;
  const receivers = new Set([targetType]);

  for (const directive of root.namedChildren.filter(node => node.type === 'using_directive')) {
    const imported = qualifiedName(directive.namedChildren.filter(notComment).at(-1)?.text ?? '');
    const alias = directive.childForFieldName('name');
    if (imported === targetType) {
      if (alias) receivers.add(alias.text.replace(/^@/, ''));
      if (directive.children.some(child => child.type === 'static')) staticImport = true;
    } else if (imported === namespace && !alias) {
      receivers.add('Targets');
    }
  }

  return function isMarmotteTarget(node) {
    const fn = node.childForFieldName('function');
    if (fn?.type === 'identifier') {
      return staticImport && !shadowed && qualifiedName(fn.text) === 'Target';
    }

    return (
      fn?.type === 'member_access_expression' &&
      qualifiedName(fn.childForFieldName('name')?.text ?? '') === 'Target' &&
      receivers.has(qualifiedName(fn.childForFieldName('expression')?.text ?? ''))
    );
  };
}

function readTargets(root) {
  const isMarmotteTarget = createTargetMatcher(root);
  const declarations = [];
  let possiblyIncomplete = false;

  for (const call of root.descendantsOfType('invocation_expression')) {
    if (!isMarmotteTarget(call)) continue;

    // Do not assume a declaration within a function, branch or preprocessor block is registered.
    if (
      call.parent?.type !== 'expression_statement' ||
      call.parent.parent?.type !== 'global_statement'
    ) {
      possiblyIncomplete = true;
      continue;
    }

    const args =
      call.childForFieldName('arguments')?.namedChildren.filter(node => node.type === 'argument') ??
      [];
    const name = readLiteral(argumentValue(args, 'name', 0));
    if (!name) {
      possiblyIncomplete = true;
      continue;
    }

    const dependencies = dependencyElements(argumentValue(args, 'dependsOn', 1))
      .map(readLiteral)
      .filter(Boolean);
    declarations.push({ name, dependencies, call: span(call.childForFieldName('function')) });
  }

  return indexTargets(declarations, possiblyIncomplete);
}

function qualifiedName(text) {
  return text.replace(/\/\*[\s\S]*?\*\/|\/\/[^\r\n]*|\s|@/gu, '').replace(/^global::/, '');
}

function notComment(node) {
  return node.type !== 'comment';
}

// Prefer the declared parameter name. A named argument in the positional
// slot may belong to a different parameter when callers reorder arguments.
function argumentValue(args, name, index) {
  const getName = arg => arg?.childForFieldName('name')?.text.replace(/^@/, '');
  const arg =
    args.find(arg => getName(arg) === name) ?? (getName(args[index]) ? undefined : args[index]);
  return arg?.namedChildren.filter(notComment).at(-1);
}

function dependencyElements(node) {
  // The C# grammar can parse a collection expression in an argument as an element binding.
  switch (node?.type) {
    case 'element_binding_expression':
    case 'collection_expression':
      return node.namedChildren.filter(notComment).map(child => {
        if (['argument', 'collection_element', 'expression_element'].includes(child.type)) {
          return child.namedChildren.find(notComment);
        }
        return child;
      });
    case 'implicit_array_creation_expression':
    case 'array_creation_expression':
      return (
        node.namedChildren
          .find(child => child.type === 'initializer_expression')
          ?.namedChildren.filter(notComment) ?? []
      );
    default:
      return [];
  }
}

const escapes = {
  0: '\0',
  a: '\x07',
  b: '\b',
  e: '\x1b',
  f: '\f',
  n: '\n',
  r: '\r',
  t: '\t',
  v: '\v',
  "'": "'",
  '"': '"',
  '\\': '\\',
};

/** Decode only constant string forms we can resolve without evaluating C# code. */
function readLiteral(node) {
  if (!node || node.hasError || node.isMissing) return undefined;

  let value;
  if (node.type === 'string_literal' && node.text.endsWith('"')) {
    value = '';
    for (const child of node.namedChildren) {
      if (child.type === 'string_literal_content') value += child.text;
      else if (child.type === 'escape_sequence') {
        const escaped = child.text.slice(1);
        if (Object.hasOwn(escapes, escaped)) value += escapes[escaped];
        else if (/^(?:x[\da-fA-F]{1,4}|u[\da-fA-F]{4}|U[\da-fA-F]{8})$/u.test(escaped)) {
          const code = Number.parseInt(escaped.slice(1), 16);
          if (code > 0x10ffff) return undefined;
          value += String.fromCodePoint(code);
        } else return undefined;
      } else return undefined;
    }
  } else if (node.type === 'verbatim_string_literal' && node.text.endsWith('"')) {
    value = node.text.slice(2, -1).replaceAll('""', '"');
  } else if (node.type === 'raw_string_literal' && !/[\r\n]/u.test(node.text)) {
    value = node.namedChildren.find(child => child.type === 'raw_string_content')?.text ?? '';
  } else return undefined;
  return { value, ...span(node) };
}

function span(node) {
  return { start: node.startIndex, end: node.endIndex };
}

// Ignore case without expanding one character to several (for example ß to SS).
function targetKey(name) {
  return Array.from(name, character => {
    const upper = character.toUpperCase();
    return upper.length === character.length ? upper : character;
  }).join('');
}

/**
 * Resolve dependencies after collecting all declarations, including forward
 * references. Edges retain the original literal for navigation and diagnostics.
 * Dynamic registrations can satisfy missing names at runtime.
 */
function indexTargets(declarations, possiblyIncomplete) {
  const byName = new Map();
  const diagnostics = [];
  const definitions = [];

  function report(code, message, range) {
    diagnostics.push({ code, message, range });
  }

  for (const target of declarations) {
    if (!target.name.value.trim()) continue;
    const key = targetKey(target.name.value);
    if (!byName.has(key)) byName.set(key, []);
    byName.get(key).push(target);
  }

  for (const group of byName.values()) {
    if (group.length > 1) {
      for (const target of group) {
        report(
          'duplicate-target',
          `Target "${target.name.value}" is declared more than once.`,
          target.name,
        );
      }
    }
  }

  const graph = new Map();
  for (const target of declarations) {
    const edges = [];
    graph.set(target, edges);

    for (const dependency of target.dependencies) {
      const matches = byName.get(targetKey(dependency.value));
      if (matches?.length === 1) {
        edges.push({ dependency, target: matches[0] });
        definitions.push({ from: dependency, to: matches[0].name });
      } else if (!matches && !possiblyIncomplete) {
        report(
          'unknown-dependency',
          `Target "${target.name.value}" depends on unknown target "${dependency.value}".`,
          dependency,
        );
      }
    }
  }

  const runnable = declarations.filter(
    target => byName.get(targetKey(target.name.value))?.length === 1,
  );
  reportCycles(runnable, graph, report);

  return { runnable, definitions, diagnostics, graph };
}

// Only edges back to the current path form cycles. A previously visited
// target on another branch is a shared dependency.
function reportCycles(runnable, graph, report) {
  const visited = new Set();
  const stack = [];
  const active = new Map();

  function visit(target) {
    if (visited.has(target)) return;
    visited.add(target);
    active.set(target, stack.length);
    stack.push(target);

    for (const edge of graph.get(target)) {
      const start = active.get(edge.target);
      if (start !== undefined) {
        const cycle = [...stack.slice(start), edge.target].map(item => item.name.value).join(' → ');
        report('dependency-cycle', `Dependency cycle: ${cycle}.`, edge.dependency);
      } else visit(edge.target);
    }

    stack.pop();
    active.delete(target);
  }

  for (const target of runnable) visit(target);
}

module.exports = { createAnalyzer };
