# Contributing to HvO-Connect-Community-API

Thank you for contributing! 🙌

## Getting Started
1. Fork the repo and clone your fork.
2. Install .NET SDK (check for version first).
3. Configure **Keycloak** as described below.
4. Configure **docker-compose.yml** as described (marked with #todo)
5. Start via:
   ```bash
   docker compose up -d
   ```

## Keycloak (most important settings)
⚠️ Important: There is a difference between **Backend Client** and **Frontend Client**.

### Backend Client (for API)

1. Create a realm (if not done already, use same as for APP)
2. Create a client for api (**Client Protocol**: openid-connect; **Access Type**: confidential)
3. Set **redirect URIs** and activate: **Client authentication**, **Authorization**, **Standart flow**, **Implicit flow** and **Direct access grants**
4. Activate **Service Accounts** and click on **Service Account Roles**, then add the following roles: 
   - `realm-management / query-clients`  
   - `realm-management / query-groups`  
   - `realm-management / query-users`  
   - `realm-management / view-users` 
   - `realm-management / manage-users`
5. Adjust additional settings (e.g. E-Mail verification, Token ifetime, ...)
6. Create a user (if not done yet)

### Frontend Client (for APP)
➡️ See [HvO-Connect-Community-APP](https://github.com/HvO-Connect/hvo-connect-community-app).