using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Pallasite.Auth.Email;
using Xunit;

namespace Auth.Tests;

/// <summary>
/// The folder sender is what the E2E tests read the emails from: a file must appear whole, and the order of the names
/// must be the order of the emails (the tests ask for "the third email of this address").
/// </summary>
public sealed class FolderEmailSenderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pallasite-mail-" + Guid.NewGuid().ToString("N"));
    private readonly FolderEmailSender _sender;

    public FolderEmailSenderTests() =>
        _sender = new FolderEmailSender(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Email:Folder"] = _folder }).Build());

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public async Task TheNamesSortInTheOrderTheEmailsWereSent_EvenWhenTheyGoOutInTheSameInstantAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < 300; i++) await _sender.SendAsync(new EmailMessage("a@b.pt", "s", i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)), ct);

        var bodies = Directory.GetFiles(_folder, "*.txt").Order(StringComparer.Ordinal).Select(f => File.ReadAllText(f)[^3..]).ToList();
        bodies.Should().Equal(Enumerable.Range(0, 300).Select(i => i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task AReaderOfTheFolder_NeverSeesAnEmailHalfWrittenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const string End = "THE-END";
        var big = new string('x', 4_000_000);
        var writing = Task.Run(async () =>
        {
            for (var i = 0; i < 25; i++) await _sender.SendAsync(new EmailMessage("a@b.pt", "s", big + End), ct);
        }, ct);

        var seen = 0;
        while (!writing.IsCompleted)
        {
            if (!Directory.Exists(_folder)) continue;
            foreach (var file in Directory.GetFiles(_folder, "*.txt"))
            {
                (await File.ReadAllTextAsync(file, ct)).Should().EndWith(End, "a file listed is a file finished");
                seen++;
            }
        }

        await writing;
        seen.Should().BeGreaterThan(0);
    }
}
