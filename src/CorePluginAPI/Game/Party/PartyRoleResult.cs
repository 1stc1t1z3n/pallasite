namespace Pallasite.API.Game.Party;

/// <summary>What came of giving or taking a role (<see cref="IPartyManager.SetAttacker"/>)</summary>
public enum PartyRoleResult
{
    /// <summary>The role changed</summary>
    Changed,

    /// <summary>It was already so: nothing to tell</summary>
    Same,

    /// <summary>The member is not in the party, or it is the leader (who cannot take a role)</summary>
    NotAMember,

    /// <summary>The party already has all the attackers its leader may have</summary>
    Full,
}
