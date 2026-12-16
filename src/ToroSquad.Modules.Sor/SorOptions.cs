using ToroSquad.Ai;

namespace ToroSquad.Modules.Sor;

/// <summary>
/// Section "Sor". Nothing here is a secret: the API key is the shared <see cref="DeepSeek.ApiKeyVariable"/>. The provider is
/// the official DeepSeek API with the fixed model <c>deepseek-flash</c>, thinking disabled and the content review on; the
/// endpoint and model can not be redirected by configuration (<see cref="BaseUrl"/> and <see cref="Model"/> are
/// compatibility checks only). Limits are starting product settings (not the provider's plan); the per-guild ones can be
/// changed within <see cref="SorLimits"/> bounds by /tsq-admin modul:sor. Validated at startup, except the provider target
/// settings, which never stop the bot (an unsupported value closes only Sor's AI path).
/// </summary>
public sealed class SorOptions
{
    public const string Section = "Sor";

    /// <summary>
    /// Compatibility only: the former endpoint setting. Requests always go to <see cref="DeepSeek.ChatCompletionsUri"/>; unset or
    /// the official base URL is fine, the former OpenCode Go default is accepted with a warning, anything else closes Sor's AI
    /// path (the key is never sent there).
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// Compatibility only: the former model setting. Unset or <c>deepseek-flash</c> is the official model; the former default
    /// <c>deepseek-v4.1-flash</c> is mapped to it with a warning; anything else closes Sor's AI path (never sent).
    /// </summary>
    public string? Model { get; set; }

    /// <summary>
    /// Questions WITHOUT the web tool only. True (default): <c>thinking: {"type": "disabled"}</c>. False: thinking enabled (no
    /// effort level is ever sent). A request that offers web search always runs with thinking disabled.
    /// </summary>
    public bool DisableThinking { get; set; } = true;

    /// <summary>
    /// Automatic web research (default on): /sor offers DeepSeek's own <c>deepseek_web_search</c> tool for questions that need
    /// current, public information (<see cref="Application.SorWebPolicy"/>); everything else goes without any tool. Off: no
    /// question gets the tool, normal answers and memory keep working.
    /// </summary>
    public bool WebSearchEnabled { get; set; } = true;

    /// <summary><c>max_tokens</c>: the answer AND the memory candidates together (per inference step when the web tool runs).</summary>
    public int MaxOutputTokens { get; set; } = 1200;

    /// <summary>The whole request without the web tool (connect + answer). On timeout nothing is posted and nothing is retried.</summary>
    public int RequestTimeoutSeconds { get; set; } = 25;

    /// <summary>The whole request that offers the web tool (searches and answer, one HTTP request).</summary>
    public int WebRequestTimeoutSeconds { get; set; } = 45;

    /// <summary>
    /// The input budget in tokens (system + history + context + question). There is no exact tokenizer here: the estimate is
    /// conservative (<see cref="CharsPerToken"/> characters per token) and the oldest turns, then the least relevant notes,
    /// are left out first.
    /// </summary>
    public int MaxInputTokens { get; set; } = 6000;

    /// <summary>The longest question (Discord's own option and modal limits are set to the same value).</summary>
    public int MaxQuestionLength { get; set; } = 4000;

    /// <summary>Sor generations running at the same time across every guild (all Sor calls together; TSQ Özet has its own limit); more are refused at once (no queue).</summary>
    public int MaxConcurrentRequests { get; set; } = 5;

    /// <summary>Default member cooldown between two questions (per guild and member; /tsq-admin can change it).</summary>
    public int UserCooldownSeconds { get; set; } = 5;

    /// <summary>Default questions per member per day (guild time zone day; web and non-web questions share it).</summary>
    public int UserDailyLimit { get; set; } = 50;

    /// <summary>Default questions per guild per day (guild time zone day).</summary>
    public int GuildDailyLimit { get; set; } = 1000;

    /// <summary>Default most recent completed question/answer pairs sent as context (and the most a conversation keeps).</summary>
    public int MaxContextTurns { get; set; } = 8;

    /// <summary>Default inactivity after which the next /sor starts a new conversation.</summary>
    public int ConversationIdleMinutes { get; set; } = 60;

    /// <summary>Default retention of conversations and their turns, counted from the last activity.</summary>
    public int HistoryRetentionHours { get; set; } = 24;

    /// <summary>The most remembered notes a member has in one guild.</summary>
    public int MaxMemoryItems { get; set; } = 30;

    /// <summary>The longest remembered note.</summary>
    public int MaxMemoryItemLength { get; set; } = 240;

    /// <summary>The most notes put into one request (the asker's and a mentioned member's shared ones together).</summary>
    public int MaxMemoryItemsPerRequest { get; set; } = 6;

    /// <summary>Conservative characters-per-token estimate for Turkish and English text.</summary>
    public const int CharsPerToken = 3;

    public TimeSpan RequestTimeout => TimeSpan.FromSeconds(RequestTimeoutSeconds);

    public TimeSpan WebRequestTimeout => TimeSpan.FromSeconds(WebRequestTimeoutSeconds);

    /// <summary>The longest single request (the HTTP client's backstop and the cleanup of unfinished work must not cut it short).</summary>
    public TimeSpan LongestRequestTimeout => TimeSpan.FromSeconds(Math.Max(RequestTimeoutSeconds, WebRequestTimeoutSeconds));

    public SorLimits DefaultLimits => new(UserCooldownSeconds, UserDailyLimit, GuildDailyLimit, MaxContextTurns, ConversationIdleMinutes, HistoryRetentionHours);

    /// <summary>
    /// The one request of a question: without the web tool (thinking as configured, <see cref="RequestTimeout"/>), or offering
    /// it (thinking always disabled, <see cref="WebRequestTimeout"/>).
    /// </summary>
    public AiChatRequest Request(IReadOnlyList<AiMessage> messages, bool web = false) => new(
        messages,
        MaxOutputTokens,
        web || DisableThinking ? AiThinking.Disabled : AiThinking.Enabled,
        web ? WebRequestTimeout : RequestTimeout,
        web);

    /// <summary>The provider target settings: names of former defaults (used as the official target) and of unsupported values (AI path closed). Never values.</summary>
    public (IReadOnlyList<string> Legacy, IReadOnlyList<string> Unsupported) ProviderCheck()
    {
        var legacy = new List<string>();
        var unsupported = new List<string>();
        foreach (var (name, status) in new[] { (nameof(BaseUrl), DeepSeek.CheckBaseUrl(BaseUrl)), (nameof(Model), DeepSeek.CheckModel(Model)) })
        {
            if (status == ProviderSettingStatus.Legacy)
                legacy.Add($"{Section}:{name}");
            else if (status == ProviderSettingStatus.Unsupported)
                unsupported.Add($"{Section}:{name}");
        }

        return (legacy, unsupported);
    }

    /// <summary>Former settings that no longer have any effect (temperature and top_p are ignored with the content review; no effort level is sent).</summary>
    public static readonly IReadOnlyList<string> IgnoredSettings = ["Temperature", "TopP", "ReasoningEffort"];

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        Range(errors, nameof(MaxOutputTokens), MaxOutputTokens, 200, 4000);
        Range(errors, nameof(RequestTimeoutSeconds), RequestTimeoutSeconds, 5, 120);
        Range(errors, nameof(WebRequestTimeoutSeconds), WebRequestTimeoutSeconds, 10, 120);
        Range(errors, nameof(MaxInputTokens), MaxInputTokens, 1500, 32000);
        Range(errors, nameof(MaxQuestionLength), MaxQuestionLength, 100, 4000);
        Range(errors, nameof(MaxConcurrentRequests), MaxConcurrentRequests, 1, 5);
        Range(errors, nameof(MaxMemoryItems), MaxMemoryItems, 1, 100);
        Range(errors, nameof(MaxMemoryItemLength), MaxMemoryItemLength, 40, 500);
        Range(errors, nameof(MaxMemoryItemsPerRequest), MaxMemoryItemsPerRequest, 0, 20);
        Range(errors, nameof(HistoryRetentionHours), HistoryRetentionHours, 1, SorLimits.MaxHistoryHours);
        foreach (var problem in DefaultLimits.Problems())
            errors.Add($"{Section}:{problem}");
        return errors;
    }

    private static void Range(List<string> errors, string name, int value, int min, int max)
    {
        if (value < min || value > max)
            errors.Add($"{Section}:{name} must be {min}-{max} (got {value})");
    }
}

/// <summary>
/// The limits one guild runs with: the configured defaults, or the guild's own values from /tsq-admin. Bounds are fixed in
/// code so a typo cannot open an unlimited budget.
/// </summary>
public sealed record SorLimits(int UserCooldownSeconds, int UserDailyLimit, int GuildDailyLimit, int MaxContextTurns, int IdleMinutes, int HistoryHours)
{
    public const int MaxCooldownSeconds = 3600;
    public const int MaxUserDaily = 500;
    public const int MaxGuildDaily = 5000;
    public const int MaxTurns = 8;
    public const int MinIdleMinutes = 5;
    public const int MaxIdleMinutes = 24 * 60;
    public const int MaxHistoryHours = 24;

    public TimeSpan Cooldown => TimeSpan.FromSeconds(UserCooldownSeconds);
    public TimeSpan Idle => TimeSpan.FromMinutes(IdleMinutes);
    public TimeSpan History => TimeSpan.FromHours(HistoryHours);

    /// <summary>
    /// Every value moved into its bounds, then the cross rules applied by NARROWING (the member limit never above the guild
    /// limit, the idle time never above the retention). A stored stricter value is never replaced by a larger default.
    /// </summary>
    public SorLimits Clamped()
    {
        var guild = Math.Clamp(GuildDailyLimit, 1, MaxGuildDaily);
        var hours = Math.Clamp(HistoryHours, 1, MaxHistoryHours);
        return new SorLimits(
            Math.Clamp(UserCooldownSeconds, 0, MaxCooldownSeconds),
            Math.Min(Math.Clamp(UserDailyLimit, 1, MaxUserDaily), guild),
            guild,
            Math.Clamp(MaxContextTurns, 0, MaxTurns),
            Math.Min(Math.Clamp(IdleMinutes, MinIdleMinutes, MaxIdleMinutes), Math.Max(MinIdleMinutes, hours * 60)),
            hours);
    }

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (UserCooldownSeconds is < 0 or > MaxCooldownSeconds)
            problems.Add($"UserCooldownSeconds must be 0-{MaxCooldownSeconds} (got {UserCooldownSeconds})");
        if (UserDailyLimit is < 1 or > MaxUserDaily)
            problems.Add($"UserDailyLimit must be 1-{MaxUserDaily} (got {UserDailyLimit})");
        if (GuildDailyLimit is < 1 or > MaxGuildDaily)
            problems.Add($"GuildDailyLimit must be 1-{MaxGuildDaily} (got {GuildDailyLimit})");
        if (UserDailyLimit > GuildDailyLimit)
            problems.Add($"UserDailyLimit must not exceed GuildDailyLimit (got {UserDailyLimit} > {GuildDailyLimit})");
        if (MaxContextTurns is < 0 or > MaxTurns)
            problems.Add($"MaxContextTurns must be 0-{MaxTurns} (got {MaxContextTurns})");
        if (IdleMinutes is < MinIdleMinutes or > MaxIdleMinutes)
            problems.Add($"ConversationIdleMinutes must be {MinIdleMinutes}-{MaxIdleMinutes} (got {IdleMinutes})");
        if (HistoryHours is < 1 or > MaxHistoryHours)
            problems.Add($"HistoryRetentionHours must be 1-{MaxHistoryHours} (got {HistoryHours})");
        if (IdleMinutes > HistoryHours * 60)
            problems.Add($"ConversationIdleMinutes must not exceed the history retention (got {IdleMinutes} min > {HistoryHours} h)");
        return problems;
    }
}
