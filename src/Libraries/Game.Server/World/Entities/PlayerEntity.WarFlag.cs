using Pallasite.API;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// What a carrier of a flag has (docs/design/guilds/guild-war-maps.md, section 8). Memory only: the affect is never saved
public partial class PlayerEntity
{
    private const byte CarrierSpeed = 50;

    /// <summary>The effect that says whose flag he carries; 0: none</summary>
    internal ulong CarriedFlagEffect { get; private set; }

    internal bool CarriesWarFlag => CarriedFlagEffect != 0;

    internal void HoldWarFlag(ulong effect)
    {
        AddAffect(WarFlagAffect, EApplyType.MOV_SPEED, 0, 0, 0, 0, evenIfZero: true);
        CarryingChanged(effect);
    }

    internal void LetGoOfWarFlag()
    {
        if (!CarriesWarFlag) return;
        RemoveAffect(WarFlagAffect, EApplyType.MOV_SPEED);
        CarryingChanged(0);
    }

    private void CarryingChanged(ulong effect)
    {
        var before = FootSpeed;
        CarriedFlagEffect = effect;
        CalculateMovement();
        // the step under way was started at the old speed, as when a form begins
        (_formStepSpeed, _formStepUntil) = (before, HitClock + TimeSpan.FromMilliseconds(_horse.StepGraceMs));
        _movement.Cap(FootSpeed * MovementValidator.BurstMs);
        if (LeftTheGame) return;
        this.SendCharacterUpdate();
        this.SendPoints();
    }
}
