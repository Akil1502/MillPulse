/**
 * Runs a real PostgreSQL 18 server for local development and tests, without Docker or a system install.
 * Binaries come from the `embedded-postgres` npm packages; data lives in `.data/postgres` at the repository root
 * (git-ignored).
 *
 *   node devdb.mjs start    start in the background on port 5434 and create the databases
 *   node devdb.mjs stop
 *   node devdb.mjs status
 *   node devdb.mjs serve    start, then stay in the foreground (used by the Aspire AppHost)
 *
 * `pg_ctl` is used rather than `postgres` directly because pg_ctl drops administrator rights on Windows, and
 * PostgreSQL refuses to run as an administrator.
 *
 * Already have PostgreSQL (Docker, a system install, Neon...)? Skip this: set ConnectionStrings:millpulse in the
 * AppHost and MillPulse:UseDevDatabase to false.
 */
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import pg from "pg";

const PORT = Number(process.env.DEV_DB_PORT ?? 5434);
const USER = "postgres";
const PASSWORD = "postgres";
const DATABASES = ["millpulse", "millpulse_test"];

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
// initdb on Windows misreads backslash paths, so use forward slashes.
const dataDir = path.join(repoRoot, ".data", "postgres").replaceAll("\\", "/");
const logFile = path.join(repoRoot, ".data", "postgres.log").replaceAll("\\", "/");

async function binaries() {
  const platform = process.platform === "win32" ? "windows" : process.platform;
  const pkg = `@embedded-postgres/${platform}-${process.arch}`;
  try {
    return await import(pkg);
  } catch {
    throw new Error(`No embedded PostgreSQL binaries for ${platform}-${process.arch} (${pkg}). Run npm install in tools/devdb.`);
  }
}

function run(bin, args) {
  return execFileSync(bin, args, { encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
}

function isRunning(bins) {
  try {
    run(bins.pg_ctl, ["status", "-D", dataDir]);
    return true;
  } catch {
    return false;
  }
}

function initialise(bins) {
  console.log("Creating a new local PostgreSQL cluster in .data/postgres ...");
  mkdirSync(path.dirname(dataDir), { recursive: true });
  const tmp = mkdtempSync(path.join(os.tmpdir(), "millpulse-pg-"));
  const pwFile = path.join(tmp, "pw");
  writeFileSync(pwFile, PASSWORD);
  try {
    run(bins.initdb, [
      `--pgdata=${dataDir}`,
      `--username=${USER}`,
      `--pwfile=${pwFile}`,
      "--auth=scram-sha-256",
      "--encoding=UTF8",
      "--locale=C",
    ]);
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
}

async function createDatabases() {
  const client = new pg.Client({ host: "localhost", port: PORT, user: USER, password: PASSWORD, database: "postgres" });
  await client.connect();
  try {
    for (const name of DATABASES) {
      const { rowCount } = await client.query("SELECT 1 FROM pg_database WHERE datname = $1", [name]);
      if (!rowCount) {
        await client.query(`CREATE DATABASE "${name}"`);
        console.log(`Created database ${name}`);
      }
    }
  } finally {
    await client.end();
  }
}

async function start() {
  const bins = await binaries();
  if (!existsSync(path.join(dataDir, "PG_VERSION"))) initialise(bins);
  if (isRunning(bins)) {
    console.log(`PostgreSQL is already running on localhost:${PORT}.`);
  } else {
    // stdio must be "ignore": the server inherits any pipes and would keep them open forever.
    execFileSync(
      bins.pg_ctl,
      ["start", "-w", "-D", dataDir, "-l", logFile, "-o", `-p ${PORT} -c max_wal_size=2GB -c synchronous_commit=off`],
      { stdio: "ignore" },
    );
    console.log(`PostgreSQL started on localhost:${PORT} (user ${USER} / ${PASSWORD}).`);
  }
  await createDatabases();
}

async function stop() {
  const bins = await binaries();
  if (!isRunning(bins)) {
    console.log("PostgreSQL is not running.");
    return;
  }
  run(bins.pg_ctl, ["stop", "-w", "-m", "fast", "-D", dataDir]);
  console.log("PostgreSQL stopped.");
}

async function status() {
  const bins = await binaries();
  console.log(isRunning(bins) ? `PostgreSQL is running on localhost:${PORT}.` : "PostgreSQL is not running.");
}

async function serve() {
  await start();
  console.log("Ready. The server keeps running in the background when this process ends; stop it with `npm run stop`.");
  const bins = await binaries();
  // Stay alive so an orchestrator shows the resource as running, and report if the server goes away.
  setInterval(() => {
    if (!isRunning(bins)) {
      console.error("PostgreSQL is no longer running.");
      process.exit(1);
    }
  }, 10_000);
}

const commands = { start, stop, status, serve };
const command = commands[process.argv[2] ?? "start"];

if (!command) {
  console.error("Usage: node devdb.mjs [start|stop|status|serve]");
  process.exit(1);
}

command().catch((error) => {
  if (error && typeof error === "object" && "stderr" in error) console.error(String(error.stderr));
  console.error(error instanceof Error ? error.message : error);
  console.error(`Server log: ${logFile}`);
  process.exit(1);
});
