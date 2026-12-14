import { createHash } from "node:crypto";

const FORBIDDEN_ENVELOPE_FIELDS = new Set([
  "plaintext",
  "contentkey",
  "recoverysecret",
  "recoveryfactor",
  "decryptionkey",
]);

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
  requireObject(state, "state");
  rejectForbiddenFields(state, "state");
  requireRevision(state.localRevision, "state.localRevision");
  requireRevision(state.serverRevision, "state.serverRevision");
  const appliedOperations = state.appliedOperations ?? [];
  if (!Array.isArray(appliedOperations)) {
    throw new TypeError("state.appliedOperations must be an array.");
  }

  for (const operation of appliedOperations) {
    requireObject(operation, "state.appliedOperations item");
    rejectForbiddenFields(operation, "state.appliedOperations item");
  }

  if (state.pendingLocalMutation === null) {
    if (state.localRevision === state.serverRevision) {
      return decision("current", "no-pending-change");
    }

    if (state.localRevision < state.serverRevision) {
      return decision("pullCiphertext", "server-newer");
    }

    return decision("conflict", "server-lag-requires-recovery");
  }

  const mutation = state.pendingLocalMutation;
  requireObject(mutation, "state.pendingLocalMutation");
  rejectForbiddenFields(mutation, "state.pendingLocalMutation");
  requireOperationId(mutation.operationId);
  requireRevision(mutation.baseRevision, "mutation.baseRevision");
  requireRevision(mutation.resultingRevision, "mutation.resultingRevision");
  if (mutation.resultingRevision <= mutation.baseRevision) {
    throw new RangeError("The resulting revision must advance the base revision.");
  }

  if (state.localRevision !== mutation.resultingRevision) {
    return decision("conflict", "local-revision-mismatch");
  }

  assertCiphertextEnvelope(mutation.encryptedPayload);
  if (!digestMatches(mutation.encryptedPayload)) {
    return decision("rejectCorruptObject", "ciphertext-digest-mismatch");
  }

  const prior = appliedOperations.find(
    (operation) => operation.operationId === mutation.operationId,
  );
  if (prior) {
    return prior.ciphertextSha256 === mutation.encryptedPayload.ciphertextSha256
      ? decision("current", "operation-already-applied")
      : decision("rejectReplay", "operation-id-reused");
  }

  return mutation.baseRevision === state.serverRevision
    ? decision("pushCiphertext", "unchanged-server-base")
    : decision("conflict", "server-changed-since-base");
}

export function evaluateRecovery(evidence) {
  requireObject(evidence, "evidence");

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

  return recoveryDecision(
    "permanentlyUnrecoverable",
    evidence.identityRecoveryComplete || evidence.operatorBackupRestored
      ? "identity-or-operator-restore-cannot-decrypt"
      : "owner-key-and-recovery-material-missing",
    false,
  );
}

export function minimizeNotification(kind, opaqueSubjectToken) {
  const body = NOTIFICATION_BODIES[kind];
  if (!body) {
    throw new RangeError(`Unknown mobile notification kind: ${String(kind)}`);
  }

  if (typeof opaqueSubjectToken !== "string" || opaqueSubjectToken.length === 0) {
    throw new TypeError("The opaque notification subject token is required.");
  }

  return Object.freeze({
    title: "Andreja",
    body,
    accessibilityText: `Andreja. ${body}`,
    kind,
    opaqueSubjectToken,
  });
}

export function createUserFacingFailure(kind) {
  const failure = USER_FAILURES[kind];
  if (!failure) {
    throw new RangeError(`Unknown mobile user failure kind: ${String(kind)}`);
  }

  return { ...failure };
}

function assertCiphertextEnvelope(envelope) {
  requireObject(envelope, "encryptedPayload");
  rejectForbiddenFields(envelope, "encryptedPayload");

  if (
    typeof envelope.objectReference !== "string" ||
    envelope.objectReference.length === 0
  ) {
    throw new TypeError("The encrypted object reference is required.");
  }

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

function rejectForbiddenFields(envelope, path) {
  for (const field of Object.keys(envelope)) {
    if (FORBIDDEN_ENVELOPE_FIELDS.has(field.toLowerCase())) {
      throw new TypeError(`${path}.${field} is forbidden.`);
    }
  }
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

function requireRevision(value, name) {
  if (!Number.isSafeInteger(value) || value < 0) {
    throw new RangeError(`${name} must be a non-negative safe integer.`);
  }
}

function requireOperationId(value) {
  if (
    typeof value !== "string" ||
    !/^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/.test(
      value,
    )
  ) {
    throw new TypeError("The sync operation id must be a UUID.");
  }
}
