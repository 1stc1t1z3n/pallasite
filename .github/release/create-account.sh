#!/bin/sh
# Creates a player account. It asks for the name and the password.
umask 077 # the database has password hashes: for this user only
cd "$(dirname "$0")" || exit 1
DOTNET_ENVIRONMENT=Production exec ./Pallasite.Single create-account "$@"
