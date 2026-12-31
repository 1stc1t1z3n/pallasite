using System.Reflection;

namespace Pallasite;

/// <summary>
/// The command line of a server, before anything is started. An option that nobody knows stops here: a misspelt <c>--check-quests</c> would else start the
/// real server, which ignores what it does not know. What goes on: a setting, by its section (<c>--Game:Quests:RefuseBadTexts=true</c>, also with the value
/// after a space), and the few names without a section that .NET or this server read
/// </summary>
public static class HostArguments
{
    // the environment variables of the same names are not looked at here: Aspire and Docker give the settings that way
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "environment", "contentRoot", "applicationName", "AllowedHosts", "BufferSize",
        // what only a web host reads: the auth server, and the management one
        "urls", "http_ports", "https_ports", "https_port", "webroot", "preferHostingUrls", "detailedErrors", "shutdownTimeoutSeconds", "captureStartupErrors", "suppressStatusMessages",
        "startupAssembly", "hostingStartupAssemblies", "hostingStartupExcludeAssemblies", "preventHostingStartup",
    };

    /// <param name="args">The command line</param>
    /// <param name="output">Where a refusal is said</param>
    /// <param name="commands">What this program does in the place of starting, as it is written: said to who misspelt one. They were looked for before</param>
    /// <returns>The exit code, or null when the server may start</returns>
    public static int? Check(string[] args, TextWriter output, params string[] commands)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(commands);
        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i].Split('=')[0];
            if (name is "--help" or "--version")
            {
                output.WriteLine(name == "--help" ? List() : Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
                return 0;
            }

            if (!name.StartsWith("--", StringComparison.Ordinal))
            {
                // .NET reads nothing from these, so they are left alone, but for a command of ours with other signs before it, or none
                if (!Array.Exists(commands, c => string.Equals(c.TrimStart('-'), name.TrimStart('-', '\u2013', '\u2014', '/'), StringComparison.OrdinalIgnoreCase))) continue;
            }
            else if (name.Length == 2) continue;
            else if (name.Contains(':', StringComparison.Ordinal) || Known.Contains(name[2..]) || name.StartsWith("--OTEL_", StringComparison.OrdinalIgnoreCase))
            {
                if (name.Length == args[i].Length) i++; // its value is the next one, whatever it looks like: .NET reads it so
                continue;
            }

            // the name only: a value may be a password
            output.WriteLine($"'{name}' is not an option of this server, or cannot stand here, so nothing was started.");
            output.WriteLine(List());
            return 1;
        }

        return null;

        string List() => $"{(commands.Length == 0 ? "" : $"In the place of starting: {string.Join(", ", commands)}.\n")}To start with other settings: --Section:Name=value, such as --Hosting:Port=13001, or one of {string.Join(", ", Known.Select(k => $"--{k}"))}.";
    }
}
