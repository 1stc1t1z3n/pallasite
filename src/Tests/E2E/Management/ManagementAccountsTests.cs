#pragma warning disable CA2000 // tests: the clients live as long as the test
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.Management;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Services;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Auth.Email;
using Pallasite.Auth.Packets;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Cache;
using Pallasite.Core.Networking;
using Pallasite.Core.Packets;
using Pallasite.HeadlessClient;
using Xunit;
using Client = Pallasite.HeadlessClient.HeadlessClient;

namespace E2E;

/// <summary>ADR-007, the account of the player: whoever holds only the site credential cannot take an account over; the login server asks for the proof</summary>
public sealed partial class ManagementAccountsTests : IDisposable
{
    private const string Site = "site-credential-0123456789abcdefghijk";
    private const string Read = "read-credential-0123456789abcdefghijk";
    private const string Command = "command-credential-0123456789abcdefghij";
    private const string Old = "palavra-passe1", New = "nova-palavra-2";

    private readonly string _mail = Path.Combine(Path.GetTempPath(), "qcx-mail-" + Guid.NewGuid().ToString("N"));
    private int _port, _next;

    public void Dispose()
    {
        if (Directory.Exists(_mail)) Directory.Delete(_mail, true);
    }

    [GeneratedRegex(@"\b\d{8}\b")]
    private static partial Regex CodeRule();

    private async Task<TestServer> StartAsync(bool email = true, Action<string, HostingOptions>? hosting = null, Action<IServiceCollection>? replace = null,
        string? secret = null)
    {
        var config = new Dictionary<string, string?>
        {
            ["Management:Address"] = "http://127.0.0.1:0", // the system gives a free port when it binds
            ["Management:Credentials:Site"] = Site,
            ["Management:Credentials:Read"] = Read,
            ["Management:Credentials:Command"] = Command,
        };
        if (email) config["Email:Folder"] = _mail;
        if (secret is not null) config["Auth:Credential"] = secret;
        config["Email:Outbox:PollMilliseconds"] = "100"; // the test waits for the worker, it need not wait for its 2 s
        var server = new TestServer
        {
            Configuration = config,
            ReplaceServices = replace ?? (_ => { }),
            Hosting = (mode, o) =>
            {
                if (mode == HostingOptions.MODE_AUTH) o.MaxLoginFailuresPerIp = 10_000;
                hosting?.Invoke(mode, o);
            },
        };
        await server.InitializeAsync();
        _port = server.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<Pallasite.Management.ManagementServer>().Single().Port!.Value;
        return server;
    }

    private HttpClient Http(string credential)
    {
        var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        return http;
    }

    private string Address() => "192.0.2." + ++_next;

    /// <summary>The "result" of an answer; one that is not a 200 with a body says its status and headers</summary>
    private static async Task<string> ResultAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (response.StatusCode != System.Net.HttpStatusCode.OK || body.Length == 0)
        {
            throw new InvalidOperationException($"{response.RequestMessage?.RequestUri?.AbsolutePath} answered {(int)response.StatusCode}, " +
                $"body '{body}', headers: {response.Headers}{response.Content.Headers}");
        }

        return JsonSerializer.Deserialize<JsonElement>(body).GetProperty("result").GetString()!;
    }

    private sealed class Failing : IManagementModule
    {
        public void Map(ManagementRoutes routes) =>
            routes.Get("/test/failing", ManagementScope.Site, _ => throw new InvalidOperationException("gm@secret.test is taken", new TimeoutException("db.secret.test did not answer")));
    }

    /// <summary>The management HTTP has no log of its own: a handler that fails must still leave a line in the server's</summary>
    [Fact]
    public async Task AHandlerThatFails_Answers500_AndTheServerLogSaysSoAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var whole = new Whole();
        await using var server = await StartAsync(replace: services => services.AddSingleton<IManagementModule, Failing>()
            .AddSingleton<ILoggerProvider>(whole));
        using var site = Http(Site);

        using var response = await site.GetAsync("/management/v1/test/failing", ct);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.InternalServerError);
        whole.Lines.Should().ContainSingle(x => x.Contains("GET /management/v1/test/failing failed", StringComparison.Ordinal))
            .Which.Should().Contain("System.InvalidOperationException < System.TimeoutException").And.Contain(nameof(Failing));
        whole.Lines.Should().NotContain(x => x.Contains("secret.test", StringComparison.Ordinal), "a message may hold an email or a host");
    }

    /// <summary>A log as a file would have it: the line and the exception object written whole</summary>
    private sealed class Whole : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }

    private async Task<string> RegisterAsync(HttpClient site, string name, string email, string password, CancellationToken ct, string? language = null) =>
        await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts", new { userName = name, email, password, playerAddress = Address(), language }, ct), ct);

    /// <summary>
    /// The nth email sent to this address (the worker writes them to a folder), waiting for it. With <paramref name="withCode"/> the notices are
    /// not counted: the notice of a change is sent after the next code's mail when the worker takes that request in a pass that began before the
    /// change
    /// </summary>
    private async Task<string> MailAsync(string to, int nth, CancellationToken ct, bool withCode = false)
    {
        for (var i = 0; i < 100; i++)
        {
            var mails = Directory.Exists(_mail)
                ? Directory.GetFiles(_mail, "*.txt").Order(StringComparer.Ordinal).Select(File.ReadAllText).Where(t => t.StartsWith("To: " + to + "\n", StringComparison.Ordinal) && (!withCode || CodeRule().IsMatch(t))).ToList() : [];
            if (mails.Count >= nth) return mails[nth - 1];
            await Task.Delay(100, ct);
        }

        throw new TimeoutException("no email for " + to);
    }

    private int Mails(string to) => Directory.Exists(_mail)
        ? Directory.GetFiles(_mail, "*.txt").Select(File.ReadAllText).Count(t => t.StartsWith("To: " + to + "\n", StringComparison.Ordinal)) : 0;

    private static string Code(string mail) => CodeRule().Match(mail).Value;

    private static async Task<string> LoginAsync(TestServer server, string name, string password, CancellationToken ct)
    {
        await using var auth = await PacketConnection.ConnectAsync("auth", server.Auth, Client.GetPacketReader(HostingOptions.MODE_AUTH),
            (_, _, _) => { }, Client.DefaultTimeout, ct);
        await auth.WaitForAsync<GcPhase>(p => p.Phase == EPhase.AUTH, Client.DefaultTimeout, ct);
        await auth.SendAsync(new LoginRequest { Username = name, Password = password, EncryptKey = new uint[4] }, ct);
        var reply = await auth.WaitForAsync<object>(p => p is LoginSuccess or LoginFailed, Client.DefaultTimeout, ct);
        return reply is LoginFailed failed ? failed.Status : "OK";
    }

    private static async Task<Guid> AccountIdAsync(TestServer server, string name)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync(name))!.Id;
    }

    [Fact]
    public async Task TheOwner_SeesTheLoginsAndThePersonalDataOfTheAccount_AndNobodyWithoutTheSiteCredentialAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await server.CreateAccountAsync("acessos");
        var id = await AccountIdAsync(server, "acessos");
        (await LoginAsync(server, "acessos", "errada-1", ct)).Should().NotBe("OK");
        (await LoginAsync(server, "acessos", TestServer.Password, ct)).Should().Be("OK");
        using var site = Http(Site);
        using var read = Http(Read);

        // the login answered first; the rows follow from the recorder
        List<JsonElement> logins = [];
        for (var i = 0; i < 100 && logins.Count < 2; i++)
        {
            logins = (await site.GetFromJsonAsync<JsonElement>($"/management/v1/accounts/mine/{id}/logins", ct)).EnumerateArray().ToList();
            if (logins.Count < 2) await Task.Delay(100, ct);
        }

        logins.Select(l => l.GetProperty("result").GetString()).Should().Equal("ok", "wrong-password"); // newest first
        (await site.GetFromJsonAsync<JsonElement>($"/management/v1/accounts/mine/{id}/logins?max=1", ct)).GetArrayLength().Should().Be(1);

        // the site's credential alone reads no email: the password of the account is checked here
        async Task<HttpResponseMessage> AskAsync(HttpClient http, Guid account, string password) =>
            await http.PostAsJsonAsync($"/management/v1/accounts/mine/{account}/personal-data", new { password, playerAddress = "198.51.100.7" }, ct);
        (await site.GetAsync($"/management/v1/accounts/mine/{id}/personal-data", ct)).IsSuccessStatusCode.Should().BeFalse();
        var wrong = await (await AskAsync(site, id, "errada-2")).Content.ReadAsStringAsync(ct);
        wrong.Should().Contain("wrong-password").And.NotContain("@");
        (await AskAsync(site, id, "")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var text = await (await AskAsync(site, id, TestServer.Password)).Content.ReadAsStringAsync(ct);
        JsonDocument.Parse(text).RootElement.GetProperty("result").GetString().Should().Be("ok");
        var data = JsonDocument.Parse(text).RootElement.GetProperty("data");
        data.GetProperty("id").GetGuid().Should().Be(id);
        data.GetProperty("events")[0].GetProperty("kind").GetString().Should().Be("personal-data-read"); // the owner sees that it was done
        data.GetProperty("userName").GetString().Should().Be("acessos");
        data.GetProperty("email").GetString().Should().Contain("@").And.NotContain("*"); // the owner's own email, whole
        data.GetProperty("lastLoginUtc").GetDateTime().Should().BeAfter(DateTime.UtcNow.AddMinutes(-5));
        data.GetProperty("logins").GetArrayLength().Should().Be(2);
        text.Should().NotContainEquivalentOf("\"password\":").And.NotContainEquivalentOf("deleteCode").And.NotContain("$2").And.NotContainEquivalentOf("address");

        // the last login does not depend on how many wrong ones came after it: 120 newer wrong passwords do not hide it
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var auth = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            auth.AccountLogins.AddRange(Enumerable.Range(1, 120).Select(i => new AccountLogin
                { Id = Guid.NewGuid(), AccountId = id, At = DateTime.UtcNow.AddMinutes(i), Succeeded = false }));
            await auth.SaveChangesAsync(ct);
        }

        var later = JsonDocument.Parse(await (await AskAsync(site, id, TestServer.Password)).Content.ReadAsStringAsync(ct)).RootElement.GetProperty("data");
        later.GetProperty("logins").GetArrayLength().Should().Be(100);
        later.GetProperty("lastLoginUtc").GetDateTime().Should().BeBefore(DateTime.UtcNow.AddMinutes(1));

        var unknown = Guid.NewGuid();
        (await site.GetAsync($"/management/v1/accounts/mine/{unknown}/logins", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AskAsync(site, unknown, TestServer.Password)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AskAsync(read, id, TestServer.Password)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await read.GetAsync($"/management/v1/accounts/mine/{id}/logins", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await site.GetAsync($"/management/v1/accounts/mine/{id}/logins?max=x", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // the staff has its own two routes, and the site cannot use them
        (await read.GetFromJsonAsync<JsonElement>($"/management/v1/accounts/{id}/logins?max=3", ct)).GetArrayLength().Should().Be(3);
        var email = data.GetProperty("email").GetString()!;
        async Task<HttpResponseMessage> RevealAsync(HttpClient http, Guid account, string staff = "marta", string reason = "pedido\nfalso \u202E do pr\u00F3prio") =>
            await http.PostAsJsonAsync($"/management/v1/accounts/{account}/personal-data", new { staff, reason }, ct);
        (await (await RevealAsync(read, id)).Content.ReadAsStringAsync(ct)).Should().Be("{\"email\":\"" + email + "\"}");
        (await read.GetStringAsync($"/management/v1/accounts/{id}", ct)).Should().NotContain(email, "who only looks at the account sees it masked");
        server.Logs.Should().Contain(l => l.Contains($"personal data of account {id} was read with the credential Read by marta: pedidofalso  do pr\u00F3prio", StringComparison.Ordinal)).And.NotContain(l => l.Contains("was read", StringComparison.Ordinal) && l.Contains(email, StringComparison.Ordinal));
        (await RevealAsync(read, unknown)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await read.GetAsync($"/management/v1/accounts/{unknown}/logins", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await site.GetAsync($"/management/v1/accounts/{id}/logins", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await RevealAsync(site, id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // the right password has a limit too: 10 an hour for the account
        var last = "";
        for (var i = 0; i < 12 && !last.Contains("too-many-attempts", StringComparison.Ordinal); i++)
            last = await (await AskAsync(site, id, TestServer.Password)).Content.ReadAsStringAsync(ct);
        last.Should().Contain("too-many-attempts").And.NotContain("@");

        // nobody asks without a name and a reason, and nobody lists the emails: there is a limit for the credential, whatever the accounts
        (await RevealAsync(read, id, staff: " \u200B")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await RevealAsync(read, id, reason: "")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var allowed = 0;
        while (allowed <= 60 && (await RevealAsync(read, Guid.NewGuid())).StatusCode == HttpStatusCode.NotFound) allowed++;
        allowed.Should().Be(58); // the two above count too
        (await RevealAsync(read, id)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        server.Logs.Should().Contain(l => l.StartsWith("Warning", StringComparison.Ordinal) && l.Contains("over its limit of personal data", StringComparison.Ordinal) && l.Contains(id.ToString(), StringComparison.Ordinal));
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero) + Ahead;
    }

    /// <summary>The caps of an hour end with the hour: a home that asks a few times each hour is never locked out, and a burst waits for the next one.</summary>
    [Fact]
    public async Task TheCapsOfAnHour_LetSteadyUseThrough_AndRefuseABurstUntilTheNextHourAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(replace: s => s.AddSingleton<TimeProvider>(clock));
        using var site = Http(Site);
        async Task<string> ForgotAsync() => await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/forgot-password",
            new { identifier = "ninguem", playerAddress = "198.51.100.9" }, ct), ct);
        for (var hour = 0; hour < 48; hour++)
        {
            clock.Ahead = TimeSpan.FromHours(hour);
            for (var i = 0; i < 5; i++)
            {
                clock.Ahead += TimeSpan.FromMinutes(10);
                (await ForgotAsync()).Should().Be("accepted", $"hour {hour}");
            }
        }

        clock.Ahead = TimeSpan.FromHours(48);
        for (var i = 0; i < 10; i++) (await ForgotAsync()).Should().Be("accepted");
        for (var i = 0; i < 20; i++) (await ForgotAsync()).Should().Be("too-many-attempts");
        clock.Ahead = TimeSpan.FromHours(49);
        (await ForgotAsync()).Should().Be("accepted");
    }

    /// <summary>A backoffice that reads 40 emails a day, never a day without one, is never refused; whoever lists them is, for the hour and for the day.</summary>
    [Fact]
    public async Task TheStaff_ReadsAFewEmailsEveryDayForWeeks_AndNobodyListsThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(replace: s => s.AddSingleton<TimeProvider>(clock));
        using var read = Http(Read);
        // an account that does not exist counts too, and costs nothing here
        async Task<HttpStatusCode> ReadAsync() => (await read.PostAsJsonAsync($"/management/v1/accounts/{Guid.NewGuid()}/personal-data", new { staff = "marta", reason = "x" }, ct)).StatusCode;
        for (var day = 0; day < 10; day++)
            for (var i = 0; i < 40; i++)
            {
                clock.Ahead = TimeSpan.FromDays(day) + TimeSpan.FromMinutes(36 * i);
                (await ReadAsync()).Should().Be(HttpStatusCode.NotFound, $"day {day}, read {i}");
            }

        var midnight = TimeSpan.FromDays(11) - TimeSpan.FromHours(10); // the clock starts at 10:00
        var answered = 0;
        for (var hour = 0; hour < 8; hour++)
        {
            clock.Ahead = midnight + TimeSpan.FromHours(hour);
            var thisHour = 0;
            for (var i = 0; i < 70; i++) if (await ReadAsync() == HttpStatusCode.NotFound) thisHour++;
            thisHour.Should().BeLessThanOrEqualTo(60);
            answered += thisHour;
        }

        answered.Should().BeInRange(200, 300);
        clock.Ahead = midnight + TimeSpan.FromDays(1);
        (await ReadAsync()).Should().Be(HttpStatusCode.NotFound); // the next day
    }

    [Fact]
    public async Task ANewAccount_ConfirmsItsEmailWithACodeSentByTheLoginServer_AndOnlyThenEntersTheGameAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        (await RegisterAsync(site, "novato", "novato@exemplo.pt", Old, ct, "pt")).Should().Be("created");
        (await RegisterAsync(site, "NOVATO", "outro@exemplo.pt", Old, ct)).Should().Be("name-taken");
        (await RegisterAsync(site, "outro", "Novato@Exemplo.pt", Old, ct)).Should().Be("email-taken");
        (await RegisterAsync(site, "curta", "c@exemplo.pt", "curta", ct)).Should().Be("refused");
        (await RegisterAsync(site, "semarroba", "sem-arroba", Old, ct)).Should().Be("refused");

        var id = await AccountIdAsync(server, "novato");
        using (var scope = server.Services.CreateScope())
        {
            var hash = (await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.AsNoTracking().SingleAsync(a => a.Id == id, ct)).Password;
            hash.Should().StartWith($"$2a${PasswordHasher.Cost}$");
            PasswordHasher.NobodysHash[..7].Should().Be(hash[..7], "an unknown name and an account of the site take the same work");
        }

        (await LoginAsync(server, "novato", Old, ct)).Should().Be("NOMAIL"); // identifies itself, does not enter
        var mail = await MailAsync("novato@exemplo.pt", 1, ct);
        mail.Should().Contain("c\u00f3digo de confirma\u00e7\u00e3o"); // PT-PT, as asked
        // with only the site credential there is nothing to confirm with: a wrong code, then the right one
        (await ResultAsync(await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/email/confirm", new { code = "00000000", playerAddress = Address() }, ct), ct)).Should().Be("invalid-code");
        (await LoginAsync(server, "novato", Old, ct)).Should().Be("NOMAIL");
        (await ResultAsync(await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/email/confirm", new { code = Code(mail), playerAddress = Address() }, ct), ct)).Should().Be("confirmed");
        (await ResultAsync(await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/email/confirm", new { code = Code(mail), playerAddress = Address() }, ct), ct)).Should().Be("invalid-code"); // once
        (await LoginAsync(server, "novato", Old, ct)).Should().Be("OK");

        // an unconfirmed account that is over 24 hours old frees its name and email
        (await RegisterAsync(site, "velho", "velho@exemplo.pt", Old, ct)).Should().Be("created");
        (await RegisterAsync(site, "vivo", "vivo@exemplo.pt", Old, ct)).Should().Be("created");
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var auth = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            await auth.Accounts.Where(a => a.Username == "velho" || a.Username == "vivo").ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, DateTime.UtcNow.AddHours(-25)), ct);
            var velho = await auth.Accounts.Where(a => a.Username == "velho").Select(a => a.Id).SingleAsync(ct);
            await auth.AccountCodes.Where(c => c.AccountId == velho).ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)), ct);
        }

        (await RegisterAsync(site, "vivo", "vivo@exemplo.pt", Old, ct)).Should().Be("name-taken"); // its code can still be used: not freed
        (await RegisterAsync(site, "velho", "velho@exemplo.pt", Old, ct)).Should().Be("created");
        (await site.GetStringAsync($"/management/v1/accounts/mine/{id}", ct)).Should().Contain("no***@exemplo.pt").And.NotContain("novato@exemplo.pt").And.NotContain("$2");
    }

    [Fact]
    public async Task ChangingThePassword_NeedsTheOldOne_CountsFailuresLikeTheLogin_ClosesSessions_AndTellsTheOwnerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(hosting: (mode, o) =>
        {
            if (mode == HostingOptions.MODE_AUTH) o.MaxLoginFailuresPerAccount = 3;
        });
        using var site = Http(Site);
        await server.CreateAccountAsync("mudar");
        var id = await AccountIdAsync(server, "mudar");
        var shared = server.Services.GetRequiredService<ICacheManager>().Shared;
        async Task<string> ChangeAsync(string old, string next, string language = "en") => await ResultAsync(await site.PutAsJsonAsync(
            $"/management/v1/accounts/mine/{id}/password", new { oldPassword = old, newPassword = next, playerAddress = Address(), language }, ct), ct);

        (await ChangeAsync("not-the-password", New)).Should().Be("wrong-password");
        (await LoginAsync(server, "mudar", TestServer.Password, ct)).Should().Be("OK"); // nothing changed
        await shared.DelAsync($"account:token:{id}");
        for (var i = 0; i < 3; i++) await ChangeAsync("not-the-password", New);
        (await ChangeAsync(TestServer.Password, New)).Should().Be("too-many-attempts"); // the login's own counter, shared with the site
        await shared.DelAsync(LoginFailures.AccountKey(id));

        var dropped = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sub = shared.Subscribe();
        sub.Register<Guid>("account:drop-connection", g => dropped.TrySetResult(g));
        sub.Listen();
        await shared.SetAsync($"account:token:{id}", "x");
        (await ChangeAsync(TestServer.Password, New, "pt")).Should().Be("changed");
        (await dropped.Task.WaitAsync(TimeSpan.FromSeconds(10), ct)).Should().Be(id); // the open sessions are closed
        (await shared.ExistsAsync($"account:token:{id}")).Should().Be(0);
        (await LoginAsync(server, "mudar", TestServer.Password, ct)).Should().Be("WRONGPWD");
        (await LoginAsync(server, "mudar", New, ct)).Should().Be("OK");
        // the owner is told, in the language asked, and the change is recorded in the database
        var mail = await MailAsync("mudar@e2e.test", 1, ct);
        mail.Should().Contain("mudou").And.NotContain(New);
        await using var scope = server.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<AuthDbContext>().AccountEvents.AnyAsync(e => e.AccountId == id && e.Kind == "password-changed", ct)).Should().BeTrue();
    }

    [Fact]
    public async Task AForgottenPassword_GetsACodeByEmailOnly_TheAnswerIsTheSameForEveryone_AndTheCodeServesOnceAndGivesUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        await server.CreateAccountAsync("esqueci");
        var id = await AccountIdAsync(server, "esqueci");
        async Task<string> ForgotAsync(string who) => await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/forgot-password",
            new { identifier = who, playerAddress = Address(), language = "en" }, ct), ct);
        async Task<string> ResetAsync(string who, string code, string? from = null) => await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/reset-password",
            new { identifier = who, code, newPassword = New, playerAddress = from ?? Address(), language = "en" }, ct), ct);

        // found or not (by name or by email), the site gets the same word, and only the owner's email gets a code
        (await ForgotAsync("nao-existe")).Should().Be("accepted");
        (await ForgotAsync("esqueci@e2e.test")).Should().Be("accepted");
        var mail = await MailAsync("esqueci@e2e.test", 1, ct);
        Mails("nao-existe").Should().Be(0);
        (await ResetAsync("esqueci", "00000000")).Should().Be("invalid-code");
        (await ResetAsync("nao-existe", Code(mail))).Should().Be("invalid-code"); // the same word for an account that is not there
        (await LoginAsync(server, "esqueci", TestServer.Password, ct)).Should().Be("OK"); // nothing changed
        (await ResetAsync("esqueci", Code(mail))).Should().Be("changed");
        (await ResetAsync("esqueci", Code(mail))).Should().Be("invalid-code"); // once
        (await LoginAsync(server, "esqueci", New, ct)).Should().Be("OK");

        // a few tries and the code is dead, even the right one
        (await ForgotAsync("esqueci")).Should().Be("accepted");
        var second = await MailAsync("esqueci@e2e.test", 2, ct, withCode: true);
        var thief = Address(); // the tries count per account AND address: a stranger spends his own
        for (var i = 0; i < 12; i++) await ResetAsync("esqueci", "111111" + (10 + i), thief); // more than any cap of one address
        (await ResetAsync("esqueci", Code(second), thief)).Should().Be("too-many-attempts");
        var accountId = (await (await site.PostAsJsonAsync("/management/v1/accounts/reset-password", new { identifier = "esqueci", code = Code(second), newPassword = New, playerAddress = Address() }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("accountId").GetGuid();
        accountId.Should().Be(id); // the owner, from another address, still has the code
        second.Should().Contain("esqueci"); // the recovery email says the user name

        // a short life
        (await ForgotAsync("esqueci")).Should().Be("accepted");
        var third = await MailAsync("esqueci@e2e.test", 3, ct, withCode: true);
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().AccountCodes.Where(c => c.AccountId == id && c.UsedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)), ct);
        (await ResetAsync("esqueci", Code(third))).Should().Be("invalid-code");
        // nothing readable stays in the database: only a hash
        await using var read = server.Services.CreateAsyncScope();
        (await read.ServiceProvider.GetRequiredService<AuthDbContext>().AccountCodes.AnyAsync(c => c.CodeHash.Contains(Code(third)), ct)).Should().BeFalse();
    }

    [Fact]
    public async Task PasswordRecovery_NeedsThePlayersAddress_AndTheWaitingRequestsHaveALimitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        (await site.PostAsJsonAsync("/management/v1/accounts/forgot-password", new { identifier = "alguem" }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await site.PostAsJsonAsync("/management/v1/accounts/reset-password", new { identifier = "alguem", code = "12345678", newPassword = New }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            // more than the worker takes in the seconds of this test
            for (var i = 0; i < 1500; i++) db.PasswordResetRequests.Add(new() { Id = Guid.NewGuid(), Identifier = "x" + i, Language = "", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        (await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/forgot-password", new { identifier = "alguem", playerAddress = Address() }, ct), ct))
            .Should().Be("too-many-attempts");
    }

    [Fact]
    public async Task TheOutbox_SendsInTheBackground_ErasesWhatItSent_AndWithoutEmailConfigurationTheRoutesSayItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var configured = await StartAsync())
        {
            using var site = Http(Site);
            (await RegisterAsync(site, "caixa", "caixa@exemplo.pt", Old, ct)).Should().Be("created");
            var mail = await MailAsync("caixa@exemplo.pt", 1, ct);
            await using var scope = configured.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            await WaitForAsync(async () => await db.EmailOutbox.AsNoTracking().AnyAsync(x => x.SentAt != null, ct), ct);
            var row = await db.EmailOutbox.AsNoTracking().FirstAsync(ct);
            (row.Body + row.Recipient + row.Subject).Should().BeEmpty(); // neither the address nor the code stays
            mail.Should().Contain(Code(mail));
        }

        await using var bare = await StartAsync(email: false);
        using var site2 = Http(Site);
        (await RegisterAsync(site2, "semcaixa", "s@exemplo.pt", Old, ct)).Should().Be("email-unavailable");
        (await ResultAsync(await site2.PostAsJsonAsync("/management/v1/accounts/forgot-password", new { identifier = "admin", playerAddress = Address() }, ct), ct))
            .Should().Be("email-unavailable");
    }

    private static async Task WaitForAsync(Func<Task<bool>> condition, CancellationToken ct)
    {
        for (var i = 0; i < 100 && !await condition(); i++) await Task.Delay(100, ct);
    }

    [Fact]
    public async Task AnAccountWithGmPermissions_CannotBeChangedOrResetThroughTheSiteAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        var admin = Account.SeedAccountId;
        (await ResultAsync(await site.PutAsJsonAsync($"/management/v1/accounts/mine/{admin}/password",
            new { oldPassword = "admin", newPassword = New, playerAddress = Address() }, ct), ct)).Should().Be("not-allowed");
        (await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/forgot-password", new { identifier = "admin", playerAddress = Address() }, ct), ct)).Should().Be("accepted");
        await WaitForAsync(async () =>
        {
            await using var s = server.Services.CreateAsyncScope();
            return !await s.ServiceProvider.GetRequiredService<AuthDbContext>().PasswordResetRequests.AnyAsync(ct);
        }, ct); // the worker took it
        Mails("admin@test.com").Should().Be(0); // the same answer, no code
        (await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/reset-password",
            new { identifier = "admin", code = "12345678", newPassword = New, playerAddress = Address() }, ct), ct)).Should().Be("invalid-code");
    }

    [Fact]
    public async Task ARecoveryAskedWhileTheStaffListIsAway_WaitsForIt_AtMostADay_AndTheCodeIsKeyedWithTheServerSecretAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var staff = new SwitchableStaff();
        await using var server = await StartAsync(secret: new string('s', 40), replace: services =>
        {
            services.RemoveAll<IStaffAccounts>();
            services.AddSingleton<IStaffAccounts>(staff);
        });
        using var site = Http(Site);
        (await RegisterAsync(site, "espera", "espera@test.com", New, ct)).Should().Be("created");
        (await RegisterAsync(site, "tarde", "tarde@test.com", New, ct)).Should().Be("created");
        await MailAsync("espera@test.com", 1, ct); // the confirmations of the registration
        await MailAsync("tarde@test.com", 1, ct);

        async Task<int> WaitingAsync(string identifier)
        {
            await using var scope = server.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AuthDbContext>().PasswordResetRequests.CountAsync(x => x.Identifier == identifier, ct);
        }

        async Task AskAsync(string identifier, TimeSpan ago)
        {
            await using var scope = server.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            db.PasswordResetRequests.Add(new() { Id = Guid.NewGuid(), Identifier = identifier, Language = "", CreatedAt = DateTime.UtcNow - ago });
            await db.SaveChangesAsync(ct);
        }

        foreach (var away in new Func<bool?>[] { () => null, () => throw new InvalidOperationException("the cache is down") })
        {
            staff.Answer = away; // the list went after the site was answered
            await AskAsync("espera", TimeSpan.FromHours(23));
            await AskAsync("tarde", TimeSpan.FromHours(25));
            await AskAsync("ninguem", TimeSpan.Zero); // needs no list: gone once the worker has been by
            await WaitForAsync(async () => await WaitingAsync("ninguem") == 0, ct);
            (await WaitingAsync("espera")).Should().BePositive("it waits for the list");
            (await WaitingAsync("tarde")).Should().Be(0, "a day is the most it waits");
        }

        Mails("espera@test.com").Should().Be(1);
        staff.Answer = () => false;
        var code = Code(await MailAsync("espera@test.com", 3, ct)); // both requests are handled, the newer code replaces the older
        Mails("tarde@test.com").Should().Be(1);

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            var account = await db.Accounts.AsNoTracking().SingleAsync(x => x.Username == "espera", ct);
            var row = await db.AccountCodes.AsNoTracking().SingleAsync(x => x.AccountId == account.Id && x.Purpose == AccountCode.ResetPassword && x.UsedAt == null, ct);
            row.CodeHash.Should().NotBe(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{account.Id:N}:{AccountCode.ResetPassword}:{code}"))),
                "eight digits tried one by one against the table must not find the code");
            // the credential the game server has is not the key itself: the key is derived from it for this use alone
            row.CodeHash.Should().NotBe(Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(new string('s', 40)),
                Encoding.UTF8.GetBytes($"account-code:{account.Id:N}:{AccountCode.ResetPassword}:{code}"))));
        }

        (await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/reset-password",
            new { identifier = "espera", code, newPassword = Old, playerAddress = Address() }, ct), ct)).Should().Be("changed");
    }

    private sealed class SwitchableStaff : IStaffAccounts
    {
        private volatile Func<bool?> _answer = () => false;
        public Func<bool?> Answer { set => _answer = value; }
        public Task<bool?> IsStaffAsync(Guid accountId, CancellationToken token = default) => Task.Run(() => _answer(), token);
    }

    [Fact]
    public async Task Deleting_NeedsThePassword_AndGivingUpNeedsItToo_AlsoAfterThe30DaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        await server.CreateAccountAsync("apagar");
        var id = await AccountIdAsync(server, "apagar");
        async Task<JsonElement> PostAsync(string path, string password) => await (await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/{path}",
            new { password, playerAddress = Address() }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);

        (await PostAsync("deletion", "wrong-password-x")).GetProperty("result").GetString().Should().Be("wrong-password");
        (await LoginAsync(server, "apagar", TestServer.Password, ct)).Should().Be("OK"); // nothing was asked
        var shared = server.Services.GetRequiredService<ICacheManager>().Shared;
        await shared.DelAsync($"account:token:{id}");
        var first = await PostAsync("deletion", TestServer.Password);
        first.GetProperty("result").GetString().Should().Be("scheduled");
        first.GetProperty("dueUtc").GetDateTime().Should().BeCloseTo(DateTime.UtcNow.AddDays(30), TimeSpan.FromMinutes(1));
        (await PostAsync("deletion", TestServer.Password)).GetProperty("dueUtc").GetDateTime().Should().Be(first.GetProperty("dueUtc").GetDateTime());
        (await LoginAsync(server, "apagar", TestServer.Password, ct)).Should().Be("DELETE");
        (await PostAsync("deletion/cancel", "wrong-password-x")).GetProperty("result").GetString().Should().Be("wrong-password");
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeletionDueAt, DateTime.UtcNow.AddDays(-5)), ct); // the 30 days are over
        (await PostAsync("deletion/cancel", TestServer.Password)).GetProperty("result").GetString().Should().Be("cancelled");
        (await LoginAsync(server, "apagar", TestServer.Password, ct)).Should().Be("OK");
    }

    /// <summary>S2-64: after the erasure every route that takes the id of the account answers as for an account that never existed</summary>
    [Fact]
    public async Task AnErasedAccount_IsNotFoundByAnyRouteAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        using var read = Http(Read);
        await server.CreateAccountAsync("apagada");
        var id = await AccountIdAsync(server, "apagada");
        async Task<List<string>> ProbeAsync()
        {
            var answers = new List<string>();
            foreach (var path in new[] { "", "/logins" })
                answers.Add($"GET mine{path}: {(int)(await site.GetAsync($"/management/v1/accounts/mine/{id}{path}", ct)).StatusCode}");
            foreach (var path in new[] { "", "/sanctions" })
                answers.Add($"GET {path}: {(int)(await read.GetAsync($"/management/v1/accounts/{id}{path}", ct)).StatusCode}");
            var proof = new { password = TestServer.Password, playerAddress = Address() };
            foreach (var (path, body) in new (string, object)[] { ("email/send-code", new { }), ("email/confirm", new { code = "12345678", playerAddress = Address() }),
                         ("personal-data", proof), ("deletion", proof), ("deletion/cancel", proof) })
                answers.Add($"POST {path}: {(int)(await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/{path}", body, ct)).StatusCode}");
            answers.Add($"PUT password: {(int)(await site.PutAsJsonAsync($"/management/v1/accounts/mine/{id}/password",
                new { oldPassword = TestServer.Password, newPassword = New, playerAddress = Address() }, ct)).StatusCode}");
            return answers;
        }

        var before = await ProbeAsync();
        before.Where(x => x.StartsWith("GET", StringComparison.Ordinal)).Should().OnlyContain(x => x.EndsWith("200", StringComparison.Ordinal), string.Join("; ", before));
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeletionDueAt, DateTime.UtcNow.AddMinutes(-1)), ct);
        (await server.Services.GetServices<IHostedService>().OfType<Pallasite.Auth.AccountErasureWorker>().Single().RunOnceAsync(ct)).Should().Be(1);

        var never = Guid.NewGuid();
        var ghost = (await site.GetAsync($"/management/v1/accounts/mine/{never}", ct)).StatusCode;
        ghost.Should().Be(HttpStatusCode.NotFound);
        var after = await ProbeAsync();
        after.Should().OnlyContain(x => x.EndsWith("404", StringComparison.Ordinal), "an erased account is as one that never existed: " + string.Join("; ", after));
    }

    /// <summary>A cancel after the erasure took the account (a claim in force, or one cut half way) is refused, not accepted and ignored</summary>
    [Fact]
    public async Task ACancelAfterTheWorkWasClaimed_IsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        await server.CreateAccountAsync("reclamada");
        var id = await AccountIdAsync(server, "reclamada");
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(a => a.DeletionDueAt, DateTime.UtcNow.AddMinutes(-1)).SetProperty(a => a.DeletionClaimedUntil, DateTime.UtcNow.AddMinutes(-30)), ct);

        var answer = await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/deletion/cancel", new { password = TestServer.Password, playerAddress = Address() }, ct);

        (await ResultAsync(answer, ct)).Should().Be("deletion-claimed");
        await using var read = server.Services.CreateAsyncScope();
        (await read.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.AsNoTracking().SingleAsync(a => a.Id == id, ct)).DeletionDueAt.Should().NotBeNull("nothing was cancelled");
    }

    /// <summary>A cancel followed by a new request starts the 30 days again: the account is closed to the game for the whole time, so there is nothing to gain by looping</summary>
    [Fact]
    public async Task ACancelFollowedByANewRequest_StartsTheThirtyDaysAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        await server.CreateAccountAsync("repete");
        var id = await AccountIdAsync(server, "repete");
        async Task<JsonElement> PostAsync(string path) => await (await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/{path}",
            new { password = TestServer.Password, playerAddress = Address() }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeletionDueAt, DateTime.UtcNow.AddDays(1)), ct); // 29 days gone

        (await PostAsync("deletion/cancel")).GetProperty("result").GetString().Should().Be("cancelled");
        var again = await PostAsync("deletion");

        again.GetProperty("dueUtc").GetDateTime().Should().BeCloseTo(DateTime.UtcNow.AddDays(30), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task TheCaps_DoNotDependOnTheAddressTheSiteDeclaresAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        await server.CreateAccountAsync("limite");
        var id = await AccountIdAsync(server, "limite");
        string? last = null;
        // a different address every time: the account still gets only so many a hour
        for (var i = 0; i < AuthSiteAccountsModuleCaps + 1; i++)
            last = await ResultAsync(await site.PutAsJsonAsync($"/management/v1/accounts/mine/{id}/password",
                new { oldPassword = "wrong-old-password", newPassword = New, playerAddress = Address() }, ct), ct);
        last.Should().Be("too-many-attempts");
    }

    private const int AuthSiteAccountsModuleCaps = Pallasite.Auth.AuthSiteAccountsModule.PerAccountPerHour;

    [Fact]
    public async Task WithOnlyTheSiteCredential_NoRouteChangesAnotherPersonsAccountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        await server.CreateAccountAsync("vitima");
        var id = await AccountIdAsync(server, "vitima");
        // everything the credential can try without the owner's password or the owner's email
        await site.PutAsJsonAsync($"/management/v1/accounts/mine/{id}/password", new { oldPassword = "guess-guess-1", newPassword = New, playerAddress = Address() }, ct);
        await site.PostAsJsonAsync("/management/v1/accounts/reset-password", new { identifier = "vitima", code = "12345678", newPassword = New, playerAddress = Address() }, ct);
        await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/deletion", new { password = "guess-guess-1", playerAddress = Address() }, ct);
        await site.PostAsJsonAsync($"/management/v1/accounts/mine/{id}/email/confirm", new { code = "12345678", playerAddress = Address() }, ct);
        (await site.PostAsJsonAsync("/management/v1/accounts/contact", new { text = "vitima" }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound); // no route that gives the email
        (await LoginAsync(server, "vitima", TestServer.Password, ct)).Should().Be("OK"); // the password is still the owner's
        await using var scope = server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        (await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == id, ct)).DeletionDueAt.Should().BeNull();
    }

    [Fact]
    public async Task TheCharactersOfAnAccount_AreListedForTheStaffWithMoreAndForTheOwnerWithOnlyWhatTheSiteNeedsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, _) = await server.EnterGameAsync("heroi", "Heroi", ct);
        await using var botScope = bot;
        var id = await AccountIdAsync(server, "heroi");
        using var read = Http(Read);
        using var site = Http(Site);
        var staff = (await read.GetFromJsonAsync<JsonElement>($"/management/v1/accounts/{id}/characters", ct))[0];
        staff.GetProperty("name").GetString().Should().Be("Heroi");
        staff.TryGetProperty("yang", out _).Should().BeTrue();
        var own = (await site.GetFromJsonAsync<JsonElement>($"/management/v1/accounts/mine/{id}/characters", ct))[0];
        own.GetProperty("name").GetString().Should().Be("Heroi");
        own.GetProperty("kingdom").GetString().Should().NotBeNullOrEmpty();
        own.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("id", "name", "level", "class", "kingdom");
        (await site.GetFromJsonAsync<JsonElement>($"/management/v1/accounts/mine/{Guid.NewGuid()}/characters", ct)).GetArrayLength().Should().Be(0);
        (await site.GetAsync($"/management/v1/accounts/{id}/characters", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden); // the owner's scope does not read the staff's list
    }

    [Fact]
    public async Task TheEmails_UseTheLanguageOfTheAccount_WhenTheRequestDoesNotSayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        await server.CreateAccountAsync("lingua");
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Username == "lingua")
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Language, "pt"), ct);
        (await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/forgot-password", new { identifier = "lingua", playerAddress = Address() }, ct), ct)).Should().Be("accepted");
        (await MailAsync("lingua@e2e.test", 1, ct)).Should().Contain("C\u00f3digo para a nova palavra-passe");
    }

    [Fact]
    public async Task WithTheLoginApartFromTheGame_TheStaffListComesFromTheSharedCache_AndAMissingListIsUnavailableNotAllowedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // no direct registration: the login server only has the shared cache, as in an installation with two processes
        await using var server = await StartAsync(replace: services => services.RemoveAll<IStaffAccounts>());
        using var site = Http(Site);
        var shared = server.Services.GetRequiredService<ICacheManager>().Shared;
        var publisher = server.Services.GetServices<IHostedService>().OfType<StaffAccountsPublisher>().Single();
        await WaitForAsync(async () => await shared.ExistsAsync(IStaffAccounts.CacheKey) == 1, ct); // published at start

        var (bot, character) = await server.EnterGameAsync("comum", "Comum", ct);
        await using var botScope = bot;
        var id = await AccountIdAsync(server, "comum");
        async Task<string> ChangeAsync(Guid account, string old, string next) => await ResultAsync(await site.PutAsJsonAsync(
            $"/management/v1/accounts/mine/{account}/password", new { oldPassword = old, newPassword = next, playerAddress = Address() }, ct), ct);

        (await ChangeAsync(Account.SeedAccountId, "admin", New)).Should().Be("not-allowed"); // in the list
        (await ChangeAsync(Account.SeedAccountId, "wrong-one", New)).Should().Be("wrong-password"); // staff or not, a wrong password gets the same word
        (await ChangeAsync(id, TestServer.Password, New)).Should().Be("changed"); // not in it

        // the list is gone (the game server stopped, or it expired): everyone is refused, with a word that names the cause
        await shared.DelAsync(IStaffAccounts.CacheKey);
        (await ChangeAsync(id, New, Old)).Should().Be("unavailable");
        (await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/forgot-password", new { identifier = "nao-existe", playerAddress = Address() }, ct), ct)).Should().Be("unavailable");
        (await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/reset-password",
            new { identifier = "comum", code = "12345678", newPassword = Old, playerAddress = Address() }, ct), ct)).Should().Be("unavailable");

        // published again it works; a permission given meanwhile is seen at the next publication
        await publisher.PublishAsync(ct);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionUsers.Add(new PermUser { GroupId = PermGroup.OperatorGroup, PlayerId = character.Id });
            await db.SaveChangesAsync(ct);
        }

        await publisher.PublishAsync(ct);
        (await ChangeAsync(id, New, Old)).Should().Be("not-allowed");
    }

    private sealed class ScriptedSender : IEmailSender
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Sent = new();

        public Task SendAsync(EmailMessage message, CancellationToken token)
        {
            if (message.To.StartsWith("b@", StringComparison.Ordinal)) throw new ArgumentException("the provider refused it"); // not an SmtpException
            Sent.AddOrUpdate(message.To, 1, (_, n) => n + 1);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task ABatchThatFailsInTheMiddle_DoesNotSendTheOthersAgain_AndWhatCannotBeSentLosesItsContentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var sender = new ScriptedSender();
        await using var server = await StartAsync(replace: services => { services.RemoveAll<IEmailSender>(); services.AddSingleton<IEmailSender>(sender); });
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            var now = DateTime.UtcNow;
            foreach (var (to, expires) in new (string, DateTime?)[] { ("a@exemplo.pt", null), ("b@exemplo.pt", null), ("c@exemplo.pt", null), ("d@exemplo.pt", now.AddMinutes(-5)), ("not an address", null) })
                db.EmailOutbox.Add(new EmailOutboxEntry { Id = Guid.NewGuid(), Recipient = to, Subject = "s", Body = "code 12345678", CreatedAt = now.AddMinutes(-10), NextAttemptAt = now.AddMinutes(-1), ExpiresAt = expires });
            await db.SaveChangesAsync(ct);
        }

        await WaitForAsync(() => Task.FromResult(sender.Sent.ContainsKey("a@exemplo.pt") && sender.Sent.ContainsKey("c@exemplo.pt")), ct);
        await Task.Delay(5000, ct); // two more rounds of the worker
        sender.Sent["a@exemplo.pt"].Should().Be(1);
        sender.Sent["c@exemplo.pt"].Should().Be(1);
        sender.Sent.Keys.Should().BeEquivalentTo("a@exemplo.pt", "c@exemplo.pt"); // not the failing one, not the dead code, not the text that is no address
        await using var read = server.Services.CreateAsyncScope();
        var rows = await read.ServiceProvider.GetRequiredService<AuthDbContext>().EmailOutbox.AsNoTracking().ToListAsync(ct);
        rows.Should().HaveCount(5);
        rows.Count(r => r.SentAt != null).Should().Be(2);
        rows.Single(r => r.Attempts == 1).Recipient.Should().Be("b@exemplo.pt"); // tried again later, not at once
        rows.Where(r => r.SentAt == null && r.Attempts == 8).Should().HaveCount(2).And.OnlyContain(r => r.Body == "" && r.Recipient == "" && r.Subject == "");
    }

    [Fact]
    public async Task AnAccountMadeInTheGame_WithAnEmailThatIsNoAddress_ChangesItsPassword_AndTheOtherMailsStillGoOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        await server.CreateAccountAsync("antigo");
        var id = await AccountIdAsync(server, "antigo");
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Email, "Jo\u00e3o <joao@x>"), ct);
        (await ResultAsync(await site.PutAsJsonAsync($"/management/v1/accounts/mine/{id}/password",
            new { oldPassword = TestServer.Password, newPassword = New, playerAddress = Address() }, ct), ct)).Should().Be("changed");
        (await RegisterAsync(site, "recente", "recente@exemplo.pt", Old, ct)).Should().Be("created");
        (await MailAsync("recente@exemplo.pt", 1, ct)).Should().Contain("To: recente@exemplo.pt");
        Directory.GetFiles(_mail, "*.txt").Select(File.ReadAllText).Should().NotContain(t => t.Contains("Jo\u00e3o", StringComparison.Ordinal));
        (await LoginAsync(server, "antigo", New, ct)).Should().Be("OK");
        // a name that is no address is also refused when it is asked in the registration
        (await RegisterAsync(site, "estranho", "Jo\u00e3o <joao@x.pt>", Old, ct)).Should().Be("refused");
    }

    [Fact]
    public async Task AskingForAForgottenPassword_StoresTheSameThingForKnownAndUnknownNames_AndDoesTheRestAfterTheAnswerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(replace: services => services.Remove(services.Single(x => x.ServiceType == typeof(IHostedService) && x.ImplementationType == typeof(EmailOutboxWorker))));
        using var site = Http(Site);
        await server.CreateAccountAsync("conhecido");
        foreach (var who in new[] { "conhecido", "desconhecido" })
            (await ResultAsync(await site.PostAsJsonAsync("/management/v1/accounts/forgot-password", new { identifier = who, playerAddress = Address(), language = "pt" }, ct), ct)).Should().Be("accepted");
        await using var scope = server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var requests = await db.PasswordResetRequests.AsNoTracking().OrderBy(x => x.Identifier).ToListAsync(ct);
        requests.Select(r => (r.Language, r.CreatedAt.Kind)).Distinct().Should().HaveCount(1); // one shape
        requests.Select(r => r.Identifier).Should().Equal("conhecido", "desconhecido");
        // nothing else happened inside the request: no code, no email, no event
        (await db.AccountCodes.CountAsync(ct)).Should().Be(0);
        (await db.EmailOutbox.CountAsync(ct)).Should().Be(0);
        (await db.AccountEvents.CountAsync(e => e.Kind == "reset-requested", ct)).Should().Be(0);
    }

    /// <summary>An erased-looking row (the account filter hides it from every look-up) that still holds a name and an address in the indexes</summary>
    private static async Task HideAsync(TestServer server, string name, string email, CancellationToken ct)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var now = DateTime.UtcNow;
        db.Accounts.Add(new Account { Id = Guid.NewGuid(), Username = name, Password = "x", Email = email, Status = 1, DeleteCode = "", EmailConfirmed = false, DeletedAt = now, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync(ct);
    }

    [Fact]
    public async Task ARegistrationThatLosesTheRaceOnTheNameOrTheEmail_IsAnsweredLikeTheOthersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);
        // the look-ups before the insert do not see this row, so what refuses the registration is the index at the insert
        await HideAsync(server, "racer", "hidden@exemplo.pt", ct);

        (await RegisterAsync(site, "Racer", "fresh@exemplo.pt", Old, ct)).Should().Be("name-taken");
        (await RegisterAsync(site, "fresh", "Hidden@Exemplo.pt", Old, ct)).Should().Be("email-taken");
        (await RegisterAsync(site, "fresh", "fresh@exemplo.pt", Old, ct)).Should().Be("created", "the refusals left nothing behind");
    }

    [Fact]
    public async Task ANameOrAnEmailOfTheFormTheErasedAccountsGet_IsNotAcceptedAtRegistrationAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using var site = Http(Site);

        (await RegisterAsync(site, "del-0123456789abcdef0123456789", "ok@exemplo.pt", Old, ct)).Should().Be("refused");
        (await RegisterAsync(site, "legit", "0123456789abcdef0123456789abcdef@erased.invalid", Old, ct)).Should().Be("refused");
        (await RegisterAsync(site, "legit", "0123456789ABCDEF0123456789abcdef@Erased.Invalid", Old, ct)).Should().Be("refused");
    }
}
