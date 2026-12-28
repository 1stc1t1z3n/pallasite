using Auth.Tests.Extensions;
using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.Auth.Email;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Auth.Persistence.Extensions;
using Pallasite.Caching;
using Pallasite.Tests;
using Xunit;

#pragma warning disable VSTHRD003 // the tasks awaited here are the ones this test holds open
namespace Auth.Tests;

/// <summary>Two login servers on one database: a waiting mail is sent by one of them, on the three providers</summary>
public class EmailClaimTests(TestDatabases databases)
{
    public static TheoryData<DatabaseProvider> All => TestDatabases.All;

    /// <summary>Holds the first send open until the test lets it go</summary>
    private sealed class HeldSender : IEmailSender
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Sends;
        public bool Fails;

        public async Task SendAsync(EmailMessage message, CancellationToken token)
        {
            if (Interlocked.Increment(ref Sends) > 1) return;
            Started.SetResult();
            await Release.Task.WaitAsync(token);
            if (Fails) throw new InvalidOperationException("the send failed");
        }
    }

    private async Task<ServiceProvider> ServicesAsync(DatabaseProvider provider, IStaffAccounts staff, CancellationToken ct)
    {
        var connectionString = await databases.CreateAsync(provider);
        var services = new ServiceCollection()
            .AddPallasiteTestLogger()
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddSingleton(Substitute.For<ICacheManager>())
            .AddSingleton(staff)
            .AddAuthDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_AUTH, o =>
            {
                o.ConnectionString = connectionString;
                o.Provider = provider;
            })
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync(ct);
        return services;
    }

    private static EmailOutboxWorker WorkerOf(IServiceProvider services, IEmailSender sender) => new(services.GetRequiredService<IServiceScopeFactory>(),
        sender, services.GetRequiredService<IConfiguration>(), NullLogger<EmailOutboxWorker>.Instance);

    [Theory]
    [MemberData(nameof(All))]
    public async Task AForgottenPasswordBeingHandled_GetsOneCodeAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var staff = Substitute.For<IStaffAccounts>();
        // the first look is held open, with the request in its hands
        staff.IsStaffAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref calls) > 1) return Task.FromResult<bool?>(false);
            asked.SetResult();
            return answer.Task;
        });
        await using var services = await ServicesAsync(provider, staff, ct);
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            db.Accounts.Add(new Account { Id = Guid.NewGuid(), Username = "esquecido", Email = "e@exemplo.pt", DeleteCode = "1234567", Status = 1, Password = "x", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
            db.PasswordResetRequests.Add(new PasswordResetRequest { Id = Guid.NewGuid(), Identifier = "esquecido", Language = "pt", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        var sender = new HeldSender();
        sender.Release.SetResult();
        using var one = WorkerOf(services, sender);
        using var other = WorkerOf(services, sender);
        var first = one.SendDueAsync(ct);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        await other.SendDueAsync(ct);
        answer.SetResult(false);
        await first;
        await other.SendDueAsync(ct);

        await using var read = services.CreateAsyncScope();
        (await read.ServiceProvider.GetRequiredService<AuthDbContext>().AccountCodes.CountAsync(ct)).Should().Be(1);
        sender.Sends.Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task AMailBeingSent_IsLeftToItsSender_UntilItsClaimRunsOutAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = await ServicesAsync(provider, Substitute.For<IStaffAccounts>(), ct);
        var now = DateTime.UtcNow;
        var waiting = new EmailOutboxEntry { Id = Guid.NewGuid(), Recipient = "a@exemplo.pt", Subject = "s", Body = "b", CreatedAt = now.AddMinutes(-2), NextAttemptAt = now.AddMinutes(-1) };
        // claimed by a process that may still be sending it
        var held = new EmailOutboxEntry { Id = Guid.NewGuid(), Recipient = "b@exemplo.pt", Subject = "s", Body = "b", CreatedAt = now.AddMinutes(-1), NextAttemptAt = now.AddMinutes(-1), ClaimedBy = Guid.NewGuid(), ClaimedUntil = now.AddMinutes(3) };
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            db.EmailOutbox.AddRange(waiting, held);
            await db.SaveChangesAsync(ct);
        }

        var sender = new HeldSender();
        using var one = WorkerOf(services, sender);
        using var other = WorkerOf(services, sender); // a second login server
        var first = one.SendDueAsync(ct);
        await sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        await other.SendDueAsync(ct); // while the first is still sending
        sender.Sends.Should().Be(1);
        sender.Release.SetResult();
        await first;

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            var sent = await db.EmailOutbox.AsNoTracking().SingleAsync(x => x.Id == waiting.Id, ct);
            (sent.SentAt, sent.ClaimedBy, sent.ClaimedUntil, sent.Body).Should().Match<(DateTime?, Guid?, DateTime?, string)>(x => x.Item1 != null && x.Item2 == null && x.Item3 == null && x.Item4 == "");
            // the process that held the other one died: its time is over
            await db.EmailOutbox.Where(x => x.Id == held.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ClaimedUntil, now.AddMinutes(-1)), ct);
        }

        await other.SendDueAsync(ct);
        sender.Sends.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task ASenderWhoseClaimWasTaken_WritesNothingOverTheNewOwnerAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = await ServicesAsync(provider, Substitute.For<IStaffAccounts>(), ct);
        var row = await WaitingMailAsync(services, ct);
        var sender = new HeldSender { Fails = true };
        using var one = WorkerOf(services, sender);
        var first = one.SendDueAsync(ct);
        await sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        var other = Guid.NewGuid(); // its claim ran out and another login server took the mail, while it was still sending
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await db.EmailOutbox.Where(x => x.Id == row).ExecuteUpdateAsync(s => s.SetProperty(x => x.ClaimedBy, other), ct);
        sender.Release.SetResult();
        await first;

        var after = await db.EmailOutbox.AsNoTracking().SingleAsync(x => x.Id == row, ct);
        after.ClaimedBy.Should().Be(other);
        after.ClaimedUntil.Should().NotBeNull();
        (after.Attempts, after.SentAt, after.Body).Should().Be((0, null, "b"));
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task AStop_GivesTheClaimBackAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = await ServicesAsync(provider, Substitute.For<IStaffAccounts>(), ct);
        var row = await WaitingMailAsync(services, ct);
        var sender = new HeldSender();
        using var one = WorkerOf(services, sender);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var first = one.SendDueAsync(stop.Token);
        await sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        await stop.CancelAsync();
        await FluentActions.Awaiting(() => first).Should().ThrowAsync<OperationCanceledException>();

        await using var scope = services.CreateAsyncScope();
        var after = await scope.ServiceProvider.GetRequiredService<AuthDbContext>().EmailOutbox.AsNoTracking().SingleAsync(x => x.Id == row, ct);
        (after.ClaimedBy, after.ClaimedUntil, after.Attempts, after.SentAt, after.Body).Should().Be((null, null, 0, null, "b"));
    }

    private static async Task<Guid> WaitingMailAsync(IServiceProvider services, CancellationToken ct)
    {
        var at = DateTime.UtcNow.AddMinutes(-1);
        var row = new EmailOutboxEntry { Id = Guid.NewGuid(), Recipient = "a@exemplo.pt", Subject = "s", Body = "b", CreatedAt = at, NextAttemptAt = at };
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        db.EmailOutbox.Add(row);
        await db.SaveChangesAsync(ct);
        return row.Id;
    }

    /// <summary>The claim counts on this: a send past its limit is given up, also when the mail server says nothing</summary>
    [Fact]
    public async Task TheSmtpSender_GivesUpWhenItsTokenIsCancelledAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        using var silent = new TcpListener(IPAddress.Loopback, 0); // takes the connection and never answers
        silent.Start();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:Smtp:Host"] = "127.0.0.1",
            ["Email:Smtp:Port"] = ((IPEndPoint)silent.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Email:Smtp:From"] = "s@exemplo.pt",
        }).Build();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(1));
        var send = new SmtpEmailSender(configuration).SendAsync(new EmailMessage("a@exemplo.pt", "s", "b"), limit.Token);

        await FluentActions.Awaiting(() => send.WaitAsync(TimeSpan.FromSeconds(20), ct)).Should().ThrowAsync<OperationCanceledException>();
    }
}
