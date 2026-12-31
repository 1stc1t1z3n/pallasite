# Player Permissions

By default every player has no permissions to execute commands.
At some point you might want to make a user an admin to execute commands.

## Authorization concept

The authorization works as follows:

* A player can be in any number of groups
* A group has any number of permissions
* A permission is the name of one command

The group `Operator` (`45bff707-1836-42b7-956d-00b9b69e0ee0`) exists from the start and is the group of the GMs.

## Add permissions for a player

Run this in the game database with any tool. The names are quoted for MySQL; the player's `Id` is in the table `Players`.

```sql
SET @PlayerId = 2; -- the Id of the player
SET @GroupId = uuid();
INSERT INTO `PermissionGroups` (`Id`, `Name`) VALUES (@GroupId, 'admins');
INSERT INTO `Permissions` (`Id`, `GroupId`, `Command`) VALUES (uuid(), @GroupId, 'spawn');
INSERT INTO `Permissions` (`Id`, `GroupId`, `Command`) VALUES (uuid(), @GroupId, 'give');
INSERT INTO `PermissionUsers` (`GroupId`, `PlayerId`) VALUES (@GroupId, @PlayerId);
```

This creates the group `admins`, lets it run `/spawn` and `/give`, and puts the player in it. Restart the game server, or
run `/reload_perms` as a GM. `/help` lists the commands.
