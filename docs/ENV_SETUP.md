# Environment Setup

Project X uses environment variables for database access, authentication, Paystack, SMTP email, and RSA license signing.

Create the API environment file:

```bash
cp apps/api/.env.example apps/api/.env
```

## Database

```env
DATABASE_URL=postgresql://user:password@localhost:5432/project_x
```

For Supabase, use the PostgreSQL connection string from the Supabase project settings.

## Server

```env
NODE_ENV=development
PORT=4000
WEB_ORIGIN=http://localhost:5173
```

## JWT

```env
JWT_ACCESS_SECRET=<generated>
JWT_REFRESH_SECRET=<generated>
JWT_ACCESS_TTL_MINUTES=15
JWT_REFRESH_TTL_DAYS=30
AUTH_TOKEN_TTL_MINUTES=30
PASSWORD_RESET_TTL_MINUTES=30
```

Generate development JWT secrets:

```bash
npm run generate:jwt
```

## Paystack

```env
PAYSTACK_SECRET_KEY=sk_test_replace_me
PAYSTACK_PUBLIC_KEY=pk_test_replace_me
PAYSTACK_MODE=test
PAYSTACK_BASE_URL=https://api.paystack.co
PAYSTACK_MAX_RETRY_ATTEMPTS=3
```

Use test keys for development and live keys only in production.

Production requirements:

- Set `PAYSTACK_MODE=live` with matching `sk_live_` and `pk_live_` credentials for live payments.
- For a staging deployment that runs with `NODE_ENV=production` but must use test payments, set `PAYSTACK_MODE=test` and matching `sk_test_` and `pk_test_` credentials. Other production safeguards remain enabled.
- `PAYMENT_PORTAL_BASE_URL` must use the deployed HTTPS host.
- `WEB_ORIGIN` must contain only deployed frontend origins; localhost is rejected.
- `DATABASE_URL` must include `sslmode=require`.

## RSA 4096 License Keys

```env
LICENSE_PRIVATE_KEY_PEM_BASE64=<generated-private-key-base64>
LICENSE_PUBLIC_KEY_PEM=-----BEGIN PUBLIC KEY-----\n...\n-----END PUBLIC KEY-----
LICENSE_KEY_ID=default
```

Generate development RSA keys:

```bash
npm run generate:rsa
```

Rules:

- The private key stays backend-only.
- The private key must never be committed.
- The desktop client stores only the public key.
- Rotate keys by generating a new pair and changing `LICENSE_KEY_ID`.

## RSA 4096 Recovery Keys

Recovery authorization uses its own signing key pair, separate from license
signing. For local development, run:

```bash
npm run generate:recovery-keys
```

This writes the private key and key ID into the ignored `apps/api/.env` file
and the Base64 DER public key into the ignored `rsa-keys/` directory. Restart
the API after generation. Package a desktop build for that local API with:

```powershell
.\apps\DesktopApp1\package-windows.ps1 -RecoveryPublicKeyPath '.\rsa-keys\recovery-public-key-YYYY-MM-DD.txt'
```

Use the matching local API endpoint when launching the package, for example by
setting `PROJECTX_API_BASE_URL=http://localhost:4000/api/v1`. The generated
local key cannot verify authorizations from a deployed API. For deployment,
set `RECOVERY_PRIVATE_KEY_PEM_BASE64` and `RECOVERY_KEY_ID` in the API host,
then package the desktop app with that deployment's matching public key. Do
not rotate a deployed key while authorizations signed by it are still active.

## Email Delivery

Production uses the Brevo transactional email API:

```env
BREVO_API_KEY=<Brevo-transactional-API-key>
EMAIL_FROM=Project X <no-reply@your-verified-domain.com>
```

Create the key in Brevo's SMTP & API settings, enable transactional email, and verify the sender address/domain. Set both variables on the Render **API service**. The sender email must be verified in Brevo; the display name is optional.

For local development or a non-production SMTP setup, the API also accepts:

```env
SMTP_HOST=smtp.example.com
SMTP_PORT=587
SMTP_SECURE=false
SMTP_USER=replace_me
SMTP_PASS=replace_me
EMAIL_FROM=Project X <no-reply@example.com>
LICENSE_DELIVERY_MAX_ATTEMPTS=5
```

When `BREVO_API_KEY` is present, the API uses Brevo even if SMTP settings are also configured. For Gmail SMTP, use an app password rather than the account password. Production startup requires `BREVO_API_KEY`.

## Complete Development Template

```env
NODE_ENV=development
PORT=4000
DATABASE_URL=postgresql://project_x:password@localhost:5432/project_x
WEB_ORIGIN=http://localhost:5173

JWT_ACCESS_SECRET=<generated>
JWT_REFRESH_SECRET=<generated>
JWT_ACCESS_TTL_MINUTES=15
JWT_REFRESH_TTL_DAYS=30
AUTH_TOKEN_TTL_MINUTES=30
PASSWORD_RESET_TTL_MINUTES=30

PAYSTACK_SECRET_KEY=sk_test_replace_me
PAYSTACK_PUBLIC_KEY=pk_test_replace_me
PAYSTACK_BASE_URL=https://api.paystack.co
PAYSTACK_MAX_RETRY_ATTEMPTS=3

LICENSE_PRIVATE_KEY_PEM_BASE64=<generated-private-key-base64>
LICENSE_PUBLIC_KEY_PEM=-----BEGIN PUBLIC KEY-----\n...\n-----END PUBLIC KEY-----
LICENSE_KEY_ID=default

BREVO_API_KEY=<Brevo-transactional-API-key>
EMAIL_FROM=Project X <no-reply@example.com>
LICENSE_DELIVERY_MAX_ATTEMPTS=5
```

## Validation

After configuring `.env`:

```bash
npm run db:validate
npm run db:generate
npm run build:api
```

