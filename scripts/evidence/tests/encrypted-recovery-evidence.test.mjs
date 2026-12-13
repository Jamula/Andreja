import { test } from "node:test";
import assert from "node:assert/strict";
import {
    access, mkdir, mkdtemp, readFile, writeFile, rm, symlink,
} from "node:fs/promises";
import { Writable } from "node:stream";
import path from "node:path";
import {
    childProcess,
    completeRecoveryBrowserEvidence,
    parseRecoveryCounts,
    postgresReadinessArguments,
    rehearseEncryptedRecovery,
    recoveryRestartPlan,
    requireFullOciRevision,
    restrictOwnerOnlyAccess,
    stagedDumpPlan,
    verifyOwnerOnlyAccess,
    verifyProviderFailureCounts,
    verifyRecoveryCounts,
} from "../encrypted-recovery-evidence.mjs";

const root = path.resolve(import.meta.dirname, "..", "..", "..");

function recoveryCounts(overrides = {}) {
    return {
        tenants: 1,
        appUsers: 2,
        passkeys: 3,
        tasks: 4,
        taskAudit: 5,
        taskReceipts: 6,
        proposalReceipts: 7,
        proposalAudit: 8,
        securityAudit: 9,
        ...overrides,
    };
}

function appImagePreflight(revision = "0123456789abcdef0123456789abcdef01234567") {
    return async () => ({
        "org.opencontainers.image.revision": revision,
    });
}

test("recovery counts require the complete continuity count shape", () => {
    const counts = recoveryCounts();
    assert.deepEqual(parseRecoveryCounts(JSON.stringify(counts)), counts);
    for (const missing of [
        "proposalReceipts",
        "proposalAudit",
    ]) {
        const incomplete = { ...counts };
        delete incomplete[missing];
        assert.throws(
            () => parseRecoveryCounts(JSON.stringify(incomplete)),
            /invalid count object/);
    }
    assert.throws(
        () => parseRecoveryCounts(JSON.stringify(recoveryCounts({ tasks: -1 }))),
        /invalid count object/);
    assert.throws(
        () => parseRecoveryCounts(JSON.stringify(recoveryCounts({ extra: 1 }))),
        /invalid count object/);
});

test("recovery counts require exact continuity", () => {
    const counts = recoveryCounts();
    assert.deepEqual(
        verifyRecoveryCounts(counts, Object.fromEntries(Object.entries(counts).reverse())),
        { ...counts, continuityMatches: true });
    assert.throws(
        () => verifyRecoveryCounts(counts, recoveryCounts({ proposalReceipts: 10 })),
        /differ from the source/);
    assert.throws(
        () => verifyRecoveryCounts(counts, recoveryCounts({ proposalAudit: 10 })),
        /differ from the source/);
});

test("provider failure rejects hidden persisted proposal and task writes", () => {
    const before = { proposals: 0, tasks: 0 };
    assert.deepEqual(
        verifyProviderFailureCounts(before, { tasks: 0, proposals: 0 }),
        {
            before,
            after: { proposals: 0, tasks: 0 },
            unchanged: true,
        });
    assert.throws(
        () => verifyProviderFailureCounts(before, { proposals: 1, tasks: 0 }),
        /persisted hidden writes.*proposal count 0 -> 1/);
    assert.throws(
        () => verifyProviderFailureCounts(before, { proposals: 0, tasks: 1 }),
        /persisted hidden writes.*task count 0 -> 1/);
});

test("approved application image requires a full OCI source revision", () => {
    const revision = "0123456789abcdef0123456789abcdef01234567";
    assert.equal(
        requireFullOciRevision({
            "org.opencontainers.image.revision": revision,
        }),
        revision);
    for (const invalid of [undefined, "01234567", `${revision}0x`]) {
        assert.throws(
            () => requireFullOciRevision({
                "org.opencontainers.image.revision": invalid,
            }),
            /full hexadecimal org\.opencontainers\.image\.revision label/);
    }
});

test("PostgreSQL readiness explicitly uses the loopback TCP listener", () => {
    assert.deepEqual(postgresReadinessArguments("andreja_evidence", "andreja"), [
        "--username", "andreja_evidence",
        "--dbname", "andreja",
        "--host", "127.0.0.1",
        "--port", "5432",
    ]);
});

test("recovery restart scope preserves telemetry, Prometheus, and TLS services", () => {
    const projectName = "andreja-evidence-scope-test";
    const plan = recoveryRestartPlan(projectName);
    assert.deepEqual(plan.stop, ["stop", "app", "postgres"]);
    assert.deepEqual(plan.remove, ["rm", "--force", "app", "postgres"]);
    assert.deepEqual(plan.volumes, [
        "volume", "rm",
        `${projectName}_postgres-data`,
        `${projectName}_data-protection-keys`,
    ]);
    assert.deepEqual(plan.startPostgres, ["up", "--detach", "postgres"]);
    assert.deepEqual(plan.startApp, ["up", "--detach", "app"]);
    assert.doesNotMatch(
        JSON.stringify(plan),
        /down|otel-collector|prometheus|tls-proxy|attachments|evidence-bootstrap/);
});

test("the staged dump is made readable only by PostgreSQL UID 999", () => {
    const projectName = "andreja-evidence-dump-test";
    const postgresImage = `postgres@sha256:${"a".repeat(64)}`;
    const plan = stagedDumpPlan({
        projectName,
        approvedImages: { postgres: postgresImage },
    });
    assert.equal(
        plan.destination,
        "/var/lib/postgresql/data/andreja-recovery.dump");
    assert.ok(plan.permissions.includes(
        `type=volume,source=${projectName}_postgres-data,`
            + "target=/var/lib/postgresql/data"));
    assert.ok(plan.permissions.includes(postgresImage));
    assert.match(
        plan.permissions.at(-1),
        /chown 999:999 .*andreja-recovery\.dump && chmod 600 .*andreja-recovery\.dump/);
});

test("sensitive paths are restricted and verified before use", async () => {
    const directory = await mkdtemp(path.join(root, ".andreja-recovery-evidence-test-"));
    const secret = path.join(directory, "secret.txt");
    const childDirectory = path.join(directory, "nested");
    const inheritedSecret = path.join(childDirectory, "inherited.txt");
    try {
        await restrictOwnerOnlyAccess(directory, true);
        await writeFile(secret, "synthetic", { mode: 0o666 });
        await restrictOwnerOnlyAccess(secret, false);
        await mkdir(childDirectory);
        await writeFile(inheritedSecret, "synthetic");
        if (process.platform !== "win32") {
            await restrictOwnerOnlyAccess(childDirectory, true);
            await restrictOwnerOnlyAccess(inheritedSecret, false);
        }
        await assert.doesNotReject(restrictOwnerOnlyAccess(directory, true));
        await assert.doesNotReject(restrictOwnerOnlyAccess(secret, false));
        await assert.doesNotReject(verifyOwnerOnlyAccess(childDirectory, true));
        await assert.doesNotReject(verifyOwnerOnlyAccess(inheritedSecret, false));
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

test("destination stream errors terminate and await the child process", async () => {
    const directory = await mkdtemp(path.join(root, ".andreja-recovery-evidence-test-"));
    const pidPath = path.join(directory, "child.pid");
    let destinationClosed = false;
    const destination = new Writable({
        write(_chunk, _encoding, callback) {
            callback(new Error("synthetic destination failure"));
        },
    });
    destination.once("close", () => {
        destinationClosed = true;
    });
    try {
        const script = [
            `require("node:fs").writeFileSync(${JSON.stringify(pidPath)}, String(process.pid));`,
            "process.stdout.write(Buffer.alloc(1024, 120));",
            "setInterval(() => process.stdout.write(Buffer.alloc(1024, 120)), 1);",
        ].join("");
        await assert.rejects(
            childProcess(process.execPath, ["-e", script], {
                streamOutput: destination,
            }),
            /synthetic destination failure/);
        assert.equal(destinationClosed, true);
        const childPid = Number(await readFile(pidPath, "utf8"));
        assert.throws(
            () => process.kill(childPid, 0),
            error => ["ESRCH", "EINVAL"].includes(error.code));
    } finally {
        destination.destroy();
        await rm(directory, { recursive: true, force: true });
    }
});

test("browser completion requires passkey, task, and audit continuity", async () => {
    const directory = await mkdtemp(path.join(root, ".andreja-recovery-evidence-test-"));
    const evidencePath = path.join(directory, "evidence.json");
    try {
        await writeFile(evidencePath, JSON.stringify({
            schema: "andreja-encrypted-recovery-evidence-v1",
            status: "pending-browser",
        }));
        await assert.rejects(
            completeRecoveryBrowserEvidence(evidencePath, {
                passkeySignIn: true,
                taskContinuity: false,
                auditContinuity: true,
            }, directory),
            /continuity is incomplete/);

        const result = await completeRecoveryBrowserEvidence(evidencePath, {
            passkeySignIn: true,
            taskContinuity: true,
            auditContinuity: true,
        }, directory);
        assert.equal(result.status, "passed");
        assert.equal(result.browser.passkeySignIn, true);
        assert.deepEqual(JSON.parse(await readFile(evidencePath, "utf8")), result);
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

test("an existing recovery evidence output is rejected before recovery phases begin", async () => {
    const directory = await mkdtemp(path.join(root, ".andreja-recovery-evidence-test-"));
    const evidencePath = path.join(directory, "evidence.json");
    const projectName = "andreja-evidence-race-test";
    let phases = 0;
    try {
        await writeFile(evidencePath, "existing evidence", "utf8");
        await assert.rejects(
            rehearseEncryptedRecovery({
                disposable: true,
                projectName,
                cleanupProjects: [projectName],
                fixtureDirectory: directory,
                approvedImages: { app: "andreja-app:approved" },
            }, evidencePath, () => phases++, {
                inspectAppImageLabels: appImagePreflight(),
            }),
            /output already exists/);
        assert.equal(phases, 0);
        assert.equal(await readFile(evidencePath, "utf8"), "existing evidence");
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});

test("a linked recovery output ancestor is rejected before any output is created", async () => {
    const directory = await mkdtemp(path.join(root, ".andreja-recovery-evidence-test-"));
    const outside = await mkdtemp(path.join(root, ".andreja-recovery-evidence-outside-"));
    const linkedAncestor = path.join(directory, "linked");
    const outputDirectory = path.join(linkedAncestor, "nested");
    const evidencePath = path.join(outputDirectory, "evidence.json");
    const projectName = "andreja-evidence-link-test";
    let phases = 0;
    try {
        await symlink(
            outside,
            linkedAncestor,
            process.platform === "win32" ? "junction" : "dir");
        await assert.rejects(
            rehearseEncryptedRecovery({
                disposable: true,
                projectName,
                cleanupProjects: [projectName],
                fixtureDirectory: directory,
                approvedImages: { app: "andreja-app:approved" },
            }, evidencePath, () => phases++, {
                inspectAppImageLabels: appImagePreflight(),
            }),
            /linked or non-directory ancestor/);
        assert.equal(phases, 0);
        await assert.rejects(
            access(path.join(outside, "nested")),
            error => error.code === "ENOENT");
    } finally {
        await rm(directory, { recursive: true, force: true });
        await rm(outside, { recursive: true, force: true });
    }
});

test("approved image preflight rejects before recovery mutation", async () => {
    const directory = await mkdtemp(path.join(root, ".andreja-recovery-evidence-test-"));
    const projectName = "andreja-evidence-preflight-test";
    const cases = [
        {
            name: "missing",
            approvedImages: {},
            inspect: async () => assert.fail("missing image must not be inspected"),
            message: /fixture\.approvedImages\.app/,
            expectedInspections: 0,
        },
        {
            name: "unknown",
            approvedImages: { app: "andreja-app:unknown" },
            inspect: async () => {
                throw new Error("synthetic unknown image");
            },
            message: /unable to inspect approved application image/,
            expectedInspections: 1,
        },
        {
            name: "bad label",
            approvedImages: { app: "andreja-app:approved" },
            inspect: async () => ({}),
            message: /full hexadecimal org\.opencontainers\.image\.revision label/,
            expectedInspections: 1,
        },
    ];
    try {
        for (const [index, scenario] of cases.entries()) {
            const evidencePath = path.join(directory, `evidence-${index}.json`);
            let inspections = 0;
            let phases = 0;
            await assert.rejects(
                rehearseEncryptedRecovery({
                    disposable: true,
                    projectName,
                    cleanupProjects: [projectName],
                    fixtureDirectory: directory,
                    approvedImages: scenario.approvedImages,
                }, evidencePath, () => phases++, {
                    inspectAppImageLabels: async (fixture, appImage) => {
                        inspections++;
                        assert.equal(fixture.approvedImages.app, appImage);
                        return scenario.inspect();
                    },
                }),
                scenario.message,
                scenario.name);
            assert.equal(inspections, scenario.expectedInspections, scenario.name);
            assert.equal(phases, 0, scenario.name);
            await assert.rejects(
                access(evidencePath),
                error => error.code === "ENOENT",
                scenario.name);
        }
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});
