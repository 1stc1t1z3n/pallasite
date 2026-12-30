#!/bin/sh
# The server reads its game data and writes its database in one folder, /app/data. It is made anew at every start: a copy of
# /gamedata (never written), the quests of this image, and a link to the database in the volume.
set -e
umask 077 # the database has password hashes: for this user only

rm -f /app/data/database.db # the link of the last start: chmod and find have only the copy to look at
chmod -R u+w /app/data
find /app/data -mindepth 1 -delete
if ! cp -RL /gamedata/. /app/data/; then
    echo "The server did not start: the game data in /gamedata cannot be read by user $(id -u)" >&2
    exit 78
fi
if [ -e /app/data/database.db ]; then
    echo "Note: the database.db in /gamedata is not used. The database of this container is in /var/lib/pallasite"
fi
rm -rf /app/data/quests/shipped /app/data/database.db*
mkdir -p /app/data/quests
cp -R /app/quests-shipped /app/data/quests/shipped
ln -s /var/lib/pallasite/database.db /app/data/database.db # SQLite puts its -wal and -shm files beside the real one

exec /app/Pallasite.Single "$@"
