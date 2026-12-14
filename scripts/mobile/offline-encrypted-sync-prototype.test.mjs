import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import test from "node:test";
import {
  createUserFacingFailure,
  evaluateRecovery,
  evaluateSync,
  minimizeNotification,
} from "./offline-encrypted-sync-prototype.mjs";

test("pushes only from an unchanged server base", () => {
  const mutation = createMutation();

  assert.deepEqual(
    evaluateSync(createState(2, 1, mutation)),
    {
      disposition: "pushCiphertext",
      reasonCode: "unchanged-server-base",
    },
  );
  assert.deepEqual(
    evaluateSync(createState(2, 2, mutation)),
    {
      disposition: "conflict",
      reasonCode: "server-changed-since-base",
    },
  );
});

test("pulls the encrypted server version without overwriting a local mutation", () => {
  assert.deepEqual(evaluateSync(createState(1, 2, null)), {
    disposition: "pullCiphertext",
    reasonCode: "server-newer",
  });
  assert.deepEqual(
    evaluateSync(createState(2, 2, createMutation())),
    {
      disposition: "conflict",
      reasonCode: "server-changed-since-base",
    },
  );
});

test("replay is idempotent but operation-id reuse with different ciphertext is rejected", () => {
  const mutation = createMutation();
  const appliedOperation = {
    operationId: mutation.operationId,
    ciphertextSha256: mutation.encryptedPayload.ciphertextSha256,
  };

  assert.deepEqual(
    evaluateSync(createState(2, 1, mutation, [appliedOperation])),
    {
      disposition: "current",
      reasonCode: "operation-already-applied",
    },
  );
  assert.deepEqual(
    evaluateSync(
      createState(2, 1, mutation, [
        {
          ...appliedOperation,
          ciphertextSha256: "a".repeat(64),
        },
      ]),
    ),
    {
      disposition: "rejectReplay",
      reasonCode: "operation-id-reused",
    },
  );
});

test("ciphertext tampering and plaintext fallback are rejected", () => {
  const mutation = createMutation();
  const tamperedCiphertextSha256 = mutation.encryptedPayload.ciphertextSha256;
  mutation.encryptedPayload.ciphertextBase64 = Buffer.from(
    "different synthetic ciphertext",
    "utf8",
  ).toString("base64");

  assert.deepEqual(
    evaluateSync(
      createState(2, 1, mutation, [
        {
          operationId: mutation.operationId,
          ciphertextSha256: tamperedCiphertextSha256,
        },
      ]),
    ),
    {
      disposition: "rejectCorruptObject",
      reasonCode: "ciphertext-digest-mismatch",
    },
  );

  const digestOnlyMutation = createMutation();
  digestOnlyMutation.encryptedPayload.ciphertextSha256 = "0".repeat(64);

  assert.deepEqual(evaluateSync(createState(2, 1, digestOnlyMutation)), {
    disposition: "rejectCorruptObject",
    reasonCode: "ciphertext-digest-mismatch",
  });

  const plaintextMutation = createMutation();
  plaintextMutation.encryptedPayload.plaintext = "synthetic private text";
  assert.throws(
    () => evaluateSync(createState(2, 1, plaintextMutation)),
    /plaintext is forbidden/,
  );
});

test("recovery cannot be bypassed by identity or operator restoration", () => {
  const identityOnly = evaluateRecovery({
    independentlyVerifiedClient: true,
    ciphertextAvailable: true,
    ownerDeviceKeyAvailable: false,
    emergencyRecoveryKitAvailable: false,
    separateRecoveryFactorAvailable: false,
    operatorBackupRestored: true,
    identityRecoveryComplete: true,
  });
  const completeOwnerRecovery = evaluateRecovery({
    independentlyVerifiedClient: true,
    ciphertextAvailable: true,
    ownerDeviceKeyAvailable: false,
    emergencyRecoveryKitAvailable: true,
    separateRecoveryFactorAvailable: true,
    operatorBackupRestored: false,
    identityRecoveryComplete: false,
  });

  assert.deepEqual(identityOnly, {
    disposition: "permanentlyUnrecoverable",
    reasonCode: "identity-or-operator-restore-cannot-decrypt",
    mayExposeDecryptedContent: false,
  });
  assert.deepEqual(completeOwnerRecovery, {
    disposition: "ownerRecoveryRequired",
    reasonCode: "complete-owner-held-recovery-material-required",
    mayExposeDecryptedContent: false,
  });
});

test("restore fails closed before an unverified client accesses keys", () => {
  const result = evaluateRecovery({
    independentlyVerifiedClient: false,
    ciphertextAvailable: true,
    ownerDeviceKeyAvailable: true,
    emergencyRecoveryKitAvailable: true,
    separateRecoveryFactorAvailable: true,
    operatorBackupRestored: true,
    identityRecoveryComplete: true,
  });

  assert.equal(result.disposition, "blockedByUnverifiedClient");
  assert.equal(result.mayExposeDecryptedContent, false);
});

test("notification content is fixed, generic, deterministic, and token-only", () => {
  const token = "opaque-sync-notification-token";
  const notification = minimizeNotification("syncReviewRequired", token);

  assert.deepEqual(notification, {
    title: "Andreja",
    body: "Open Andreja to review a sync decision.",
    accessibilityText: "Andreja. Open Andreja to review a sync decision.",
    kind: "syncReviewRequired",
    opaqueSubjectToken: token,
  });
  assert.equal(notification.body.includes("task"), false);
  assert.equal(notification.body.includes("details"), false);
});

test("user-facing failures include stable accessible action fields without diagnostics", () => {
  for (const kind of [
    "syncConflict",
    "restoreRequired",
    "permanentKeyLoss",
    "releaseUntrusted",
  ]) {
    const failure = createUserFacingFailure(kind);
    assert.ok(failure.stableCode);
    assert.ok(failure.title);
    assert.ok(failure.message);
    assert.ok(failure.primaryActionLabel);
    assert.doesNotMatch(JSON.stringify(failure), /exception|stack/i);
  }
});

function createState(
  localRevision,
  serverRevision,
  pendingLocalMutation,
  appliedOperations = [],
) {
  return {
    localRevision,
    serverRevision,
    pendingLocalMutation,
    appliedOperations,
  };
}

function createMutation() {
  const ciphertext = Buffer.from([
    0x04, 0x3d, 0xa1, 0x88, 0x10, 0xfe, 0x27, 0x6c, 0x91, 0xb2,
  ]);
  return {
    operationId: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
    baseRevision: 1,
    resultingRevision: 2,
    encryptedPayload: {
      objectReference: "task/opaque-object-reference",
      ciphertextBase64: ciphertext.toString("base64"),
      ciphertextSha256: createHash("sha256").update(ciphertext).digest("hex"),
    },
  };
}
