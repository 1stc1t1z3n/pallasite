using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>
/// One side of a friendship (S2-61): <see cref="PlayerId"/> has <see cref="FriendId"/> in the list. A friendship is
/// two rows, one for each side, so that removing a friend only changes the list of whoever removed. It is kept by
/// character id, so a rename keeps it, and it goes with the character (either side): deleting a character deletes
/// both its list and every row that names it.
/// </summary>
public class PlayerFriend
{
    public uint PlayerId { get; set; }
    public Player Player { get; set; } = null!;
    public uint FriendId { get; set; }
    public Player Friend { get; set; } = null!;

    internal static void Configure(EntityTypeBuilder<PlayerFriend> builder, DatabaseFacade database)
    {
        builder.HasKey(x => new { x.PlayerId, x.FriendId });
        builder.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Friend).WithMany().HasForeignKey(x => x.FriendId).OnDelete(DeleteBehavior.Cascade);
    }
}
