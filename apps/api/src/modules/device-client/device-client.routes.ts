import crypto from "node:crypto";
import { Router } from "express";
import type { Request, Response } from "express";
import { prisma } from "../../lib/prisma.js";
import { AppError, asyncHandler } from "../../middleware/error.middleware.js";
import { authenticate, requirePermission, requireRole } from "../../middleware/auth.middleware.js";
import { licenseService } from "../licenses/license.service.js";
import { Permissions, Roles } from "../auth/auth.constants.js";
import { issueDeviceClientCredential } from "./device-client.service.js";

export const deviceClientRouter = Router();

deviceClientRouter.post("/device-client/enroll", authenticate, requireRole(Roles.SuperAdmin, Roles.Dealer), requirePermission(Permissions.LicensesRead), asyncHandler(async (req: Request, res: Response) => {
  const { deviceId, contractId } = req.body as { deviceId?: string; contractId?: string };
  if (!deviceId || !contractId || !req.auth?.dealerId) {
    throw new AppError(400, "DEVICE_ENROLLMENT_INVALID", "Device and contract identifiers are required.");
  }
  const contract = await prisma.contract.findFirst({
    where: { id: contractId, deviceId, dealerId: req.auth.dealerId, deletedAt: null },
    select: { id: true }
  });
  if (!contract) throw new AppError(404, "DEVICE_CONTRACT_NOT_FOUND", "This device is not assigned to that dealer contract.");
  const deviceClientToken = await issueDeviceClientCredential(req.auth.dealerId, deviceId);
  return res.status(200).json({ data: { deviceClientToken } });
}));

deviceClientRouter.get("/device-client/status", asyncHandler(async (req: Request, res: Response) => {
  const token = req.headers.authorization?.startsWith("Bearer ")
    ? req.headers.authorization.slice("Bearer ".length).trim()
    : "";
  if (!token) throw new AppError(401, "DEVICE_AUTH_REQUIRED", "Registered device access is required.");

  const tokenHash = crypto.createHash("sha256").update(token).digest("hex");
  const credential = await prisma.deviceClientCredential.findFirst({
    where: { tokenHash, revokedAt: null, expiresAt: { gt: new Date() } },
    include: { device: true, dealer: true }
  });
  if (!credential || credential.device.deletedAt || credential.dealer.status !== "active") {
    throw new AppError(401, "DEVICE_AUTH_INVALID", "Registered device access is expired or unavailable.");
  }

  await prisma.deviceClientCredential.update({ where: { id: credential.id }, data: { lastUsedAt: new Date() } });
  const contract = await prisma.contract.findFirst({
    where: { dealerId: credential.dealerId, deviceId: credential.deviceId, deletedAt: null },
    orderBy: { createdAt: "desc" },
    select: { id: true, contractNumber: true, currency: true, remainingBalance: true }
  });
  if (!contract) throw new AppError(404, "DEVICE_CONTRACT_NOT_FOUND", "No active contract is associated with this device.");

  const license = await licenseService.activeForDevice(credential.dealerId, credential.deviceId);
  return res.status(200).json({ data: {
    contract,
    licenseStatus: license
  }});
}));
