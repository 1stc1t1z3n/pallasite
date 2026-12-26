#!/bin/sh
# Creates a player account. It asks for the name and the password.
cd "$(dirname "$0")" || exit 1
DOTNET_ENVIRONMENT=Production exec ./Pallasite.Single create-account "$@"
