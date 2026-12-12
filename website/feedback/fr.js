const localCommand = 'dotnet run --file build.cs';
const testCommand = 'dotnet run --file build.cs -- --target Test --no-deps';

export const workflows = {
  local: {
    tag: 'SUR VOTRE MACHINE',
    core: 'build.cs',
    summary: 'Itérez en local. Poussez quand tout est vert.',
    nodes: ['Modifier C#', 'Lancer', 'Lire', 'Corriger'],
    steps: [
      {
        short: 'Écrire', station: 0, lap: 1, location: 'Éditeur', title: 'Mettre la logique dans build.cs',
        text: 'Le script C# orchestre la restauration, le build et les tests. Le YAML n’a plus à reproduire cette logique.',
        filename: 'build.cs', place: 'Machine locale', status: 'LOGIQUE DE BUILD', tone: 'neutral',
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
        short: 'Échec 1', station: 2, lap: 1, location: 'Terminal local', title: 'Premier tour · le projet de tests est introuvable',
        text: 'Restore et Build passent. Test échoue parce que le chemin du projet est mauvais. Vous voyez l’erreur sans pousser.',
        filename: 'terminal', place: 'Machine locale', status: 'TEST EN ÉCHEC · TOUR 1', tone: 'error',
        lines: [['command', '$ ' + localCommand], ['', ''], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['error', 'Test     · Failed'], ['error', 'MSBUILD : error MSB1009: Project file does not exist.'], ['muted', 'Switch: tests/App.Tests.csproj']],
      },
      {
        short: 'Chemin', station: 3, lap: 1, location: 'Éditeur', title: 'Corriger le chemin et rester en local',
        text: 'La correction ne touche que build.cs. Comme les binaires sont déjà compilés, vous pouvez relancer la cible Test seule.',
        filename: 'build.cs · diff', place: 'Machine locale', status: 'CORRECTION LOCALE', tone: 'neutral',
        lines: [['muted', 'Target("Test", ["Build"], () => Dotnet.Test(o => o with'], ['muted', '{'], ['error', '-   Project = "tests/App.Tests.csproj",'], ['ok', '+   Project = "tests/App.Tests/App.Tests.csproj",'], ['muted', '    NoBuild = true, NoRestore = true,'], ['muted', '}));']],
      },
      {
        short: 'Échec 2', station: 2, lap: 2, location: 'Terminal local', title: 'Deuxième tour · l’API de test n’est pas prête',
        text: 'Le projet est trouvé. Cette fois le test d’intégration démarre trop tôt et reçoit un 503. Encore un retour exploitable avant le push.',
        filename: 'terminal', place: 'Machine locale', status: 'TEST EN ÉCHEC · TOUR 2', tone: 'error',
        lines: [['command', '$ ' + testCommand], ['', ''], ['muted', 'Skipping dependencies: Restore, Build'], ['error', 'Failed HealthEndpointTests.ReturnsOk'], ['muted', 'Expected: 200 OK'], ['error', 'Actual:   503 Service Unavailable'], ['error', 'Exit code: 1']],
      },
      {
        short: 'Fixture', station: 3, lap: 2, location: 'Éditeur', title: 'Attendre que l’API soit prête',
        text: 'La fixture attend maintenant que l’API soit disponible avant de lancer les tests. Comme le code de test a changé, on relance le build complet.',
        filename: 'ApiFixture.cs · extrait', place: 'Machine locale', status: 'CORRECTION LOCALE', tone: 'neutral',
        lines: [['muted', 'public async Task InitializeAsync()'], ['muted', '{'], ['', '    await StartApiAsync();'], ['ok', '+   await WaitForHealthyApiAsync();'], ['muted', '}']],
      },
      {
        short: 'Tout vert', station: 1, lap: 3, exit: 'ready', location: 'Terminal local', title: 'Troisième tour · tout passe en local',
        text: 'Cette fois, le pipeline complet est vert : Restore, Build et Test. C’est le signal pour sortir de la boucle et pousser.',
        filename: 'terminal', place: 'Machine locale', status: 'PIPELINE LOCAL AU VERT', tone: 'ok',
        lines: [['command', '$ ' + localCommand], ['', ''], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['ok', 'Test     · Succeeded'], ['', ''], ['ok', 'Exit code: 0']],
      },
      {
        short: 'Push', station: null, exit: 'push', location: 'Git', title: 'Pousser une fois le local au vert',
        text: 'Les trois passages locaux ont identifié puis validé les corrections. Le premier push du scénario déclenche maintenant le runner.',
        filename: 'terminal', place: 'Machine locale', status: 'PREMIER PUSH', tone: 'work',
        lines: [['command', '$ git add build.cs .github/workflows/ci.yml tests/'], ['command', '$ git commit -m "Migrate and validate build script"'], ['command', '$ git push'], ['', ''], ['muted', 'Workflow triggered']],
      },
      {
        short: 'CI', station: null, exit: 'ci', location: 'Runner CI', title: 'Valider le même script en CI',
        text: 'Le workflow prépare le SDK et exécute le même build.cs. Le runner confirme le résultat dans son propre environnement.',
        filename: 'GitHub Actions · workflow log', place: 'Runner CI', status: 'PIPELINE CI AU VERT', tone: 'ok',
        lines: [['muted', 'Run dotnet run --file build.cs'], ['', ''], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['ok', 'Test     · Succeeded'], ['', ''], ['ok', 'Process completed with exit code 0.']],
      },
    ],
  },
  remote: {
    tag: 'SUR LE RUNNER CI',
    core: 'ci.yml',
    summary: 'Dans ce workflow, chaque essai dépend d’un push.',
    nodes: ['Modifier YAML', 'Pousser', 'Attendre la CI', 'Lire les logs', 'Corriger'],
    steps: [
      {
        short: 'Écrire', station: 0, location: 'Éditeur', title: 'Modifier le workflow YAML',
        text: 'Dans cet exemple, les commandes sont inscrites directement dans le workflow. L’essai passe par le runner.',
        filename: '.github/workflows/ci.yml', place: 'Machine locale', status: 'LOGIQUE DANS LE YAML', tone: 'neutral',
        lines: [['muted', '# Extrait du workflow GitHub Actions'], ['', 'steps:'], ['', '  - run: dotnet restore'], ['', '  - run: dotnet build'], ['mark', '  - run: dotnet test --project tests/App.Tests.csproj']],
      },
      {
        short: 'Pousser', station: 1, location: 'Git', title: 'Committer et pousser le changement',
        text: 'Le push déclenche la vérification sur le runner. À ce stade, vous ne savez pas encore si le chemin de test est correct.',
        filename: 'terminal', place: 'Machine locale', status: 'PREMIER PUSH', tone: 'work',
        lines: [['command', '$ git add .github/workflows/ci.yml'], ['command', '$ git commit -m "Update test step"'], ['command', '$ git push'], ['', ''], ['muted', 'Pipeline triggered']],
      },
      {
        short: 'Attendre', station: 2, location: 'Runner CI', title: 'Attendre le retour du runner',
        text: 'Le runner prend le job, prépare son environnement, restaure les dépendances et compile avant d’arriver aux tests.',
        filename: 'GitHub Actions · workflow log', place: 'Runner CI', status: 'VÉRIFICATION EN COURS', tone: 'work',
        lines: [['muted', 'Prepare runner'], ['muted', 'Checkout repository'], ['muted', 'Set up .NET SDK'], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['mark', 'Test     · Running…']],
      },
      {
        short: 'Lire', station: 3, location: 'Runner CI', title: 'Ouvrir les logs de CI',
        text: 'Le build est passé, mais le runner ne trouve pas le projet de tests. C’est la même erreur que dans le scénario local, découverte après le push.',
        filename: 'GitHub Actions · workflow log', place: 'Runner CI', status: 'TEST EN ÉCHEC', tone: 'error',
        lines: [['command', '$ dotnet test --project tests/App.Tests.csproj'], ['error', 'MSBUILD : error MSB1009: Project file does not exist.'], ['muted', 'Switch: tests/App.Tests.csproj'], ['', ''], ['error', 'Process completed with exit code 1.']],
      },
      {
        short: 'Corriger', station: 4, location: 'Éditeur', title: 'Corriger le chemin dans le YAML',
        text: 'Le changement est petit. Dans ce workflow, il faut tout de même un nouveau push pour obtenir le prochain résultat.',
        filename: 'ci.yml · diff', place: 'Machine locale', status: 'CORRECTION À POUSSER', tone: 'neutral',
        lines: [['muted', 'steps:'], ['error', '-  - run: dotnet test --project tests/App.Tests.csproj'], ['ok', '+  - run: dotnet test --project tests/App.Tests/App.Tests.csproj']],
      },
      {
        short: 'Rejouer', station: 2, location: 'Runner CI', title: 'Repousser et attendre le nouveau run',
        text: 'Cette fois les tests passent. Dans les deux workflows, la CI garde son rôle. Ce qui change, c’est le moment où vous obtenez le premier feedback.',
        filename: 'GitHub Actions · workflow log', place: 'Runner CI', status: 'TEST RÉUSSI', tone: 'ok',
        lines: [['muted', 'Second push · new runner job'], ['', ''], ['ok', 'Restore  · Succeeded'], ['ok', 'Build    · Succeeded'], ['ok', 'Test     · Succeeded'], ['ok', 'Process completed with exit code 0.']],
      },
    ],
  },
};
