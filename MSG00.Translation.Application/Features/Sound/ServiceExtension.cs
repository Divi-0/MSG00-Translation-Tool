using Microsoft.Extensions.DependencyInjection;

namespace MSG00.Translation.Application.Features.Sound;

public static class ServiceExtension
{
    public static IServiceCollection AddSound(this IServiceCollection services)
    {
        services.AddSingleton<IMusicService, MusicService>();

        return services;
    }
}
