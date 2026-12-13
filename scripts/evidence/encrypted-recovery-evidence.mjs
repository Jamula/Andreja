import { spawn } from "node:child_process";
import { createHash, randomBytes } from "node:crypto";
import {
    chmod, lstat, mkdir, open, readFile, readdir, realpath, rm, writeFile,
} from "node:fs/promises";
import { once } from "node:events";
import { pipeline } from "node:stream/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const ociRevisionLabel = "org.opencontainers.image.revision";
const windowsAclScript = String.raw`
$request = [Text.Encoding]::UTF8.GetString(
    [Convert]::FromBase64String('__RECOVERY_ACL_REQUEST__')) | ConvertFrom-Json
$targetPath = [string] $request.path
$isDirectory = [bool] $request.isDirectory
$enforce = [bool] $request.enforce
$item = Get-Item -LiteralPath $targetPath -Force
if ($item.PSIsContainer -ne $isDirectory) {
    throw "The access-controlled path has the wrong object type."
}
$currentUser = [Security.Principal.WindowsIdentity]::GetCurrent().User
if ($enforce) {
    $acl = Get-Acl -LiteralPath $targetPath
    $acl.SetOwner($currentUser)
    $acl.SetAccessRuleProtection($true, $false)
    $identities = @($acl.Access | ForEach-Object {
        $_.IdentityReference
    } | Select-Object -Unique)
    foreach ($identity in $identities) {
        if ($identity -isnot [Security.Principal.SecurityIdentifier]) {
            $identity = $identity.Translate(
                [Security.Principal.SecurityIdentifier])
        }
        $acl.PurgeAccessRules($identity)
    }
    $inheritanceFlags = if ($isDirectory) {
        [Security.AccessControl.InheritanceFlags]::ContainerInherit -bor
            [Security.AccessControl.InheritanceFlags]::ObjectInherit
    }
    else {
        [Security.AccessControl.InheritanceFlags]::None
    }
    $ownerRule = [Security.AccessControl.FileSystemAccessRule]::new(
        $currentUser,
        [Security.AccessControl.FileSystemRights]::FullControl,
        $inheritanceFlags,
        [Security.AccessControl.PropagationFlags]::None,
        [Security.AccessControl.AccessControlType]::Allow)
    $acl.AddAccessRule($ownerRule)
    Set-Acl -LiteralPath $targetPath -AclObject $acl
}
$verified = Get-Acl -LiteralPath $targetPath
if ($verified.GetOwner(
    [Security.Principal.SecurityIdentifier]).Value -ne $currentUser.Value) {
    throw "The access-controlled path is not owned by the current user."
}
$rules = @($verified.Access)
if ($rules.Count -ne 1) {
    throw "The access-controlled path has unexpected ACL entries."
}
$rule = $rules[0]
$ruleIdentity = $rule.IdentityReference
if ($ruleIdentity -isnot [Security.Principal.SecurityIdentifier]) {
    $ruleIdentity = $ruleIdentity.Translate(
        [Security.Principal.SecurityIdentifier])
}
$expectedInheritance = if ($isDirectory) {
    [Security.AccessControl.InheritanceFlags]::ContainerInherit -bor
        [Security.AccessControl.InheritanceFlags]::ObjectInherit
}
else {
    [Security.AccessControl.InheritanceFlags]::None
}
if ($ruleIdentity.Value -ne $currentUser.Value -or
    $rule.AccessControlType -ne [Security.AccessControl.AccessControlType]::Allow -or
    $rule.FileSystemRights -ne [Security.AccessControl.FileSystemRights]::FullControl -or
    $rule.InheritanceFlags -ne $expectedInheritance -or
    $rule.PropagationFlags -ne [Security.AccessControl.PropagationFlags]::None) {
    throw "The access-controlled path is not owner-only."
}
`;

function requireThat(condition, message) {
    if (!condition) throw new Error(`Recovery evidence: ${message}`);
}

function comparablePath(value) {
    const resolved = path.resolve(value);
    return process.platform === "win32" ? resolved.toLowerCase() : resolved;
}

function isInsideDirectory(directory, candidate) {
    const relative = path.relative(
        comparablePath(directory),
        comparablePath(candidate));
    return relative === ""
        || (relative !== ".."
            && !relative.startsWith(`..${path.sep}`)
            && !path.isAbsolute(relative));
}

async function authorizedFixtureRoot(fixtureDirectory) {
    const rootPath = path.resolve(fixtureDirectory);
    const metadata = await lstat(rootPath);
    requireThat(
        metadata.isDirectory() && !metadata.isSymbolicLink(),
        `authorized fixture root is not a regular directory: ${rootPath}`);
    const realRoot = await realpath(rootPath);
    requireThat(
        comparablePath(realRoot) === comparablePath(rootPath),
        `authorized fixture root traverses a link: ${rootPath}`);
    return { rootPath, realRoot };
}

export async function ensureAuthorizedRecoveryDirectory(fixtureDirectory, directory) {
    const { rootPath, realRoot } = await authorizedFixtureRoot(fixtureDirectory);
    const target = path.resolve(directory);
    requireThat(
        isInsideDirectory(rootPath, target),
        `recovery path must remain inside the authorized fixture directory: ${target}`);
    if (comparablePath(target) === comparablePath(rootPath)) return;

    const relative = path.relative(rootPath, target);
    let current = rootPath;
    for (const segment of relative.split(path.sep)) {
        current = path.join(current, segment);
        let metadata;
        try {
            metadata = await lstat(current);
        } catch (error) {
            if (error.code !== "ENOENT") throw error;
            await mkdir(current, { mode: 0o700 });
            metadata = await lstat(current);
        }
        requireThat(
            metadata.isDirectory() && !metadata.isSymbolicLink(),
            `recovery path contains a linked or non-directory ancestor: ${current}`);
        const realCurrent = await realpath(current);
        requireThat(
            isInsideDirectory(realRoot, realCurrent),
            `recovery path resolves outside the authorized fixture directory: ${current}`);
    }
}

async function verifyAuthorizedRecoveryFile(
    fixtureDirectory, filePath, file) {
    const { rootPath, realRoot } = await authorizedFixtureRoot(fixtureDirectory);
    requireThat(
        isInsideDirectory(rootPath, path.resolve(filePath)),
        `recovery file must remain inside the authorized fixture directory: ${filePath}`);
    const namedMetadata = await lstat(filePath);
    const openedMetadata = await file.stat();
    requireThat(
        namedMetadata.isFile()
            && !namedMetadata.isSymbolicLink()
            && openedMetadata.isFile()
            && namedMetadata.dev === openedMetadata.dev
            && namedMetadata.ino === openedMetadata.ino,
        `recovery output is not the opened regular file: ${filePath}`);
    const realFile = await realpath(filePath);
    requireThat(
        isInsideDirectory(realRoot, realFile),
        `recovery file resolves outside the authorized fixture directory: ${filePath}`);
}

async function verifyExistingAuthorizedRecoveryFile(fixtureDirectory, filePath) {
    const { rootPath, realRoot } = await authorizedFixtureRoot(fixtureDirectory);
    const target = path.resolve(filePath);
    requireThat(
        isInsideDirectory(rootPath, target),
        `recovery file must remain inside the authorized fixture directory: ${filePath}`);
    const metadata = await lstat(target);
    requireThat(
        metadata.isFile() && !metadata.isSymbolicLink(),
        `recovery output is not a regular file: ${filePath}`);
    const realFile = await realpath(target);
    requireThat(
        isInsideDirectory(realRoot, realFile),
        `recovery file resolves outside the authorized fixture directory: ${filePath}`);
}

function terminateChild(child) {
    if (child.exitCode === null && child.signalCode === null) child.kill();
}

export async function childProcess(command, args, options = {}) {
    const child = spawn(command, args, {
        cwd: options.cwd ?? root,
        windowsHide: true,
        stdio: ["ignore", "pipe", "pipe"],
    });
    let stdout = "";
    let stderr = "";
    const completed = new Promise((resolve, reject) => {
        if (!options.streamOutput) {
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
    if (!options.streamOutput) return completed;

    const streamed = pipeline(child.stdout, options.streamOutput);
    const guardedStream = streamed.catch(error => {
        terminateChild(child);
        throw error;
    });
    try {
        await Promise.all([completed, guardedStream]);
        return "";
    } catch (error) {
        terminateChild(child);
        const [processResult, streamResult] = await Promise.allSettled([
            completed, streamed,
        ]);
        if (streamResult.status === "rejected") throw streamResult.reason;
        if (processResult.status === "rejected") throw processResult.reason;
        throw error;
    }
}

export async function verifyOwnerOnlyAccess(targetPath, isDirectory) {
    const metadata = await lstat(targetPath);
    requireThat(
        isDirectory ? metadata.isDirectory() : metadata.isFile(),
        `access-controlled path is not a regular ${isDirectory ? "directory" : "file"}: ${targetPath}`);
    if (process.platform === "win32") {
        const request = Buffer.from(JSON.stringify({
            path: targetPath,
            isDirectory,
            enforce: false,
        }), "utf8").toString("base64");
        await childProcess("pwsh", [
            "-NoProfile", "-NonInteractive", "-Command",
            windowsAclScript.replace("__RECOVERY_ACL_REQUEST__", request),
        ]);
        return;
    }
    const expectedMode = isDirectory ? 0o700 : 0o600;
    requireThat(
        (metadata.mode & 0o777) === expectedMode && metadata.uid === process.getuid(),
        `access-controlled path must be owned by the current user with mode `
            + `${expectedMode.toString(8)}: ${targetPath}`);
}

export async function restrictOwnerOnlyAccess(targetPath, isDirectory) {
    const metadata = await lstat(targetPath);
    requireThat(
        isDirectory ? metadata.isDirectory() : metadata.isFile(),
        `access-controlled path is not a regular ${isDirectory ? "directory" : "file"}: ${targetPath}`);
    if (process.platform === "win32") {
        const request = Buffer.from(JSON.stringify({
            path: targetPath,
            isDirectory,
            enforce: true,
        }), "utf8").toString("base64");
        await childProcess("pwsh", [
            "-NoProfile", "-NonInteractive", "-Command",
            windowsAclScript.replace("__RECOVERY_ACL_REQUEST__", request),
        ]);
        return;
    }
    await chmod(targetPath, isDirectory ? 0o700 : 0o600);
    await verifyOwnerOnlyAccess(targetPath, isDirectory);
}

async function writeNewOwnerOnlyFile(targetPath, contents) {
    const file = await open(targetPath, "wx", 0o600);
    try {
        await restrictOwnerOnlyAccess(targetPath, false);
        await file.writeFile(contents, "utf8");
    } finally {
        await file.close();
    }
}

async function waitForStreamClose(stream) {
    if (!stream.closed) await once(stream, "close");
}

export function requireFullOciRevision(labels) {
    const revision = labels?.[ociRevisionLabel];
    requireThat(
        typeof revision === "string"
            && /^(?:[0-9a-f]{40}|[0-9a-f]{64})$/.test(revision),
        `approved application image must have a full hexadecimal ${ociRevisionLabel} label`);
    return revision;
}

async function inspectApprovedApplicationImage(fixture, appImage) {
    return JSON.parse(await runDocker(fixture, [
        "image", "inspect", appImage,
        "--format", "{{json .Config.Labels}}",
    ]));
}

export async function preflightApprovedApplicationImage(
    fixture, inspectImage = inspectApprovedApplicationImage) {
    const appImage = fixture.approvedImages?.app;
    requireThat(
        typeof appImage === "string"
            && appImage.length > 0
            && appImage.trim() === appImage,
        "fixture.approvedImages.app must identify the approved application image");
    let labels;
    try {
        labels = await inspectImage(fixture, appImage);
    } catch (error) {
        throw new Error(
            `Recovery evidence: unable to inspect approved application image: ${appImage}`,
            { cause: error });
    }
    return {
        appImage,
        appImageOciRevision: requireFullOciRevision(labels),
    };
}

export function postgresReadinessArguments(username, database) {
    return [
        "--username", username,
        "--dbname", database,
        "--host", "127.0.0.1",
        "--port", "5432",
    ];
}

export function recoveryRestartPlan(projectName) {
    requireThat(
        /^andreja-evidence-[a-z0-9][a-z0-9-]{2,39}$/.test(projectName),
        "recovery restart plan requires an authorized disposable project");
    return {
        stop: ["stop", "app", "postgres"],
        remove: ["rm", "--force", "app", "postgres"],
        volumes: [
            "volume", "rm",
            `${projectName}_postgres-data`,
            `${projectName}_data-protection-keys`,
        ],
        startPostgres: ["up", "--detach", "postgres"],
        startApp: ["up", "--detach", "app"],
    };
}

export function stagedDumpPlan(fixture) {
    const projectName = fixture.projectName;
    requireThat(
        /^andreja-evidence-[a-z0-9][a-z0-9-]{2,39}$/.test(projectName),
        "staged dump requires an authorized disposable project");
    const destination = "/var/lib/postgresql/data/andreja-recovery.dump";
    return {
        destination,
        permissions: [
            "run", "--rm",
            "--entrypoint", "/bin/sh",
            "--user", "0:0",
            "--mount",
            `type=volume,source=${projectName}_postgres-data,`
                + "target=/var/lib/postgresql/data",
            fixture.approvedImages.postgres,
            "-c",
            `chown 999:999 ${destination} && chmod 600 ${destination}`,
        ],
    };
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
        await verifyOwnerOnlyAccess(current, true);
        for (const entry of await readdir(current, { withFileTypes: true })) {
            const next = path.join(current, entry.name);
            const nextRelative = path.join(relative, entry.name);
            if (entry.isDirectory()) {
                await visit(next, nextRelative);
            } else if (entry.isFile()) {
                await verifyOwnerOnlyAccess(next, false);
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

const recoveryCountFields = [
    "appUsers",
    "passkeys",
    "proposalAudit",
    "proposalReceipts",
    "securityAudit",
    "taskAudit",
    "taskReceipts",
    "tasks",
    "tenants",
];

export function parseRecoveryCounts(output) {
    let counts;
    try {
        counts = JSON.parse(output);
    } catch (error) {
        throw new Error(
            "Recovery evidence: PostgreSQL continuity count query returned invalid JSON",
            { cause: error });
    }
    requireThat(
        counts
            && !Array.isArray(counts)
            && Object.keys(counts).sort().join(",") === recoveryCountFields.join(",")
            && recoveryCountFields.every(
                field => Number.isSafeInteger(counts[field]) && counts[field] >= 0),
        "PostgreSQL continuity count query returned an invalid count object");
    return counts;
}

export function verifyRecoveryCounts(source, restored) {
    parseRecoveryCounts(JSON.stringify(source));
    parseRecoveryCounts(JSON.stringify(restored));
    const sourceEntries = Object.entries(source).sort();
    const restoredEntries = Object.entries(restored).sort();
    requireThat(
        JSON.stringify(sourceEntries) === JSON.stringify(restoredEntries),
        "restored PostgreSQL continuity counts differ from the source");
    return { ...source, continuityMatches: true };
}

export async function completeRecoveryBrowserEvidence(
    evidencePath, browserEvidence, fixtureDirectory) {
    await ensureAuthorizedRecoveryDirectory(
        fixtureDirectory,
        path.dirname(path.resolve(evidencePath)));
    await verifyExistingAuthorizedRecoveryFile(fixtureDirectory, evidencePath);
    const file = await open(evidencePath, "r+");
    try {
        await verifyAuthorizedRecoveryFile(
            fixtureDirectory, evidencePath, file);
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
        await verifyAuthorizedRecoveryFile(
            fixtureDirectory, evidencePath, file);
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
  'proposalReceipts', (SELECT count(*) FROM control_plane.proposal_receipts),
  'proposalAudit', (SELECT count(*) FROM control_plane.proposal_audit),
  'securityAudit', (SELECT count(*) FROM identity.security_audit)
);`.replaceAll(/\s+/g, " ").trim();
    const output = await runCompose(fixture, [
        "exec", "--no-TTY", "postgres", "psql",
        "--username", username,
        "--dbname", database,
        "--no-psqlrc", "--tuples-only", "--no-align",
        "--command", sql,
    ]);
    return parseRecoveryCounts(output);
}

function requireDisposableDatabaseFixture(fixture) {
    requireThat(
        fixture.disposable === true
            && /^andreja-evidence-[a-z0-9][a-z0-9-]{2,39}$/.test(fixture.projectName),
        "database evidence requires an explicitly disposable andreja-evidence-* fixture");
    requireThat(
        Array.isArray(fixture.cleanupProjects)
            && fixture.cleanupProjects.length === 1
            && fixture.cleanupProjects[0] === fixture.projectName,
        "fixture authorization must name exactly its disposable project");
}

export async function queryProviderFailureCounts(fixture) {
    requireDisposableDatabaseFixture(fixture);
    const database = await runCompose(fixture, [
        "exec", "--no-TTY", "postgres", "printenv", "POSTGRES_DB",
    ]);
    const username = await runCompose(fixture, [
        "exec", "--no-TTY", "postgres", "printenv", "POSTGRES_USER",
    ]);
    const sql = `
SELECT json_build_object(
  'proposals', (SELECT count(*) FROM control_plane.proposals),
  'tasks', (SELECT count(*) FROM open_loops.tasks)
);`.replaceAll(/\s+/g, " ").trim();
    const output = await runCompose(fixture, [
        "exec", "--no-TTY", "postgres", "psql",
        "--username", username,
        "--dbname", database,
        "--no-psqlrc", "--tuples-only", "--no-align",
        "--command", sql,
    ]);
    const counts = JSON.parse(output);
    requireThat(
        Object.keys(counts).sort().join(",") === "proposals,tasks"
            && [counts.proposals, counts.tasks]
                .every(value => Number.isSafeInteger(value) && value >= 0),
        "PostgreSQL provider-failure count query returned an invalid count object");
    return counts;
}

export function verifyProviderFailureCounts(before, after) {
    for (const counts of [before, after]) {
        requireThat(
            counts
                && !Array.isArray(counts)
                && Object.keys(counts).sort().join(",") === "proposals,tasks"
                && [counts.proposals, counts.tasks]
                    .every(value => Number.isSafeInteger(value) && value >= 0),
            "provider-failure database evidence contains invalid counts");
    }
    requireThat(
        before.proposals === after.proposals && before.tasks === after.tasks,
        `provider failure persisted hidden writes; proposal count `
            + `${before.proposals} -> ${after.proposals}, task count `
            + `${before.tasks} -> ${after.tasks}`);
    return {
        before: { ...before },
        after: { ...after },
        unchanged: true,
    };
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
                ...postgresReadinessArguments(username, database),
            ]);
            return;
        } catch (error) {
            lastError = error;
            await new Promise(resolve => setTimeout(resolve, 500));
        }
    }
    throw new Error(`Recovery PostgreSQL did not become ready: ${lastError?.message ?? "timeout"}`);
}

export async function rehearseEncryptedRecovery(
    fixture, outputPath, onPhase = () => {}, options = {}) {
    requireDisposableDatabaseFixture(fixture);
    const approvedApplicationImage = await preflightApprovedApplicationImage(
        fixture, options.inspectAppImageLabels);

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
    await ensureAuthorizedRecoveryDirectory(
        fixture.fixtureDirectory,
        path.dirname(evidencePath));
    await restrictOwnerOnlyAccess(path.dirname(evidencePath), true);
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
        await verifyAuthorizedRecoveryFile(
            fixture.fixtureDirectory, evidencePath, evidenceFile);
        await restrictOwnerOnlyAccess(evidencePath, false);
        await ensureAuthorizedRecoveryDirectory(fixture.fixtureDirectory, workspace);
        await restrictOwnerOnlyAccess(workspace, true);
        for (const directory of [
            sourceDirectory,
            sourceKeys,
            restoredDirectory,
            mountedKeys,
            bundleDirectory,
        ]) {
            await ensureAuthorizedRecoveryDirectory(
                fixture.fixtureDirectory, directory);
            await restrictOwnerOnlyAccess(directory, true);
        }
        await writeNewOwnerOnlyFile(
            passphrasePath,
            `${randomBytes(48).toString("base64url")}\n`);

        onPhase("capture");
        const preservedServices = ["otel-collector", "prometheus", "tls-proxy"];
        const preservedContainerIds = new Map();
        for (const service of preservedServices) {
            preservedContainerIds.set(
                service,
                await queryComposeService(fixture, service));
        }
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

        const dumpFile = await open(dumpPath, "wx", 0o600);
        let dumpOutput;
        try {
            await restrictOwnerOnlyAccess(dumpPath, false);
            dumpOutput = dumpFile.createWriteStream();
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
            if (dumpOutput) await waitForStreamClose(dumpOutput);
            else await dumpFile.close();
        }
        const dumpHash = await hashFile(dumpPath);
        await writeFile(`${dumpPath}.sha256`, `${dumpHash}  postgres.dump\n`, {
            encoding: "ascii",
            mode: 0o600,
            flag: "wx",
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
        const restart = recoveryRestartPlan(fixture.projectName);
        await runCompose(fixture, restart.stop);
        await runCompose(fixture, restart.remove);
        await runDocker(fixture, restart.volumes);
        await runCompose(fixture, restart.startPostgres);
        await waitForPostgres(fixture, username, database);
        const postgresContainer = await queryComposeService(fixture, "postgres");
        const stagedDump = stagedDumpPlan(fixture);
        await copyToContainer(
            fixture,
            restoredDump,
            postgresContainer,
            stagedDump.destination);
        try {
            await runDocker(fixture, stagedDump.permissions);
            await runCompose(fixture, [
                "exec", "--no-TTY", "postgres", "pg_restore",
                "--username", username,
                "--dbname", database,
                "--no-owner", "--no-acl",
                "--single-transaction", "--exit-on-error",
                stagedDump.destination,
            ]);
        } finally {
            await runCompose(fixture, [
                "exec", "--no-TTY", "postgres", "rm",
                "-f", stagedDump.destination,
            ]);
        }
        const targetCounts = await queryDatabaseCounts(fixture, username, database);
        verifyRecoveryCounts(sourceCounts, targetCounts);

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
        await runCompose(fixture, restart.startApp);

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
        for (const service of preservedServices) {
            requireThat(
                await queryComposeService(fixture, service)
                    === preservedContainerIds.get(service),
                `${service} was unexpectedly recreated during recovery`);
        }

        onPhase("browser-pending");
        const runnerGitHead = await childProcess("git", [
            "rev-parse", "HEAD",
        ]);
        requireThat(
            /^(?:[0-9a-f]{40}|[0-9a-f]{64})$/.test(runnerGitHead),
            "runner Git HEAD is not a full hexadecimal revision");
        const runningImage = await runDocker(fixture, [
            "inspect", runningAppContainer, "--format", "{{.Config.Image}}",
        ]);
        requireThat(
            runningImage === fixture.approvedImages.app,
            "running application image differs from the approved immutable reference");
        const evidence = {
            schema: "andreja-encrypted-recovery-evidence-v1",
            status: "pending-browser",
            approval: "synthetic disposable evidence only; no release or Phase 1A exit claim",
            createdAtUtc: new Date().toISOString(),
            projectName: fixture.projectName,
            runnerGitHead,
            appImage: approvedApplicationImage.appImage,
            appImageOciRevision: approvedApplicationImage.appImageOciRevision,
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
        await verifyAuthorizedRecoveryFile(
            fixture.fixtureDirectory, evidencePath, evidenceFile);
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
