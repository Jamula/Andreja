import { test } from "node:test";
import assert from "node:assert/strict";
import { mkdtemp, readFile, writeFile, rm } from "node:fs/promises";
import path from "node:path";
import {
    completeRecoveryBrowserEvidence,
    rehearseEncryptedRecovery,
    verifyRecoveryCounts,
} from "../encrypted-recovery-evidence.mjs";

const root = path.resolve(import.meta.dirname, "..", "..", "..");

test("recovery counts require exact continuity", () => {
    assert.deepEqual(
        verifyRecoveryCounts({ tasks: 1, taskAudit: 3 }, { taskAudit: 3, tasks: 1 }),
        { tasks: 1, taskAudit: 3, continuityMatches: true });
    assert.throws(
        () => verifyRecoveryCounts({ tasks: 1 }, { tasks: 2 }),
        /differ from the source/);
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
            }),
            /continuity is incomplete/);

        const result = await completeRecoveryBrowserEvidence(evidencePath, {
            passkeySignIn: true,
            taskContinuity: true,
            auditContinuity: true,
        });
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
            }, evidencePath, () => phases++),
            /output already exists/);
        assert.equal(phases, 0);
        assert.equal(await readFile(evidencePath, "utf8"), "existing evidence");
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});
