#:project ../../src/Tools/Pallasite.HeadlessClient/Pallasite.HeadlessClient.csproj
#:property PublishAot=false
// dotnet run .github/scripts/try-login.cs -- <account> [character], with the password on the input: logs in to the server of this machine
// (ports 11002 and 13001), makes and selects the character when one is named, and says the characters of the account
using System.Net;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.HeadlessClient;

var password = Console.ReadLine() ?? "";
try
{
    await using var client = await HeadlessClient.ConnectAsync(new IPEndPoint(IPAddress.Loopback, 11002), null, args[0], password);
    if (args.Length > 1)
    {
        await client.CreateOrSelectCharacterAsync(args[1], EPlayerClassGendered.WARRIOR_MALE, EEmpire.SHINSOO);
    }

    Console.WriteLine("characters: " + string.Join(' ', client.Characters.CharacterList.Where(c => c.Id != 0).Select(c => c.Name)));
    return 0;
}
catch (InvalidOperationException e)
{
    Console.WriteLine(e.Message);
    return 1;
}
