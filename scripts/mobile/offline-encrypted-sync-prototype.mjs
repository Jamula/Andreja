import { createHash } from "node:crypto";

const SYNC_STATE_FIELDS = [
  "localRevision",
  "serverRevision",
  "pendingLocalMutation",
  "appliedOperations",
];
const SYNC_MUTATION_FIELDS = [
  "operationId",
  "baseRevision",
  "resultingRevision",
  "encryptedPayload",
];
const ENCRYPTED_PAYLOAD_FIELDS = [
  "objectReference",
  "ciphertextBase64",
  "ciphertextSha256",
];
const APPLIED_OPERATION_FIELDS = [
  "operationId",
  "objectReference",
  "baseRevision",
  "resultingRevision",
  "ciphertextSha256",
];
const RECOVERY_EVIDENCE_FIELDS = [
  "independentlyVerifiedClient",
  "ciphertextAvailable",
  "ownerDeviceKeyAvailable",
  "emergencyRecoveryKitAvailable",
  "separateRecoveryFactorAvailable",
  "operatorBackupRestored",
  "identityRecoveryComplete",
  "recoveryMaterialConfirmedLost",
];

const NOTIFICATION_BODIES = Object.freeze({
  updateAvailable: "Open Andreja to review an update.",
  syncReviewRequired: "Open Andreja to review a sync decision.",
  recoveryRequired: "Open Andreja to continue owner recovery.",
  securityReviewRequired: "Open Andreja to review a security update.",
});

const USER_FAILURES = Object.freeze({
  syncConflict: Object.freeze({
    stableCode: "mobile-sync-conflict",
    title: "Sync needs review",
    message:
      "A local change and a newer version both exist. Review them in Andreja before continuing.",
    primaryActionLabel: "Review versions",
  }),
  restoreRequired: Object.freeze({
    stableCode: "mobile-restore-required",
    title: "Owner recovery required",
    message:
      "Restoration requires this owner's protected key or complete offline recovery material.",
    primaryActionLabel: "Review recovery",
  }),
  permanentKeyLoss: Object.freeze({
    stableCode: "mobile-key-loss",
    title: "Content cannot be decrypted",
    message:
      "Identity sign-in or an operator restore cannot recover content without owner-held recovery material.",
    primaryActionLabel: "Review recovery",
  }),
  releaseUntrusted: Object.freeze({
    stableCode: "mobile-release-untrusted",
    title: "App verification required",
    message:
      "This app version could not be verified. Andreja did not access protected content or keys.",
    primaryActionLabel: "Close app",
  }),
});

export function evaluateSync(state) {
  requireExactFields(state, SYNC_STATE_FIELDS, "state");
  requireRevision(state.localRevision, "state.localRevision");
  requireRevision(state.serverRevision, "state.serverRevision");
  if (!Array.isArray(state.appliedOperations)) {
    throw new TypeError("state.appliedOperations must be an array.");
  }

  for (const operation of state.appliedOperations) {
    validateAppliedOperation(operation);
  }

  if (state.pendingLocalMutation === null) {
    return reconcileRevisions(
      state.localRevision,
      state.serverRevision,
      "no-pending-change",
    );
  }

  const mutation = state.pendingLocalMutation;
  requireExactFields(mutation, SYNC_MUTATION_FIELDS, "state.pendingLocalMutation");
  requireUuid(mutation.operationId, "mutation.operationId");
  requireRevision(mutation.baseRevision, "mutation.baseRevision");
  requireRevision(mutation.resultingRevision, "mutation.resultingRevision");
  if (mutation.resultingRevision <= mutation.baseRevision) {
    throw new RangeError("The resulting revision must advance the base revision.");
  }

  assertCiphertextEnvelope(mutation.encryptedPayload);
  if (!digestMatches(mutation.encryptedPayload)) {
    return decision("rejectCorruptObject", "ciphertext-digest-mismatch");
  }

  if (state.localRevision !== mutation.resultingRevision) {
    return decision("conflict", "local-revision-mismatch");
  }

  const prior = state.appliedOperations.find(
    (operation) => operation.operationId === mutation.operationId,
  );
  if (prior) {
    if (!replayFingerprintMatches(prior, mutation)) {
      return decision("rejectReplay", "operation-id-reused");
    }

    return reconcileRevisions(
      state.localRevision,
      state.serverRevision,
      "operation-already-applied",
    );
  }

  return mutation.baseRevision === state.serverRevision
    ? decision("pushCiphertext", "unchanged-server-base")
    : decision("conflict", "server-changed-since-base");
}

export function evaluateRecovery(evidence) {
  requireExactFields(evidence, RECOVERY_EVIDENCE_FIELDS, "evidence");
  for (const field of RECOVERY_EVIDENCE_FIELDS) {
    requireBoolean(evidence[field], `evidence.${field}`);
  }

  if (
    evidence.recoveryMaterialConfirmedLost &&
    (evidence.emergencyRecoveryKitAvailable ||
      evidence.separateRecoveryFactorAvailable)
  ) {
    throw new TypeError(
      "Confirmed total recovery loss cannot include available recovery material.",
    );
  }

  if (!evidence.independentlyVerifiedClient) {
    return recoveryDecision(
      "blockedByUnverifiedClient",
      "verified-client-required-before-key-access",
      false,
    );
  }

  if (!evidence.ciphertextAvailable) {
    return recoveryDecision(
      "noCiphertextToRestore",
      "ciphertext-unavailable",
      false,
    );
  }

  if (evidence.ownerDeviceKeyAvailable) {
    return recoveryDecision(
      "availableWithOwnerKey",
      "owner-device-key-available",
      true,
    );
  }

  if (
    evidence.emergencyRecoveryKitAvailable &&
    evidence.separateRecoveryFactorAvailable
  ) {
    return recoveryDecision(
      "ownerRecoveryRequired",
      "complete-owner-held-recovery-material-required",
      false,
    );
  }

  if (evidence.recoveryMaterialConfirmedLost) {
    return recoveryDecision(
      "permanentlyUnrecoverable",
      evidence.identityRecoveryComplete || evidence.operatorBackupRestored
        ? "confirmed-total-loss-identity-or-operator-restore-cannot-decrypt"
        : "confirmed-total-owner-key-and-recovery-loss",
      false,
    );
  }

  return recoveryDecision(
    "ownerRecoveryRequired",
    "owner-recovery-material-unavailable-or-incomplete",
    false,
  );
}

export function minimizeNotification(kind, opaqueSubjectToken) {
  if (typeof kind !== "string" || !Object.hasOwn(NOTIFICATION_BODIES, kind)) {
    throw new RangeError(`Unknown mobile notification kind: ${String(kind)}`);
  }

  requireUuid(opaqueSubjectToken, "opaqueSubjectToken");
  const body = NOTIFICATION_BODIES[kind];

  return Object.freeze({
    title: "Andreja",
    body,
    accessibilityText: `Andreja. ${body}`,
    kind,
    opaqueSubjectToken,
  });
}

export function createUserFacingFailure(kind) {
  if (typeof kind !== "string" || !Object.hasOwn(USER_FAILURES, kind)) {
    throw new RangeError(`Unknown mobile user failure kind: ${String(kind)}`);
  }

  const failure = USER_FAILURES[kind];
  return { ...failure };
}

function assertCiphertextEnvelope(envelope) {
  requireExactFields(
    envelope,
    ENCRYPTED_PAYLOAD_FIELDS,
    "encryptedPayload",
  );

  requireObjectReference(envelope.objectReference, "objectReference");

  if (
    typeof envelope.ciphertextBase64 !== "string" ||
    envelope.ciphertextBase64.length === 0
  ) {
    throw new TypeError("Ciphertext is required; plaintext fallback is forbidden.");
  }

  if (!/^[0-9a-f]{64}$/.test(envelope.ciphertextSha256)) {
    throw new TypeError("The ciphertext SHA-256 must be lowercase hexadecimal.");
  }
}

function validateAppliedOperation(operation) {
  requireExactFields(
    operation,
    APPLIED_OPERATION_FIELDS,
    "state.appliedOperations item",
  );
  requireUuid(operation.operationId, "appliedOperation.operationId");
  requireObjectReference(
    operation.objectReference,
    "appliedOperation.objectReference",
  );
  requireRevision(operation.baseRevision, "appliedOperation.baseRevision");
  requireRevision(
    operation.resultingRevision,
    "appliedOperation.resultingRevision",
  );
  if (operation.resultingRevision <= operation.baseRevision) {
    throw new RangeError(
      "The applied resulting revision must advance the base revision.",
    );
  }
  requireSha256(
    operation.ciphertextSha256,
    "appliedOperation.ciphertextSha256",
  );
}

function replayFingerprintMatches(applied, mutation) {
  return (
    applied.objectReference === mutation.encryptedPayload.objectReference &&
    applied.baseRevision === mutation.baseRevision &&
    applied.resultingRevision === mutation.resultingRevision &&
    applied.ciphertextSha256 === mutation.encryptedPayload.ciphertextSha256
  );
}

function reconcileRevisions(localRevision, serverRevision, matchingReason) {
  if (localRevision === serverRevision) {
    return decision("current", matchingReason);
  }

  if (localRevision < serverRevision) {
    return decision(
      "pullCiphertext",
      matchingReason === "no-pending-change"
        ? "server-newer"
        : `${matchingReason}-server-newer`,
    );
  }

  return decision(
    "conflict",
    matchingReason === "no-pending-change"
      ? "server-lag-requires-recovery"
      : `${matchingReason}-server-lag`,
  );
}

function digestMatches(envelope) {
  const bytes = Buffer.from(envelope.ciphertextBase64, "base64");
  if (
    bytes.length === 0 ||
    bytes.toString("base64") !== envelope.ciphertextBase64
  ) {
    return false;
  }

  const actual = createHash("sha256").update(bytes).digest("hex");
  return actual === envelope.ciphertextSha256;
}

function decision(disposition, reasonCode) {
  return Object.freeze({ disposition, reasonCode });
}

function recoveryDecision(disposition, reasonCode, mayExposeDecryptedContent) {
  return Object.freeze({
    disposition,
    reasonCode,
    mayExposeDecryptedContent,
  });
}

function requireObject(value, name) {
  if (value === null || typeof value !== "object" || Array.isArray(value)) {
    throw new TypeError(`${name} must be an object.`);
  }
}

function requireExactFields(value, fields, name) {
  requireObject(value, name);
  const prototype = Object.getPrototypeOf(value);
  if (prototype !== Object.prototype && prototype !== null) {
    throw new TypeError(`${name} must be a plain object.`);
  }

  const allowed = new Set(fields);
  const actual = Reflect.ownKeys(value);
  for (const key of actual) {
    if (typeof key !== "string" || !allowed.has(key)) {
      throw new TypeError(`${name}.${String(key)} is not an allowed field.`);
    }
  }

  for (const field of fields) {
    if (!Object.hasOwn(value, field)) {
      throw new TypeError(`${name}.${field} is required.`);
    }
  }
}

function requireBoolean(value, name) {
  if (typeof value !== "boolean") {
    throw new TypeError(`${name} must be a boolean.`);
  }
}

function requireObjectReference(value, name) {
  if (typeof value !== "string" || value.length === 0) {
    throw new TypeError(`${name} is required.`);
  }
}

function requireRevision(value, name) {
  if (!Number.isSafeInteger(value) || value < 0) {
    throw new RangeError(`${name} must be a non-negative safe integer.`);
  }
}

function requireSha256(value, name) {
  if (typeof value !== "string" || !/^[0-9a-f]{64}$/.test(value)) {
    throw new TypeError(`${name} must be a lowercase SHA-256 digest.`);
  }
}

function requireUuid(value, name) {
  if (
    typeof value !== "string" ||
    !/^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/.test(
      value,
    )
  ) {
    throw new TypeError(`${name} must be a UUID.`);
  }
}
