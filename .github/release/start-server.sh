#!/bin/sh
# Starts the server. Stop it with Ctrl+C.
cd "$(dirname "$0")" || exit 1
DOTNET_ENVIRONMENT=Production exec ./Pallasite.Single
