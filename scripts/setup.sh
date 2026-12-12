#!/bin/sh
# Generate local configuration (.env) with fresh keys. Requires only openssl.
set -eu

target="$(cd "$(dirname "$0")/.." && pwd)/.env"
if [ -e "$target" ]; then
  echo ".env already exists; leaving your keys unchanged."
  exit 0
fi

echo 'Create a Google OAuth client (type "Web application") with redirect URI'
echo '  http://localhost:8080/api/auth/google/callback'
printf 'Google client ID: '; read -r client_id
printf 'Google client secret: '; read -r client_secret
printf 'Your Google email (owns existing data): '; read -r owner_email
owner_email=$(printf '%s' "$owner_email" | tr '[:upper:]' '[:lower:]')

db_password=$(openssl rand -hex 24)
umask 077
cat > "$target" <<EOF
MASTER_KEY=$(openssl rand -base64 32)
SESSION_SECRET=$(openssl rand -hex 32)
GOOGLE_CLIENT_ID=$client_id
GOOGLE_CLIENT_SECRET=$client_secret
OWNER_EMAIL=$owner_email
POSTGRES_PASSWORD=$db_password
DATABASE_URL=postgresql://metadata:$db_password@localhost:5433/metadata
ALLOWED_ORIGIN=http://localhost:8080
COOKIE_SECURE=false
READ_API_TOKEN=
EOF

echo "Created .env. Keep a private backup: the master key is required to decrypt your secrets."
echo "Next: docker compose up --build"
