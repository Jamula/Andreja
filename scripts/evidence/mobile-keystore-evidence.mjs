import { pathToFileURL } from "node:url";

export const mobileEvidenceIssue = 358;
export const mobileHumanGateIssue = 281;
export const contentEncryptionAdr = {
    number: "0012",
    status: "Proposed",
};

export const mobileArchitectureCandidates = Object.freeze([
    Object.freeze({
        id: "maui-blazor-hybrid",
        shell: "One MAUI application shell with a Blazor WebView",
        platformWork: Object.freeze([
            "iOS and Android lifecycle/bootstrap adapters",
            "native keystore and WebAuthn prf bridge",
            "native accessibility and release-trust integration",
        ]),
        benefits: Object.freeze([
            "shared C# and Blazor UI contract",
            "one typed application workflow for responsive and mobile clients",
        ]),
        risks: Object.freeze([
            "WebView-to-native bridge and lifecycle failure surface",
            "hybrid accessibility and low-memory behavior require platform evidence",
        ]),
        selection: null,
    }),
    Object.freeze({
        id: "native-ios-android",
        shell: "Separate native iOS and Android UI shells over a shared typed core",
        platformWork: Object.freeze([
            "two independent native UI implementations",
            "native keystore and WebAuthn prf integration per platform",
            "cross-platform parity tests for recovery and accessibility",
        ]),
        benefits: Object.freeze([
            "direct platform lifecycle, accessibility, and keystore integration",
            "independent shell tuning for device resource behavior",
        ]),
        risks: Object.freeze([
            "duplicated implementation and support surface",
            "workflow drift between platforms without strict conformance tests",
        ]),
        selection: null,
    }),
]);

const requiredDecisionEvidence = Object.freeze([
    "performance",
    "accessibility",
    "maintainability",
    "hardwareKeystore",
    "prfCapability",
    "securityReview",
    "releaseTrust",
    "migration",
]);

const requiredBenchmarkMetrics = Object.freeze([
    "coldStartMs",
    "interactiveReadyMs",
    "enrollmentMs",
    "recoveryMs",
    "rotationMs",
    "revocationMs",
    "peakWorkingSetMb",
]);

const requiredThreats = Object.freeze([
    "stolen-device",
    "identity-recovery-confusion",
    "prf-downgrade",
    "tampered-client",
    "recovery-kit-theft-or-loss",
    "offline-revoked-device",
    "plaintext-migration-fallback",
    "rotation-replay-or-rollback",
]);

function requireThat(condition, message) {
    if (!condition) {
        throw new Error(message);
    }
}

function clone(value) {
    return JSON.parse(JSON.stringify(value));
}

function exactRevision(value) {
    return typeof value === "string" && /^[0-9a-f]{40}$/u.test(value);
}

function exactReleaseDigest(value) {
    return typeof value === "string" && /^sha256:[0-9a-f]{64}$/u.test(value);
}

function completeEvidence(value, selectedArchitecture) {
    return value?.status === "complete"
        && value.synthetic === false
        && value.eligible === true
        && value.architecture === selectedArchitecture
        && exactDeviceScope(value.platforms)
        && typeof value.environment === "string"
        && value.environment.length > 0
        && exactRevision(value.revision)
        && typeof value.artifact === "string"
        && value.artifact.length > 0;
}

function exactDeviceScope(value) {
    return Array.isArray(value)
        && value.length === 2
        && value.every(platform => platform === "ios" || platform === "android")
        && value.includes("ios")
        && value.includes("android");
}

export function evaluateArchitectureDecision(input = {}) {
    const selectedArchitecture = input.selectedArchitecture;
    const evidence = input.evidence ?? {};
    const humanDecision = input.humanDecision ?? {};
    const blockers = [];

    if (!mobileArchitectureCandidates.some(candidate => candidate.id === selectedArchitecture)) {
        blockers.push("selected architecture is not an M12 candidate");
    }

    for (const dimension of requiredDecisionEvidence) {
        if (!completeEvidence(evidence[dimension], selectedArchitecture)) {
            blockers.push(`missing exact-revision ${dimension} evidence`);
        }
    }

    if (humanDecision.authorityIssue !== mobileHumanGateIssue
        || humanDecision.disposition !== "proceed"
        || humanDecision.selectedArchitecture !== selectedArchitecture
        || !exactRevision(humanDecision.candidateRevision)
        || !exactDeviceScope(humanDecision.deviceScope)) {
        blockers.push("#281 must record a scoped proceed decision for the exact candidate");
    }

    if (exactRevision(humanDecision.candidateRevision)) {
        const mismatched = requiredDecisionEvidence.some(
            dimension => evidence[dimension]?.revision !== humanDecision.candidateRevision,
        );
        if (mismatched) {
            blockers.push("evidence revisions do not match the human-decision revision");
        }
    }

    return {
        selectedArchitecture: blockers.length === 0 ? selectedArchitecture : null,
        eligibleForDecision: blockers.length === 0,
        blockers,
    };
}

function orderedMetricValues(values) {
    requireThat(Array.isArray(values) && values.length > 0, "benchmark metric samples are required");
    const ordered = [...values].sort((left, right) => left - right);
    for (const value of ordered) {
        requireThat(Number.isFinite(value) && value >= 0, "benchmark metric samples must be finite and non-negative");
    }
    return ordered;
}

function percentile(values, fraction) {
    const ordered = orderedMetricValues(values);
    return ordered[Math.ceil(fraction * ordered.length) - 1];
}

function median(values) {
    const ordered = orderedMetricValues(values);
    const middle = Math.floor(ordered.length / 2);
    return ordered.length % 2 === 1
        ? ordered[middle]
        : (ordered[middle - 1] + ordered[middle]) / 2;
}

export function summarizeBenchmarkSamples(samples) {
    requireThat(Array.isArray(samples) && samples.length > 0, "benchmark samples are required");

    const summaries = {};
    for (const sample of samples) {
        requireThat(
            mobileArchitectureCandidates.some(candidate => candidate.id === sample.architecture),
            `unknown benchmark architecture: ${sample.architecture}`,
        );
        requireThat(sample.platform === "ios" || sample.platform === "android", "benchmark platform must be ios or android");
        requireThat(typeof sample.synthetic === "boolean", "benchmark samples must identify synthetic status");
        requireThat(
            sample.synthetic || (
                typeof sample.deviceModel === "string"
                && sample.deviceModel.length > 0
                && typeof sample.osVersion === "string"
                && sample.osVersion.length > 0
                && exactRevision(sample.revision)
                && exactReleaseDigest(sample.releaseDigest)
            ),
            "device benchmark samples require device, OS, revision, and a full sha256 release digest",
        );

        const key = `${sample.architecture}/${sample.platform}`;
        const metrics = summaries[key] ?? (summaries[key] = {
            architecture: sample.architecture,
            platform: sample.platform,
            synthetic: sample.synthetic,
            sampleCount: 0,
            metrics: {},
            provenance: sample.synthetic
                ? null
                : {
                    revision: sample.revision,
                    releaseDigest: sample.releaseDigest,
                    deviceModel: sample.deviceModel,
                    osVersion: sample.osVersion,
                },
        });
        requireThat(metrics.synthetic === sample.synthetic, "do not combine synthetic and device samples");
        if (!sample.synthetic) {
            requireThat(
                metrics.provenance.revision === sample.revision
                && metrics.provenance.releaseDigest === sample.releaseDigest
                && metrics.provenance.deviceModel === sample.deviceModel
                && metrics.provenance.osVersion === sample.osVersion,
                "do not combine different benchmark provenance in one group",
            );
        }

        metrics.sampleCount += 1;
        for (const name of requiredBenchmarkMetrics) {
            requireThat(Array.isArray(sample.metrics?.[name]), `missing benchmark metric ${name}`);
            const values = metrics.metrics[name] ?? (metrics.metrics[name] = []);
            values.push(...sample.metrics[name]);
        }
    }

    for (const summary of Object.values(summaries)) {
        for (const name of requiredBenchmarkMetrics) {
            const values = summary.metrics[name];
            requireThat(values.length > 0, `no samples for benchmark metric ${name}`);
            summary.metrics[name] = {
                median: median(values),
                p95: percentile(values, 0.95),
                count: values.length,
            };
        }
    }

    const requiredKeys = mobileArchitectureCandidates.flatMap(candidate => [
        `${candidate.id}/ios`,
        `${candidate.id}/android`,
    ]);
    const missing = requiredKeys.filter(key => !summaries[key]);
    const blockers = [];
    if (missing.length === 0 && Object.values(summaries).every(summary => !summary.synthetic)) {
        const revisions = new Set(
            Object.values(summaries).map(summary => summary.provenance.revision),
        );
        if (revisions.size !== 1) {
            blockers.push("all benchmark groups must use one candidate revision");
        }

        for (const platform of ["ios", "android"]) {
            const maui = summaries[`maui-blazor-hybrid/${platform}`];
            const native = summaries[`native-ios-android/${platform}`];
            if (maui.provenance.deviceModel !== native.provenance.deviceModel
                || maui.provenance.osVersion !== native.provenance.osVersion) {
                blockers.push(`${platform} device and OS provenance must match across architectures`);
            }
        }
    }
    const eligible = missing.length === 0
        && blockers.length === 0
        && Object.values(summaries).every(summary => !summary.synthetic);
    return {
        eligibleForArchitectureComparison: eligible,
        claimBoundary: eligible
            ? "paired benchmark inputs complete; human and review gates still apply"
            : "synthetic, incomplete, or incompatible benchmark validator only",
        missing,
        blockers,
        summaries,
    };
}

function validateClient(client) {
    requireThat(client?.evidenceKind === "synthetic-contract", "client evidence must remain synthetic in this prototype");
    requireThat(
        client.hardwareBackedEvidence !== true,
        "the synthetic prototype cannot assert hardware-backed behavior",
    );
    requireThat(
        !Object.prototype.hasOwnProperty.call(client, "rawPrfOutput"),
        "raw prf output must not enter client state",
    );
    requireThat(client.trustedRelease === true, "untrusted client is not allowed to receive key material");
    requireThat(client.tampered === false, "client tamper evidence must be explicitly false");
    requireThat(client.downgraded === false, "client downgrade evidence must be explicitly false");
    requireThat(client.keystoreContract === "opaque-device-bound", "an opaque device-keystore contract is required");
}

function validatePrf(prf) {
    requireThat(prf?.supported === true, "WebAuthn prf is required; no silent fallback is permitted");
    requireThat(
        !Object.prototype.hasOwnProperty.call(prf, "rawOutput"),
        "raw prf output must not enter client state",
    );
    requireThat(
        prf.domainSeparation === "andreja/m12/content-kek/wrapper/v1",
        "prf output must be domain-separated for content-key wrapping",
    );
    requireThat(prf.rawOutputPersisted === false, "raw prf persistence evidence must be explicitly false");
    requireThat(prf.evidenceKind === "synthetic-contract", "prf behavior is not hardware evidence in this prototype");
}

function cloneState(state) {
    return clone(state);
}

function requireActiveDevice(state, deviceId) {
    const device = state.devices.find(candidate => candidate.deviceId === deviceId);
    requireThat(device, `unknown device ${deviceId}`);
    requireThat(device.status === "active", `device ${deviceId} is not active`);
    requireThat(device.wrapEpoch === state.epoch, `device ${deviceId} has a stale wrapping epoch`);
    requireThat(
        device.wrapHandle === `opaque-wrap:${state.epoch}:${device.deviceId}`,
        `device ${deviceId} has a stale wrapping handle`,
    );
    return device;
}

function requireEnrolledActiveDevice(state, deviceId) {
    const device = state.devices.find(candidate => candidate.deviceId === deviceId);
    requireThat(device, `unknown device ${deviceId}`);
    requireThat(device.status === "active", `device ${deviceId} is not active`);
    return device;
}

function validateDeviceRequest(request) {
    requireThat(typeof request.deviceId === "string" && request.deviceId.length > 0, "deviceId is required");
    validateClient(request.client);
    validatePrf(request.prf);
}

function addDevice(state, request, authorizationSource) {
    requireThat(
        !state.devices.some(device => device.deviceId === request.deviceId),
        `device ${request.deviceId} is already enrolled`,
    );
    validateDeviceRequest(request);
    requireThat(
        request.client.revision === state.revision,
        "client revision must match the synthetic candidate revision",
    );

    const next = cloneState(state);
    next.devices.push({
        deviceId: request.deviceId,
        status: "active",
        clientRevision: request.client.revision,
        keystoreContract: request.client.keystoreContract,
        prfDomainSeparation: request.prf.domainSeparation,
        wrapEpoch: state.epoch,
        wrapHandle: `opaque-wrap:${state.epoch}:${request.deviceId}`,
        authorizationSource,
        evidenceKind: "synthetic-contract",
    });
    return next;
}

export function createSyntheticCustody({ revision, recoveryKitVersion = 1 } = {}) {
    requireThat(exactRevision(revision), "a full 40-character candidate revision is required");
    requireThat(Number.isSafeInteger(recoveryKitVersion) && recoveryKitVersion > 0, "recovery kit version is required");
    return {
        schemaVersion: 1,
        evidenceKind: "synthetic-contract",
        revision,
        epoch: 0,
        recoveryKitVersion,
        devices: [],
        limitations: [
            "No key material or custom cryptography is implemented.",
            "Synthetic state proves no hardware-backed, authenticator, OS, or release behavior.",
            "Revocation cannot recall key material from a compromised or offline copy.",
        ],
    };
}

function validateOwnerKit(state, ownerKit) {
    requireThat(
        ownerKit?.version === state.recoveryKitVersion
        && ownerKit.integrityVerified === true,
        "an authenticated version-matched owner Emergency Recovery Kit is required",
    );
    requireThat(
        ownerKit.recoveryFactorVerified === true,
        "the separate owner-held recovery factor must be verified",
    );
}

function authorizeOwnerAction(state, authorization) {
    if (authorization?.kind === "owner-active-device") {
        const source = requireActiveDevice(state, authorization.sourceDeviceId);
        validateClient(authorization.client);
        requireThat(
            authorization.client.revision === source.clientRevision,
            "owner device authorization requires its enrolled client revision",
        );
        return `owner-active-device:${source.deviceId}`;
    }

    if (authorization?.kind === "owner-emergency-recovery-kit") {
        validateOwnerKit(state, authorization.ownerKit);
        validateClient(authorization.client);
        requireThat(
            authorization.client.revision === state.revision,
            "recovery-kit authorization requires the synthetic candidate revision",
        );
        return `owner-emergency-recovery-kit:v${state.recoveryKitVersion}`;
    }

    throw new Error("verified owner-device or owner-recovery-kit authorization is required");
}

export function enrollDevice(state, request) {
    requireThat(
        request.authorization?.kind === "owner-active-device",
        "active-owner-device authorization is required for enrollment",
    );
    const authorization = authorizeOwnerAction(state, request.authorization);
    return addDevice(state, request, authorization);
}

export function recoverDevice(state, request) {
    validateOwnerKit(state, request.ownerKit);
    requireThat(
        request.identityRecovery?.verified !== true,
        "identity recovery cannot be submitted as content recovery authority",
    );
    return addDevice(state, request, `owner-emergency-recovery-kit:v${state.recoveryKitVersion}`);
}

export function rotateDeviceKeys(state, { deviceId, client }) {
    requireActiveDevice(state, deviceId);
    validateClient(client);
    const active = state.devices.find(device => device.deviceId === deviceId);
    requireThat(client.revision === active.clientRevision, "rotation must use the enrolled client revision");

    const next = cloneState(state);
    next.epoch += 1;
    next.devices = next.devices.map(device => device.status === "active"
        ? {
            ...device,
            wrapEpoch: next.epoch,
            wrapHandle: `opaque-wrap:${next.epoch}:${device.deviceId}`,
        }
        : device);
    return next;
}

export function revokeDevice(state, { deviceId, reason = "owner-request", authorization }) {
    const authorizationSource = authorizeOwnerAction(state, authorization);
    const existing = requireEnrolledActiveDevice(state, deviceId);
    const next = cloneState(state);
    const revoked = next.devices.find(device => device.deviceId === existing.deviceId);
    revoked.status = "revoked";
    revoked.revocationReason = reason;
    revoked.revocationAuthorization = authorizationSource;
    revoked.limitation = "cooperative/server access stops; copied or offline key material cannot be recalled";
    return next;
}

export function assertDeviceCanUnwrap(state, { deviceId, client }) {
    const device = requireActiveDevice(state, deviceId);
    validateClient(client);
    requireThat(client.revision === device.clientRevision, "client revision is not enrolled for this device");
    return {
        allowed: true,
        wrapHandle: device.wrapHandle,
        evidenceKind: "synthetic-contract",
    };
}

export function evaluateMigration(input = {}) {
    const blockers = [];
    requireThat(
        Number.isSafeInteger(input.sourceRecordCount) && input.sourceRecordCount >= 0,
        "source record count must be a non-negative integer",
    );
    requireThat(
        Number.isSafeInteger(input.encryptedRecordCount) && input.encryptedRecordCount >= 0,
        "encrypted record count must be a non-negative integer",
    );

    if (input.encryptedRecordCount !== input.sourceRecordCount) {
        blockers.push("every retained source record must have an owner-client encrypted counterpart");
    }
    if (!Array.isArray(input.plaintextCopies)
        || input.plaintextCopies.some(copy => copy?.dispositionApproved !== true || !copy?.owner)) {
        blockers.push("every plaintext/database/backup/provider copy needs an approved disposition and owner");
    }
    if (input.sourceRecordCount > 0
        && Array.isArray(input.plaintextCopies)
        && input.plaintextCopies.length === 0) {
        blockers.push("a non-empty migration requires a plaintext copy inventory");
    }
    if (input.noPlaintextFallback !== true) {
        blockers.push("cutover must fail closed instead of falling back to plaintext");
    }
    if (input.rollbackTested !== true) {
        blockers.push("exact-revision rollback must preserve state and be tested");
    }
    if (input.ownerKeyRestoreTested !== true) {
        blockers.push("owner-key content restore must be tested separately from identity/operator restore");
    }
    if (input.identityRecoveryCannotDecrypt !== true) {
        blockers.push("identity recovery must be proven unable to decrypt content");
    }

    return {
        status: blockers.length === 0 ? "migration-contract-ready" : "blocked",
        eligibleForActivation: false,
        blockers,
    };
}

export function mobileThreatMatrix() {
    return clone([
        {
            id: "stolen-device",
            threat: "A stolen or shared unlocked device exposes a content session or local cache.",
            requiredControl: "device/session lock, keystore binding, recent authorization, cooperative revocation",
            residual: "An unlocked or compromised owner device and coercion remain outside storage-encryption protection.",
            localEvidence: "lifecycle fail-closed contract",
            externalEvidence: "hardware, OS, and real-device evidence blocked",
        },
        {
            id: "identity-recovery-confusion",
            threat: "Identity passkey recovery is treated as authority to recover content keys.",
            requiredControl: "separate owner Emergency Recovery Kit and factor; identity recovery never unwraps content",
            residual: "Total loss of usable devices plus the kit remains unrecoverable.",
            localEvidence: "deterministic negative contract",
            externalEvidence: "review of production ceremony blocked",
        },
        {
            id: "prf-downgrade",
            threat: "Unsupported prf is silently replaced by a weaker secret or server-held key.",
            requiredControl: "closed admission or an independently reviewed explicit recovery path",
            residual: "Supported browser/authenticator/device matrix is unknown.",
            localEvidence: "unsupported capability fails closed",
            externalEvidence: "WebAuthn prf platform matrix blocked",
        },
        {
            id: "tampered-client",
            threat: "A forged, altered, downgraded, or unverifiable client receives wrapping material.",
            requiredControl: "independent trust root and verification before key unwrap",
            residual: "Signing-chain and hostile verified code risks remain.",
            localEvidence: "tamper, downgrade, and trust negatives",
            externalEvidence: "signed release and independent root evidence blocked",
        },
        {
            id: "recovery-kit-theft-or-loss",
            threat: "The kit is stolen, copied, lost, or used without the owner factor.",
            requiredControl: "owner custody, separate high-entropy factor, integrity versioning, no operator escrow",
            residual: "Custody, coercion, backup, and usability evidence remain human-gated.",
            localEvidence: "version/factor negative contract",
            externalEvidence: "usability and independent security review blocked",
        },
        {
            id: "offline-revoked-device",
            threat: "A revoked client retained key copies while offline or compromised.",
            requiredControl: "deny future server access; cooperatively erase local keys; disclose non-recall limits",
            residual: "Revocation cannot recall copied plaintext, ciphertext, or keys.",
            localEvidence: "revoked-device and cooperative limitation assertions",
            externalEvidence: "real offline/revocation behavior blocked",
        },
        {
            id: "plaintext-migration-fallback",
            threat: "Migration leaves old copies or silently falls back to server-side plaintext.",
            requiredControl: "record-by-record encryption, approved copy disposition, strict no-fallback cutover, rollback",
            residual: "Legacy retention and provider copies are outside the current product implementation.",
            localEvidence: "migration admission negatives",
            externalEvidence: "exact-content migration and privacy review blocked",
        },
        {
            id: "rotation-replay-or-rollback",
            threat: "A stale wrapper, downgrade, replay, or rollback restores an old key epoch.",
            requiredControl: "authenticated epoch binding, stale-wrap rejection, exact-release rollback proof",
            residual: "A compromised device may retain usable historical material.",
            localEvidence: "epoch transition and stale-device negatives",
            externalEvidence: "keystore and signed rollback evidence blocked",
        },
    ]);
}

export function createLocalMobileEvidence(revision) {
    const state = createSyntheticCustody({ revision });
    const client = {
        evidenceKind: "synthetic-contract",
        revision,
        trustedRelease: true,
        tampered: false,
        downgraded: false,
        keystoreContract: "opaque-device-bound",
    };
    const prf = {
        supported: true,
        domainSeparation: "andreja/m12/content-kek/wrapper/v1",
        rawOutputPersisted: false,
        evidenceKind: "synthetic-contract",
    };
    const recovered = recoverDevice(state, {
        deviceId: "synthetic-owner-a",
        client,
        prf,
        ownerKit: {
            version: 1,
            integrityVerified: true,
            recoveryFactorVerified: true,
        },
    });
    const enrolled = enrollDevice(recovered, {
        deviceId: "synthetic-owner-b",
        client,
        prf,
        authorization: {
            kind: "owner-active-device",
            sourceDeviceId: "synthetic-owner-a",
            client,
        },
    });
    const rotated = rotateDeviceKeys(enrolled, {
        deviceId: "synthetic-owner-a",
        client,
    });
    const revoked = revokeDevice(rotated, {
        deviceId: "synthetic-owner-a",
        reason: "synthetic-lost-device",
        authorization: {
            kind: "owner-active-device",
            sourceDeviceId: "synthetic-owner-b",
            client,
        },
    });

    requireThat(
        requiredThreats.every(id => mobileThreatMatrix().some(threat => threat.id === id)),
        "mobile threat matrix is incomplete",
    );

    return {
        issue: mobileEvidenceIssue,
        humanGate: mobileHumanGateIssue,
        adr0012: contentEncryptionAdr.status,
        revision,
        status: "local-synthetic-contract",
        candidateArchitectures: clone(mobileArchitectureCandidates),
        decision: evaluateArchitectureDecision(),
        lifecycle: revoked,
        threatMatrix: mobileThreatMatrix(),
        benchmarkProtocolMetrics: [...requiredBenchmarkMetrics],
        benchmark: summarizeBenchmarkSamples([{
            architecture: "maui-blazor-hybrid",
            platform: "ios",
            synthetic: true,
            metrics: Object.fromEntries(requiredBenchmarkMetrics.map(name => [name, [0, 1, 2]])),
        }, {
            architecture: "maui-blazor-hybrid",
            platform: "android",
            synthetic: true,
            metrics: Object.fromEntries(requiredBenchmarkMetrics.map(name => [name, [0, 1, 2]])),
        }, {
            architecture: "native-ios-android",
            platform: "ios",
            synthetic: true,
            metrics: Object.fromEntries(requiredBenchmarkMetrics.map(name => [name, [0, 1, 2]])),
        }, {
            architecture: "native-ios-android",
            platform: "android",
            synthetic: true,
            metrics: Object.fromEntries(requiredBenchmarkMetrics.map(name => [name, [0, 1, 2]])),
        }]),
        migration: evaluateMigration({
            sourceRecordCount: 2,
            encryptedRecordCount: 2,
            plaintextCopies: [{
                owner: "synthetic-owner",
                dispositionApproved: true,
            }],
            noPlaintextFallback: true,
            rollbackTested: true,
            ownerKeyRestoreTested: true,
            identityRecoveryCannotDecrypt: true,
        }),
    };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const revision = process.argv[2];
    requireThat(exactRevision(revision), "usage: node scripts/evidence/mobile-keystore-evidence.mjs <40-character-sha>");
    process.stdout.write(`${JSON.stringify(createLocalMobileEvidence(revision), null, 2)}\n`);
}
