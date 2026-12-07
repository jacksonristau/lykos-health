#!/usr/bin/env bash
# Builds release artifacts into ./artifacts:
#   upload-validator-<ver>.zip   Lambda (linux-arm64)
#   lykos-<ver>.tar.gz           self-contained web app + EF migration bundle + host config
set -euo pipefail
cd "$(dirname "$0")/../.."
VER="${1:-$(date -u +%Y%m%d%H%M%S)}"
OUT=artifacts; STAGE="$OUT/stage-$VER"
rm -rf "$STAGE"; mkdir -p "$STAGE/app" "$OUT"

echo "==> Lambda"
dotnet publish src/LykosHealth.UploadValidator -c Release -r linux-arm64 --self-contained false -o "$STAGE/lambda"
(cd "$STAGE/lambda" && zip -qr "../../upload-validator-$VER.zip" .)

echo "==> Web app"
dotnet publish src/LykosHealth.Web -c Release -r linux-arm64 --self-contained true -p:PublishSingleFile=false -o "$STAGE/app"

echo "==> EF migrations bundle"
dotnet ef migrations bundle -p src/LykosHealth.Web -r linux-arm64 --self-contained --force -o "$STAGE/efbundle"

cp infra/nginx/lykos.conf infra/systemd/lykos.service infra/scripts/deploy-on-host.sh "$STAGE/"
COPYFILE_DISABLE=1 tar --no-xattrs -C "$STAGE" -czf "$OUT/lykos-$VER.tar.gz" app efbundle lykos.conf lykos.service deploy-on-host.sh
rm -rf "$STAGE"
echo "$VER" > "$OUT/LATEST"
ls -lh "$OUT"/*"$VER"*
