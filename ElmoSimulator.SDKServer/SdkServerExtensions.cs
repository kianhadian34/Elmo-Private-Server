using ElmoSimulator.Common.Manager;
using ElmoSimulator.SDKServer.Controllers;
using ElmoSimulator.SDKServer.Services;

namespace ElmoSimulator.SDKServer
{
    public static class SdkServerExtensions
    {
        public static IServiceCollection AddSdkServer(this IServiceCollection services)
        {
            services.AddScoped<IAuthService, AuthService>();

            services.AddControllers()
                    .AddApplicationPart(typeof(SDKController).Assembly);

            return services;
        }
    }
}
