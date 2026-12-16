using Microsoft.Extensions.Logging;
using ToroSquad.Ai;

namespace ToroSquad.Modules.Sor.Application;

/// <summary>
/// The provider target of /sor as configured: <see cref="Supported"/> is false when a former endpoint or model setting has
/// a value that is not the official target nor a known former default — then the AI path stays closed (no request, the key
/// never leaves) while the rest of the bot runs. Only setting NAMES are kept and logged, never values.
/// </summary>
public sealed record SorProvider(IReadOnlyList<string> LegacySettings, IReadOnlyList<string> UnsupportedSettings, IReadOnlyList<string> IgnoredSettings)
{
    public bool Supported => UnsupportedSettings.Count == 0;

    public static SorProvider Create(SorOptions options, IReadOnlyList<string> ignored, ILogger? logger)
    {
        var (legacy, unsupported) = options.ProviderCheck();
        var provider = new SorProvider(legacy, unsupported, ignored);
        if (logger is not null && (legacy.Count > 0 || unsupported.Count > 0 || ignored.Count > 0))
        {
            logger.LogWarning(
                "Sor provider settings: former defaults used as the official DeepSeek target [{Legacy}]; unsupported, AI path closed [{Unsupported}]; ignored [{Ignored}]",
                string.Join(", ", legacy), string.Join(", ", unsupported), string.Join(", ", ignored));
        }

        return provider;
    }
}
