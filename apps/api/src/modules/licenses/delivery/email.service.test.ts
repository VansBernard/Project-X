import assert from "node:assert/strict";
import test from "node:test";

const emailServicePath = "./email.service.js";

const originalProviderEnvironment = ["NODE_ENV", "BREVO_API_KEY", "SMTP_HOST", "SMTP_USER", "SMTP_PASS"]
  .map((key) => [key, process.env[key]] as const);
process.env.NODE_ENV = "test";
process.env.BREVO_API_KEY = "brevo-test-key";
process.env.SMTP_HOST = "smtp.invalid";
process.env.SMTP_USER = "smtp-test-user";
process.env.SMTP_PASS = "smtp-test-password";
const emailServiceModule = await import(emailServicePath);
for (const [key, value] of originalProviderEnvironment) {
  if (value === undefined) delete process.env[key];
  else process.env[key] = value;
}

test("email service module is available for Brevo API delivery", async () => {
  assert.equal(typeof emailServiceModule.emailService.sendDealerRegistrationEmail, "function");
  assert.equal(typeof emailServiceModule.emailService.sendCustomerWelcomeEmail, "function");
  assert.equal(typeof emailServiceModule.emailService.sendLicenseEmail, "function");
  assert.equal(typeof emailServiceModule.emailService.sendPasswordResetEmail, "function");
  assert.equal(typeof emailServiceModule.emailService.sendPayoutFailureEmail, "function");
});

test("email delivery prefers Brevo when SMTP settings are also configured", async () => {
  const originalFetch = globalThis.fetch;
  let requestUrl: string | undefined;
  let requestInit: RequestInit | undefined;

  globalThis.fetch = async (input, init) => {
    requestUrl = String(input);
    requestInit = init;
    return new Response(JSON.stringify({ messageId: "brevo-test-message" }), { status: 201 });
  };

  try {
    const response = await emailServiceModule.emailService.sendSignupOtpEmail({
      to: "elrombernard@gmail.com",
      dealerName: "Email Delivery Test",
      otpCode: "123456",
      expiresInMinutes: 10
    });

    assert.deepEqual(response, { messageId: "brevo-test-message" });
    assert.equal(requestUrl, "https://api.brevo.com/v3/smtp/email");
    assert.equal(requestInit?.method, "POST");
    assert.equal((requestInit?.headers as Record<string, string>)?.["api-key"], "brevo-test-key");
    assert.equal(JSON.parse(String(requestInit?.body)).to[0].email, "elrombernard@gmail.com");
  } finally {
    globalThis.fetch = originalFetch;
  }
});

test("password reset email includes the reset link and expiry", async () => {
  const originalFetch = globalThis.fetch;
  let requestInit: RequestInit | undefined;

  globalThis.fetch = async (_input, init) => {
    requestInit = init;
    return new Response(JSON.stringify({ messageId: "brevo-reset-message" }), { status: 201 });
  };

  try {
    const resetUrl = "https://admin.example.com/reset-password?token=test-reset-token";
    const response = await emailServiceModule.emailService.sendPasswordResetEmail({
      to: "user@example.com",
      resetUrl,
      expiresInMinutes: 30
    });
    const body = JSON.parse(String(requestInit?.body));

    assert.deepEqual(response, { messageId: "brevo-reset-message" });
    assert.equal(body.to[0].email, "user@example.com");
    assert.match(body.textContent, new RegExp(resetUrl.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")));
    assert.match(body.textContent, /30 minutes/);
    assert.match(body.htmlContent, /Reset password/);
  } finally {
    globalThis.fetch = originalFetch;
  }
});
