# Changelog
All notable changes to this project will be documented in this file.

## [2.1.2] - 2026-12-27

This version belongs to version 2.1.2 of the app. Update the API first, then the app.

### Added
- New fields, for example ventilation, blood gas, vascular access, perfusor, injury map, Glasgow Coma Scale, status times and vehicle trips
- Library with predefined protocol templates
- Address book
- Logo for exported PDF files
- Group hierarchy
- More statistics, for example comparison, durations, helper hours and mileage
- Sharing of protocols. It is off by default and needs a separate share service, see the README.
- Export and import of the system
- Login with HiOrg-Server

### Changed
- All settings are now in `src/.env`, see `src/.env.example`. Several settings have a new name.
- The build context of the Docker image is now the main folder of the project
- .NET 10

### Security
- Encrypted requests are always answered encrypted, in addition to HTTPS
- The server decides if a protocol is approved and writes the change history itself
- Logs contain no personal data by default
- Errors no longer contain internal details
- The certificate of OpenSearch is checked
- Names are escaped in emails

### Upgrade
- Make a backup of the database first. The API updates the database when it starts.
- Create `src/.env` from `src/.env.example` and enter your old values there. The old `docker-compose.yml` is replaced.
- Keycloak 26.8.2 or newer: add the client scope `kc-admin-api` to the client of the API, see the README.

## [v1] - 2025-08-31
### Added
- Initial open source release of HvO-Connect-Community-API
