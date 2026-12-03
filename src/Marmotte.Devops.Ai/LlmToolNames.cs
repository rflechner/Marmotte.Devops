namespace Marmotte.Devops.Ai;

/// <summary>Stable built-in MCP tool names for tool selection and SDK function choices.</summary>
public static class LlmToolNames
{
    /// <summary>Names of the Dotnet tools.</summary>
    public static class Dotnet
    {
        /// <summary>The <c>dotnet_execute</c> tool.</summary>
        public const string Execute = "dotnet_execute";

        /// <summary>The <c>dotnet_restore</c> tool.</summary>
        public const string Restore = "dotnet_restore";

        /// <summary>The <c>dotnet_build</c> tool.</summary>
        public const string Build = "dotnet_build";

        /// <summary>The <c>dotnet_test</c> tool.</summary>
        public const string Test = "dotnet_test";

        /// <summary>The <c>dotnet_pack</c> tool.</summary>
        public const string Pack = "dotnet_pack";

        /// <summary>The <c>dotnet_publish</c> tool.</summary>
        public const string Publish = "dotnet_publish";

    }

    /// <summary>Names of the Shell tools.</summary>
    public static class Shell
    {
        /// <summary>The <c>shell_execute</c> tool.</summary>
        public const string Execute = "shell_execute";

    }

    /// <summary>Names of the Git tools.</summary>
    public static class Git
    {
        /// <summary>The <c>git_status</c> tool.</summary>
        public const string Status = "git_status";

        /// <summary>The <c>git_diff</c> tool.</summary>
        public const string Diff = "git_diff";

        /// <summary>The <c>git_log</c> tool.</summary>
        public const string Log = "git_log";

        /// <summary>The <c>git_changes_since_tag</c> tool.</summary>
        public const string ChangesSinceTag = "git_changes_since_tag";

        /// <summary>The <c>git_stage</c> tool.</summary>
        public const string Stage = "git_stage";

        /// <summary>The <c>git_commit</c> tool.</summary>
        public const string Commit = "git_commit";

        /// <summary>The <c>git_create_tag</c> tool.</summary>
        public const string CreateTag = "git_create_tag";

    }

    /// <summary>Names of the ContinuousIntegration tools.</summary>
    public static class ContinuousIntegration
    {
        /// <summary>The <c>ci_get_context</c> tool.</summary>
        public const string GetContext = "ci_get_context";

    }

    /// <summary>Names of the Files tools.</summary>
    public static class Files
    {
        /// <summary>The <c>files_read</c> tool.</summary>
        public const string Read = "files_read";

        /// <summary>The <c>files_less</c> tool.</summary>
        public const string Less = "files_less";

        /// <summary>The <c>files_tail</c> tool.</summary>
        public const string Tail = "files_tail";

        /// <summary>The <c>files_list</c> tool.</summary>
        public const string List = "files_list";

        /// <summary>The <c>files_grep</c> tool.</summary>
        public const string Grep = "files_grep";

        /// <summary>The <c>files_write</c> tool.</summary>
        public const string Write = "files_write";

        /// <summary>The <c>files_replace</c> tool.</summary>
        public const string Replace = "files_replace";

        /// <summary>The <c>files_edit_lines</c> tool.</summary>
        public const string EditLines = "files_edit_lines";

        /// <summary>The <c>files_append</c> tool.</summary>
        public const string Append = "files_append";

        /// <summary>The <c>files_prepend</c> tool.</summary>
        public const string Prepend = "files_prepend";

        /// <summary>The <c>files_delete</c> tool.</summary>
        public const string Delete = "files_delete";

    }

}
