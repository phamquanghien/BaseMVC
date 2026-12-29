# BaseMVC

BaseMVC is an ASP.NET Core MVC foundation targeting .NET 10. Identity data is
stored in SQLite; the default local database is `basemvc.db`.

## Initial Identity setup

At startup, the application applies pending EF Core migrations and ensures the
`Administrator` and `SuperAdmin` roles exist. To create the initial SuperAdmin,
provide both settings through a secret provider before the first application
startup:

- `SeedAdmin:Email`
- `SeedAdmin:Password`

For environment-variable configuration, use `SeedAdmin__Email` and
`SeedAdmin__Password`. In development, use ASP.NET Core User Secrets; in
deployed environments, use the platform's secret store. Do not put the admin
password in `appsettings.json`, source control, or deployment manifests.

If neither setting is configured, the roles are still seeded and no admin
account is created. Providing only one setting fails startup with an explicit
configuration error. If an account with the configured email already exists,
it is assigned the `SuperAdmin` role without changing its password.

The connection string can be overridden with
`ConnectionStrings__DefaultConnection`.

## Health checks

`/health/live` is an anonymous liveness endpoint that reports whether the
application process is running. `/health/ready` is an anonymous readiness
endpoint that also checks connectivity to the configured SQLite database.
Both endpoints return a plain-text health status without exposing dependency
details.

## GitHub Actions deployment

The workflow in `.github/workflows/cicd.yml` restores, builds, and tests the
solution for pull requests and pushes to `master`. A successful push to
`master` also publishes `BaseMVC.WebUI` and deploys the publish output to the
IIS site's `/httpdocs/` directory over FTP. The deployment action is pinned to
a commit and does not perform a clean-slate deletion.

Before the first deployment, add these repository or `production` environment
Actions secrets in GitHub:

- `FTP_SERVER`: FTP hostname provided by the host, without a URL scheme.
- `FTP_USERNAME`: a dedicated deployment account restricted to the site's
  `/httpdocs/` directory.
- `FTP_PASSWORD`: that account's password.
- Optional `FTP_PORT`: FTP port (defaults to `21`).
- Optional `FTP_TARGET_DIR`: FTP path for the IIS site (defaults to
  `/httpdocs/`).

After the FTP secrets are configured, each successful push to `master`
deploys automatically. Pull requests run CI but never deploy. A missing or
invalid FTP secret causes the deploy job to fail instead of silently skipping
deployment.

Plain FTP does not encrypt credentials or transferred files. Use it only if
the hosting provider does not support SFTP or FTPS. Create a dedicated FTP
account with access restricted to the deployment directory, use a unique
strong password, and rotate it periodically. Do not reuse the hosting control
panel password. Prefer SFTP or FTPS with a valid certificate whenever the host
can provide it.

The workflow intentionally excludes `App_Data/` and SQLite database files so
deployments do not overwrite runtime data or backups. Keep production
connection strings, `SeedAdmin` credentials, SMTP credentials, and trusted
proxy IPs in the hosting provider's environment configuration or secret store;
do not add them to this repository or the workflow. Confirm the IIS site is
configured for ASP.NET Core on .NET 10 and has writable persistent storage for
the SQLite database before enabling production deploys.
Before replacing assemblies, it uploads `app_offline.htm` as a separate FTP
operation and waits for IIS to release the running application's file locks.
The marker is excluded from the publish sync and is removed after deployment,
including when deployment fails. The cleanup explicitly changes to
`FTP_TARGET_DIR` before deleting the marker, because FTP quote commands run
before curl changes to the URL path.

## Authentication

Sign in at `/Account/Login` with an Identity account. The application does not
expose public self-registration. Sign-out is a protected POST request, and
login and logout forms include ASP.NET Core Anti-Forgery tokens. Cookie
challenges use `/Account/Login`; denied authorization uses
`/Account/AccessDenied`.

### Microsoft 365 single sign-on

Microsoft 365 sign-in uses Microsoft Entra ID OpenID Connect and is enabled when
all four settings below are configured. The authority is restricted to the
configured tenant. Existing password sign-in remains available.

- `Authentication__Microsoft__TenantId`: Entra tenant ID.
- `Authentication__Microsoft__ClientId`: application (client) ID.
- `Authentication__Microsoft__ClientSecret`: client secret value.
- `Authentication__Microsoft__RedirectUri`: exact HTTPS callback URL ending
  in `/signin-oidc` (localhost may use HTTP).

For local development, set these values with User Secrets, for example:

```sh
dotnet user-secrets set "Authentication:Microsoft:TenantId" "<tenant-id>" --project src/BaseMVC.WebUI
dotnet user-secrets set "Authentication:Microsoft:ClientId" "<client-id>" --project src/BaseMVC.WebUI
dotnet user-secrets set "Authentication:Microsoft:ClientSecret" "<client-secret-value>" --project src/BaseMVC.WebUI
dotnet user-secrets set "Authentication:Microsoft:RedirectUri" "https://localhost:7274/signin-oidc" --project src/BaseMVC.WebUI
```

Register the same redirect URI under the Entra app registration's Web platform.
For the HTTP launch profile, use `http://localhost:5255/signin-oidc` in both
places. Configure production in the GitHub `production` environment with the
secrets `MICROSOFT_TENANT_ID`, `MICROSOFT_CLIENT_ID`, and
`MICROSOFT_CLIENT_SECRET`, plus the variable `MICROSOFT_REDIRECT_URI`. The
deploy workflow writes these as IIS runtime environment variables in the
published `web.config`; configure all four or leave them unset to keep SSO
disabled.

On first sign-in, a local Identity account is created without a password and
without roles or permissions. Its Microsoft login is stored in Identity's
external-login table. A matching existing account is linked only when its
email is already confirmed. Administrators can then grant roles and
permissions through the existing user management screens.

The application cookie is always marked `Secure`, is `HttpOnly`, and uses
`SameSite=Lax`. It has a 14-day sliding expiration and is only issued over
HTTPS; the application redirects HTTP requests to HTTPS. When TLS terminates
at a reverse proxy, configure trusted forwarded headers before deploying so
the application recognizes the original HTTPS scheme and does not redirect
already-secure requests back to HTTPS.

The cookie handler checks the account's current lockout state on each
authenticated request. Locking an account therefore invalidates its existing
session on the next request; the user must sign in again after an administrator
unlocks it. Security stamps are also checked on every request, so password
changes and resets immediately invalidate other sessions for that account.

Authenticated users can change their password at `/Account/ChangePassword`.
The operation requires the current password, enforces the configured Identity
password policy, and refreshes the current sign-in after a successful change.

Users can request a one-time reset link at `/Account/ForgotPassword`. Reset
requests use the configured canonical `Email:PublicBaseUrl`, require a
confirmed email address, and do not reveal whether an account exists. Reset
tokens use the ASP.NET Core Identity token provider and its configured
expiration.

Configure SMTP through a secret provider or environment variables:

- `Email__SmtpHost`
- `Email__SmtpPort` (587 by default; uses required STARTTLS)
- `Email__SmtpUsername` and `Email__SmtpPassword` (both set or both omitted)
- `Email__UseSslOnConnect` (`true` for implicit TLS, commonly port 465)
- `Email__FromAddress` and optional `Email__FromName`
- `Email__PublicBaseUrl` (canonical public application URL; use HTTPS in production)

SMTP credentials must not be committed to source control or placed in
`appsettings.json`.

Login and password-reset POST requests are rate-limited by the remote client IP.
Defaults are 5 login attempts per 300 seconds and 3 reset requests per 900
seconds. Tune the limits through configuration keys
`RateLimits__Account__LoginPermitLimit`,
`RateLimits__Account__LoginWindowSeconds`,
`RateLimits__Account__PasswordResetPermitLimit`, and
`RateLimits__Account__PasswordResetWindowSeconds`. Limits must be positive
integers; permit limits are capped at 1000 and windows at 86400 seconds.
Rejected requests receive HTTP 429 and a `Retry-After` header. Forwarded
`X-Forwarded-For` and `X-Forwarded-Proto` headers are processed before HTTPS
redirection, and only from explicitly configured proxy IP addresses. Configure
the IP address the application sees as the direct connection peer, not the
public IP addresses of clients. For example, if the reverse proxy connects from
`10.0.0.10`, set `ForwardedHeaders__KnownProxies__0=10.0.0.10`. Add additional
trusted direct proxies with indexed keys such as
`ForwardedHeaders__KnownProxies__1=10.0.0.11`.

The application processes at most one proxy hop. Configure the proxy directly
in front of the application to remove client-supplied `X-Forwarded-For` and
`X-Forwarded-Proto` values and set them to the actual client IP and original
request scheme. Do not trust arbitrary forwarded headers or add client IP
addresses to the proxy allowlist. If an untrusted proxy connects to the
application, its forwarded headers are ignored. If no trusted proxy IPs are
configured, forwarded-header processing is disabled; HTTPS redirection and
rate limiting then use the connection information seen by the application.

For TLS termination at a proxy, configure it to forward the original scheme as
`X-Forwarded-Proto: https` for HTTPS requests and ensure its direct IP is in the
allowlist. This allows the application to recognize HTTPS before its redirect
middleware runs and avoids redirect loops. Keep the application unreachable
from untrusted networks where possible; the forwarded-header allowlist is not
a substitute for network-level access controls.

## Dynamic permissions

Protect an MVC action with a policy such as
`[Authorize(Policy = "Permissions.Users.Read")]`. Permission names have the
form `Permissions.{Module}.{Action}`. The policy provider creates valid
permission policies at runtime; malformed permission policies fail closed.

The authorization handler checks both direct user permission claims and role
permission claims in SQLite for every authorization request. Permission grants
and revocations therefore take effect on the next authorization check instead
of waiting for a user cookie to be refreshed.

The initial catalog is defined in
`BaseMVC.Infrastructure.Authorization.PermissionCatalog`. `SuperAdmin` is
seeded with every catalog permission. `Administrator` receives user and role
management permissions plus read access to the permission catalog. Seeding is
additive and retains additional role permission claims. Use the claim type
`Permission` with values such as `Permissions.Reports.Export` to grant
additional permissions.

Run the infrastructure and user-management integration tests with:

```bash
dotnet test tests/BaseMVC.Infrastructure.Tests/BaseMVC.Infrastructure.Tests.csproj
```

## Role management

Users with `Permissions.Roles.Read` can open `/Admin/Roles`. Search, paging,
create, edit, and delete use JSON endpoints and update the table without a page
reload. Write requests require the ASP.NET Core Anti-Forgery token. The
`Administrator` and `SuperAdmin` system roles cannot be renamed or deleted,
and a role assigned to users cannot be deleted.

## User management

Users with `Permissions.Users.Read` can open `/Admin/Users`. Search and paging
use JSON endpoints; authorized operators can create accounts with an initial
password, update email and role assignments, lock/unlock accounts, set a user's
password directly, and delete accounts without reloading the page. Setting a
password requires `Permissions.Users.Update`, enforces the Identity password
policy, does not send email, and invalidates the target account's existing
sessions. All write requests require an ASP.NET Core Anti-Forgery token. Editing
does not change an existing password. Operators cannot lock or delete their own
account, and the last unlocked SuperAdmin cannot be locked, removed from the
SuperAdmin role, or deleted. Email addresses of accounts assigned to the
SuperAdmin role cannot be changed. Assigning the SuperAdmin role additionally
requires `Permissions.Access.Manage`.

## Role permissions

Users with `Permissions.Access.Read` can open `/Admin/Permissions` to inspect
the permission catalog. Changing grants requires `Permissions.Access.Manage`;
updates use JSON POST requests protected by an Anti-Forgery token.
SuperAdmin retains both `Permissions.Access.Read` and
`Permissions.Access.Manage` so its permission manager cannot lock itself out.
Grant and revoke operations update role claims in SQLite immediately.

## Audit log

Authentication outcomes, password reset/change events (including direct
password changes by an administrator), and successful administrative user,
role, and permission mutations are recorded in the
append-only `AuditLogEntries` table. Records contain a UTC timestamp, fixed
event/outcome names, and optional internal actor/target IDs. They do not store
email addresses, IP addresses, passwords, reset tokens, URLs, or request
payloads. Audit rows deliberately have no foreign keys to Identity records so
they remain available after a user or role is deleted. Define and enforce an
operational retention policy appropriate to the deployment's privacy and
compliance requirements.

Users granted `Permissions.Audit.Read` can open `/Admin/Audit` to search and
filter records by event, outcome, and internal IDs with server-side paging.
Results are ordered newest-first by append-only entry ID. Only `SuperAdmin`
receives this permission by default; it can be granted to other roles through
the dynamic permission manager.

Audit records are retained for 90 days. A background service deletes records
older than 90 days at application startup and then every 24 hours. If cleanup
fails, the failure is logged and the next scheduled run retries it.

## SQLite backups and restore

The admin sidebar's **Hệ thống → Sao lưu và khôi phục** page downloads a
consistent SQLite snapshot or restores an uploaded SQLite database.
`Permissions.Database.Backup` and `Permissions.Database.Restore` are separate
permissions, seeded to SuperAdmin and assignable to other roles. Both actions
require an anti-forgery token. Files contain sensitive account, permission, and
application data; protect them in encrypted, access-controlled storage.

Restore replaces all current data, including accounts, permissions, and audit
history, and discards changes made since the backup. It accepts only an intact
database with the same schema and migration history as the running application.
Back up current data before restoring. Requests and audit retention on this
instance wait while restore runs; stop all other application instances and
external database writers before restoring. Review the restored accounts,
permissions, and application data afterwards. Restoring old Identity state can
also restore previously valid credentials and sessions. Restore events are
logged after replacement, so earlier audit history is whatever the file contains.

There are no automatic scheduled backups, retention, archive copies, or backup
readiness checks. Existing backup files are not deleted. Operators are
responsible for regular downloads, protected off-host storage, and periodic
restore drills. Restore requests are limited to 1 GiB including form overhead;
server/proxy limits may be lower and may need configuration for large uploads.
