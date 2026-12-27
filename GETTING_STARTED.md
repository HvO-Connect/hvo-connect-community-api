# Getting started

This guide sets up everything on one computer: Keycloak for the login, the API and the web app.
Use it to try HvO-Connect. For real data, read [Use it with real data](#use-it-with-real-data) first.

| Part | Address in this guide |
|---|---|
| Web app | <http://localhost:8080> |
| Keycloak | <http://host.docker.internal:8081> |
| API | <http://localhost:3000> |

## 1. Preparation

Install [Git](https://git-scm.com/downloads) and [Docker Desktop](https://docs.docker.com/get-started/get-docker/), and start Docker.
On Windows, run the commands in **Git Bash**, which is part of Git. `MSYS_NO_PATHCONV=1` in front of a command is only
needed there and does nothing on other systems.

Get both projects:

```
git clone https://github.com/HvO-Connect/hvo-connect-community-api.git
git clone https://github.com/HvO-Connect/hvo-connect-community-app.git
```

`host.docker.internal` is the name of your own computer inside a container. Docker Desktop also sets it up for your browser.
On Linux without Docker Desktop, use the IP address of your computer instead, for example `192.168.0.10`, in every step.

## 2. Keycloak

1. Start Keycloak. Choose your own admin password:

   ```
   MSYS_NO_PATHCONV=1 docker run -d --name keycloak -p 8081:8080 -v keycloak-data:/opt/keycloak/data -e KC_BOOTSTRAP_ADMIN_USERNAME=admin -e KC_BOOTSTRAP_ADMIN_PASSWORD=change-me quay.io/keycloak/keycloak:26.8.3 start-dev
   ```

2. Open <http://localhost:8081> after about a minute and log in as `admin`.
3. **Manage realms** -> **Create realm**. Name: `my-realm`.

### Client of the web app

**Clients** -> **Create client**:

| Setting | Value |
|---|---|
| Client type | OpenID Connect |
| Client ID | `web-client` |
| Client authentication | Off |
| Authentication flow | only **Standard flow** |
| PKCE Method | `S256` |
| Valid redirect URIs | `http://localhost:8080/callback.html` |
| Valid post logout redirect URIs | `http://localhost:8080` |
| Web origins | `http://localhost:8080` |

### Client of the API

1. **Clients** -> **Create client**:

   | Setting | Value |
   |---|---|
   | Client type | OpenID Connect |
   | Client ID | `api-client` |
   | Client authentication | On |
   | Authentication flow | only **Service account roles** |

2. Open the tab **Service account roles** -> **Assign role** -> **Client roles** and assign `view-users` and `view-realm` of
   `realm-management`. The API uses them to read the users and their roles. It cannot change anything.
3. Open the tab **Client scopes** -> **Add client scope**, select `kc-admin-api` and add it as **Default**.
4. Open the tab **Credentials** and copy the **Client secret**. You need it in the next step.

### Users

**Users** -> **Create new user**. Enter a username, email, first name and last name, and switch **Email verified** on.
Then open the tab **Credentials** -> **Set password** and switch **Temporary** off.

Create a second user to check the permissions later.

## 3. API

1. Open the folder and create the configuration:

   ```
   cd hvo-connect-community-api/src
   cp .env.example .env
   ```

2. Change these lines in `.env`:

   ```
   CUSTOMER_WEBAPP_URL=http://localhost:8080/
   DBPassword=<your own password>
   MinioAccessKey=<your own name>
   MinioSecretKey=<your own password, at least 8 characters>
   AuthProviders__Keycloak__Authority=http://host.docker.internal:8081/realms/my-realm/
   AuthProviders__Keycloak__KeycloakEndpoint=http://host.docker.internal:8081/admin/realms/my-realm/
   AuthProviders__Keycloak__ClientSecret=<the client secret from step 2>
   WebStorageKey__MasterKey=<output of: openssl rand -base64 32>
   ASPIRE_BROWSER_TOKEN=<your own password>
   ASPIRE_OTLP_API_KEY=<your own password>
   ```

3. Create the certificate that signs the PDFs:

   ```
   mkdir -p certificates
   MSYS_NO_PATHCONV=1 openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=HvO-Connect" -keyout certificates/key.pem -out certificates/cert.pem
   chmod 644 certificates/key.pem
   ```

4. Start the API. The first start takes several minutes:

   ```
   docker compose up --build -d
   ```

5. Open <http://localhost:3000/health>. It must show `Healthy`.

## 4. Web app

1. Open the folder and create the configuration:

   ```
   cd ../../hvo-connect-community-app
   cp .env.example .env
   ```

2. Change this line in `.env`:

   ```
   AUTH_ISSUER=http://host.docker.internal:8081/realms/my-realm/
   ```

3. Start the app:

   ```
   docker compose up --build -d
   ```

4. Open <http://localhost:8080> and log in with your first user.

## 5. Permissions

Do this right after the first login. Open **Settings** -> **Configure permissions**:

1. Add a group, click it, choose **edit permissions** and add a role.
2. Add yourself to the group with **edit user**.
3. Add a **system-wide role**, for example `ADMIN`, add yourself to it and grant it all permissions.
4. **Remove all permissions from Default_ApplicationRole.** Every new user gets this role. As long as it has permissions, every
   user can make themselves an administrator.

Log in with the second user and check that this user has no permissions.

## Use it with real data

The steps above are for a test on your own computer. A real server also needs:

- **HTTPS** for the app, the API and Keycloak, for example with a reverse proxy
- `ASPNETCORE_ENVIRONMENT=Production` in the `.env` of the API
- Keycloak in [production mode](https://www.keycloak.org/server/configuration-production) with its own database
- A firewall: only the app, the API and Keycloak may be reachable. Block the ports 5432, 9000, 9001, 9200, 9600 and 18888.
- Your own addresses instead of `localhost` in both `.env` files and in the clients of Keycloak
- Regular backups of the database, the file storage and the `.env` files

## If something does not work

| Problem | Solution |
|---|---|
| The health page does not open | Wait two minutes. Then look at the log: `docker compose logs api` |
| Keycloak shows `Invalid parameter: redirect_uri` | The redirect URI of `web-client` must be exactly `http://localhost:8080/callback.html` |
| The login works, but the app shows an error | `AUTH_ISSUER` of the app and `AuthProviders__Keycloak__Authority` of the API must be the same address |
| New users are missing | The API copies the users when it starts and then every 50 minutes. Run `docker compose restart api` |
| The login fails and the log of the API shows `401` from Keycloak | The client scope `kc-admin-api` is missing, see step 2. The API then does not know any user |
| The log of the API shows `403` from Keycloak | The role `view-users` or `view-realm` is missing, see step 2 |
| `host.docker.internal` does not open in the browser | Restart Docker Desktop, or use the IP address of your computer in every step |
