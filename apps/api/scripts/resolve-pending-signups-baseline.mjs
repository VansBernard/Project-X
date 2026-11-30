import { spawnSync } from "node:child_process";
import pg from "pg";

const { Client } = pg;
const migrationName = "202608140001_pending_dealer_signups";

async function main() {
  if (!process.env.DATABASE_URL) {
    throw new Error("DATABASE_URL is required to check the pending-signups migration state.");
  }

  const client = new Client({ connectionString: process.env.DATABASE_URL });
  await client.connect();

  try {
    const migrationTable = await client.query(
      "SELECT to_regclass(format('%I.%I', current_schema(), '_prisma_migrations')) IS NOT NULL AS exists"
    );
    const signupTable = await client.query(
      "SELECT to_regclass(format('%I.%I', current_schema(), 'pending_dealer_signups')) IS NOT NULL AS exists"
    );

    if (!migrationTable.rows[0]?.exists) {
      if (signupTable.rows[0]?.exists) {
        throw new Error("The database has the signup table but no Prisma migration history; refusing an unsafe partial baseline.");
      }
      console.log("Prisma migration history is not initialized; normal migrations will create it.");
      return;
    }

    const migration = await client.query(
      'SELECT finished_at, rolled_back_at FROM "_prisma_migrations" WHERE migration_name = $1 ORDER BY started_at DESC LIMIT 1',
      [migrationName]
    );
    if (migration.rows[0]?.finished_at && !migration.rows[0]?.rolled_back_at) {
      console.log("Pending-signups migration is already applied.");
      return;
    }

    if (!signupTable.rows[0]?.exists) {
      console.log("Pending-signups table is absent; Prisma will apply its migration normally.");
      return;
    }

    const columns = await client.query(
      "SELECT column_name FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'pending_dealer_signups'"
    );
    const actualColumns = new Set(columns.rows.map((row) => row.column_name));
    const requiredColumns = ["id", "email", "slug", "payload", "token_hash", "expires_at", "confirmed_at", "created_at"];
    const indexes = await client.query(
      "SELECT indexname FROM pg_indexes WHERE schemaname = current_schema() AND tablename = 'pending_dealer_signups'"
    );
    const actualIndexes = new Set(indexes.rows.map((row) => row.indexname));
    const requiredIndexes = [
      "pending_dealer_signups_pkey",
      "pending_dealer_signups_token_hash_key",
      "pending_dealer_signups_email_key",
      "pending_dealer_signups_slug_key",
      "pending_dealer_signups_expires_at_idx"
    ];
    const missingColumns = requiredColumns.filter((name) => !actualColumns.has(name));
    const missingIndexes = requiredIndexes.filter((name) => !actualIndexes.has(name));
    if (missingColumns.length || missingIndexes.length) {
      throw new Error("The pre-existing signup table is incomplete; refusing to mark its migration applied.");
    }

    const command = process.platform === "win32" ? "npx.cmd" : "npx";
    const resolved = spawnSync(command, [
      "prisma", "migrate", "resolve", "--applied", migrationName, "--schema", "prisma/schema.prisma"
    ], { stdio: "inherit", shell: process.platform === "win32" });
    if (resolved.error) throw new Error("Could not run Prisma migration baseline resolution.");
    if (resolved.status !== 0) throw new Error("Prisma migration baseline resolution failed.");
    console.log("Existing complete signup table was safely recorded as applied.");
  } finally {
    await client.end();
  }
}

main().catch((error) => {
  console.error(error instanceof Error ? error.message : "Migration baseline check failed.");
  process.exitCode = 1;
});
