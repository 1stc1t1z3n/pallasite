using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>S2-122: the record of a staff command says what it changed. The events have their checks with their own tests</summary>
public sealed class GmCommandChangeTests
{
    [Fact]
    public async Task EveryCommandThatChangesAnAccountOrMoney_LeavesWhatItChangedInItsLineAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (staff, character) = await server.EnterGameAsync("registo", "Registo", ct);
        await using var _s = staff;
        var (target, _) = await server.EnterGameAsync("alvo", "Alvo", ct);
        await using var _t = target;
        // the rank that lets him sanction is read from the database, what he may type from the entity
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionUsers.Add(new PermUser { GroupId = PermGroup.OperatorGroup, PlayerId = character.Id });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => server.Player("Registo").Groups.Add(PermGroup.OperatorGroup));
        var (me, account) = (Guid.Empty, Guid.Empty);
        await server.OnTheTickAsync(() => (me, account) = (server.Player("Registo").Player.AccountId, server.Player("Alvo").Player.AccountId));

        Task<string> RunAsync(string line) => RunAsStaffAsync(server, staff, line, ct);

        (await RunAsync("/gold 500 Alvo")).Should().Be("Alvo: yang 0 -> 500");
        (await RunAsync("/set Alvo gold 100")).Should().Be("Alvo: yang 500 -> 100");
        (await RunAsync("/set Alvo align 50")).Should().StartWith("Alvo: alignment 0 -> ");
        (await RunAsync("/level 3 Alvo")).Should().Be("Alvo: level 1 -> 3");
        (await RunAsync("/advance Alvo 1")).Should().Be("Alvo: level 3 -> 4");
        (await RunAsync("/exp 10 Alvo")).Should().StartWith("Alvo: exp ").And.Contain(", level 4 -> ");
        (await RunAsync($"/give Alvo {TestServer.Sword} 1")).Should().Be($"Alvo: given item {TestServer.Sword} x1");
        (await RunAsync($"/item {TestServer.Sword} 1")).Should().Be($"Registo: given item {TestServer.Sword} x1");
        (await RunAsync("/ipurge")).Should().StartWith("Registo: destroyed ").And.Contain($"{TestServer.Sword} x1");
        (await RunAsync("/horse 1")).Should().Contain("Registo: horse level 0 -> 1");
        (await RunAsync("/full_set Alvo")).Should().Contain("Alvo: given items");
        (await RunAsync("/eventflag sino_tocado 3")).Should().Be("flag sino_tocado: 0 -> 3");
        (await RunAsync("/eventflag sino_tocado")).Should().BeEmpty("reading changes nothing");
        (await RunAsync("/makeguild Registos")).Should().BeEmpty();
        (await RunAsync("/deleteguild Registos")).Should().StartWith("guild Registos (#").And.EndWith(") removed, 0 yang in its vault");

        (await RunAsync("/market_review alvo hold \"motivo escrito\"")).Should().Be($"account {account}: hold none -> held");
        (await RunAsync("/market_review alvo release \"outro motivo\"")).Should()
            .StartWith($"account {account}: hold by {me} at ").And.EndWith(" -> none").And.NotContain("motivo");
        (await RunAsync("/mute alvo 10 \"barulho\"")).Should().StartWith($"account {account}: MUTE until 2");
        (await RunAsync("/lift alvo")).Should().Be($"account {account}: 1 sanctions lifted");
        (await RunAsync("/suspend alvo 0 \"teste\"")).Should().Be($"account {account}: SUSPEND until lifted");
        (await RunAsync("/ban alvo \"teste\"")).Should().Be($"account {account}: BAN until lifted");
    }

    /// <summary>Types the command and returns what its line says it changed, once the line is written</summary>
    private static async Task<string> RunAsStaffAsync(TestServer server, Client staff, string line, CancellationToken ct)
    {
        var last = (await LinesAsync(server, ct)).Select(x => x.Id).DefaultIfEmpty().Max();
        await staff.ChatAsync(line, ct);
        GmCommandLogEntry? written = null;
        await TestServer.WaitUntilAsync(async () => (written = (await LinesAsync(server, ct)).FirstOrDefault(x => x.Id > last)) is not null,
            $"the line of {line}", ct);
        return written!.Detail ?? "";
    }

    internal static async Task<List<GmCommandLogEntry>> LinesAsync(TestServer server, CancellationToken ct)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().GmCommandLog.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
    }

    /// <summary>Waits until a line of this command says this</summary>
    internal static Task SaysAsync(TestServer server, string command, string detail, CancellationToken ct) => TestServer.WaitUntilAsync(
        async () => (await LinesAsync(server, ct)).Any(x => x.Command == command && x.Detail?.Contains(detail, StringComparison.Ordinal) == true), $"/{command}: {detail}", ct);
}
