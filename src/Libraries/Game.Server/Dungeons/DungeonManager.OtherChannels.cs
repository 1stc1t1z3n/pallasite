using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Timekeeping;

namespace Pallasite.Game.Dungeons;

/// <summary>What a process tells the other channels about its dungeons (C4): the live copies and the wait of each account, the copies of each address</summary>
internal sealed class DungeonLimitsMessage
{
    public const string Channel = "dungeons:limits";

    public Guid Owner { get; set; }
    public List<OfAccount> Accounts { get; set; } = [];
    public List<OfAddress> Addresses { get; set; } = [];

    public sealed class OfAccount
    {
        public Guid Account { get; set; }
        public int Live { get; set; }

        /// <summary>Seconds and not a time: the clocks of two machines need not agree</summary>
        public int WaitSeconds { get; set; }
    }

    public sealed class OfAddress
    {
        /// <summary>Its hash, and not the address (<see cref="DungeonManager.AddressKeyOf"/>)</summary>
        public string Address { get; set; } = "";
        public int Live { get; set; }
    }
}

/// <summary>
/// The limits of an account count over all the channels (docs/design/world/channels.md): each process tells the others the whole of what it counts, at once
/// after an entry and every two seconds while there is something to count, so a lost message is mended by the next. What was said is
/// forgotten after <see cref="SaidLives"/>: a channel that stopped holds nobody back, as a restart does. With one channel nothing is sent.
/// </summary>
internal sealed partial class DungeonManager
{
    private static readonly TimeSpan TellEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SaidLives = TimeSpan.FromSeconds(15);

    private readonly Guid _me = Guid.NewGuid();
    private readonly Dictionary<Guid, (ServerTimestamp At, DungeonLimitsMessage Said)> _others = new();
    private ServerTimestamp? _toldAt;
    private bool _toldSomething;
    private bool _tellNow;

    private bool HasOthers => cache is not null && channel is { All.Count: > 1 };

    private void ListenToOthers()
    {
        if (!HasOthers) return;
        var subscriber = cache!.Shared.Subscribe();
        subscriber.Register<DungeonLimitsMessage>(DungeonLimitsMessage.Channel, said =>
        {
            if (said is null || said.Owner == _me) return;
            if (simulation is { IsCurrent: false }) simulation.Posted.Enqueue(() => Hear(said));
            else Hear(said);
        });
        subscriber.Listen();
    }

    /// <summary>The most accounts, and the most addresses, one message may have: far over the players of a process</summary>
    internal const int MaxSaid = 10_000;

    /// <summary>The most live copies counted for one account or address: far over any limit, and a sum that cannot wrap</summary>
    internal const int MaxLive = 1000;

    internal void Hear(DungeonLimitsMessage said)
    {
        var now = clock.Now;
        foreach (var (owner, (at, _)) in _others)
        {
            if (clock.ElapsedBetween(at, now) >= SaidLives) _others.Remove(owner); // a process has a new name at each start
        }

        if (said.Accounts is not { Count: <= MaxSaid } accounts || said.Addresses is not { Count: <= MaxSaid } addresses || accounts.Contains(null!) || addresses.Contains(null!))
        {
            logger.LogWarning("What process {Owner} says of its dungeons is not usable: ignored", said.Owner);
            return;
        }

        _others[said.Owner] = (now, said);
    }

    /// <summary>How many processes are remembered</summary>
    internal int Heard => _others.Count;

    private byte[]? _addressKey;

    /// <summary>
    /// The address as the count and the other processes know it. The key is the credential of the servers (<c>Auth:Credential</c>), the same on every
    /// process that has it; without one the hash has no secret, and who reads the cache can find an IPv4 address by trying them all
    /// </summary>
    internal string? AddressKeyOf(IPAddress? address)
    {
        if (AddressOf(address) is not { } text) return null;
        _addressKey ??= Encoding.UTF8.GetBytes("pallasite:dungeon-address:" + (configuration is null ? null : ServiceCredential.Read(configuration)));
        return Convert.ToHexString(HMACSHA256.HashData(_addressKey, Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>Live copies of the account on the other channels</summary>
    internal int LiveElsewhere(Guid account)
    {
        var live = 0;
        foreach (var (at, said) in _others.Values)
        {
            if (clock.ElapsedBetween(at, clock.Now) >= SaidLives) continue;
            foreach (var one in said.Accounts)
            {
                if (one.Account == account) live = Math.Min(MaxLive, live + Math.Clamp(one.Live, 0, MaxLive));
            }
        }

        return live;
    }

    private int LiveElsewhere(string address)
    {
        var live = 0;
        foreach (var (at, said) in _others.Values)
        {
            if (clock.ElapsedBetween(at, clock.Now) >= SaidLives) continue;
            foreach (var one in said.Addresses)
            {
                if (one.Address == address) live = Math.Min(MaxLive, live + Math.Clamp(one.Live, 0, MaxLive));
            }
        }

        return live;
    }

    /// <summary>What is left of a wait another channel told of, never more than the option gives</summary>
    private int WaitElsewhere(Guid account, ServerTimestamp now)
    {
        var most = 0;
        foreach (var (at, said) in _others.Values)
        {
            var ago = clock.ElapsedBetween(at, now);
            if (ago >= SaidLives) continue;
            foreach (var one in said.Accounts)
            {
                if (one.Account == account) most = Math.Max(most, (int)Math.Ceiling(Math.Min(one.WaitSeconds, options.Value.Dungeons.EntryEverySeconds) - ago.TotalSeconds));
            }
        }

        return most;
    }

    /// <summary>
    /// Every tick: tells when it is time.
    /// ponytail: two characters of one address who enter on two channels before the first is heard of pass the limit of the address by one
    /// </summary>
    private void TellOthers(TickContext ctx)
    {
        if (!HasOthers || (!_tellNow && _toldAt is { } last && ctx.ElapsedSince(last) < TellEvery)) return;
        _toldAt = clock.Now;
        _tellNow = false;
        var any = _running.Count > 0 || _mayMakeFrom.Count > 0;
        if (!any && !_toldSomething) return; // the last word, that there is nothing, was said
        _toldSomething = any;
        _ = SendAsync(LimitsNow());
    }

    internal DungeonLimitsMessage LimitsNow()
    {
        var now = clock.Now;
        var accounts = new Dictionary<Guid, DungeonLimitsMessage.OfAccount>();
        var addresses = new Dictionary<string, DungeonLimitsMessage.OfAddress>(StringComparer.Ordinal);
        foreach (var run in _running)
        {
            if (run.Copy.Closing) continue;
            Of(run.Account).Live++;
            if (run.Address is not { } address) continue;
            if (!addresses.TryGetValue(address, out var there)) addresses[address] = there = new() { Address = address };
            there.Live++;
        }

        foreach (var account in _mayMakeFrom.Keys)
        {
            if (OwnWaitSeconds(account, now) is > 0 and var wait) Of(account).WaitSeconds = wait;
        }

        return new DungeonLimitsMessage { Owner = _me, Accounts = [.. accounts.Values], Addresses = [.. addresses.Values] };

        DungeonLimitsMessage.OfAccount Of(Guid account)
        {
            if (!accounts.TryGetValue(account, out var one)) accounts[account] = one = new() { Account = account };
            return one;
        }
    }

    private async Task SendAsync(DungeonLimitsMessage message)
    {
        try
        {
            await Task.Run(() => cache!.Shared.PublishAsync(DungeonLimitsMessage.Channel, message).AsTask()); // made into text off the tick
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The dungeons of this channel could not be told to the others: told again in a moment");
        }
    }
}
