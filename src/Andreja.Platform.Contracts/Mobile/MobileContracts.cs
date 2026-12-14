namespace Andreja.Platform.Contracts.Mobile;

public enum MobileSyncDisposition
{
    Current,
    PullCiphertext,
    PushCiphertext,
    Conflict,
    RejectReplay,
    RejectCorruptObject,
}

public sealed record EncryptedSyncObject(
    string ObjectReference,
    ReadOnlyMemory<byte> Ciphertext,
    string CiphertextSha256);

public sealed record EncryptedSyncMutation(
    Guid OperationId,
    long BaseRevision,
    long ResultingRevision,
    EncryptedSyncObject EncryptedPayload);

public sealed record AppliedSyncOperation(
    Guid OperationId,
    string ObjectReference,
    long BaseRevision,
    long ResultingRevision,
    string CiphertextSha256);

public sealed record MobileSyncState(
    long LocalRevision,
    long ServerRevision,
    EncryptedSyncMutation? PendingLocalMutation,
    IReadOnlyList<AppliedSyncOperation> AppliedOperations);

public sealed record MobileSyncDecision(
    MobileSyncDisposition Disposition,
    string ReasonCode);

public enum MobileRecoveryDisposition
{
    AvailableWithOwnerKey,
    OwnerRecoveryRequired,
    NoCiphertextToRestore,
    PermanentlyUnrecoverable,
    BlockedByUnverifiedClient,
}

public sealed record MobileRestoreEvidence(
    bool IndependentlyVerifiedClient,
    bool CiphertextAvailable,
    bool OwnerDeviceKeyAvailable,
    bool EmergencyRecoveryKitAvailable,
    bool SeparateRecoveryFactorAvailable,
    bool OperatorBackupRestored,
    bool IdentityRecoveryComplete,
    bool RecoveryMaterialConfirmedLost);

public sealed record MobileRecoveryDecision(
    MobileRecoveryDisposition Disposition,
    string ReasonCode,
    bool MayExposeDecryptedContent);

public enum MobileNotificationKind
{
    UpdateAvailable,
    SyncReviewRequired,
    RecoveryRequired,
    SecurityReviewRequired,
}

public sealed record MobileNotificationContent(
    string Title,
    string Body,
    string AccessibilityText,
    MobileNotificationKind Kind,
    Guid OpaqueSubjectToken);

public enum MobileUserFailureKind
{
    SyncConflict,
    RestoreRequired,
    PermanentKeyLoss,
    ReleaseUntrusted,
    ShareRejected,
}

public sealed record MobileUserFacingFailure(
    string StableCode,
    string Title,
    string Message,
    string PrimaryActionLabel);
