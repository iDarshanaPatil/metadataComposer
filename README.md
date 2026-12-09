# MetadataComposer

A workspace for managing app configuration and secrets, organized as organizations → apps → namespaces → variables. Secrets are encrypted with AES-256-GCM and every change is recorded in history.

<!-- Demo: add a short clip or screenshot here -->


## Features

- Organizations, apps and namespaces, each app with a protected `default` namespace.
- Variable types: `string`, `number`, `boolean`, secret, and `ref` (points to another namespace).
- Locked-by-default editing: stage changes, review the diff, then save in one atomic batch.
- Secrets hidden by default; every reveal is audited.
- Copy namespaces or variables between apps (re-encrypted for the destination, never overwrites).
- Filterable history, and a zoomable tree view of the whole hierarchy.
- Read-only config API for scripts and deployments.

<!-- Screenshots: editor, review dialog, tree view -->

## Tech stack

| Area | Technology |
| --- | --- |
| Backend | C#, ASP.NET Core 9 minimal APIs, EF Core 9 |
| Database | PostgreSQL 17 |
| Frontend | React 18, TypeScript, Vite, Tailwind, D3 |
| Hosting | Docker Compose, Nginx |
| Tests | xUnit, Vitest |

## Quick start

Requires Docker Desktop.

```bash
python3 scripts/setup.py   # creates .env with your password and keys
docker compose up --build
```

Open **http://localhost:8080** and sign in. Use `localhost`, not `127.0.0.1`.

Stop with `docker compose down`. Data is kept in the `postgres_data` volume; don't add `--volumes` unless you want to delete it.

> Back up `.env` together with your database. Without `MASTER_KEY`, stored secrets can't be decrypted.

## Local development

Requires the .NET 9 SDK and Node 22.

```bash
docker compose up -d db

cd backend-dotnet
ALLOWED_ORIGIN=http://localhost:5173 dotnet watch --project src/MetadataComposer.Api
```

In a second terminal:

```bash
cd frontend
npm install
npm run dev -- --host localhost
```

Open http://localhost:5173. The backend runs on port 8000 and applies migrations on startup.

To add a migration:

```bash
cd backend-dotnet
dotnet tool restore
dotnet ef migrations add <Name> --project src/MetadataComposer.Api --output-dir Data/Migrations
```

## Project structure

```text
backend-dotnet/src/MetadataComposer.Api/
  Endpoints/        route definitions
  Contracts/        request validation and response shapes
  Services/         business logic
  Domain/           entities and naming rules
  Data/             DbContext and migrations
  Security/         login, sessions, CSRF, encryption
  Infrastructure/   error handling, request safety, transactions
backend-dotnet/tests/   xUnit integration tests
frontend/src/           React app
```

## Tests

```bash
# Backend (uses a separate throwaway database)
docker compose --profile test run --build --rm test

# Frontend
cd frontend && npm test
```

## API

Routes live under `/api/v1`. Browser clients sign in with `POST /api/auth/login` and send the `X-CSRF-Token` header (from `GET /api/auth/me`) on writes.

For scripts, set `READ_API_TOKEN` in `.env` and pass it as `Authorization: Bearer <token>`. This token can read all configuration, including secrets, but cannot write.

```text
GET /api/v1/config/org/web-dev
GET /api/v1/config/org/web-dev?expand=1
GET /api/v1/config/org/web-dev?refs=database.PASSWORD&reveal=true
```

Response: `{ "config": { ... }, "missing": [...] }`. Hidden secrets are returned as `null`.

## Limitations

- Single-owner login; no users or roles yet.
- Built for local use. For production, add HTTPS, set `COOKIE_SECURE=true` and `ALLOWED_ORIGIN`, and use managed secrets and backups.
