const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { after, before, test } = require('node:test');
const { createAnalyzer } = require('../src/targets');

let analyzer;
before(async () => {
  analyzer = await createAnalyzer();
});
after(() => analyzer?.dispose());

const preamble =
  '#!/usr/bin/env dotnet\n#:package Marmotte.Devops.Build@*-*\nusing static Marmotte.Devops.Build.Targets;\n';
const names = result => result.runnable.map(target => target.name.value);
const codes = result => result.diagnostics.map(issue => issue.code);

for (const [script, expected] of [
  [
    'build.cs',
    [
      'Clean',
      'Restore',
      'GenerateDocumentation',
      'Build',
      'Test',
      'Pack',
      'Publish',
      'PromoteNugets',
    ],
  ],
  ['build-website.cs', ['Clean', 'Generate', 'Serve']],
  ['samples/AspNetCoreStart/build.cs', ['Build', 'IntegrationTests']],
  [
    'samples/Llm/build.cs',
    ['Explain', 'ExplainWithTools', 'InspectPipeline', 'ReleaseNotes', 'ExplainWithManualTools'],
  ],
]) {
  test(`indexes repository script ${script}`, () => {
    const source = fs.readFileSync(path.resolve(__dirname, '../../..', script), 'utf8');
    const result = analyzer.analyze(source);
    assert.deepEqual(names(result), expected);
    assert.deepEqual(codes(result), []);
  });
}

test('navigates forward across case differences, CRLF and non-ASCII source', () => {
  const source = (
    preamble + '// 🚀\nTarget("Tést", ["build"], RunTests);\nTarget("Build", Build);\n'
  ).replaceAll('\n', '\r\n');
  const result = analyzer.analyze(source);
  assert.deepEqual(names(result), ['Tést', 'Build']);
  assert.deepEqual(
    result.definitions.map(({ from, to }) => [
      source.slice(from.start, from.end),
      source.slice(to.start, to.end),
    ]),
    [['"build"', '"Build"']],
  );
  assert.equal(result.definitions[0].to.start, source.lastIndexOf('"Build"'));
});

test('reads named arguments, arrays, and qualified or aliased calls', () => {
  const result = analyzer.analyze(String.raw`using Marmotte.Devops.Build;
using Pipeline = global::Marmotte.Devops.Build.Targets;
Targets.Target(dependsOn: new[] { "\u0042uild" }, name: "Test");
Pipeline.Target(name: @"Build", dependsOn: new string[] { """Restore""" });
global::Marmotte.Devops.Build.Targets.Target("Restore", action: Restore);
Other.Target("Unrelated", ["DoesNotExist"]);
`);
  assert.deepEqual(names(result), ['Test', 'Build', 'Restore']);
  assert.deepEqual(
    result.definitions.map(({ from, to }) => [from.value, to.value]),
    [
      ['Build', 'Build'],
      ['Restore', 'Restore'],
    ],
  );
  assert.deepEqual(codes(result), []);
});

test('ignores comments, strings, unrelated receivers and shadowed calls', () => {
  const result = analyzer.analyze(
    preamble +
      `
// Target("Comment", ["Missing"]);
var action = "Target(\\\"Text\\\")";
var message = """
#:project "unrelated.csproj"
Target("RawText", ["Missing"]);
""";
Other.Target("Other", ["Missing"]);
Target("Real", () => Console.WriteLine("Not a dependency"));
`,
  );
  assert.deepEqual(names(result), ['Real']);
  assert.deepEqual(codes(result), []);
  assert.deepEqual(
    names(analyzer.analyze(preamble + 'void Target(string name) {}\nTarget("NotMarmotte");')),
    [],
  );
  assert.deepEqual(names(analyzer.analyze('using Other.Build;\nTarget("NotMarmotte");')), []);
});

test('diagnoses unknown dependencies, case-insensitive duplicates and cycles', () => {
  const result = analyzer.analyze(
    preamble +
      `
Target("Pack", ["Test", "missing", "duplicate"]);
Target("Test", ["pack"], when: () => false);
Target("Self", ["self"]);
Target("Duplicate", () => {});
Target("duplicate", () => {});
`,
  );
  assert.deepEqual(names(result), ['Pack', 'Test', 'Self']);
  assert.deepEqual(codes(result), [
    'duplicate-target',
    'duplicate-target',
    'unknown-dependency',
    'dependency-cycle',
    'dependency-cycle',
  ]);
  assert.deepEqual(
    result.diagnostics.map(issue => issue.range.value),
    ['Duplicate', 'duplicate', 'missing', 'pack', 'self'],
  );
  assert.match(result.diagnostics[3].message, /Pack → Test → Pack/);
  assert.ok(!result.definitions.some(link => link.from.value === 'duplicate'));
});

test('does not report missing targets when registration is dynamic or conditional', () => {
  for (const dynamicDeclaration of [
    'Target(GetName(), DoWork);',
    'if (enabled) Target("Generated", DoWork);',
    '#if DEBUG\nTarget("Generated", DoWork);\n#endif',
    'Target($"{Prefix}Generated", DoWork);',
  ]) {
    const result = analyzer.analyze(
      preamble + `Target("Pack", ["Generated", "Pack"]);\n${dynamicDeclaration}\n`,
    );
    assert.deepEqual(names(result), ['Pack']);
    assert.deepEqual(codes(result), ['dependency-cycle']);
  }
});

test('recognizes independent literal dependencies in a collection with dynamic values', () => {
  const result = analyzer.analyze(
    preamble +
      'Target("Test", [/*first*/ "Build", runtimeName, ..extra]);\nTarget("Build", Build);',
  );
  assert.deepEqual(
    result.definitions.map(link => link.from.value),
    ['Build'],
  );
  assert.deepEqual(codes(result), []);
});

test('does not treat a diamond dependency as a cycle', () => {
  const result = analyzer.analyze(
    preamble +
      `
Target("All", ["Build", "Test"]);
Target("Build", ["Restore"]);
Target("Test", ["Restore"]);
Target("Restore", Restore);
`,
  );
  assert.equal(result.definitions.length, 4);
  assert.deepEqual(codes(result), []);
});

test('orders plan tiles by dependency and includes shared targets once', () => {
  const { buildPlan } = require('../src/plan');
  const result = analyzer.analyze(
    preamble +
      `
    Target("Test", ["Build", "Lint"]);
    Target("Lint", ["restore"]);
    Target("Build", ["Restore"]);
    Target("Restore", Work);
    Target("Other", Work);`,
  );
  assert.deepEqual(buildPlan(result, 'Test').order, ['Restore', 'Build', 'Lint', 'Test']);
});

test('links repeated dependencies to the first tile and keeps independent roots', () => {
  const { buildPlan } = require('../src/plan');
  const result = analyzer.analyze(
    preamble +
      `
    Target("Build", ["Restore"]);
    Target("Lint", ["Restore"]);
    Target("Restore", Work);
    Target("Other", Work);`,
  );
  assert.deepEqual(buildPlan(result).forest, [
    { index: 0, children: [{ index: 2, children: [] }] },
    { index: 1, children: [{ index: 2, reference: true }] },
    { index: 3, children: [] },
  ]);
  const focused = buildPlan(result, 'Lint');
  assert.deepEqual(focused.forest, buildPlan(result).forest);
  assert.deepEqual(focused.tiles, buildPlan(result).tiles);
  assert.deepEqual(focused.order, ['Restore', 'Lint']);
  assert.deepEqual(buildPlan(result, 'Lint', true).order, ['Lint']);
});

test('keeps cyclic components visible without expanding them forever', () => {
  const { buildPlan } = require('../src/plan');
  const result = analyzer.analyze(preamble + 'Target("A", ["B"]); Target("B", ["A"]);');
  const plan = buildPlan(result);
  assert.equal(plan.issues, 1);
  assert.deepEqual(plan.forest[0].children[0].children, [{ index: 0, reference: true }]);
});
