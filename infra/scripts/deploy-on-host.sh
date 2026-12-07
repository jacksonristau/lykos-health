#!/usr/bin/env bash
# Runs ON the EC2 instance (via SSM Run Command) from inside an extracted release directory.
# Usage: deploy-on-host.sh <release-dir>
#
# Two database identities:
#   /lykos/migrate/ConnectionStrings/Default  - lykos_admin (RDS master): runs migrations, manages lykos_app
#   /lykos/prod/ConnectionStrings/Default     - lykos_app: what the web app uses (DML only, no DDL)
set -euo pipefail
REL_DIR="$1"
DOMAIN="$(cat /opt/lykos/domain)"
export AWS_REGION=us-east-2

param() { aws ssm get-parameter --name "$1" --with-decryption --query Parameter.Value --output text; }
field() { echo "$1" | tr ';' '\n' | sed -n "s/^$2=//p" | head -1; }

echo "==> Migrating database (as admin)"
ADMIN_CONN="$(param /lykos/migrate/ConnectionStrings/Default)"
chmod +x "$REL_DIR/efbundle"
"$REL_DIR/efbundle" --connection "$ADMIN_CONN"

echo "==> Ensuring least-privilege app role"
APP_CONN="$(param /lykos/prod/ConnectionStrings/Default)"
APP_USER="$(field "$APP_CONN" Username)"
APP_PW="$(field "$APP_CONN" Password)"
ADMIN_USER="$(field "$ADMIN_CONN" Username)"
if [ "$APP_USER" != "$ADMIN_USER" ]; then
  # Password and SQL go over stdin, so they never appear in the process list.
  PGPASSWORD="$(field "$ADMIN_CONN" Password)" psql -v ON_ERROR_STOP=1 -q \
    "host=$(field "$ADMIN_CONN" Host) dbname=$(field "$ADMIN_CONN" Database) user=$ADMIN_USER sslmode=verify-full sslrootcert=/opt/lykos/rds-ca.pem" <<SQL
\set app_user '$APP_USER'
\set app_pw '$APP_PW'
SELECT NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'app_user') AS create_role \gset
\if :create_role
  CREATE ROLE :"app_user" LOGIN;
\endif
ALTER ROLE :"app_user" WITH LOGIN PASSWORD :'app_pw';  -- new roles are already NOSUPERUSER/NOCREATEDB/NOCREATEROLE (RDS master cannot set them)
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
GRANT CONNECT ON DATABASE lykos TO :"app_user";
GRANT USAGE ON SCHEMA public TO :"app_user";
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO :"app_user";
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO :"app_user";
REVOKE ALL ON "__EFMigrationsHistory" FROM :"app_user";
ALTER DEFAULT PRIVILEGES FOR ROLE "$ADMIN_USER" IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO :"app_user";
ALTER DEFAULT PRIVILEGES FOR ROLE "$ADMIN_USER" IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO :"app_user";
SQL
fi
unset ADMIN_CONN APP_CONN APP_PW

echo "==> Installing release"
chown -R root:lykos "$REL_DIR/app" && chmod -R g+rX,o-rwx "$REL_DIR/app"
chmod +x "$REL_DIR/app/LykosHealth.Web"
ln -sfn "$REL_DIR" /opt/lykos/current

install -m 644 "$REL_DIR/lykos.service" /etc/systemd/system/lykos.service
echo "AllowedHosts=$DOMAIN;localhost;127.0.0.1" > /etc/lykos.env
systemctl daemon-reload
systemctl enable lykos
systemctl restart lykos

# Install nginx site only if certbot hasn't taken it over yet
if ! grep -q "managed by Certbot" /etc/nginx/conf.d/lykos.conf 2>/dev/null; then
  sed "s/__DOMAIN__/$DOMAIN/" "$REL_DIR/lykos.conf" > /etc/nginx/conf.d/lykos.conf
fi
nginx -t && systemctl reload nginx

echo "==> Health check"
for i in $(seq 1 30); do
  if curl -sf http://127.0.0.1:5000/healthz >/dev/null; then echo "healthy"; break; fi
  sleep 2
done
curl -sf http://127.0.0.1:5000/healthz

# Keep the 3 most recent releases
ls -1dt /opt/lykos/releases/*/ | tail -n +4 | xargs -r rm -rf
