import { spawn } from "node:child_process";
import { createHash, randomBytes } from "node:crypto";
import { createWriteStream } from "node:fs";
import {
    chmod, mkdir, open, readFile, readdir, rm, writeFile,
} from "node:fs/promises";
import { once } from "node:events";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");

function requireThat(condition, message) {
    if (!condition) throw new Error(`Recovery evidence: ${message}`);
}

function childProcess(command, args, options = {}) {
    return new Promise((resolve, reject) => {
        const child = spawn(command, args, {
            cwd: options.cwd ?? root,
            windowsHide: true,
            stdio: ["ignore", options.streamOutput ? "pipe" : "pipe", "pipe"],
        });
        let stdout = "";
        let stderr = "";
        if (options.streamOutput) {
            child.stdout.pipe(options.streamOutput);
        } else {
            child.stdout.setEncoding("utf8");
            child.stdout.on("data", chunk => {
                stdout += chunk;
            });
        }
        child.stderr.setEncoding("utf8");
        child.stderr.on("data", chunk => {
            stderr += chunk;
        });
        child.once("error", reject);
        child.once("close", code => {
            if (code === 0) resolve(stdout.trim());
            else reject(new Error(
                `${command} failed with exit code ${code}: ${stderr.trim() || stdout.trim()}`));
        });
    });
}

async function runDocker(fixture, args, options = {}) {
    return childProcess("docker", [
        "--context", fixture.dockerContext,
        ...args,
    ], options);
}

async function runCompose(fixture, args, options = {}) {
    return runDocker(fixture, [...fixture.compose.slice(2), ...args], options);
}

async function queryComposeService(fixture, service) {
    const id = await runCompose(fixture, ["ps", "--all", "--quiet", service]);
    requireThat(/^[a-f0-9]{12,64}$/.test(id), `${service} has no exact container identity`);
    return id;
}

async function hashFile(filePath) {
    const file = await open(filePath, "r");
    try {
        const content = await file.readFile();
        return createHash("sha256").update(content).digest("hex");
    } finally {
        await file.close();
    }
}

async function replaceFileContents(file, contents) {
    const data = Buffer.from(contents, "utf8");
    await file.truncate(0);
    let position = 0;
    while (position < data.length) {
        const { bytesWritten } = await file.write(
            data, position, data.length - position, position);
        if (bytesWritten === 0) throw new Error("Recovery evidence: unable to write evidence file");
        position += bytesWritten;
    }
}

async function keyInventory(directory) {
    const entries = [];
    async function visit(current, relative = "") {
        for (const entry of await readdir(current, { withFileTypes: true })) {
            const next = path.join(current, entry.name);
            const nextRelative = path.join(relative, entry.name);
            if (entry.isDirectory()) {
                await visit(next, nextRelative);
            } else if (entry.isFile()) {
                const file = await open(next, "r");
                try {
                    const metadata = await file.stat();
                    requireThat(
                        metadata.isFile(),
                        `Data Protection key is not a regular file: ${nextRelative}`);
                    const content = await file.readFile();
                    entries.push({
                        path: nextRelative.replaceAll(path.sep, "/"),
                        sha256: createHash("sha256").update(content).digest("hex"),
                        bytes: metadata.size,
                    });
                } finally {
                    await file.close();
                }
            } else {
                throw new Error(`Recovery key ring contains a non-regular entry: ${nextRelative}`);
            }
        }
    }
    await visit(directory);
    requireThat(entries.length > 0, "the Data Protection key ring is empty");
    return entries.sort((left, right) => left.path.localeCompare(right.path));
}

export function verifyRecoveryCounts(source, restored) {
    const sourceEntries = Object.entries(source).sort();
    const restoredEntries = Object.entries(restored).sort();
    requireThat(
        JSON.stringify(sourceEntries) === JSON.stringify(restoredEntries),
        "restored PostgreSQL continuity counts differ from the source");
    return { ...source, continuityMatches: true };
}

export async function completeRecoveryBrowserEvidence(evidencePath, browserEvidence) {
    const file = await open(evidencePath, "r+");
    try {
        const evidence = JSON.parse(await file.readFile("utf8"));
        requireThat(
            evidence.schema === "andreja-encrypted-recovery-evidence-v1"
                && evidence.status === "pending-browser",
            "recovery evidence is not awaiting browser continuity");
        requireThat(
            browserEvidence.passkeySignIn === true
                && browserEvidence.taskContinuity === true
                && browserEvidence.auditContinuity === true,
            "browser recovery continuity is incomplete");
        evidence.browser = browserEvidence;
        evidence.status = "passed";
        evidence.completedAtUtc = new Date().toISOString();
        await replaceFileContents(file, `${JSON.stringify(evidence, null, 2)}\n`);
        return evidence;
    } finally {
        await file.close();
    }
}

async function queryDatabaseCounts(fixture, username, database) {
    const sql = `
SELECT json_build_object(
  'tenants', (SELECT count(*) FROM identity.tenants),
  'appUsers', (SELECT count(*) FROM identity.app_users),
  'passkeys', (SELECT count(*) FROM identity.user_passkeys),
  'tasks', (SELECT count(*) FROM open_loops.tasks),
  'taskAudit', (SELECT count(*) FROM open_loops.task_audit),
  'taskReceipts', (SELECT count(*) FROM open_loops.task_receipts),
  'securityAudit', (SELECT count(*) FROM identity.security_audit)
);`.replaceAll(/\s+/g, " ").trim();
    const output = await runCompose(fixture, [
        "exec", "--no-TTY", "postgres", "psql",
        "--username", username,
        "--dbname", database,
        "--no-psqlrc", "--tuples-only", "--no-align",
        "--command", sql,
    ]);
    return JSON.parse(output);
}

async function copyFromContainer(fixture, containerId, source, destination) {
    await runDocker(fixture, ["cp", `${containerId}:${source}`, destination]);
}

async function copyToContainer(fixture, source, containerId, destination) {
    await runDocker(fixture, ["cp", source, `${containerId}:${destination}`]);
}

async function waitForPostgres(fixture, username, database) {
    const deadline = Date.now() + 120000;
    let lastError;
    while (Date.now() < deadline) {
        try {
            await runCompose(fixture, [
                "exec", "--no-TTY", "postgres", "pg_isready",
                "--username", username, "--dbname", database,
            ]);
            return;
        } catch (error) {
            lastError = error;
            await new Promise(resolve => setTimeout(resolve, 500));
        }
    }
    throw new Error(`Recovery PostgreSQL did not become ready: ${lastError?.message ?? "timeout"}`);
}

export async function rehearseEncryptedRecovery(fixture, outputPath, onPhase = () => {}) {
    requireThat(fixture.disposable === true
        && /^andreja-evidence-[a-z0-9][a-z0-9-]{2,39}$/.test(fixture.projectName),
    "only an explicitly disposable andreja-evidence-* fixture may be destructively restored");
    requireThat(Array.isArray(fixture.cleanupProjects)
        && fixture.cleanupProjects.length === 1
        && fixture.cleanupProjects[0] === fixture.projectName,
    "fixture authorization must name exactly its disposable project");

    const workspace = path.join(
        fixture.fixtureDirectory,
        `recovery-${new Date().toISOString().replaceAll(/[:.]/g, "-")}`);
    const sourceDirectory = path.join(workspace, "source");
    const sourceKeys = path.join(sourceDirectory, "data-protection-keys");
    const restoredDirectory = path.join(workspace, "restored");
    const mountedKeys = path.join(workspace, "mounted-keys");
    const bundleDirectory = path.join(workspace, "bundle");
    const passphrasePath = path.join(workspace, "recovery-passphrase.txt");
    const dumpPath = path.join(sourceDirectory, "postgres.dump");
    const evidencePath = path.resolve(outputPath);
    requireThat(
        evidencePath.startsWith(`${path.resolve(fixture.fixtureDirectory)}${path.sep}`),
        "evidence output must remain inside the authorized fixture directory");
    await mkdir(path.dirname(evidencePath), { recursive: true, mode: 0o700 });
    let evidenceFile;
    try {
        evidenceFile = await open(evidencePath, "wx", 0o600);
    } catch (error) {
        if (error.code === "EEXIST") {
            throw new Error("Recovery evidence: recovery evidence output already exists", {
                cause: error,
            });
        }
        throw error;
    }
    try {
        await mkdir(workspace, { recursive: true, mode: 0o700 });
        await mkdir(sourceDirectory, { recursive: true, mode: 0o700 });
        await mkdir(sourceKeys, { recursive: true, mode: 0o700 });
        await writeFile(passphrasePath, `${randomBytes(48).toString("base64url")}\n`, {
            mode: 0o600,
            flag: "wx",
        });
        await chmod(workspace, 0o700);

        onPhase("capture");
        const appContainer = await queryComposeService(fixture, "app");
        const database = await runCompose(fixture, [
            "exec", "--no-TTY", "postgres", "printenv", "POSTGRES_DB",
        ]);
        const username = await runCompose(fixture, [
            "exec", "--no-TTY", "postgres", "printenv", "POSTGRES_USER",
        ]);
        const sourceCounts = await queryDatabaseCounts(fixture, username, database);
        await runCompose(fixture, ["stop", "app"]);
        await copyFromContainer(
            fixture,
            appContainer,
            "/var/lib/andreja/keys/.",
            sourceKeys);
        const sourceKeysInventory = await keyInventory(sourceKeys);

        const dumpOutput = createWriteStream(dumpPath, {
            flags: "wx",
            mode: 0o600,
        });
        try {
            await childProcess("docker", [
                "--context", fixture.dockerContext,
                ...fixture.compose.slice(2),
                "exec", "--no-TTY", "postgres", "pg_dump",
                "--username", username,
                "--dbname", database,
                "--format", "custom",
                "--compress", "9",
                "--no-owner",
                "--no-acl",
            ], { streamOutput: dumpOutput });
        } finally {
            if (!dumpOutput.closed) {
                await once(dumpOutput, "close");
            }
        }
        const dumpHash = await hashFile(dumpPath);
        await writeFile(`${dumpPath}.sha256`, `${dumpHash}  postgres.dump\n`, {
            encoding: "ascii",
            mode: 0o600,
        });

        onPhase("encrypt");
        const bundlePath = await childProcess("pwsh", [
            "-NoProfile", "-File",
            path.join(root, "scripts", "operations", "New-EncryptedRecoveryBundle.ps1"),
            "-DumpPath", dumpPath,
            "-DataProtectionKeysPath", sourceKeys,
            "-PassphraseFile", passphrasePath,
            "-OutputDirectory", bundleDirectory,
        ]);
        const bundleHash = await hashFile(bundlePath);
        const expectedBundleHash = (await readFile(`${bundlePath}.sha256`, "utf8"))
            .trim().split(/\s+/)[0];
        requireThat(bundleHash === expectedBundleHash,
            "the encrypted bundle checksum sidecar differs from the artifact");

        onPhase("decrypt");
        const restoredPath = await childProcess("pwsh", [
            "-NoProfile", "-File",
            path.join(root, "scripts", "operations", "Restore-EncryptedRecoveryBundle.ps1"),
            "-BundlePath", bundlePath,
            "-PassphraseFile", passphrasePath,
            "-OutputDirectory", restoredDirectory,
        ]);
        const restoredDump = path.join(restoredPath, "postgres.dump");
        const restoredKeys = path.join(restoredPath, "data-protection-keys");
        requireThat(await hashFile(restoredDump) === dumpHash,
            "the decrypted PostgreSQL dump differs from the captured source");
        const restoredKeysInventory = await keyInventory(restoredKeys);
        requireThat(
            JSON.stringify(restoredKeysInventory) === JSON.stringify(sourceKeysInventory),
            "the restored Data Protection key inventory differs from the source");

        onPhase("clean-restore");
        await runCompose(fixture, ["down", "--volumes", "--remove-orphans"]);
        await runCompose(fixture, ["up", "--detach", "postgres"]);
        await waitForPostgres(fixture, username, database);
        const postgresContainer = await queryComposeService(fixture, "postgres");
        await copyToContainer(
            fixture,
            restoredDump,
            postgresContainer,
            "/tmp/andreja-recovery.dump");
        await runCompose(fixture, [
            "exec", "--no-TTY", "postgres", "pg_restore",
            "--username", username,
            "--dbname", database,
            "--no-owner", "--no-acl",
            "--single-transaction", "--exit-on-error",
            "/tmp/andreja-recovery.dump",
        ]);
        await runCompose(fixture, [
            "exec", "--no-TTY", "--user", "0:0", "postgres", "rm",
            "-f", "/tmp/andreja-recovery.dump",
        ]);
        const targetCounts = verifyRecoveryCounts(
            sourceCounts,
            await queryDatabaseCounts(fixture, username, database));

        await runCompose(fixture, ["create", "app"]);
        const targetAppContainer = await queryComposeService(fixture, "app");
        await copyToContainer(
            fixture,
            `${restoredKeys}${path.sep}.`,
            targetAppContainer,
            "/var/lib/andreja/keys");
        await runDocker(fixture, [
            "run", "--rm",
            "--entrypoint", "/bin/sh",
            "--user", "0:0",
            "--mount",
            `type=volume,source=${fixture.projectName}_data-protection-keys,target=/keys`,
            fixture.approvedImages.postgres,
            "-c",
            "chown -R 1654:1654 /keys && " +
                "chmod 700 /keys && " +
                "find /keys -type f -exec chmod 600 {} \\;",
        ]);
        await runCompose(fixture, ["up", "--detach"]);

        await mkdir(mountedKeys, { recursive: true, mode: 0o700 });
        const runningAppContainer = await queryComposeService(fixture, "app");
        await copyFromContainer(
            fixture,
            runningAppContainer,
            "/var/lib/andreja/keys/.",
            mountedKeys);
        const mountedKeysInventory = await keyInventory(mountedKeys);
        requireThat(
            JSON.stringify(mountedKeysInventory) === JSON.stringify(sourceKeysInventory),
            "the mounted Data Protection key inventory differs from the source");

        onPhase("browser-pending");
        const sourceCommit = await childProcess("git", [
            "rev-parse", "HEAD",
        ]);
        const evidence = {
            schema: "andreja-encrypted-recovery-evidence-v1",
            status: "pending-browser",
            approval: "synthetic disposable evidence only; no release or Phase 1A exit claim",
            createdAtUtc: new Date().toISOString(),
            projectName: fixture.projectName,
            sourceCommit,
            appImage: fixture.approvedImages.app,
            bundle: {
                path: path.relative(root, bundlePath).replaceAll(path.sep, "/"),
                sha256: bundleHash,
            },
            database: {
                sourceCommitSafeCounts: sourceCounts,
                restoredCommitSafeCounts: targetCounts,
                continuityMatches: true,
            },
            dataProtection: {
                source: sourceKeysInventory,
                restored: restoredKeysInventory,
                mounted: mountedKeysInventory,
                continuityMatches: true,
            },
            browser: {
                passkeySignIn: null,
                taskContinuity: null,
                auditContinuity: null,
            },
        };
        await replaceFileContents(
            evidenceFile,
            `${JSON.stringify(evidence, null, 2)}\n`);
        return {
            evidencePath,
            bundlePath,
            sourceCounts,
            targetCounts,
        };
    } finally {
        await evidenceFile.close();
        await rm(sourceDirectory, { recursive: true, force: true });
        await rm(restoredDirectory, { recursive: true, force: true });
        await rm(mountedKeys, { recursive: true, force: true });
        await rm(passphrasePath, { force: true });
    }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    throw new Error(
        "This module is invoked by browser-e2e.mjs so restored passkey and task continuity share one fixture.");
}
