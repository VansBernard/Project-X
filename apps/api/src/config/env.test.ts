import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { test } from "node:test";

const requiredProductionEnv = {
  NODE_ENV: "production",
  DATABASE_URL: "postgresql://project_x:password@localhost:5432/project_x?sslmode=require",
  JWT_ACCESS_SECRET: "a".repeat(32),
  JWT_REFRESH_SECRET: "b".repeat(32),
  WEB_ORIGIN: "https://admin.example.com",
  PAYSTACK_SECRET_KEY: "sk_test_example",
  PAYSTACK_PUBLIC_KEY: "pk_test_example",
  PAYMENT_PORTAL_BASE_URL: "https://api.example.com",
  PAYMENT_LINK_SECRET: "payment-link-secret-for-testing-only",
  LICENSE_PRIVATE_KEY_PEM_BASE64: "private-key-base64",
  LICENSE_PUBLIC_KEY_PEM_BASE64: "public-key-base64",
  BREVO_API_KEY: "brevo-test-key",
  EMAIL_FROM: "verified@example.com"
};

function validateProductionEnv(overrides: Record<string, string> = {}) {
  const envModuleUrl = new URL("./env.js", import.meta.url).href;
  return spawnSync(
    process.execPath,
    ["--input-type=module", "-e", `await import(${JSON.stringify(envModuleUrl)})`],
    {
      env: { ...process.env, ...requiredProductionEnv, ...overrides },
      encoding: "utf8"
    }
  );
}

test("production allows matching Paystack test keys when test mode is explicit", () => {
  const result = validateProductionEnv({ PAYSTACK_MODE: "test" });

  assert.equal(result.status, 0, result.stderr);
});

test("production defaults to live Paystack keys", () => {
  const result = validateProductionEnv();

  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /PAYSTACK_MODE=live/);
});

test("production rejects keys that do not match the selected Paystack mode", () => {
  const result = validateProductionEnv({
    PAYSTACK_MODE: "test",
    PAYSTACK_PUBLIC_KEY: "pk_live_example"
  });

  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /PAYSTACK_MODE=test/);
});
