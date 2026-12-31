using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Microsoft.Extensions.Options;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.KingdomWar;
using Pallasite.Game.World;
using Xunit;

namespace E2E;

/// <summary>What only a realm can refuse in <c>kingdom-war.json</c> (docs/design/combat/kingdom-war.md, section 8). The ground is the test realm's</summary>
public class KingdomWarFileTests
{
    internal const uint Administrator = 9105, Seal = 9106;

    internal const string Access = "war_access", Holy = "war_holy";
    private const int MeterX = 100, MeterY = 100;

    /// <summary>Two maps of their own for the war, closed, away from the test realm's start</summary>
    internal static readonly string[] WarMaps = [$"{Access} 2048000 0 4 4", $"{Holy} 2252800 0 4 4"];

    /// <summary>Blocked ground from 500 m east on the access map, nowhere else</summary>
    private sealed class Wall : IMapAttributeProvider
    {
        public Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth,
            uint mapHeight, CancellationToken cancellationToken = default) => Task.FromResult<IMapAttributeSet?>(new Set());

        private sealed class Set : IMapAttributeSet
        {
            public EMapAttributes GetAttributesAt(Coordinates coords) => coords.X is >= 2_098_000 and < 2_150_400 ? EMapAttributes.BLOCK : EMapAttributes.NONE;
        }
    }

    private static string Ground(string at, bool listed)
    {
        var monsters = listed ? $$""" "monsters": [ { "monster": {{TestServer.WildDog}}, {{at}} } ],""" : "";
        return $$"""
            { "map": "{{Access}}", "entry": {{{at}}},{{monsters}}
              "boss": { "monster": {{TestServer.WildDog}}, {{at}} }, "seal": { "npc": {{Seal}}, {{at}} } }
            """;
    }

    internal static string Json(bool listed = true)
    {
        var at = $"\"x\": {MeterX}, \"y\": {MeterY}";
        return $$"""
            { "npc": {{Administrator}}, "keyItem": {{TestServer.UselessItem}},
              "access": { "shinsoo": {{Ground(at, listed)}}, "chunjo": {{Ground(at, listed)}}, "jinno": {{Ground(at, listed)}} },
              "holyLand": { "map": "{{Holy}}", "start": { "shinsoo": {{{at}}}, "chunjo": {{{at}}}, "jinno": {{{at}}} },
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
            MoreMaps = WarMaps,
            ReplaceServices = s => s.AddSingleton<IMapAttributeProvider, Wall>(),
            GameSettings = o =>
            {
                o.KingdomWar.Enabled = true;
                o.Maps.Closed = [Access, Holy];
            },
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
            Holy_(land with { Map = "nowhere" }, "holyLand.map*no map");
            Holy_(land with { Start = land.Start! with { Jinno = new(100_000, MeterY) } }, "holyLand.start.jinno is outside");
            Holy_(land with { Monsters = [new(Seal, MeterX, MeterY)] }, "holyLand.monsters*no monster");
            Holy_(land with { Boss = new(Seal, MeterX, MeterY) }, "holyLand.boss*no monster");

            Chunjo(ground with { Monsters = [new(TestServer.WildDog, 600, MeterY)] }, "access.chunjo.monsters*cannot be walked");
            Chunjo(ground with { Boss = new(TestServer.WildDog, 600, MeterY) }, "access.chunjo.boss*cannot be walked");
            Chunjo(ground with { Map = Holy }, "holyLand.map*access ground");
            Holy_(land with { Map = TestServer.MapName }, "holyLand.map*not in Game:Maps:Closed");
            var closed = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Maps.Closed;
            closed.Add(TestServer.MapName);
            Holy_(land with { Map = TestServer.MapName }, "holyLand.map*kingdom starts");
            closed.Remove(TestServer.MapName);
            var dungeonKey = () => war.CheckKeyItem(new HashSet<uint>(), [TestServer.UselessItem]);
            dungeonKey.Should().Throw<FatalLoadException>().WithMessage("*key of a dungeon*");

            var taken = () => war.CheckKeyItem(new HashSet<uint> { TestServer.UselessItem });
            taken.Should().Throw<FatalLoadException>().WithMessage("*number of its own*");
        });

        void Chunjo(AccessGround changed, string why) => Refused(good with { Access = good.Access! with { Chunjo = changed } }, why);
        void Holy_(HolyLand changed, string why) => Refused(good with { HolyLand = changed }, why);

        void Refused(KingdomWarFile file, string why)
        {
            war.File = file;
            var check = () => war.Validate(world, monsters, items, server.Services.GetRequiredService<DungeonManager>());
            check.Should().Throw<FatalLoadException>().WithMessage($"*{why}*");
            war.File = good;
        }
    }
}
