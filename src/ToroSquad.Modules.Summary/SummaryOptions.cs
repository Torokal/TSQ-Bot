using System.Globalization;

using ToroSquad.Ai;
using ToroSquad.Modules.Summary.Application;

namespace ToroSquad.Modules.Summary;

/// <summary>How one /ozetle produces its summary. Chosen once per run; a run never uses both.</summary>
public enum SummaryGenerationMode
{
    /// <summary>The original path: a "Name: text" transcript and the model's Markdown, lightly cleaned up.</summary>
    Legacy = 0,

    /// <summary>
    /// Records with references and reply links, one JSON answer whose texts carry quotes from their sources, checked and
    /// rendered by the application. A refused answer is not published — and never replaced by a legacy request.
    /// </summary>
    Grounded = 1,
}

/// <summary>Why a run uses the mode it uses (for logs and /bot status).</summary>
public enum SummaryModeSource
{
    /// <summary>The configured global mode is Legacy and the channel is not a canary: the legacy request.</summary>
    Legacy = 0,

    /// <summary><see cref="SummaryOptions.GenerationMode"/> is Grounded: every channel.</summary>
    Global = 1,

    /// <summary>The global mode is Legacy, but this exact channel or thread is listed as a grounded canary.</summary>
    Canary = 2,
}

/// <summary>The mode of one run and where it came from. Decided once, at the start of the run.</summary>
public readonly record struct SummaryModeDecision(SummaryGenerationMode Mode, SummaryModeSource Source);

/// <summary>
/// Section "Summary". Nothing here is a secret: the API key comes only from <see cref="ApiKeyVariable"/> (environment
/// variable, or user-secrets in development). Defaults are the production values; every value is validated at startup —
/// except the provider target settings (<see cref="BaseUrl"/> and the model ids), which never stop the bot: an unsupported
/// value closes only the AI path of /ozetle (<see cref="ProviderCheck"/>).
/// </summary>
public sealed class SummaryOptions
{
    public const string Section = "Summary";

    /// <summary>
    /// Legacy (default) or Grounded. Read once at the start of each /ozetle; changing it (a configuration change and restart)
    /// affects only later commands. Rollback: <c>Summary:GenerationMode=Legacy</c>.
    /// </summary>
    public SummaryGenerationMode GenerationMode { get; set; } = SummaryGenerationMode.Legacy;

    /// <summary>
    /// <c>max_tokens</c> of the grounded request only: its JSON carries references and quotes next to the visible text, so
    /// it needs more room than <see cref="MaxOutputTokens"/> (which the legacy request keeps). Never raised automatically.
    /// </summary>
    public int GroundedMaxOutputTokens { get; set; } = 2000;

    /// <summary>
    /// Compatibility only: the generator's former model setting. Unset or <c>deepseek-flash</c> is the official model; a known
    /// former TSQ default (<c>glm-5.3-flash</c>, <c>deepseek-v4.1-flash</c>) is mapped to it with a warning; anything else closes
    /// /ozetle's AI path (never sent).
    /// </summary>
    public string? GroundedGeneratorModel { get; set; }

    /// <summary>Compatibility only, like <see cref="GroundedGeneratorModel"/>: the reviewer's former model setting.</summary>
    public string? GroundedReviewerModel { get; set; }

    /// <summary>
    /// The whole grounded generator request (connect + answer). Longer than <see cref="RequestTimeoutSeconds"/>: it writes a
    /// sourced JSON draft. One request, never a retry.
    /// </summary>
    public int GroundedGeneratorTimeoutSeconds { get; set; } = 35;

    /// <summary>The whole grounded reviewer request (connect + answer).</summary>
    public int GroundedReviewerTimeoutSeconds { get; set; } = 25;

    /// <summary>
    /// Grounded canary: the EXACT channel or thread ids in which /ozetle uses the grounded mode while the global
    /// <see cref="GenerationMode"/> stays Legacy. Empty (the default) means no canary. A thread is its own id: a listed
    /// parent channel does not make its threads grounded, and there is no category or guild-wide inheritance. When the
    /// global mode is Grounded this list changes nothing.
    /// </summary>
    public ulong[] GroundedCanaryChannelIds { get; set; } = [];

    public TimeSpan GroundedGeneratorTimeout => TimeSpan.FromSeconds(GroundedGeneratorTimeoutSeconds);

    public TimeSpan GroundedReviewerTimeout => TimeSpan.FromSeconds(GroundedReviewerTimeoutSeconds);

    /// <summary>The longest single request of any mode (the HTTP client's backstop must not cut a request short).</summary>
    public TimeSpan LongestRequestTimeout =>
        TimeSpan.FromSeconds(Math.Max(RequestTimeoutSeconds, Math.Max(GroundedGeneratorTimeoutSeconds, GroundedReviewerTimeoutSeconds)));

    public SummaryAiProfile GroundedGenerator => new("generator", GroundedGeneratorTimeout);

    public SummaryAiProfile GroundedReviewer => new("reviewer", GroundedReviewerTimeout);

    /// <summary>
    /// The provider target settings, checked against the official API (<see cref="DeepSeek.CheckBaseUrl"/>,
    /// <see cref="DeepSeek.CheckModel"/>): the setting NAMES that are former defaults (used as the official target, with a
    /// warning) and those that are unsupported (the AI path stays closed). Values are never reported.
    /// </summary>
    public (IReadOnlyList<string> Legacy, IReadOnlyList<string> Unsupported) ProviderCheck()
    {
        var legacy = new List<string>();
        var unsupported = new List<string>();
        void Add(string name, ProviderSettingStatus status)
        {
            if (status == ProviderSettingStatus.Legacy)
                legacy.Add($"{Section}:{name}");
            else if (status == ProviderSettingStatus.Unsupported)
                unsupported.Add($"{Section}:{name}");
        }

        Add(nameof(BaseUrl), DeepSeek.CheckBaseUrl(BaseUrl));
        Add(nameof(Model), DeepSeek.CheckModel(Model));
        Add(nameof(GroundedGeneratorModel), DeepSeek.CheckModel(GroundedGeneratorModel));
        Add(nameof(GroundedReviewerModel), DeepSeek.CheckModel(GroundedReviewerModel));
        return (legacy, unsupported);
    }

    /// <summary>Former settings that no longer have any effect (temperature and top_p are ignored with the content review; no effort level is sent).</summary>
    public static readonly IReadOnlyList<string> IgnoredSettings = ["Temperature", "TopP", "ReasoningEffort", "GroundedGeneratorReasoningEffort"];

    /// <summary>
    /// The mode of a run in <paramref name="channelId"/> (the interaction's own channel or thread id). Global Grounded wins
    /// everywhere; otherwise an exact canary match is Grounded; otherwise Legacy. Pure: no state, no clock.
    /// </summary>
    public SummaryModeDecision ResolveGenerationMode(ulong channelId) =>
        GenerationMode == SummaryGenerationMode.Grounded ? new(SummaryGenerationMode.Grounded, SummaryModeSource.Global)
        : Array.IndexOf(GroundedCanaryChannelIds, channelId) >= 0 ? new(SummaryGenerationMode.Grounded, SummaryModeSource.Canary)
        : new(SummaryGenerationMode.Legacy, SummaryModeSource.Legacy);

    /// <summary>The DeepSeek API key: an environment variable (Railway Variables), or a user-secrets key of the same name.</summary>
    public const string ApiKeyVariable = DeepSeek.ApiKeyVariable;

    /// <summary>A canary is a short explicit list, not a rollout system.</summary>
    public const int MaxCanaryChannels = 20;

    /// <summary>Smallest id Discord can issue (timestamp bits above the 22 worker/process/increment bits).</summary>
    public const ulong MinSnowflake = 1UL << 22;

    /// <summary>
    /// Compatibility only: the former endpoint setting. Requests always go to <see cref="DeepSeek.ChatCompletionsUri"/>; unset
    /// or the official base URL is fine, the former OpenCode Go default is accepted with a warning, anything else closes the
    /// AI path of /ozetle (the key is never sent there).
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>Compatibility only: the former model setting (see <see cref="GroundedGeneratorModel"/>). Requests use <see cref="DeepSeek.Model"/>.</summary>
    public string? Model { get; set; }

    /// <summary>
    /// The most member messages one summary reads (newest first when collecting, sent oldest → newest) — and, once the
    /// channel or thread has an earlier TSQ summary, how many new member messages must follow it before the next one.
    /// </summary>
    public int MaxMessages { get; set; } = 100;

    /// <summary>
    /// First summary of a channel or thread (no earlier TSQ summary in its history): fewer usable member messages than this
    /// means no AI request and a private "not enough messages" answer.
    /// </summary>
    public int MinMessages { get; set; } = 5;

    /// <summary>After a summary was posted, the same member waits this long before the next one.</summary>
    public int UserCooldownSeconds { get; set; } = 30;

    /// <summary>After a summary was posted, the same channel or thread waits this long before the next one (whoever asks).</summary>
    public int ChannelCooldownSeconds { get; set; } = 120;

    /// <summary>The roles that may use /ozetle when nothing is configured (any one of them is enough).</summary>
    public static readonly IReadOnlyList<ulong> DefaultAllowedRoleIds =
        [1338605015417487440, 1254401028359458887, 700799880549105674, 702465621992144926, 1066826260803764234, 1333687724669931602];

    /// <summary>
    /// Members need at least ONE of these roles (any-of, never all). Empty (not configured) means
    /// <see cref="DefaultAllowedRoleIds"/>; a configured list replaces the defaults (the configuration binder would otherwise
    /// append to an initialized list).
    /// </summary>
    public ulong[] AllowedRoleIds { get; set; } = [];

    public IReadOnlyList<ulong> EffectiveAllowedRoleIds => AllowedRoleIds.Length > 0 ? AllowedRoleIds : DefaultAllowedRoleIds;

    /// <summary>AI requests running at the same time across the bot; more are refused at once (no queue).</summary>
    public int MaxConcurrentRequests { get; set; } = 2;

    /// <summary>The whole AI request (connect + answer). On timeout nothing is posted and nothing is retried.</summary>
    public int RequestTimeoutSeconds { get; set; } = 25;

    /// <summary>
    /// <c>max_tokens</c>. With thinking disabled it only has to hold the answer: the prompt asks for 150–250 words, which
    /// measured ~640 tokens for 100 messages.
    /// </summary>
    public int MaxOutputTokens { get; set; } = 1200;

    /// <summary>
    /// The LEGACY request only. True (default): <c>thinking: {"type": "disabled"}</c>. False: <c>thinking: {"type": "enabled"}</c>
    /// (no effort level is ever sent). The grounded generator and reviewer always run with thinking disabled. The API itself
    /// defaults to thinking ON, so the value is always sent explicitly.
    /// </summary>
    public bool DisableThinking { get; set; } = true;

    public TimeSpan RequestTimeout => TimeSpan.FromSeconds(RequestTimeoutSeconds);
    public TimeSpan UserCooldown => TimeSpan.FromSeconds(UserCooldownSeconds);
    public TimeSpan ChannelCooldown => TimeSpan.FromSeconds(ChannelCooldownSeconds);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MaxMessages is < 10 or > 200)
            errors.Add($"{Section}:MaxMessages must be 10-200 (got {MaxMessages})");
        if (MinMessages < 1 || MinMessages > MaxMessages)
            errors.Add($"{Section}:MinMessages must be 1-MaxMessages (got {MinMessages})");
        if (UserCooldownSeconds is < 0 or > 3600)
            errors.Add($"{Section}:UserCooldownSeconds must be 0-3600 (got {UserCooldownSeconds})");
        if (ChannelCooldownSeconds is < 0 or > 3600)
            errors.Add($"{Section}:ChannelCooldownSeconds must be 0-3600 (got {ChannelCooldownSeconds})");
        if (MaxConcurrentRequests is < 1 or > 10)
            errors.Add($"{Section}:MaxConcurrentRequests must be 1-10 (got {MaxConcurrentRequests})");
        if (RequestTimeoutSeconds is < 5 or > 120)
            errors.Add($"{Section}:RequestTimeoutSeconds must be 5-120 (got {RequestTimeoutSeconds})");
        if (MaxOutputTokens is < 200 or > 4000)
            errors.Add($"{Section}:MaxOutputTokens must be 200-4000 (got {MaxOutputTokens})");
        if (!Enum.IsDefined(GenerationMode))
            errors.Add($"{Section}:GenerationMode must be Legacy or Grounded (got '{GenerationMode}')");
        if (GroundedMaxOutputTokens is < 500 or > 4000)
            errors.Add($"{Section}:GroundedMaxOutputTokens must be 500-4000 (got {GroundedMaxOutputTokens})");
        if (GroundedGeneratorTimeoutSeconds is < 5 or > 120)
            errors.Add($"{Section}:GroundedGeneratorTimeoutSeconds must be 5-120 (got {GroundedGeneratorTimeoutSeconds})");
        if (GroundedReviewerTimeoutSeconds is < 5 or > 120)
            errors.Add($"{Section}:GroundedReviewerTimeoutSeconds must be 5-120 (got {GroundedReviewerTimeoutSeconds})");
        if (GroundedCanaryChannelIds.Length > MaxCanaryChannels || GroundedCanaryChannelIds.Any(id => id is < MinSnowflake or > long.MaxValue))
            errors.Add($"{Section}:GroundedCanaryChannelIds must contain at most {MaxCanaryChannels} Discord channel or thread ids (got {string.Join(", ", GroundedCanaryChannelIds)})");
        if (AllowedRoleIds.Any(id => id is < MinSnowflake or > long.MaxValue))
            errors.Add($"{Section}:AllowedRoleIds must contain Discord role ids only (got {string.Join(", ", AllowedRoleIds)})");
        return errors;
    }
}
