import { test } from "node:test";
import assert from "node:assert/strict";
import { mkdtemp, writeFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import {
    completeRecoveryBrowserEvidence,
    verifyRecoveryCounts,
} from "../encrypted-recovery-evidence.mjs";

test("recovery counts require exact continuity", () => {
    assert.deepEqual(
        verifyRecoveryCounts({ tasks: 1, taskAudit: 3 }, { taskAudit: 3, tasks: 1 }),
        { tasks: 1, taskAudit: 3, continuityMatches: true });
    assert.throws(
        () => verifyRecoveryCounts({ tasks: 1 }, { tasks: 2 }),
        /differ from the source/);
});

test("browser completion requires passkey, task, and audit continuity", async () => {
    const directory = await mkdtemp(path.join(tmpdir(), "andreja-recovery-evidence-"));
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
    } finally {
        await rm(directory, { recursive: true, force: true });
    }
});
