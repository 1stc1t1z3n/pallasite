using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("debug_damage", "Print the damage values, and toggle the damage trace of every hit")]
public class DebugCommandDamage : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        var minWeapon = context.Player.GetPoint(EPoint.MIN_WEAPON_DAMAGE);
        var maxWeapon = context.Player.GetPoint(EPoint.MAX_WEAPON_DAMAGE);
        var minAttack = context.Player.GetPoint(EPoint.MIN_ATTACK_DAMAGE);
        var maxAttack = context.Player.GetPoint(EPoint.MAX_ATTACK_DAMAGE);
        context.Player.SendChatMessage($"Weapon Damage: {minWeapon}-{maxWeapon}");
        context.Player.SendChatMessage($"Attack Damage: {minAttack}-{maxAttack}");
        if (context.Player is PlayerEntity player)
        {
            player.DebugDamage = !player.DebugDamage;
            context.Player.SendChatMessage(player.DebugDamage ? "Damage trace on" : "Damage trace off");
        }

        return Task.CompletedTask;
    }
}
