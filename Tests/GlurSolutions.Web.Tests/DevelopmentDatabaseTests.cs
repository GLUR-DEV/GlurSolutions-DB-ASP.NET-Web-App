using GlurSolutions.Web.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace GlurSolutions.Web.Tests;

/// <summary>A development copy never connects to the live database by accident (audit item H4).</summary>
public class DevelopmentDatabaseTests
{
    private const string Remote = "tcp:example.database.windows.net,1433";

    [Theory]
    [InlineData(@"(localdb)\MSSQLLocalDB", true)]
    [InlineData(@"np:\\.\pipe\LOCALDB#1234\tsql\query", true)]     // how the DevAssist screenshot setup connects
    [InlineData(@".\SQLEXPRESS", true)]
    [InlineData("(local)", true)]
    [InlineData("tcp:localhost,1433", true)]
    [InlineData("127.0.0.1,1433", true)]
    [InlineData(Remote, false)]
    [InlineData(@"np:\\server\pipe\sql\query", false)]
    [InlineData("localhost.example.com", false)]
    [InlineData("192.168.1.20", false)]
    [InlineData("", false)]
    public void Knows_which_servers_are_this_computer(string server, bool expected) =>
        Assert.Equal(expected, DevelopmentDatabase.IsLocal(server));

    [Theory]
    [InlineData("Development", Remote, null, true)]
    [InlineData("Development", Remote, "false", true)]
    [InlineData("Development", Remote, "true", false)]
    [InlineData("Development", @"(localdb)\MSSQLLocalDB", null, false)]
    [InlineData("Production", Remote, null, false)]
    public void Only_stops_a_development_copy_with_a_remote_database(string environment, string server, string? allow, bool stops)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection([new(DevelopmentDatabase.AllowRemoteSetting, allow)]).Build();
        var error = Record.Exception(() => DevelopmentDatabase.Check(
            new HostingEnvironment { EnvironmentName = environment }, cfg, new SqlConnectionStringBuilder { DataSource = server, Password = "hidden" }));

        Assert.Equal(stops, error is InvalidOperationException);
        Assert.DoesNotContain("hidden", error?.Message ?? "");
    }
}
