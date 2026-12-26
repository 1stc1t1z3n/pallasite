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

    /// <summary>The party already has all the members of this role that its leader's Leadership allows</summary>
    Full,

    /// <summary>The leader's Leadership is too low for this role</summary>
    Locked,

    /// <summary>The member has a role: it must be taken away before another is given</summary>
    HasRole,

    /// <summary>The party already has all the roles its leader's Leadership allows, whichever they are</summary>
    TotalFull,
}
