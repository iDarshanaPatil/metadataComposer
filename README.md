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

## Application flow

In Docker Compose, Nginx serves the React app and proxies `/api/*` to ASP.NET Core. In local development, Vite provides the API proxy. The API uses EF Core to store accounts, workspace data, and history in PostgreSQL.

```mermaid
flowchart TD
    accTitle: MetadataComposer application flow
    accDescr: Browser sign-in leads to a private workspace for reading, editing, and revealing variables. Deployment scripts use a separate config read path.

    subgraph SignIn["1. Browser sign-in"]
        direction TB
        Open["Open the React app"] --> Me["GET /api/auth/me"]
        Me --> Session{"Valid session?"}
        Session -->|Yes| Csrf["Return user profile and CSRF token"]
        Session -->|No| Start["Continue with Google: GET /api/auth/google"]
        Start --> Google["Redirect to Google with OAuth state and a PKCE challenge"]
        Google --> Callback["Callback: check state, exchange code, validate ID token claims"]
        Callback --> Accepted{"Sign-in accepted?"}
        Accepted -->|No| Retry["Return to sign-in with an error"]
        Retry --> Start
        Accepted -->|Yes| Account["Create or update account by Google subject"]
        Account --> Cookie["Set HTTP-only session cookie and redirect to the app"]
        Cookie --> Me
    end

    subgraph Workspace["2. Browse and edit the private workspace"]
        direction TB
        Browse["Select organization, app, and namespace"]
        Browse --> Load["GET /api/v1/variables/{org}/{app}/{ns}"]
        Load --> View["Show variables and namespace revision; secrets are masked"]
        View -->|Unlock editing| Draft["Stage additions, updates, or deletions in the browser"]
        Draft --> Review["Review the diff"]
        Review -->|Discard| View
        Review -->|Confirm| Batch["POST to the variables route with /batch<br/>Send revision, changes, and CSRF header"]
        Batch --> Validate["Verify session and CSRF; scope to the account<br/>Lock the app and check revision and changes"]
        Validate -->|Stale revision| Conflict["409 Conflict<br/>Discard the draft and reload before editing"]
        Conflict --> Load
        Validate -->|Other error| Failed["Show error; no partial save"]
        Validate -->|Valid| Save["Apply changes, encrypt secrets, record history, and update the revision"]
        Save --> Commit["Commit variables, revision, and history together"]
        Commit -->|Success| Load
        Commit -->|Failure| Failed
        View -->|Reveal or copy secret value| Reveal["POST to the variable route with /reveal<br/>Send CSRF header"]
        Reveal --> Plaintext["Verify session and CSRF, then decrypt<br/>Commit the reveal audit before returning plaintext"]
    end

    subgraph Config["3. Read app config for scripts or deployments"]
        direction TB
        Script["Script or deployment sends READ_API_TOKEN as Bearer token"]
        Script --> ConfigGet["GET /api/v1/config/{org}/{app}"]
        ConfigGet --> Reader["Validate token and resolve OWNER_EMAIL account<br/>Browser sessions also work"]
        Reader -->|Unauthorized| Denied["401: no valid session or usable read token"]
        Reader -->|Authorized| Select["Load scoped config and select refs<br/>Optionally expand references one level"]
        Select --> Show{"reveal=true?"}
        Show -->|No| Hide["Return null for secret values"]
        Show -->|Yes| Audit["Decrypt returned secrets and commit reveal audit entries"]
        Hide --> Result["Return JSON with config and missing keys"]
        Audit --> Result
    end

    Csrf --> Browse
```

- Every app starts with a protected `default` namespace. The account matching `OWNER_EMAIL` can claim unassigned organizations from before accounts existed.
- Secret values are encrypted with AES-256-GCM before storage. Copying a variable or namespace to another app re-encrypts secrets for the destination and rejects conflicts without overwriting existing entries.
- The read token is accepted only by the config endpoint, and the owner must sign in once before the token can be used. `refs` selects specific variables; `expand=1` controls whether namespace references are expanded.

## Quick start

Requires Docker Desktop.

First, in Google Cloud Console create an OAuth client of type **Web application** with the authorized redirect URI `http://localhost:8080/api/auth/google/callback` (in general, `ALLOWED_ORIGIN` + `/api/auth/google/callback`).

```bash
./scripts/setup.sh         # creates .env with your Google client, owner email and keys
docker compose up --build
```

Open **http://localhost:8080** and choose **Continue with Google**. Signing in for the first time creates your account; every account has its own private workspace. The account matching `OWNER_EMAIL` takes over any orgs created before accounts existed. Use `localhost`, not `127.0.0.1`.

Stop with `docker compose down`. Data is kept in the `postgres_data` volume; don't add `--volumes` unless you want to delete it.

> Back up `.env` together with your database. Without `MASTER_KEY`, stored secrets can't be decrypted.

## Hosting and upgrading

- The Compose ports bind to localhost. For public hosting, terminate HTTPS at a reverse proxy and serve the frontend and `/api/*` on the same origin. Set `ALLOWED_ORIGIN` to that HTTPS origin, set `COOKIE_SECURE=true`, and register the exact `<origin>/api/auth/google/callback` URI with Google.
- Inject real credentials through the host's secret settings, not Git. Set `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET`, `MASTER_KEY`, `SESSION_SECRET`, and `DATABASE_URL` for the backend. Compose overrides `DATABASE_URL` to use its bundled PostgreSQL; when hosting the API outside Compose, point it at your PostgreSQL 17 database directly.
- When upgrading, back up PostgreSQL and keep the existing `MASTER_KEY`. Add the Google settings and set `OWNER_EMAIL` to the Google account that should inherit existing organizations. `setup.sh` does not overwrite an existing `.env`; for Compose, make sure it also contains `POSTGRES_PASSWORD` matching your database. The API applies migrations on startup; old password sessions must sign in again, and the owner must sign in once before `READ_API_TOKEN` works.

## Local development

Requires the .NET 9 SDK and Node 22.

```bash
docker compose up -d db

cd backend-dotnet
ALLOWED_ORIGIN=http://localhost:5173 dotnet watch --project src/MetadataComposer.Api
```

Add `http://localhost:5173/api/auth/google/callback` as a redirect URI on your Google OAuth client for this setup.

In a second terminal:

```bash
cd frontend
npm install
npm run dev -- --host localhost
```

Open http://localhost:5173. The backend runs on port 8000 and applies migrations on startup. If you're reusing an older `.env`, use port `5433` in `DATABASE_URL` to connect to the Compose database from the host.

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

Routes live under `/api/v1`. Browser clients sign in by navigating to `GET /api/auth/google` and send the `X-CSRF-Token` header (from `GET /api/auth/me`) on writes.

For scripts, set `READ_API_TOKEN` in `.env` and pass it as `Authorization: Bearer <token>`. This token reads the `OWNER_EMAIL` account's configuration, including secrets, but cannot write.

```text
GET /api/v1/config/org/web-dev
GET /api/v1/config/org/web-dev?expand=1
GET /api/v1/config/org/web-dev?refs=database.PASSWORD&reveal=true
```

Response: `{ "config": { ... }, "missing": [...] }`. Hidden secrets are returned as `null`.

## Limitations

- Google sign-in only. Workspaces are private; orgs can't be shared with other accounts yet.
