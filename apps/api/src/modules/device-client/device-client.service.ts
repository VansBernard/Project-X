import crypto from "node:crypto";
import { prisma } from "../../lib/prisma.js";

export async function issueDeviceClientCredential(dealerId: string, deviceId: string) {
  const token = crypto.randomBytes(32).toString("base64url");
  const tokenHash = crypto.createHash("sha256").update(token).digest("hex");
  const expiresAt = new Date(Date.now() + 365 * 24 * 60 * 60 * 1000);
  await prisma.deviceClientCredential.upsert({
    where: { deviceId },
    create: { dealerId, deviceId, tokenHash, expiresAt },
    update: { dealerId, tokenHash, expiresAt, revokedAt: null }
  });
  return token;
}
