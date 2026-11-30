#!/usr/bin/env node

import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const repositoryRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const apiEnvPath = path.join(repositoryRoot, "apps", "api", ".env");
const keysDirectory = path.join(repositoryRoot, "rsa-keys");
const rotate = process.argv.includes("--rotate");

function setEnvValue(source, key, value) {
  const line = `${key}=${value}`;
  const pattern = new RegExp(`^${key}=.*$`, "m");
  return pattern.test(source) ? source.replace(pattern, line) : `${source.trimEnd()}\n${line}\n`;
}

function main() {
  if (!fs.existsSync(apiEnvPath)) {
    throw new Error("apps/api/.env is missing. Copy apps/api/.env.example first.");
  }

  const envSource = fs.readFileSync(apiEnvPath, "utf8");
  if (/^RECOVERY_PRIVATE_KEY_PEM_BASE64=\S+/m.test(envSource) && !rotate) {
    throw new Error("A recovery signing key is already configured. Pass --rotate only when intentionally invalidating existing recovery authorizations.");
  }

  const { publicKey, privateKey } = crypto.generateKeyPairSync("rsa", {
    modulusLength: 4096,
    publicKeyEncoding: { type: "spki", format: "der" },
    privateKeyEncoding: { type: "pkcs8", format: "pem" }
  });

  const timestamp = new Date().toISOString().slice(0, 10);
  const keyId = `recovery-${timestamp}`;
  const publicKeyPath = path.join(keysDirectory, `recovery-public-key-${timestamp}.txt`);
  fs.mkdirSync(keysDirectory, { recursive: true });

  const updatedEnv = setEnvValue(
    setEnvValue(envSource, "RECOVERY_PRIVATE_KEY_PEM_BASE64", Buffer.from(privateKey, "utf8").toString("base64")),
    "RECOVERY_KEY_ID",
    keyId
  );

  // Write the API config first so a failed env update never leaves a public key
  // that appears ready to package without a corresponding signing key.
  fs.writeFileSync(apiEnvPath, updatedEnv, { mode: 0o600 });
  fs.writeFileSync(publicKeyPath, publicKey.toString("base64") + "\n", { mode: 0o600 });

  console.log("Generated a separate RSA-4096 recovery key pair.");
  console.log(`API private key configured in ignored file: ${path.relative(repositoryRoot, apiEnvPath)}`);
  console.log(`Public key for desktop packaging: ${path.relative(repositoryRoot, publicKeyPath)}`);
  console.log(`Recovery key ID: ${keyId}`);
  console.log("Restart the local API before testing recovery. Do not use this local key for a deployed API.");
}

try {
  main();
} catch (error) {
  console.error(error instanceof Error ? error.message : "Recovery key generation failed.");
  process.exitCode = 1;
}
