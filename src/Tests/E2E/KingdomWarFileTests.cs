using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.KingdomWar;
using Pallasite.Game.World;
using Xunit;

namespace E2E;

/// <summary>What only a realm can refuse in <c>kingdom-war.json</c> (docs/design/kingdom-war.md, section 8). The ground is the test realm's</summary>
public class KingdomWarFileTests
{
    private const uint Administrator = 9105, Seal = 9106;

    private const int MeterX = (TestServer.StartX - 409_600) / 100, MeterY = (TestServer.StartY - 896_000) / 100;

    private static string Ground(string at) => $$"""
        { "map": "{{TestServer.MapName}}", "entry": {{{at}}}, "monsters": [ { "monster": {{TestServer.WildDog}}, {{at}} } ],
          "boss": { "monster": {{TestServer.WildDog}}, {{at}} }, "seal": { "npc": {{Seal}}, {{at}} } }
        """;

    private static string Json()
    {
        var at = $"\"x\": {MeterX}, \"y\": {MeterY}";
        return $$"""
            { "npc": {{Administrator}}, "keyItem": {{TestServer.UselessItem}},
              "access": { "shinsoo": {{Ground(at)}}, "chunjo": {{Ground(at)}}, "jinno": {{Ground(at)}} },
              "holyLand": { "map": "{{TestServer.MapName}}", "start": { "shinsoo": {{{at}}}, "chunjo": {{{at}}}, "jinno": {{{at}}} },
                "monsters": [ { "monster": {{TestServer.WildDog}}, {{at}} } ], "respawnSeconds": 90, "boss": { "monster": {{TestServer.WildDog}}, {{at}} } } }
            """;
    }

    [Fact]
    public async Task AGoodFileStartsTheServer_AndWhatTheRealmHasNotStopsItAsync()
    {
        await using var server = new TestServer
        {
            Npcs = [Administrator, Seal],
            KingdomWar = Json(),
            GameSettings = o => o.KingdomWar.Enabled = true,
        };
        await server.InitializeAsync();
        var war = server.Services.GetRequiredService<KingdomWarService>();
        var (world, monsters, items) = (server.Services.GetRequiredService<IWorld>(), server.Services.GetRequiredService<IMonsterManager>(),
            server.Services.GetRequiredService<IItemManager>());
        var good = war.File!;
        var (ground, land) = (good.Access!.Chunjo!, good.HolyLand!);

        await server.OnTheTickAsync(() =>
        {
            Refused(good with { Npc = TestServer.WildDog }, "npc is*no NPC");
            Refused(good with { KeyItem = 999_999 }, "not in item_proto");
            Refused(good with { KeyItem = TestServer.Sword }, "larger than one cell");
            Chunjo(ground with { Map = "nowhere" }, "access.chunjo.map*no map nowhere");
            Chunjo(ground with { Entry = new(100_000, MeterY) }, "access.chunjo.entry is outside");
            Chunjo(ground with { Monsters = [new(Seal, MeterX, MeterY)] }, "access.chunjo.monsters*no monster");
            Chunjo(ground with { Monsters = [new(TestServer.WildDog, 100_000, MeterY)] }, "access.chunjo.monsters is outside");
            Chunjo(ground with { Boss = new(999_999, MeterX, MeterY) }, "access.chunjo.boss*no monster");
            Chunjo(ground with { Seal = new(TestServer.WildDog, MeterX, MeterY) }, "access.chunjo.seal.npc*no NPC");
            Chunjo(ground with { Seal = new(Seal, 100_000, MeterY) }, "access.chunjo.seal is outside");
            Holy(land with { Map = "nowhere" }, "holyLand.map*no map");
            Holy(land with { Start = land.Start! with { Jinno = new(100_000, MeterY) } }, "holyLand.start.jinno is outside");
            Holy(land with { Monsters = [new(Seal, MeterX, MeterY)] }, "holyLand.monsters*no monster");
            Holy(land with { Boss = new(Seal, MeterX, MeterY) }, "holyLand.boss*no monster");

            var taken = () => war.CheckKeyItem(new HashSet<uint> { TestServer.UselessItem });
            taken.Should().Throw<FatalLoadException>().WithMessage("*number of its own*");
        });

        void Chunjo(AccessGround changed, string why) => Refused(good with { Access = good.Access! with { Chunjo = changed } }, why);
        void Holy(HolyLand changed, string why) => Refused(good with { HolyLand = changed }, why);

        void Refused(KingdomWarFile file, string why)
        {
            war.File = file;
            var check = () => war.Validate(world, monsters, items);
            check.Should().Throw<FatalLoadException>().WithMessage($"*{why}*");
            war.File = good;
        }
    }
}
