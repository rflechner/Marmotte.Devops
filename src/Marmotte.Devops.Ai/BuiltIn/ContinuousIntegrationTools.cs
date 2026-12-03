using System.ComponentModel;
using Marmotte.Devops.ContinuousIntegration;
using ModelContextProtocol.Server;

namespace Marmotte.Devops.Ai;

[McpServerToolType]
internal sealed class ContinuousIntegrationTools
{
    [McpServerTool(Name = LlmToolNames.ContinuousIntegration.GetContext, ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Read selected metadata for the active GitHub Actions or Azure Pipelines run: provider, repository, branch, commit, job and pull-request branches. Returns provider=local outside these runners. Does not return tokens or arbitrary environment variables.")]
    public Dictionary<string, string?> GetContext()
    {
        if (GitHubActions.IsRunning)
            return new()
            {
                ["provider"] = "github_actions", ["repository"] = GitHubActions.Repository,
                ["branch"] = GitHubActions.Ref, ["commit"] = GitHubActions.Sha,
                ["runId"] = GitHubActions.RunId, ["runNumber"] = GitHubActions.RunNumber,
                ["workflow"] = GitHubActions.Workflow, ["job"] = GitHubActions.Job,
                ["trigger"] = GitHubActions.EventName, ["sourceBranch"] = GitHubActions.HeadRef,
                ["targetBranch"] = GitHubActions.BaseRef, ["workspace"] = GitHubActions.Workspace,
            };
        if (AzureDevOps.IsRunning)
            return new()
            {
                ["provider"] = "azure_pipelines", ["repository"] = AzureDevOps.Build.Repository.Name,
                ["branch"] = AzureDevOps.Build.SourceBranch, ["commit"] = AzureDevOps.Build.SourceVersion,
                ["runId"] = AzureDevOps.Build.BuildId, ["runNumber"] = AzureDevOps.Build.BuildNumber,
                ["workflow"] = AzureDevOps.Build.DefinitionName, ["job"] = AzureDevOps.System.JobName,
                ["trigger"] = AzureDevOps.Build.Reason, ["sourceBranch"] = AzureDevOps.System.PullRequest.SourceBranch,
                ["targetBranch"] = AzureDevOps.System.PullRequest.TargetBranch, ["workspace"] = AzureDevOps.Pipeline.Workspace,
            };
        return new() { ["provider"] = "local" };
    }
}
