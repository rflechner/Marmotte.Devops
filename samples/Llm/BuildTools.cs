using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

/// <summary>Local tools reusable with Ask or with a .NET MCP server's WithTools registration.</summary>
[McpServerToolType]
public sealed class BuildTools
{
    /// <summary>Returns the predefined failure used by this sample.</summary>
    /// <param name="testName">The exact name of the recorded test.</param>
    [McpServerTool(Name = "get_test_failure", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns the recorded failure details for GetCustomer_returns_ok_for_authenticated_user.")]
    public TestFailure GetTestFailure([Description("The exact name of the failing test.")] string testName)
    {
        if (testName != "GetCustomer_returns_ok_for_authenticated_user")
            throw new McpException("This sample has no failure recorded for that test.");

        Console.WriteLine($"MCP tool: get_test_failure({testName})");
        return new(testName, 200, 401, "GET /customers/42", AuthorizationHeaderPresent: false);
    }

    /// <summary>A sample failure returned as structured MCP content.</summary>
    /// <param name="TestName">The test name.</param>
    /// <param name="ExpectedStatus">The expected HTTP status.</param>
    /// <param name="ActualStatus">The observed HTTP status.</param>
    /// <param name="Request">The HTTP request.</param>
    /// <param name="AuthorizationHeaderPresent">Whether the request included an Authorization header.</param>
    public sealed record TestFailure(string TestName, int ExpectedStatus, int ActualStatus, string Request, bool AuthorizationHeaderPresent);
}
