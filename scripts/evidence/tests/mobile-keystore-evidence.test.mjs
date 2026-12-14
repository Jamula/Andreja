import assert from "node:assert/strict";
import test from "node:test";

import {
    assertDeviceCanUnwrap,
    createLocalMobileEvidence,
    createSyntheticCustody,
    enrollDevice,
    evaluateArchitectureDecision,
    evaluateMigration,
    mobileArchitectureCandidates,
    mobileHumanGateIssue,
    mobileThreatMatrix,
    recoverDevice,
    revokeDevice,
    rotateDeviceKeys,
    summarizeBenchmarkSamples,
} from "../mobile-keystore-evidence.mjs";

const revision = "0123456789abcdef0123456789abcdef01234567";
const prf = Object.freeze({
    supported: true,
    domainSeparation: "andreja/m12/content-kek/wrapper/v1",
    rawOutputPersisted: false,
    evidenceKind: "synthetic-contract",
});
const client = Object.freeze({
    evidenceKind: "synthetic-contract",
    revision,
    trustedRelease: true,
    tampered: false,
    downgraded: false,
    keystoreContract: "opaque-device-bound",
});

function recoveredState(deviceId = "owner-a") {
    return recoverDevice(createSyntheticCustody({ revision }), {
        deviceId,
        client,
        prf,
        ownerKit: {
            version: 1,
            integrityVerified: true,
            recoveryFactorVerified: true,
        },
    });
}

function benchmarkSample(architecture, platform, synthetic = true, metrics = [0, 1, 2, 3]) {
    const sample = {
        architecture,
        platform,
        synthetic,
        metrics: {
            coldStartMs: metrics,
            interactiveReadyMs: metrics,
            enrollmentMs: metrics,
            recoveryMs: metrics,
            rotationMs: metrics,
            revocationMs: metrics,
            peakWorkingSetMb: metrics,
        },
    };
    if (!synthetic) {
        sample.deviceModel = `recorded-${platform}-device`;
        sample.osVersion = `recorded-${platform}-os`;
        sample.revision = revision;
        sample.releaseDigest = `sha256:${"a".repeat(64)}`;
    }
    return sample;
}

function completeDecisionInput() {
    const dimensions = [
        "performance",
        "accessibility",
        "maintainability",
        "hardwareKeystore",
        "prfCapability",
        "securityReview",
        "releaseTrust",
        "migration",
    ];
    return {
        selectedArchitecture: "maui-blazor-hybrid",
        evidence: Object.fromEntries(dimensions.map(dimension => [dimension, {
            status: "complete",
            synthetic: false,
            eligible: true,
            architecture: "maui-blazor-hybrid",
            platforms: ["ios", "android"],
            environment: `exact-${dimension}-environment`,
            revision,
            artifact: `artifact-${dimension}`,
        }])),
        humanDecision: {
            authorityIssue: mobileHumanGateIssue,
            disposition: "proceed",
            selectedArchitecture: "maui-blazor-hybrid",
            candidateRevision: revision,
            deviceScope: ["ios", "android"],
        },
    };
}

test("architecture comparison preserves both M12 candidates without selecting a winner", () => {
    assert.deepEqual(
        mobileArchitectureCandidates.map(candidate => candidate.id),
        ["maui-blazor-hybrid", "native-ios-android"],
    );
    assert.ok(mobileArchitectureCandidates.every(candidate => candidate.selection === null));
    assert.equal(mobileHumanGateIssue, 281);
});

test("architecture decision fails closed without exact evidence and the #281 record", () => {
    const result = evaluateArchitectureDecision({
        selectedArchitecture: "native-ios-android",
    });
    assert.equal(result.eligibleForDecision, false);
    assert.equal(result.selectedArchitecture, null);
    assert.ok(result.blockers.some(blocker => blocker.includes("performance")));
    assert.ok(result.blockers.some(blocker => blocker.includes("#281")));
});

test("architecture decision admits only a complete same-revision scoped human decision", () => {
    const result = evaluateArchitectureDecision(completeDecisionInput());
    assert.deepEqual(result, {
        selectedArchitecture: "maui-blazor-hybrid",
        eligibleForDecision: true,
        blockers: [],
    });
});

test("architecture decision rejects evidence from a different candidate revision", () => {
    const input = completeDecisionInput();
    input.humanDecision.candidateRevision = "f".repeat(40);
    const result = evaluateArchitectureDecision(input);
    assert.equal(result.eligibleForDecision, false);
    assert.ok(result.blockers.includes("evidence revisions do not match the human-decision revision"));
});

test("architecture decision requires the exact iOS and Android device scope", () => {
    const input = completeDecisionInput();
    input.humanDecision.deviceScope = ["ios"];
    const result = evaluateArchitectureDecision(input);
    assert.equal(result.eligibleForDecision, false);
    assert.ok(result.blockers.some(blocker => blocker.includes("#281")));
});

test("architecture decision rejects synthetic, ineligible, or wrong-architecture evidence", () => {
    for (const change of [
        { synthetic: true },
        { eligible: false },
        { architecture: "native-ios-android" },
        { platforms: ["ios"] },
    ]) {
        const input = completeDecisionInput();
        input.evidence.performance = {
            ...input.evidence.performance,
            ...change,
        };
        const result = evaluateArchitectureDecision(input);
        assert.equal(result.eligibleForDecision, false);
        assert.ok(result.blockers.includes("missing exact-revision performance evidence"));
    }
});

test("synthetic paired benchmark smoke is summarized but cannot support an architecture claim", () => {
    const result = summarizeBenchmarkSamples([
        benchmarkSample("maui-blazor-hybrid", "ios"),
        benchmarkSample("maui-blazor-hybrid", "android"),
        benchmarkSample("native-ios-android", "ios"),
        benchmarkSample("native-ios-android", "android"),
    ]);
    assert.equal(result.eligibleForArchitectureComparison, false);
    assert.equal(result.claimBoundary, "synthetic, incomplete, or incompatible benchmark validator only");
    assert.deepEqual(result.missing, []);
    assert.equal(result.summaries["maui-blazor-hybrid/ios"].metrics.coldStartMs.median, 1.5);
    assert.equal(result.summaries["maui-blazor-hybrid/ios"].metrics.coldStartMs.p95, 3);
});

test("benchmark matrix reports missing architecture-platform pairs and rejects unbound device claims", () => {
    const incomplete = summarizeBenchmarkSamples([
        benchmarkSample("maui-blazor-hybrid", "ios", false),
    ]);
    assert.equal(incomplete.eligibleForArchitectureComparison, false);
    assert.equal(incomplete.missing.length, 3);

    const invalid = benchmarkSample("maui-blazor-hybrid", "ios", false);
    delete invalid.deviceModel;
    assert.throws(
        () => summarizeBenchmarkSamples([invalid]),
        /full sha256 release digest/u,
    );

    const missingMetric = benchmarkSample("maui-blazor-hybrid", "ios");
    delete missingMetric.metrics.recoveryMs;
    assert.throws(
        () => summarizeBenchmarkSamples([missingMetric]),
        /missing benchmark metric recoveryMs/u,
    );
});

test("complete real benchmark evidence is eligible only with shared compatible provenance", () => {
    const samples = [
        benchmarkSample("maui-blazor-hybrid", "ios", false),
        benchmarkSample("maui-blazor-hybrid", "android", false),
        benchmarkSample("native-ios-android", "ios", false),
        benchmarkSample("native-ios-android", "android", false),
    ];
    assert.equal(summarizeBenchmarkSamples(samples).eligibleForArchitectureComparison, true);

    const mismatchedDevice = structuredClone(samples);
    mismatchedDevice[2].deviceModel = "different-ios-device";
    const result = summarizeBenchmarkSamples(mismatchedDevice);
    assert.equal(result.eligibleForArchitectureComparison, false);
    assert.ok(result.blockers.includes("ios device and OS provenance must match across architectures"));

    const mismatchedRevision = structuredClone(samples);
    mismatchedRevision[1].revision = "f".repeat(40);
    assert.ok(
        summarizeBenchmarkSamples(mismatchedRevision).blockers.includes(
            "all benchmark groups must use one candidate revision",
        ),
    );
});

test("benchmark evidence rejects invalid digests and mixed records within a group", () => {
    const invalidDigest = benchmarkSample("maui-blazor-hybrid", "ios", false);
    invalidDigest.releaseDigest = "pending";
    assert.throws(
        () => summarizeBenchmarkSamples([invalidDigest]),
        /full sha256 release digest/u,
    );

    const first = benchmarkSample("maui-blazor-hybrid", "ios", false);
    const mixed = benchmarkSample("maui-blazor-hybrid", "ios", false);
    mixed.revision = "f".repeat(40);
    assert.throws(
        () => summarizeBenchmarkSamples([first, mixed]),
        /different benchmark provenance/u,
    );
});

test("owner recovery kit enrolls an opaque device handle without retaining key or prf bytes", () => {
    const state = recoveredState();
    assert.equal(state.devices[0].authorizationSource, "owner-emergency-recovery-kit:v1");
    assert.equal(state.devices[0].evidenceKind, "synthetic-contract");
    assert.match(state.devices[0].wrapHandle, /^opaque-wrap:/u);

    const serialized = JSON.stringify(state);
    assert.doesNotMatch(serialized, /RAW-PRF-SENTINEL/u);
    assert.doesNotMatch(serialized, /rawPrfOutput/u);
    assert.doesNotMatch(serialized, /rootKeyBytes/u);
});

test("unsupported prf and persisted raw prf output fail closed", () => {
    assert.throws(
        () => recoverDevice(createSyntheticCustody({ revision }), {
            deviceId: "unsupported",
            client,
            prf: {
                ...prf,
                supported: false,
            },
            ownerKit: {
                version: 1,
                integrityVerified: true,
                recoveryFactorVerified: true,
            },
        }),
        /no silent fallback/u,
    );

    assert.throws(
        () => recoverDevice(createSyntheticCustody({ revision }), {
            deviceId: "raw-output",
            client,
            prf: {
                ...prf,
                rawOutputPersisted: true,
            },
            ownerKit: {
                version: 1,
                integrityVerified: true,
                recoveryFactorVerified: true,
            },
        }),
        /raw prf persistence evidence must be explicitly false/u,
    );

    assert.throws(
        () => recoverDevice(createSyntheticCustody({ revision }), {
            deviceId: "raw-output-value",
            client,
            prf: {
                ...prf,
                rawOutput: "RAW-PRF-SENTINEL",
            },
            ownerKit: {
                version: 1,
                integrityVerified: true,
                recoveryFactorVerified: true,
            },
        }),
        /raw prf output must not enter client state/u,
    );

    assert.throws(
        () => recoverDevice(createSyntheticCustody({ revision }), {
            deviceId: "wrong-domain",
            client,
            prf: {
                ...prf,
                domainSeparation: "identity-passkey",
            },
            ownerKit: {
                version: 1,
                integrityVerified: true,
                recoveryFactorVerified: true,
            },
        }),
        /domain-separated for content-key wrapping/u,
    );
});

test("identity recovery cannot authorize content-key recovery", () => {
    assert.throws(
        () => recoverDevice(createSyntheticCustody({ revision }), {
            deviceId: "identity-only",
            client,
            prf,
            identityRecovery: {
                verified: true,
            },
            ownerKit: {
                version: 1,
                integrityVerified: true,
                recoveryFactorVerified: true,
            },
        }),
        /identity recovery cannot be submitted as content recovery authority/u,
    );
});

test("owner recovery requires the versioned kit and separate recovery factor", () => {
    for (const ownerKit of [
        {
            version: 2,
            integrityVerified: true,
            recoveryFactorVerified: true,
        },
        {
            version: 1,
            integrityVerified: false,
            recoveryFactorVerified: true,
        },
        {
            version: 1,
            integrityVerified: true,
            recoveryFactorVerified: false,
        },
    ]) {
        assert.throws(
            () => recoverDevice(createSyntheticCustody({ revision }), {
                deviceId: "kit-negative",
                client,
                prf,
                ownerKit,
            }),
            /Emergency Recovery Kit|recovery factor/u,
        );
    }
});

test("active owner device enrollment requires an active source and trusted release", () => {
    const state = recoveredState();
    const enrolled = enrollDevice(state, {
        deviceId: "owner-b",
        client,
        prf,
        authorization: {
            kind: "owner-active-device",
            sourceDeviceId: "owner-a",
            client,
        },
    });
    assert.equal(enrolled.devices[1].authorizationSource, "owner-active-device:owner-a");

    assert.throws(
        () => enrollDevice(state, {
            deviceId: "owner-c",
            client,
            prf,
            authorization: {
                kind: "owner-active-device",
                sourceDeviceId: "missing",
                client,
            },
        }),
        /unknown device/u,
    );
});

test("tampered and downgraded clients fail before key unwrap", () => {
    const state = recoveredState();
    for (const changes of [{ tampered: true }, { downgraded: true }, { trustedRelease: false }]) {
        assert.throws(
            () => assertDeviceCanUnwrap(state, {
                deviceId: "owner-a",
                client: {
                    ...client,
                    ...changes,
                },
            }),
            /tamper evidence|downgrade evidence|untrusted client/u,
        );
    }

    assert.throws(
        () => assertDeviceCanUnwrap(state, {
            deviceId: "owner-a",
            client: {
                ...client,
                hardwareBackedEvidence: true,
            },
        }),
        /cannot assert hardware-backed behavior/u,
    );
});

test("missing trust flags and raw PRF client state fail closed on unwrap and recovery", () => {
    const state = recoveredState();
    for (const field of ["tampered", "downgraded"]) {
        const incompleteClient = {
            ...client,
        };
        delete incompleteClient[field];
        assert.throws(
            () => assertDeviceCanUnwrap(state, {
                deviceId: "owner-a",
                client: incompleteClient,
            }),
            /must be explicitly false/u,
        );
    }

    const incompletePrf = {
        ...prf,
    };
    delete incompletePrf.rawOutputPersisted;
    assert.throws(
        () => recoverDevice(createSyntheticCustody({ revision }), {
            deviceId: "missing-prf-check",
            client,
            prf: incompletePrf,
            ownerKit: {
                version: 1,
                integrityVerified: true,
                recoveryFactorVerified: true,
            },
        }),
        /must be explicitly false/u,
    );

    assert.throws(
        () => assertDeviceCanUnwrap(state, {
            deviceId: "owner-a",
            client: {
                ...client,
                rawPrfOutput: "RAW-PRF-SENTINEL",
            },
        }),
        /raw prf output must not enter client state/u,
    );
});

test("rotation advances every active wrapping epoch and rejects stale devices", () => {
    const ownerA = recoveredState();
    const withOwnerB = enrollDevice(ownerA, {
        deviceId: "owner-b",
        client,
        prf,
        authorization: {
            kind: "owner-active-device",
            sourceDeviceId: "owner-a",
            client,
        },
    });
    const rotated = rotateDeviceKeys(withOwnerB, {
        deviceId: "owner-a",
        client,
    });

    assert.equal(rotated.epoch, 1);
    assert.deepEqual(
        rotated.devices.map(device => device.wrapEpoch),
        [1, 1],
    );
    assert.notEqual(rotated.devices[0].wrapHandle, withOwnerB.devices[0].wrapHandle);
    const stale = structuredClone(rotated);
    stale.devices[0].wrapEpoch = 0;
    assert.throws(
        () => assertDeviceCanUnwrap(stale, {
            deviceId: "owner-a",
            client,
        }),
        /stale wrapping epoch/u,
    );

    const replayed = structuredClone(rotated);
    replayed.devices[0].wrapHandle = `opaque-wrap:0:${replayed.devices[0].deviceId}`;
    assert.throws(
        () => assertDeviceCanUnwrap(replayed, {
            deviceId: "owner-a",
            client,
        }),
        /stale wrapping handle/u,
    );
});

test("revocation denies future unwrap and records the non-recall limitation", () => {
    const revoked = revokeDevice(recoveredState(), {
        deviceId: "owner-a",
        reason: "lost-device",
        authorization: {
            kind: "owner-emergency-recovery-kit",
            client,
            ownerKit: {
                version: 1,
                integrityVerified: true,
                recoveryFactorVerified: true,
            },
        },
    });
    assert.equal(revoked.devices[0].status, "revoked");
    assert.match(revoked.devices[0].limitation, /cannot be recalled/u);
    assert.equal(
        revoked.devices[0].revocationAuthorization,
        "owner-emergency-recovery-kit:v1",
    );
    assert.throws(
        () => assertDeviceCanUnwrap(revoked, {
            deviceId: "owner-a",
            client,
        }),
        /is not active/u,
    );
});

test("revocation requires owner authority and can revoke a stale active target", () => {
    const state = recoveredState();
    assert.throws(
        () => revokeDevice(state, {
            deviceId: "owner-a",
            reason: "unauthorized",
        }),
        /owner-device or owner-recovery-kit authorization is required/u,
    );

    const withOwnerB = enrollDevice(state, {
        deviceId: "owner-b",
        client,
        prf,
        authorization: {
            kind: "owner-active-device",
            sourceDeviceId: "owner-a",
            client,
        },
    });
    const rotated = rotateDeviceKeys(withOwnerB, {
        deviceId: "owner-a",
        client,
    });
    const staleTarget = structuredClone(rotated);
    staleTarget.devices[0].wrapEpoch = 0;
    const revoked = revokeDevice(staleTarget, {
        deviceId: "owner-a",
        reason: "lost-stale-device",
        authorization: {
            kind: "owner-active-device",
            sourceDeviceId: "owner-b",
            client,
        },
    });
    assert.equal(revoked.devices[0].status, "revoked");
});

test("migration contract requires complete encryption, copy disposition, rollback, and no fallback", () => {
    const ready = evaluateMigration({
        sourceRecordCount: 3,
        encryptedRecordCount: 3,
        plaintextCopies: [{
            owner: "privacy-review",
            dispositionApproved: true,
        }],
        noPlaintextFallback: true,
        rollbackTested: true,
        ownerKeyRestoreTested: true,
        identityRecoveryCannotDecrypt: true,
    });
    assert.equal(ready.status, "migration-contract-ready");
    assert.equal(ready.eligibleForActivation, false);

    const blocked = evaluateMigration({
        sourceRecordCount: 3,
        encryptedRecordCount: 2,
        plaintextCopies: [{
            owner: "unknown",
            dispositionApproved: false,
        }],
        noPlaintextFallback: false,
        rollbackTested: false,
        ownerKeyRestoreTested: false,
        identityRecoveryCannotDecrypt: false,
    });
    assert.equal(blocked.status, "blocked");
    assert.equal(blocked.blockers.length, 6);

    const missingInventory = evaluateMigration({
        sourceRecordCount: 1,
        encryptedRecordCount: 1,
        plaintextCopies: [],
        noPlaintextFallback: true,
        rollbackTested: true,
        ownerKeyRestoreTested: true,
        identityRecoveryCannotDecrypt: true,
    });
    assert.equal(missingInventory.status, "blocked");
    assert.ok(
        missingInventory.blockers.includes("a non-empty migration requires a plaintext copy inventory"),
    );
});

test("threat matrix covers platform, custody, tamper, migration, and revocation risks", () => {
    const matrix = mobileThreatMatrix();
    const required = [
        "stolen-device",
        "identity-recovery-confusion",
        "prf-downgrade",
        "tampered-client",
        "recovery-kit-theft-or-loss",
        "offline-revoked-device",
        "plaintext-migration-fallback",
        "rotation-replay-or-rollback",
    ];
    assert.deepEqual(matrix.map(threat => threat.id), required);
    assert.ok(matrix.every(threat => threat.externalEvidence.toLowerCase().includes("blocked")));
    assert.ok(matrix.every(threat => typeof threat.residual === "string" && threat.residual.length > 0));
});

test("local evidence remains synthetic and exposes exact human and hardware blockers", () => {
    const evidence = createLocalMobileEvidence(revision);
    assert.equal(evidence.status, "local-synthetic-contract");
    assert.equal(evidence.eligibleForDecision, undefined);
    assert.equal(evidence.decision.eligibleForDecision, false);
    assert.equal(evidence.lifecycle.status, undefined);
    assert.equal(evidence.lifecycle.devices.at(-1).status, "active");
    assert.equal(evidence.lifecycle.devices.at(0).status, "revoked");
    assert.equal(evidence.benchmark.eligibleForArchitectureComparison, false);
    assert.equal(evidence.migration.eligibleForActivation, false);
});
