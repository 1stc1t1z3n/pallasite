# Documentation

## Run a server

- [Getting started](guide/getting-started/user.md), [Docker](guide/getting-started/docker.md), [client setup](guide/getting-started/client.md)
- [Configuration](guide/configuration/index.md)
- [Operations](guide/guides/operations.md), [accounts](guide/guides/account-creation.md), [player permissions](guide/guides/player-permission.md)

## Change the engine

- [Developer setup](guide/getting-started/developer.md), [technical rules](../CLAUDE.md), [contributing](../CONTRIBUTING.md)
- [Decisions](decisions/README.md)
- [Writing a feature](guide/guides/features.md), [migrations](guide/guides/dev-migrations.md), [benchmarks](guide/guides/benchmarks.md)
- [Plugin API breaks](project/API-BREAKS.md)

## Write content

- [Writing quests](guide/guides/writing-quests.md)
- [Design](design/README.md)

## Follow the project

- [Roadmap](project/ROADMAP.md), [backlog](project/BACKLOG.md), [parity with the classic game](project/classic-parity.md)
- [Headless tests](project/HEADLESS-TESTS.md), [security scenarios](project/security-e2e-matrix.md), [client validation](project/reference-client-validation.md)
- [Reports](reports): measurements and research, by date

`guide` is what the documentation site shows; `site` only builds it (`npm ci` and `npm start` there).
