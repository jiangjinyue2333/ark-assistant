using ArkAssistant.Infrastructure;

namespace ArkAssistant.Features;

internal enum PageId { Account, Keys, Models, Catalog, Endpoints, TextModels, AudioModels, ImageModels, VideoModels, Fees, Balance, FreeQuota, Bills, Settings }

internal sealed record CloudKeyIdentity(string Id, string Sid, string Project);
internal sealed record SpeechKeyIdentity(string Id, string Project);

internal sealed record ContentRecord(string Id, string Name, string State, string Details,
    PageId? Child = null, string? SecretId = null, string? Profile = null, string? ModelVersion = null, CloudKeyIdentity? CloudKey = null,
    string? EndpointProject = null, string? ServiceProject = null, SpeechKeyIdentity? SpeechKey = null)
{
    public string Caption => string.IsNullOrEmpty(State) ? Name : $"{Name}，{State}";
}

internal sealed record PageResult(IReadOnlyList<ContentRecord> Items, string Scope,
    bool HasMore = false, int NextOffset = 0, string Notice = "");

internal interface IContentSource
{
    Task<SafeModeChange> PrepareSafeModeAsync(string scope, CancellationToken token);
    Task<SafeModeState> ChangeSafeModeAsync(SafeModeChange operation, CancellationToken token);
    Task<RechargeOperation> PrepareRechargeAsync(RechargeDraft draft, string scope, CancellationToken token);
    Task<RechargeOperation> PrepareExistingRechargeAsync(string payNo, string channel, string scope, CancellationToken token);
    Task<RechargeCode> CreateRechargeAsync(RechargeOperation operation, CancellationToken token);
    Task<RechargeState> QueryRechargeAsync(RechargeOperation operation, CancellationToken token);
    Task<AppSettings> AuthorizeKeysAsync(string scope, CancellationToken token, IProgress<string>? deviceCode = null);
    Task LogoutKeysAsync(CancellationToken token);
    Task<KeyCreation> PrepareCreateKeyAsync(KeyDraft draft, string scope, CancellationToken token);
    Task<ContentRecord> CreateKeyAsync(KeyCreation operation, CancellationToken token);
    Task<SpeechKeyCreation> PrepareCreateSpeechKeyAsync(SpeechKeyDraft draft, string scope, CancellationToken token);
    Task<string> CreateSpeechKeyAsync(SpeechKeyCreation operation, CancellationToken token);
    Task<SpeechKeyChange> PrepareSpeechKeyChangeAsync(ContentRecord row, string scope, CancellationToken token);
    Task EditSpeechKeyAsync(SpeechKeyChange operation, SpeechKeyEditDraft draft, CancellationToken token);
    Task DeleteSpeechKeyAsync(SpeechKeyChange operation, CancellationToken token);
    Task<KeyDeletion> PrepareDeleteKeyAsync(ContentRecord row, string scope, CancellationToken token);
    Task DeleteKeyAsync(KeyDeletion operation, CancellationToken token);
    Task<KeyEdit> PrepareEditKeyAsync(ContentRecord row, string scope, CancellationToken token);
    Task EditKeyAsync(KeyEdit operation, KeyDraft draft, CancellationToken token);
    Task<PageResult> LoadAsync(PageId page, int offset, CancellationToken cancellationToken);
    Task<string> ReadCloudKeyAsync(CloudKeyIdentity key, string expectedScope, CancellationToken token);
    Task<string> ReadSpeechKeyAsync(SpeechKeyIdentity key, string expectedScope, CancellationToken token);
    Task<ContentRecord> GetModelAsync(ContentRecord model, string expectedScope, CancellationToken cancellationToken);
    Task<ModelActivation> PrepareActivationAsync(ContentRecord model, string expectedScope, CancellationToken cancellationToken);
    Task<ContentRecord> ActivateAsync(ModelActivation activation, CancellationToken cancellationToken);
    Task<EndpointDeployment> PrepareDeploymentAsync(ContentRecord model, string name, string project, string expectedScope, CancellationToken cancellationToken);
    Task<ContentRecord> DeployAsync(EndpointDeployment deployment, CancellationToken cancellationToken);
    Task<AudioGeneration> PrepareAudioAsync(ContentRecord model, string prompt, string outputDirectory, string expectedScope, CancellationToken token);
    Task<string> GenerateAudioAsync(AudioGeneration operation, CancellationToken token);
}

internal sealed class PageState
{
    public IReadOnlyList<ContentRecord> Items { get; set; } = [];
    public string? SelectedId { get; set; }
    public int SelectedIndex { get; set; }
    public string? TopId { get; set; }
    public DateTimeOffset? RefreshedAt { get; set; }
    public bool HasMore { get; set; }
    public int NextOffset { get; set; }
    public string Notice { get; set; } = "尚未刷新";
}

internal sealed class UserFacingException(string message, bool requiresKeyAuthorization = false) : Exception(message)
{
    public bool RequiresKeyAuthorization { get; } = requiresKeyAuthorization;
}
