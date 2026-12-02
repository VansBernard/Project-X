CREATE TABLE "device_client_credentials" (
    "id" UUID NOT NULL DEFAULT gen_random_uuid(),
    "dealer_id" UUID NOT NULL,
    "device_id" UUID NOT NULL,
    "token_hash" TEXT NOT NULL,
    "expires_at" TIMESTAMPTZ(6) NOT NULL,
    "revoked_at" TIMESTAMPTZ(6),
    "last_used_at" TIMESTAMPTZ(6),
    "created_at" TIMESTAMPTZ(6) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "updated_at" TIMESTAMPTZ(6) NOT NULL,
    CONSTRAINT "device_client_credentials_pkey" PRIMARY KEY ("id")
);
CREATE UNIQUE INDEX "device_client_credentials_device_id_key" ON "device_client_credentials"("device_id");
CREATE UNIQUE INDEX "device_client_credentials_token_hash_key" ON "device_client_credentials"("token_hash");
CREATE INDEX "device_client_credentials_dealer_id_expires_at_idx" ON "device_client_credentials"("dealer_id", "expires_at");
ALTER TABLE "device_client_credentials" ADD CONSTRAINT "device_client_credentials_dealer_id_fkey" FOREIGN KEY ("dealer_id") REFERENCES "dealers"("id") ON DELETE CASCADE ON UPDATE CASCADE;
ALTER TABLE "device_client_credentials" ADD CONSTRAINT "device_client_credentials_device_id_fkey" FOREIGN KEY ("device_id") REFERENCES "devices"("id") ON DELETE CASCADE ON UPDATE CASCADE;
