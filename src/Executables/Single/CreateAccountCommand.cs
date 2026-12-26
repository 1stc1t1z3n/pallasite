using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Auth.Persistence;

namespace Pallasite.Single;

/// <summary>
/// <c>Pallasite.Single create-account [name]</c>: makes a player account in the database of the server, which starts no
/// server. The server has no registration of its own and <c>admin</c>/<c>admin</c> only works in Development.
/// </summary>
public static class CreateAccountCommand
{
    public const string Name = "create-account";

    public static async Task<int> RunAsync(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        using var host = SingleHost.CreateBuilder(["--Serilog:MinimumLevel:Default=Warning"]).Build();
        await SingleHost.MigrateAsync(host.Services);

        var name = args.Length > 1 ? args[1] : Ask("Account name: ", hidden: false);
        var password = Ask("Password (4 to 16 characters): ", hidden: true);
        if (Ask("Password again: ", hidden: true) != password)
        {
            await Console.Error.WriteLineAsync("The two passwords are not the same. No account was made.");
            return 1;
        }

        return await CreateAsync(host.Services, name, password, Console.Out);
    }

    /// <summary>The limits are those of the login packet and of what the client can type</summary>
    public static async Task<int> CreateAsync(IServiceProvider services, string name, string password, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(output);
        if (name.Length is < 2 or > 30 || !name.All(char.IsAsciiLetterOrDigit))
        {
            await output.WriteLineAsync("The name has 2 to 30 characters: letters without accents and digits. No account was made.");
            return 1;
        }

        if (password.Length is < 4 or > 16 || !password.All(c => c is > ' ' and <= '~'))
        {
            await output.WriteLineAsync("The password has 4 to 16 characters, without spaces or accents. No account was made.");
            return 1;
        }

        using var scope = services.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<IAccountManager>();
        if (await accounts.FindByNameAsync(name) is not null)
        {
            await output.WriteLineAsync($"The account {name} already exists. Nothing was changed.");
            return 1;
        }

        var deleteCode = RandomNumberGenerator.GetInt32(10_000_000).ToString("D7", System.Globalization.CultureInfo.InvariantCulture);
        await accounts.CreateAsync(name, password, $"{name}@localhost", deleteCode);
        await output.WriteLineAsync($"Account {name} created.");
        await output.WriteLineAsync($"Character delete code: {deleteCode} (write it down, the client asks for it to delete a character)");
        return 0;
    }

    private static string Ask(string question, bool hidden)
    {
        Console.Write(question);
        if (!hidden || Console.IsInputRedirected)
        {
            return Console.ReadLine()?.Trim() ?? "";
        }

        var typed = new StringBuilder();
        for (var key = Console.ReadKey(true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(true))
        {
            if (key.Key == ConsoleKey.Backspace) typed.Length = Math.Max(0, typed.Length - 1);
            else if (!char.IsControl(key.KeyChar)) typed.Append(key.KeyChar);
        }

        Console.WriteLine();
        return typed.ToString();
    }
}
