# Lykos Health — Community Health Report Portal

Residents report public health concerns (food safety, unsafe housing, sanitation) with an optional photo and get a tracking ID to check status. Built with **ASP.NET Core (.NET 10) Razor Pages + EF Core** on **AWS (EC2, RDS PostgreSQL, S3, Lambda)**.

**Residents** (no account) submit a report with an optional photo, get a tracking ID, and look up its status.
**Staff** sign in to a dashboard where they filter and sort reports, open a report to see its sanitized photo, move it through **New → In review → Resolved** (with reopen), and add internal notes.
**Admins** also create staff accounts, grant or remove admin access, disable accounts, and reset passwords.

## Architecture

```mermaid
flowchart LR
    U[Resident browser] -- HTTPS --> N[Nginx + Let's Encrypt<br/>EC2 t4g.micro, public subnet]
    N -- 127.0.0.1:5000 --> K[ASP.NET Core<br/>Razor Pages]
    S[Staff browser] -- HTTPS, Identity cookie --> N
    K -- EF Core / Npgsql, TLS<br/>as lykos_app --> DB[(RDS PostgreSQL<br/>private subnets)]
    K -- GetParametersByPath --> SSM[SSM Parameter Store<br/>/lykos/prod/*]
    K -. presign PUT uploads/, 5 min .-> U
    K -. presign GET sanitized/, 5 min .-> S
    U -- PUT photo --> S3[(S3 private bucket<br/>uploads/ · sanitized/)]
    S3 -- ObjectCreated uploads/ --> L[Lambda .NET 10<br/>validate + strip EXIF]
    L -- clean copy to sanitized/,<br/>delete original --> S3
    L --> CW[CloudWatch Logs]
```

- **EC2** has an IAM instance role, so no AWS keys are stored anywhere. Admin access is through SSM Session Manager, and port 22 is closed. IMDSv2 is required.
- **RDS** is not publicly accessible. Its security group only allows 5432 from the web server's security group. Connections use TLS, verified against the RDS CA bundle.
- **S3**: Block Public Access is fully on, objects are encrypted with SSE-S3, and a bucket policy requires TLS. Browsers upload directly with presigned PUT URLs that last 5 minutes. CORS allows only the site origin.
- **Lambda** runs outside the VPC (so no NAT gateway is needed). It checks the real file type (JPEG/PNG magic bytes) and size (5 MB or less), then fully decodes the image with ImageSharp. That catches files that only fake the header and caps images at 24 MP to block decompression bombs. It applies EXIF orientation to the pixels, strips **all metadata (EXIF including GPS, IPTC, XMP)**, downscales anything over 4096 px, and writes the clean copy to `sanitized/<same name>`. It then deletes the original, so un-sanitized photos never persist. Invalid files are deleted too, and every outcome is logged as structured JSON. A 1-day lifecycle rule on `uploads/` is a safety net.
- **Infrastructure as code** lives in [`infra/stack.yaml`](infra/stack.yaml) (CloudFormation), with the artifacts bucket in [`infra/bootstrap.yaml`](infra/bootstrap.yaml).

## Project layout

```
src/LykosHealth.Web/              Razor Pages app, Identity, EF Core DbContext + migrations
  Pages/Report, Status            public pages
  Pages/Staff                     dashboard + report detail   (Staff or Admin role)
  Pages/Admin                     staff account management    (Admin role)
  Pages/Account                   login, logout, change password
src/LykosHealth.UploadValidator/  S3-triggered Lambda (validation + EXIF stripping)
tests/LykosHealth.Tests/          xUnit unit tests + integration tests (WebApplicationFactory + Testcontainers)
tests/a11y/                       axe-core / keyboard / reflow audit (Playwright)
infra/                            CloudFormation, nginx, systemd, build/deploy scripts
```

## Local setup

Requires the .NET 10 SDK (or newer) and Docker.

```bash
docker compose up -d                         # Postgres 17 on 127.0.0.1:5432
dotnet tool install -g dotnet-ef
dotnet ef database update -p src/LykosHealth.Web

# The first admin is seeded on startup when no admin exists. You must change the password at first sign-in.
Seed__AdminEmail=admin@local.test Seed__AdminPassword=change-me-on-first-login \
  dotnet run --project src/LykosHealth.Web   # http://localhost:5238, staff sign-in at /Account/Login
```

Photo upload is hidden locally unless `Storage:BucketName` is set, and setting it requires AWS credentials.

## Tests

```bash
dotnet test        # Docker must be running: integration tests start a Postgres container
```

- **Unit tests:** tracking IDs, form validation, status transitions, magic-byte detection, and EXIF/GPS stripping. The stripping tests build JPEGs that contain real GPS tags and assert the tags are gone. Orientation, downscaling and corrupt files are also covered. The Lambda flow runs against a mocked S3 client: valid files are sanitized and the original deleted, while fake, corrupt and oversized files are deleted.
- **Integration tests** use `WebApplicationFactory` and a throwaway PostgreSQL 17 container with the real migrations applied. They cover:
  - Submit → confirm → status lookup. The lookup must not leak the description or email.
  - The error summary and its ARIA wiring, and requests missing an anti-forgery token are rejected.
  - Anonymous users are redirected to login, staff can't open admin pages, and temporary passwords must be changed.
  - Lockout after 5 failed attempts, plus the generic login error.
  - Dashboard filters, status transitions (including blocked ones), the optimistic-concurrency conflict, and notes with their audit entries.
  - Disabling an account, admin self-protection, and sign-out.
- **Accessibility:** `tests/a11y` runs axe-core (WCAG 2.1 A/AA plus best practices) against 22 page states, including error, empty and success states. It also checks keyboard behavior (skip link, focus on the error summary, error links focusing their fields) and reflow at 320 px.
  ```bash
  cd tests/a11y && npm install && npx playwright install chromium && node audit.mjs   # app running on :5238 with a fresh seed admin
  ```

## Deployment (us-east-2)

One-time setup:
1. Create a **$5 monthly AWS Budget** with email alerts.
2. Store the RDS master password as a SecureString in SSM: `/lykos/admin/db-master-password`.
3. Deploy `infra/bootstrap.yaml` as stack `lykos-bootstrap`. This creates the deploy bucket `lykos-deploy-<account>-<region>`.

Each release:
1. Run `infra/scripts/package.sh`. It builds `artifacts/upload-validator-<ver>.zip` and `artifacts/lykos-<ver>.tar.gz` (a self-contained linux-arm64 app plus an EF migrations bundle).
2. Upload both to the deploy bucket (`lambda/` and `releases/`).
3. Create or update stack `lykos` from `infra/stack.yaml` with the parameters `DomainName`, `DeployBucketName`, `LambdaCodeKey` and `DbEngineVersion`. Use `CAPABILITY_NAMED_IAM`.
4. Set the config in SSM:
   - `/lykos/migrate/ConnectionStrings/Default` (SecureString): `Host=<DbEndpoint>;Database=lykos;Username=lykos_admin;Password=…;SSL Mode=VerifyFull;Root Certificate=/opt/lykos/rds-ca.pem`. This is the RDS master user, used only for migrations.
   - `/lykos/prod/ConnectionStrings/Default` (SecureString): the same string with `Username=lykos_app` and its own random password. This is what the app uses. The deploy script creates or updates this role.
   - `/lykos/prod/Storage/BucketName` (String): `<ReportsBucketName>`
   - `/lykos/prod/Seed/AdminEmail` (String) and `/lykos/prod/Seed/AdminPassword` (SecureString): the first admin. It's created only if no admin exists and must change its password at first sign-in. You can delete these parameters after that.
5. Point DNS (DuckDNS) at the stack's `PublicIp` output.
6. Run `infra/scripts/deploy-on-host.sh` on the instance with SSM Run Command. It downloads and extracts the release, runs migrations as `lykos_admin`, then ensures the `lykos_app` role. That role has DML on the app tables and default privileges for future tables, but no DDL and no access to the migration history. Finally it installs the systemd unit and nginx site and runs a health check. The first time, also run `certbot --nginx -d <domain> --redirect`.

### Teardown

To stop all charges:
1. Delete stack `lykos`. RDS leaves a final snapshot, and the reports bucket is retained.
2. Delete that snapshot.
3. Empty and delete `lykos-reports-*` and `lykos-deploy-*`, then delete stack `lykos-bootstrap`.
4. Delete the `/lykos/*` SSM parameters.

## Security notes

- Server-side validation uses data annotations. Every POST has an anti-forgery token, including the presign endpoint.
- EF Core runs parameterized queries only. There is no raw SQL. The app connects as `lykos_app`, which can't create, alter or drop tables, so even a SQL injection bug couldn't change the schema.
- **Authentication:** ASP.NET Core Identity (PBKDF2 password hashes with per-user salts). Passwords are at least 12 characters. Accounts lock for 15 minutes after 5 failures. Login is rate limited per IP, and one generic error message keeps accounts from being enumerated. Admin-issued passwords are temporary, and users must change them before reaching any staff page. Disabling an account or changing its roles rotates the security stamp, which revokes existing sessions within 5 minutes.
- **Authorization:** Razor Pages folder conventions. `/Staff` requires the Staff or Admin role, and `/Admin` requires Admin. Admins can't demote or disable themselves.
- **Session cookie:** `HttpOnly`, `Secure`, `SameSite=Strict`, with an 8-hour sliding expiry. Staff pages are sent with `Cache-Control: no-store`.
- **Concurrency:** status changes use PostgreSQL `xmin` as an optimistic concurrency token. If two staff update the same report, one gets a "someone else updated this" message instead of silently overwriting. Every status change also writes an audit note.
- Tracking IDs are `LH-` plus 8 Crockford base32 characters (40 bits from a CSPRNG), so they can't be guessed sequentially. Status lookup shows only status, category and dates. It never shows the description, email or photo.
- The server accepts only photo keys matching `uploads/<guid>.(jpg|png)`, so a client can't attach some other object to a report.
- Public pages are rate limited by IP (ASP.NET Core rate limiting).
- Security headers: CSP (no inline script or style), HSTS, `nosniff`, `Referrer-Policy: no-referrer`, and `frame-ancestors 'none'`.
- Least-privilege IAM. The web role can only `PutObject` to `uploads/*` (for presigning), `GetObject` from `sanitized/*`, read `/lykos/prod/*` and read `/lykos/migrate/*`. Staff only ever see sanitized photos, through 5-minute presigned GET URLs. The Lambda role is scoped to the bucket's prefixes. The Lambda trust policy is pinned to the account with `aws:SourceAccount`.
- systemd sandboxing: `ProtectSystem=strict`, `NoNewPrivileges` and related settings. Data Protection keys persist in `/var/lib/lykos/keys`.

## Accessibility notes (WCAG 2.1 AA target)

- Semantic landmarks, a skip link, and `aria-current` on navigation.
- Every input has a label. Grouped fields (category radios, "When and where") are in fieldsets with legends.
- After a failed submit, focus moves to the **error summary**. Each summary link moves focus to its field. Invalid fields get `aria-invalid` and an `aria-describedby` that points at their error message.
- Focus is always visible (a high-contrast yellow and black ring). Text meets 4.5:1 contrast. Status is shown as text plus an icon, never color alone.
- Photo upload is progressive enhancement. It has an `aria-live` status region, and the form works without JavaScript.
- Staff dashboard:
  - Filters are labelled form controls, and sorting uses a labelled select rather than clickable headers.
  - The results count is a heading. The table has a caption, `scope`d headers and row headers, and sits in a focusable, labelled scroll region so it reflows at 320 px.
  - Pagination uses `aria-current="page"`.
  - Status-change and note results move focus to a status message.
  - Repeated action buttons carry visually hidden context, for example "Disable *alice@…*".
- Every page's `<title>` starts with "Error:" when the page shows validation errors.
- **Verified:** axe-core found 0 WCAG 2.1 A/AA violations across 22 page states, keyboard behavior is correct, and nothing reflows badly at 320 px (`tests/a11y`). Still to do by hand: an NVDA (or VoiceOver) pass and a Lighthouse run in Chrome DevTools.

## Third-party notes

- [SixLabors.ImageSharp](https://github.com/SixLabors/ImageSharp) 3.1 is used under the Six Labors Split License, which is free for open-source and small projects. ImageSharp 4.x requires a commercial license key at build time, so the project stays on 3.1.
