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
  const appliedOperation = createAppliedOperation(mutation);

  assert.deepEqual(
    evaluateSync(createState(2, 2, mutation, [appliedOperation])),
    {
      disposition: "current",
      reasonCode: "operation-already-applied",
    },
  );

  for (const changedField of [
    { objectReference: "task/another-object-reference" },
    { baseRevision: 0 },
    { resultingRevision: 3 },
    { ciphertextSha256: "a".repeat(64) },
  ]) {
    assert.deepEqual(
      evaluateSync(
        createState(2, 2, mutation, [
          {
            ...appliedOperation,
            ...changedField,
          },
        ]),
      ),
      {
        disposition: "rejectReplay",
        reasonCode: "operation-id-reused",
      },
    );
  }
});

test("applied retries reconcile against the current server revision", () => {
  const mutation = createMutation();
  const appliedOperation = createAppliedOperation(mutation);

  assert.deepEqual(
    evaluateSync(createState(2, 3, mutation, [appliedOperation])),
    {
      disposition: "pullCiphertext",
      reasonCode: "operation-already-applied-server-newer",
    },
  );
  assert.deepEqual(
    evaluateSync(createState(2, 1, mutation, [appliedOperation])),
    {
      disposition: "conflict",
      reasonCode: "operation-already-applied-server-lag",
    },
  );
});

test("ciphertext tampering and plaintext fallback are rejected", () => {
  const mutation = createMutation();
  mutation.encryptedPayload.ciphertextBase64 = Buffer.from(
    "different synthetic ciphertext",
    "utf8",
  ).toString("base64");

  assert.deepEqual(
    evaluateSync(
      createState(2, 1, mutation, [createAppliedOperation(mutation)]),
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
    /plaintext is not an allowed field/,
  );

  const revisionMismatch = createMutation();
  revisionMismatch.encryptedPayload.ciphertextSha256 = "0".repeat(64);
  assert.deepEqual(evaluateSync(createState(3, 1, revisionMismatch)), {
    disposition: "rejectCorruptObject",
    reasonCode: "ciphertext-digest-mismatch",
  });

  const plaintextRevisionMismatch = createMutation();
  plaintextRevisionMismatch.encryptedPayload.plaintext =
    "synthetic private text";
  assert.throws(
    () => evaluateSync(createState(3, 1, plaintextRevisionMismatch)),
    /plaintext is not an allowed field/,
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
    recoveryMaterialConfirmedLost: false,
  });
  const completeOwnerRecovery = evaluateRecovery({
    independentlyVerifiedClient: true,
    ciphertextAvailable: true,
    ownerDeviceKeyAvailable: false,
    emergencyRecoveryKitAvailable: true,
    separateRecoveryFactorAvailable: true,
    operatorBackupRestored: false,
    identityRecoveryComplete: false,
    recoveryMaterialConfirmedLost: false,
  });

  assert.deepEqual(identityOnly, {
    disposition: "ownerRecoveryRequired",
    reasonCode: "owner-recovery-material-unavailable-or-incomplete",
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
    recoveryMaterialConfirmedLost: false,
  });

  assert.equal(result.disposition, "blockedByUnverifiedClient");
  assert.equal(result.mayExposeDecryptedContent, false);
});

test("recovery distinguishes incomplete material from confirmed total loss", () => {
  const incomplete = evaluateRecovery({
    independentlyVerifiedClient: true,
    ciphertextAvailable: true,
    ownerDeviceKeyAvailable: false,
    emergencyRecoveryKitAvailable: true,
    separateRecoveryFactorAvailable: false,
    operatorBackupRestored: false,
    identityRecoveryComplete: false,
    recoveryMaterialConfirmedLost: false,
  });
  const confirmedLoss = evaluateRecovery({
    independentlyVerifiedClient: true,
    ciphertextAvailable: true,
    ownerDeviceKeyAvailable: false,
    emergencyRecoveryKitAvailable: false,
    separateRecoveryFactorAvailable: false,
    operatorBackupRestored: true,
    identityRecoveryComplete: true,
    recoveryMaterialConfirmedLost: true,
  });

  assert.equal(incomplete.disposition, "ownerRecoveryRequired");
  assert.equal(
    confirmedLoss.disposition,
    "permanentlyUnrecoverable",
  );
  assert.equal(
    confirmedLoss.reasonCode,
    "confirmed-total-loss-identity-or-operator-restore-cannot-decrypt",
  );
});

test("recovery evidence requires boolean flags", () => {
  const valid = {
    independentlyVerifiedClient: true,
    ciphertextAvailable: true,
    ownerDeviceKeyAvailable: true,
    emergencyRecoveryKitAvailable: true,
    separateRecoveryFactorAvailable: true,
    operatorBackupRestored: false,
    identityRecoveryComplete: false,
    recoveryMaterialConfirmedLost: false,
  };

  assert.throws(
    () =>
      evaluateRecovery({
        ...valid,
        independentlyVerifiedClient: "false",
      }),
    /independentlyVerifiedClient must be a boolean/,
  );
  assert.throws(
    () =>
      evaluateRecovery({
        ...valid,
        recoveryMaterialConfirmedLost: 1,
      }),
    /recoveryMaterialConfirmedLost must be a boolean/,
  );
});

test("notification content is fixed, generic, deterministic, and token-only", () => {
  const token = "eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee";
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
  assert.throws(
    () => minimizeNotification("syncReviewRequired", "private task details"),
    /opaqueSubjectToken must be a UUID/,
  );
});

test("notification and failure kinds must be strings and own table keys", () => {
  for (const kind of ["constructor", "toString", "__proto__", 42]) {
    assert.throws(() => minimizeNotification(kind, createNotificationToken()));
    assert.throws(() => createUserFacingFailure(kind));
  }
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

test("sync contracts reject undeclared fields and invalid nested value types", () => {
  const extraState = createState(2, 1, createMutation());
  extraState.metadata = {
    plaintext: "synthetic private text",
    contentKey: "synthetic-key",
  };
  assert.throws(() => evaluateSync(extraState), /metadata is not an allowed field/);

  const extraMutation = createMutation();
  extraMutation.privateKey = "synthetic-key";
  assert.throws(
    () => evaluateSync(createState(2, 1, extraMutation)),
    /privateKey is not an allowed field/,
  );

  const extraPayload = createMutation();
  extraPayload.encryptedPayload.metadata = {
    plaintext: "synthetic private text",
  };
  assert.throws(
    () => evaluateSync(createState(2, 1, extraPayload)),
    /metadata is not an allowed field/,
  );

  const invalidPayloadType = createMutation();
  invalidPayloadType.encryptedPayload.ciphertextBase64 = 42;
  assert.throws(
    () => evaluateSync(createState(2, 1, invalidPayloadType)),
    /Ciphertext is required/,
  );

  const mutation = createMutation();
  const invalidApplied = createAppliedOperation(mutation);
  invalidApplied.baseRevision = "1";
  assert.throws(
    () => evaluateSync(createState(2, 2, mutation, [invalidApplied])),
    /baseRevision must be a non-negative safe integer/,
  );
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

function createAppliedOperation(mutation) {
  return {
    operationId: mutation.operationId,
    objectReference: mutation.encryptedPayload.objectReference,
    baseRevision: mutation.baseRevision,
    resultingRevision: mutation.resultingRevision,
    ciphertextSha256: mutation.encryptedPayload.ciphertextSha256,
  };
}

function createNotificationToken() {
  return "ffffffff-ffff-4fff-8fff-ffffffffffff";
}
