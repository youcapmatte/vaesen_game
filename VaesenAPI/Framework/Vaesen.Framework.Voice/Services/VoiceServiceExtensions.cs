using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vaesen.Framework.Voice.Models;

namespace Vaesen.Framework.Voice.Services;

public static class VoiceServiceExtensions
{
    /// <summary>
    /// In-game voice over LiveKit ("Voice" section). Controller: VoiceController. Needs AddCommonServices (characters,
    /// guilds). Without a configured LiveKit server, joining answers 503 and the game plays without voice.
    /// </summary>
    public static IServiceCollection AddVoiceServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<VoiceOptions>(configuration.GetSection(VoiceOptions.SectionName));
        services.AddSingleton<VoiceService>();
        return services;
    }
}
