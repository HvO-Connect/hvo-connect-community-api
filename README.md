# HvO-Connect-Community-API

Backend of the [HvO-Connect-Community-APP](https://github.com/HvO-Connect/hvo-connect-community-app). It stores protocols, templates, groups and statistics,
creates the PDFs and checks the permissions. It is written in C# with ASP.NET Core.

## Requirements

- Docker, to run the API with its database, file storage and search
- A Keycloak realm (or HiOrg) for the login
- .NET 10 SDK, only for development

The API and the app must have the same release. Try the demo: <https://hvo-connect.de/demo/>

New here? [GETTING_STARTED.md](GETTING_STARTED.md) sets up Keycloak, the API and the app step by step.

## Run the API with Docker

1. Clone this repository and open the folder `src`:

   ```
   git clone https://github.com/HvO-Connect/hvo-connect-community-api.git
   cd hvo-connect-community-api/src
   ```

2. Copy the example configuration and enter your own values:

   ```
   cp .env.example .env
   ```

3. Create a certificate. The API signs the PDFs with it:

   ```
   mkdir -p certificates
   openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=HvO-Connect" -keyout certificates/key.pem -out certificates/cert.pem
   ```

   In Git Bash on Windows, put `MSYS_NO_PATHCONV=1` in front of the `openssl` command.
   The container must be able to read both files. Git ignores them, never commit the key.

4. Build and start everything:

   ```
   docker compose up --build -d
   ```

5. Open <http://localhost:3000/health>. The API is ready when it shows `Healthy`.

The API creates and updates the database when it starts. The values in `.env` are read when the container starts.
After a change, run `docker compose up -d` again.

| Service | Address |
|---|---|
| API | <http://localhost:3000> |
| API documentation, only with `ASPNETCORE_ENVIRONMENT=Development` | <http://localhost:3000/scalar> |
| Logs (Aspire dashboard) | <http://localhost:18888> |
| File storage (MinIO) | <http://localhost:9001> |

## Configuration

All settings are in `src/.env`. The file `.env.example` lists and explains them. These need your own values:

| Variable | Description |
|---|---|
| `DBPassword`, `MinioAccessKey`, `MinioSecretKey` | Passwords of the database and the file storage |
| `AUTH_PROVIDER_ID`, `Auth__Onboarding__Provider` | `keycloak` or `hiorg`, the same value twice |
| `AuthProviders__Keycloak__...` or `AuthProviders__HiOrg__...` | Addresses and clients of the login |
| `CUSTOMER_WEBAPP_URL` | Address of the web app, used in emails |
| `AllowedOrigins__0` | Address of the web app, so that the browser may call the API |
| `WebStorageKey__MasterKey` | Main key for the local data of the web app |
| `EMAIL__...` | Mail server |

### Keycloak client

The API and the app need different clients in the same realm. Create this one for the API:

- Client authentication: on
- Authentication flow: only **Service account roles**
- Service account roles: `view-users` and `view-realm` of the client `realm-management`. The API only reads the users and their roles.
- Client scope, only in Keycloak 26.8.2 or newer: `kc-admin-api` as **Default**. Without it, Keycloak answers `401` and the API cannot copy the users.

Enter its name in `AuthProviders__Keycloak__ServiceClientId` and its secret in `AuthProviders__Keycloak__ClientSecret`.
The client of the app is described in the [README of the app](https://github.com/HvO-Connect/hvo-connect-community-app#keycloak-client).

The API must reach Keycloak at the address in `AuthProviders__Keycloak__Authority`, and the app must use the same address.
Inside a container, `localhost` is the container itself.

The API copies the users from Keycloak when it starts and then every 50 minutes.

A person who manages the users in Keycloak needs other roles. Assign them to this user:
`manage-users` and `view-users` of the client `realm-management`, `manage-account` and `view-profile` of the client `account`.

### First login

Every new user gets the role `Default_ApplicationRole`. **Remove all permissions from this role after the setup.**
As long as it has permissions, every user can become an administrator.
The [README of the app](https://github.com/HvO-Connect/hvo-connect-community-app#first-login) shows the steps.

### Sharing protocols

The API can create links that open a protocol without a login. This needs a separate share service that is not part of the
community edition. Leave `ProtocolSharing__Enabled=false`.

### Production

- Set `ASPNETCORE_ENVIRONMENT=Production`. Keycloak then needs an `https://` address.
- Run the API behind a reverse proxy with HTTPS.
- Do not open the ports of the database, the file storage, the search and the dashboard to the internet.
- Leave `LOG_SENSITIVE_DATA=false`.

## Development

| Folder | Content |
|---|---|
| `src/API` | Endpoints, permissions, database, encryption and jobs |
| `src/HVO.Domain` | Shared data types |
| `src/HVO.Fields` | Fields of a protocol and their validation |
| `src/HVO.Protocol` | PDF export |
| `tests/API.Tests` | Tests |
| `src/API.IntegrationTests` | Tests against a real database, search and Keycloak |

Run the tests before a commit:

```
dotnet test tests/API.Tests/API.Tests.csproj
```

The integration tests need Docker and the `TEST_AUTH_...` values in `src/.env`.

After a change to the database model, create a migration in `src/API`. Install the tool once with
`dotnet tool install --global dotnet-ef`:

```
dotnet ef migrations add MyChange
```

## Update

1. Read the [CHANGELOG](CHANGELOG.md) and make a backup of the database and the file storage.
2. Update the API first, then the app. Run in the folder `src`:

   ```
   git pull
   docker compose up --build -d
   ```

## Documentation

- **[CONTRIBUTING.md](CONTRIBUTING.md)**: how to develop and contribute
- **[CHANGELOG.md](CHANGELOG.md)**: what has changed
- **[SECURITY.md](SECURITY.md)**: how to report vulnerabilities
- **[CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md)**: rules for participating in this project

## License

This project is licensed under the AGPL-3.0 License. See [LICENSE](LICENSE) for details.
Earlier parts were published under the Apache License 2.0, see [LICENSES/Apache-2.0.txt](LICENSES/Apache-2.0.txt).

Third-party dependencies are licensed separately. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
**Public authorities need a paid license of QuestPDF**, the library that creates the PDFs.
