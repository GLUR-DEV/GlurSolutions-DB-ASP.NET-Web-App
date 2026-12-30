using Microsoft.Data.SqlClient;

namespace GlurSolutions.Web.Data;

/// <summary>Keeps a copy of the app on a developer's computer away from the live database. In Development the app updates the
/// database's structure on start-up and every save goes straight in, so a live connection string in the user secrets
/// would change the live content.</summary>
public static class DevelopmentDatabase
{
    public const string AllowRemoteSetting = "Database:AllowRemote";

    /// <summary>Stops the app before its first connection when it runs in Development with a database on another computer.</summary>
    public static void Check(IHostEnvironment environment, IConfiguration cfg, SqlConnectionStringBuilder connection)
    {
        if (!environment.IsDevelopment() || IsLocal(connection.DataSource) || cfg.GetValue<bool>(AllowRemoteSetting)) return;
        throw new InvalidOperationException(
            $"Stopped before connecting: this development copy is set to use the database on \"{connection.DataSource}\", which is not on this computer. " +
            "It may be the live one. To use LocalDB, run: dotnet user-secrets remove \"ConnectionStrings:DefaultConnection\". " +
            $"To use the remote database on purpose, set {AllowRemoteSetting} to true (see README).");
    }

    /// <summary>Whether a connection string's server is this computer, e.g. "(localdb)\MSSQLLocalDB", ".\SQLEXPRESS" or "tcp:localhost,1433".</summary>
    public static bool IsLocal(string dataSource)
    {
        var server = dataSource.Trim();
        foreach (var protocol in new[] { "tcp:", "np:", "lpc:", "admin:" })
            if (server.StartsWith(protocol, StringComparison.OrdinalIgnoreCase)) server = server[protocol.Length..].Trim();

        // A named pipe is \\computer\pipe\...; anything else is computer\instance,port
        if (server.StartsWith(@"\\", StringComparison.Ordinal)) server = server[2..];
        server = server.Split('\\', ',')[0].Trim();

        return new[] { "(localdb)", "(local)", ".", "localhost", "127.0.0.1", "::1", "[::1]", Environment.MachineName }
            .Contains(server, StringComparer.OrdinalIgnoreCase);
    }
}
