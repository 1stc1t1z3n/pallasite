#!/bin/sh
# Starts the server. Stop it with Ctrl+C.
umask 077 # the database has password hashes: for this user only
cd "$(dirname "$0")" || exit 1
DOTNET_ENVIRONMENT=Production exec ./Pallasite.Single
