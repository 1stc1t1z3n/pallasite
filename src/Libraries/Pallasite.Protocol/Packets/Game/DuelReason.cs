namespace Pallasite.API.Packets;

/// <summary>
/// The reasons of a duel notice (kind 1 of <see cref="Notice"/>): one list, one meaning each, whatever the event. 1 to 6 come with
/// <see cref="Notice.Ended"/>, 7 to 13 and 16 with <see cref="Notice.Denied"/>, 14 and 15 with <see cref="Notice.BlockState"/>; the others carry 0.
/// </summary>
public static class DuelReason
{
    public const byte None = 0;
    public const byte RefusedByOther = 1, RefusedByYou = 2, WithdrawnByOther = 3, WithdrawnByYou = 4, Expired = 5, Started = 6;
    public const byte NotFound = 7, TooFar = 8, SameParty = 9, TakesNoDuels = 10, TooSoon = 11, TooMany = 12, AlreadyAsked = 13;
    public const byte BlockOff = 14, BlockOn = 15, SafeZone = 16;
}
