namespace Pallasite.API.Game.Guild;

/// <summary>
/// Active guild penalties of a player in days, 0 when not active. Like the original's withdraw and disband
/// delays: after leaving (or being removed from) a guild the player cannot join or create one for
/// <see cref="WithdrawDays"/>, after disbanding a guild for <see cref="DisbandDays"/>.
/// </summary>
public readonly record struct GuildJoinPenalty(int WithdrawDays, int DisbandDays);
