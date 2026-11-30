#!/usr/bin/env node

import crypto from "node:crypto";
import fs from "node:fs";

try {
  const keyPath = process.argv[2];
  if (!keyPath) throw new Error("Provide the recovery public key file path.");
  const encoded = fs.readFileSync(keyPath, "utf8").trim();
  const der = Buffer.from(encoded, "base64");
  if (!encoded || der.toString("base64") !== encoded) throw new Error("Key must be Base64-encoded DER SubjectPublicKeyInfo.");
  const key = crypto.createPublicKey({ key: der, format: "der", type: "spki" });
  if (key.asymmetricKeyType !== "rsa" || key.asymmetricKeyDetails?.modulusLength !== 4096) {
    throw new Error("Recovery public key must be RSA-4096.");
  }
  console.log("Recovery public key is valid RSA-4096 SubjectPublicKeyInfo.");
} catch (error) {
  console.error(error instanceof Error ? error.message : "Recovery public key validation failed.");
  process.exitCode = 1;
}
