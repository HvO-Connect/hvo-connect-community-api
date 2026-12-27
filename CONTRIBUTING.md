# Contributing to HvO-Connect-Community-API

Thank you for considering contributing! 🚀

Issues and pull requests are welcome. Please follow the [Code of Conduct](CODE_OF_CONDUCT.md).
Report security problems as described in [SECURITY.md](SECURITY.md), not in an issue.

## Getting Started

1. Fork the repo and clone your fork.
2. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) and [Docker](https://docs.docker.com/get-started/get-docker/).
3. Set up `.env`, the certificate and Keycloak as described in the [README](README.md).
4. Build and start the API in the folder `src`:

   ```
   docker compose up --build -d
   ```

## Before you open a pull request

1. Run the tests:

   ```
   dotnet test tests/API.Tests/API.Tests.csproj
   ```

2. Never commit `.env`, certificates, passwords or real personal data.
3. Leave MediatR at version 12.5.0. Newer versions have a license that does not fit the AGPL.
4. Describe what you changed and how you tested it.

## How changes get into a release

The maintainers develop HvO-Connect in a separate project and publish each release here.
They add your accepted change to that project first, so it can take until the next release to appear here.
