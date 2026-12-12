const localCommand = 'dotnet run --file build.cs';
const testCommand = 'dotnet run --file build.cs -- --target Test --no-deps';

export const workflows = {
  local: {
    tag: 'ON YOUR MACHINE',
    core: 'build.cs',
    summary: 'Iterate locally. Push once everything is green.',
    nodes: ['Edit C#', 'Run', 'Inspect', 'Fix'],
    steps: [
      {
        short: 'Write', station: 0, lap: 1, location: 'Editor', title: 'Put build logic in build.cs',
        text: 'The C# script restores, builds and tests. The YAML doesn’t have to repeat that logic.',
        filename: 'build.cs', place: 'Local machine', status: 'BUILD LOGIC', tone: 'neutral',
        lines: [
          ['muted', '#:property TargetFramework=net11.0'],
          ['muted', '#:package Marmotte.Devops.Build@*-*'],
          ['', ''], ['muted', 'using Marmotte.Devops.DotnetCli;'],
          ['muted', 'using static Marmotte.Devops.Build.Targets;'],
          ['', ''], ['', 'Target("Restore", () => Dotnet.Restore());'],
          ['', 'Target("Build", ["Restore"], () => Dotnet.Build());'],
          ['', 'Target("Test", ["Build"], () => Dotnet.Test(o => o with {'],
          ['mark', '    Project = "tests/App.Tests.csproj",'],
          ['', '    NoBuild = true, NoRestore = true,'], ['', '}));'],
          ['', ''], ['mark', 'return await RunTarget(args, defaultTarget: "Test");'],
        ],
      },
      {
        short: 'Fail 1', station: 2, lap: 1, location: 'Local terminal', title: 'First lap · the test project is missing',
        text: 'Restore and Build pass. Test fails because the project path is wrong. You see the error without pushing.',
        filename: 'terminal', place: 'Local machine', status: 'TEST FAILED · LAP 1', tone: 'error',
        lines: [['command', '$ ' + localCommand], ['', ''], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['error', 'Test     · Failed'], ['error', 'MSBUILD : error MSB1009: Project file does not exist.'], ['muted', 'Switch: tests/App.Tests.csproj']],
      },
      {
        short: 'Path', station: 3, lap: 1, location: 'Editor', title: 'Fix the path without leaving your machine',
        text: 'The fix only changes build.cs. With the binaries already built, you can rerun just the Test target.',
        filename: 'build.cs · diff', place: 'Local machine', status: 'LOCAL FIX', tone: 'neutral',
        lines: [['muted', 'Target("Test", ["Build"], () => Dotnet.Test(o => o with'], ['muted', '{'], ['error', '-   Project = "tests/App.Tests.csproj",'], ['ok', '+   Project = "tests/App.Tests/App.Tests.csproj",'], ['muted', '    NoBuild = true, NoRestore = true,'], ['muted', '}));']],
      },
      {
        short: 'Fail 2', station: 2, lap: 2, location: 'Local terminal', title: 'Second lap · the test API is not ready',
        text: 'The project is found. Now the integration test starts too soon and gets a 503. That’s another fix you can make before pushing.',
        filename: 'terminal', place: 'Local machine', status: 'TEST FAILED · LAP 2', tone: 'error',
        lines: [['command', '$ ' + testCommand], ['', ''], ['muted', 'Skipping dependencies: Restore, Build'], ['error', 'Failed HealthEndpointTests.ReturnsOk'], ['muted', 'Expected: 200 OK'], ['error', 'Actual:   503 Service Unavailable'], ['error', 'Exit code: 1']],
      },
      {
        short: 'Fixture', station: 3, lap: 2, location: 'Editor', title: 'Wait until the API is ready',
        text: 'The fixture now waits for the API before running tests. Since the test code changed, rerun the full build.',
        filename: 'ApiFixture.cs · excerpt', place: 'Local machine', status: 'LOCAL FIX', tone: 'neutral',
        lines: [['muted', 'public async Task InitializeAsync()'], ['muted', '{'], ['', '    await StartApiAsync();'], ['ok', '+   await WaitForHealthyApiAsync();'], ['muted', '}']],
      },
      {
        short: 'All green', station: 1, lap: 3, exit: 'ready', location: 'Local terminal', title: 'Third lap · everything passes locally',
        text: 'The complete pipeline is green: Restore, Build and Test. Now it makes sense to leave the loop and push.',
        filename: 'terminal', place: 'Local machine', status: 'LOCAL PIPELINE PASSED', tone: 'ok',
        lines: [['command', '$ ' + localCommand], ['', ''], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['ok', 'Test     · Succeeded'], ['', ''], ['ok', 'Exit code: 0']],
      },
      {
        short: 'Push', station: null, exit: 'push', location: 'Git', title: 'Push once the local run is green',
        text: 'The three local laps uncovered and verified the fixes. The first push in this scenario now triggers the runner.',
        filename: 'terminal', place: 'Local machine', status: 'FIRST PUSH', tone: 'work',
        lines: [['command', '$ git add build.cs .github/workflows/ci.yml tests/'], ['command', '$ git commit -m "Migrate and validate build script"'], ['command', '$ git push'], ['', ''], ['muted', 'Workflow triggered']],
      },
      {
        short: 'CI', station: null, exit: 'ci', location: 'CI runner', title: 'Validate the same script in CI',
        text: 'The workflow sets up the SDK and runs the same build.cs. The runner confirms the result in its own environment.',
        filename: 'GitHub Actions · workflow log', place: 'CI runner', status: 'CI PIPELINE PASSED', tone: 'ok',
        lines: [['muted', 'Run dotnet run --file build.cs'], ['', ''], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['ok', 'Test     · Succeeded'], ['', ''], ['ok', 'Process completed with exit code 0.']],
      },
    ],
  },
  remote: {
    tag: 'ON THE CI RUNNER',
    core: 'ci.yml',
    summary: 'In this workflow, each attempt needs a push.',
    nodes: ['Edit YAML', 'Push', 'Wait for CI', 'Read logs', 'Fix'],
    steps: [
      {
        short: 'Edit', station: 0, location: 'Editor', title: 'Edit the YAML workflow',
        text: 'In this example, the commands live directly in the workflow. You use the runner to try the changes.',
        filename: '.github/workflows/ci.yml', place: 'Local machine', status: 'LOGIC IN YAML', tone: 'neutral',
        lines: [['muted', '# GitHub Actions workflow excerpt'], ['', 'steps:'], ['', '  - run: dotnet restore'], ['', '  - run: dotnet build'], ['mark', '  - run: dotnet test --project tests/App.Tests.csproj']],
      },
      {
        short: 'Push', station: 1, location: 'Git', title: 'Commit and push the change',
        text: 'The push triggers a check on the runner. You don’t yet know whether the test project path is correct.',
        filename: 'terminal', place: 'Local machine', status: 'FIRST PUSH', tone: 'work',
        lines: [['command', '$ git add .github/workflows/ci.yml'], ['command', '$ git commit -m "Update test step"'], ['command', '$ git push'], ['', ''], ['muted', 'Pipeline triggered']],
      },
      {
        short: 'Wait', station: 2, location: 'CI runner', title: 'Wait for the runner',
        text: 'The runner picks up the job, prepares its environment, restores dependencies and compiles before running tests.',
        filename: 'GitHub Actions · workflow log', place: 'CI runner', status: 'CHECK IN PROGRESS', tone: 'work',
        lines: [['muted', 'Prepare runner'], ['muted', 'Checkout repository'], ['muted', 'Set up .NET SDK'], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['mark', 'Test     · Running…']],
      },
      {
        short: 'Inspect', station: 3, location: 'CI runner', title: 'Open the CI logs',
        text: 'Build passed, but the runner can’t find the test project. It’s the same path error as in the local scenario, discovered after the push.',
        filename: 'GitHub Actions · workflow log', place: 'CI runner', status: 'TEST FAILED', tone: 'error',
        lines: [['command', '$ dotnet test --project tests/App.Tests.csproj'], ['error', 'MSBUILD : error MSB1009: Project file does not exist.'], ['muted', 'Switch: tests/App.Tests.csproj'], ['', ''], ['error', 'Process completed with exit code 1.']],
      },
      {
        short: 'Fix', station: 4, location: 'Editor', title: 'Fix the path in YAML',
        text: 'It’s a small change. In this workflow, it still takes another push to get the next result.',
        filename: 'ci.yml · diff', place: 'Local machine', status: 'FIX READY TO PUSH', tone: 'neutral',
        lines: [['muted', 'steps:'], ['error', '-  - run: dotnet test --project tests/App.Tests.csproj'], ['ok', '+  - run: dotnet test --project tests/App.Tests/App.Tests.csproj']],
      },
      {
        short: 'Rerun', station: 2, location: 'CI runner', title: 'Push again and wait for the next run',
        text: 'This time the tests pass. CI still has a role in both workflows. The difference is when you get the first feedback.',
        filename: 'GitHub Actions · workflow log', place: 'CI runner', status: 'TEST PASSED', tone: 'ok',
        lines: [['muted', 'Second push · new runner job'], ['', ''], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['ok', 'Test     · Succeeded'], ['', ''], ['ok', 'Process completed with exit code 0.']],
      },
    ],
  },
};
