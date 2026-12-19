using Marmotte.Deploy.Unix;
using Xunit;

namespace Marmotte.Devops.Deploy.Tests;

public class SshOptionsTests
{
    [Fact]
    public void Destination_includes_the_user_when_given()
    {
        Assert.Equal("deploy@server", new SshOptions("deploy", "server").Destination);
        Assert.Equal("server", new SshOptions(null, "server").Destination);
        Assert.Equal("server", new SshOptions("", "server").Destination);
    }

    [Fact]
    public void Ssh_arguments_end_with_the_destination()
    {
        var arguments = new SshOptions("deploy", "server", 2222).ToSshCommandArgs();

        Assert.Equal(["-p", "2222", "deploy@server"], arguments[^3..]);
    }

    [Fact]
    public void Scp_target_joins_the_destination_and_the_remote_path()
    {
        Assert.Equal("deploy@server:apps/api/", new SshOptions("deploy", "server").ToScpTarget("apps/api/"));
        Assert.Equal("server:/opt/api/", new SshOptions(null, "server").ToScpTarget("/opt/api/"));
    }

    [Fact]
    public void Ipv6_address_is_in_brackets_for_file_transfers_only()
    {
        var options = new SshOptions("deploy", "::1");

        Assert.Equal("deploy@::1", options.Destination);
        Assert.Equal("deploy@[::1]", options.FileTransferDestination);
        Assert.Equal("deploy@[::1]:app/", options.ToScpTarget("app/"));
    }
}
